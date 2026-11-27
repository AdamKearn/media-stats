using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaStats.Core;
using MediaStats.Core.Model;
using MediaStats.Core.Util;
using MediaStats.Jellyfin.Data;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MediaStats.Jellyfin
{
    /// <summary>Singleton owning the MediaStats engine for the lifetime of the Jellyfin process.</summary>
    public sealed class EngineHost : IHostedService, IDisposable
    {
        private readonly ISessionManager _sessions;
        private readonly ILibraryManager _library;
        private readonly ILogger<EngineHost> _logger;
        private readonly JellyfinAdapter _adapter;
        private MediaStatsEngine _engine;

        public EngineHost(IServerApplicationHost host, IUserManager users, ILibraryManager library, ISessionManager sessions, ILogger<EngineHost> logger)
        {
            _sessions = sessions;
            _library = library;
            _logger = logger;
            _adapter = new JellyfinAdapter(host, users, library, sessions);
        }

        public MediaStatsEngine Engine => _engine ?? throw new InvalidOperationException("MediaStats has not started yet.");

        public Task StartAsync(CancellationToken cancellationToken)
        {
            var plugin = Plugin.Instance ?? throw new InvalidOperationException("MediaStats plugin instance is not available.");
            var log = new LoggerBridge(_logger);
            _engine = new MediaStatsEngine(
                _adapter,
                new MicrosoftSqliteProvider(),
                () => plugin.Configuration.Settings ?? new MediaStatsSettings(),
                s =>
                {
                    plugin.Configuration.Settings = s;
                    plugin.SaveConfiguration();
                },
                Path.Combine(plugin.DataFolderPath, "data"),
                log);
            _engine.Start();

            _sessions.PlaybackStart += OnPlaybackStart;
            _sessions.PlaybackProgress += OnPlaybackProgress;
            _sessions.PlaybackStopped += OnPlaybackStopped;
            _sessions.SessionStarted += OnSessionStarted;
            _library.ItemAdded += OnItemAdded;
            _library.ItemUpdated += OnItemUpdated;
            _library.ItemRemoved += OnItemRemoved;
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            Unhook();
            _engine?.Dispose();
            return Task.CompletedTask;
        }

        private void Unhook()
        {
            _sessions.PlaybackStart -= OnPlaybackStart;
            _sessions.PlaybackProgress -= OnPlaybackProgress;
            _sessions.PlaybackStopped -= OnPlaybackStopped;
            _sessions.SessionStarted -= OnSessionStarted;
            _library.ItemAdded -= OnItemAdded;
            _library.ItemUpdated -= OnItemUpdated;
            _library.ItemRemoved -= OnItemRemoved;
        }

        // ---- Event handlers: capture cheap values only; anything expensive is deferred to the worker.

        private void OnPlaybackStart(object sender, PlaybackProgressEventArgs e) => Forward(PlaybackEventKind.Start, e, false);

        private void OnPlaybackProgress(object sender, PlaybackProgressEventArgs e) => Forward(PlaybackEventKind.Progress, e, false);

        private void OnPlaybackStopped(object sender, PlaybackStopEventArgs e) => Forward(PlaybackEventKind.Stop, e, e.PlayedToCompletion);

        private void Forward(PlaybackEventKind kind, PlaybackProgressEventArgs e, bool completed)
        {
            try
            {
                var item = e.Item;
                if (item == null || e.Users == null || e.Users.Count == 0) return;
                var session = e.Session;
                var now = DateTime.UtcNow;
                var transcode = JellyfinAdapter.MapTranscode(session?.TranscodingInfo);
                var method = session?.PlayState?.PlayMethod?.ToString();
                foreach (var user in e.Users.Where(u => u != null))
                {
                    _engine?.Tracker.Enqueue(new PlaybackEvent
                    {
                        Kind = kind,
                        TimestampUtc = now,
                        ServerSessionId = session?.Id,
                        PlaySessionId = e.PlaySessionId,
                        UserId = user.Id.ToString("N"),
                        UserName = user.Username,
                        ItemId = item.Id.ToString("N"),
                        ItemType = item.GetBaseItemKind().ToString(),
                        ItemName = item.Name,
                        RuntimeTicks = item.RunTimeTicks,
                        ResolveItem = () => _adapter.Map(item, includePeople: true),
                        PositionTicks = e.PlaybackPositionTicks,
                        IsPaused = e.IsPaused,
                        PlayedToCompletion = completed,
                        Client = e.ClientName ?? session?.Client,
                        AppVersion = session?.ApplicationVersion,
                        DeviceName = e.DeviceName ?? session?.DeviceName,
                        DeviceId = e.DeviceId ?? session?.DeviceId,
                        PlayMethod = method,
                        Transcode = transcode,
                    });
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "MediaStats: failed to queue playback event");
            }
        }

        private void OnSessionStarted(object sender, SessionEventArgs e)
        {
            var s = e.SessionInfo;
            if (s == null || s.UserId == Guid.Empty) return;
            _engine?.Tracker.RecordUserActive(s.UserId.ToString("N"), s.UserName, s.Client, s.DeviceName);
        }

        private void OnItemAdded(object sender, ItemChangeEventArgs e)
        {
            var item = e.Item;
            if (item == null || item.IsVirtualItem || !IsCatalogue(item)) return;
            _engine?.Library.OnItemAdded(() => _adapter.Map(item, includePeople: false));
        }

        private void OnItemUpdated(object sender, ItemChangeEventArgs e)
        {
            var item = e.Item;
            if (item == null || item.IsVirtualItem || !IsCatalogue(item)) return;
            _engine?.Library.OnItemUpdated(() => _adapter.Map(item, includePeople: false));
        }

        private void OnItemRemoved(object sender, ItemChangeEventArgs e)
        {
            if (e.Item != null) _engine?.Library.OnItemRemoved(e.Item.Id.ToString("N"));
        }

        private static bool IsCatalogue(MediaBrowser.Controller.Entities.BaseItem item)
        {
            switch (item.GetBaseItemKind())
            {
                case global::Jellyfin.Data.Enums.BaseItemKind.Movie:
                case global::Jellyfin.Data.Enums.BaseItemKind.Series:
                case global::Jellyfin.Data.Enums.BaseItemKind.Season:
                case global::Jellyfin.Data.Enums.BaseItemKind.Episode:
                case global::Jellyfin.Data.Enums.BaseItemKind.MusicArtist:
                case global::Jellyfin.Data.Enums.BaseItemKind.MusicAlbum:
                case global::Jellyfin.Data.Enums.BaseItemKind.Audio:
                case global::Jellyfin.Data.Enums.BaseItemKind.MusicVideo:
                    return true;
                default:
                    return false;
            }
        }

        public void Dispose()
        {
            Unhook();
            _engine?.Dispose();
        }

        private sealed class LoggerBridge : IStatsLogger
        {
            private readonly ILogger _l;

            public LoggerBridge(ILogger l) { _l = l; }

            public void Debug(string message) => _l.LogDebug("{Message}", message);

            public void Info(string message) => _l.LogInformation("{Message}", message);

            public void Warn(string message) => _l.LogWarning("{Message}", message);

            public void Error(string message, Exception ex = null) => _l.LogError(ex, "{Message}", message);
        }
    }
}
