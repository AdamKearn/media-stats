using System;
using System.IO;
using System.Linq;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Logging;
using MediaStats.Core;
using MediaStats.Core.Data;
using MediaStats.Core.Model;
using MediaStats.Core.Util;

namespace MediaStats.Emby
{
    /// <summary>Starts the MediaStats engine with the Emby server and forwards server events to it.</summary>
    public sealed class EntryPoint : IServerEntryPoint
    {
        private readonly ISessionManager _sessions;
        private readonly ILibraryManager _library;
        private readonly ILogger _logger;
        private readonly EmbyAdapter _adapter;
        private readonly IServerApplicationHost _host;

        public EntryPoint(IServerApplicationHost host, IUserManager users, ILibraryManager library, ISessionManager sessions, ILogManager logManager)
        {
            _host = host;
            _sessions = sessions;
            _library = library;
            _logger = logManager.GetLogger("MediaStats");
            _adapter = new EmbyAdapter(host, users, library, sessions);
        }

        /// <summary>The running engine; null until the server has started the entry point.</summary>
        public static MediaStatsEngine Engine { get; private set; }

        public void Run()
        {
            var plugin = Plugin.Instance ?? throw new InvalidOperationException("MediaStats plugin instance is not available.");
            var log = new LoggerBridge(_logger);

            // Emby's SDK has no managed SQLite API; bind to the native SQLite library the server ships.
            var serverDir = Path.GetDirectoryName(typeof(IServerApplicationHost).Assembly.Location);
            var provider = new NativeSqliteProvider(new[] { serverDir, Path.Combine(serverDir ?? string.Empty, "..", "lib") });

            Engine = new MediaStatsEngine(
                _adapter,
                provider,
                () => plugin.Configuration.Settings ?? new MediaStatsSettings(),
                s =>
                {
                    plugin.Configuration.Settings = s;
                    plugin.SaveConfiguration();
                },
                Path.Combine(plugin.DataFolderPath, "data"),
                log);
            Engine.Start();

            _sessions.PlaybackStart += OnPlaybackStart;
            _sessions.PlaybackProgress += OnPlaybackProgress;
            _sessions.PlaybackStopped += OnPlaybackStopped;
            _sessions.SessionStarted += OnSessionStarted;
            _library.ItemAdded += OnItemAdded;
            _library.ItemUpdated += OnItemUpdated;
            _library.ItemRemoved += OnItemRemoved;
        }

        private void OnPlaybackStart(object sender, PlaybackProgressEventArgs e) => Forward(PlaybackEventKind.Start, e, false);

        private void OnPlaybackProgress(object sender, PlaybackProgressEventArgs e) => Forward(PlaybackEventKind.Progress, e, false);

        private void OnPlaybackStopped(object sender, PlaybackStopEventArgs e) => Forward(PlaybackEventKind.Stop, e, e.PlayedToCompletion);

        private void Forward(PlaybackEventKind kind, PlaybackProgressEventArgs e, bool completed)
        {
            try
            {
                var engine = Engine;
                var item = e.Item;
                if (engine == null || item == null || e.Users == null || e.Users.Count == 0) return;
                var session = e.Session;
                var now = DateTime.UtcNow;
                var transcode = EmbyAdapter.MapTranscode(session?.TranscodingInfo);
                var method = session?.PlayState?.PlayMethod?.ToString();
                var library = e.CollectionFolders?.FirstOrDefault();
                foreach (var user in e.Users.Where(u => u != null))
                {
                    engine.Tracker.Enqueue(new PlaybackEvent
                    {
                        Kind = kind,
                        TimestampUtc = now,
                        ServerSessionId = session?.Id,
                        PlaySessionId = e.PlaySessionId,
                        UserId = EmbyAdapter.UserId(user),
                        UserName = user.Name,
                        ItemId = EmbyAdapter.ItemId(item),
                        ItemType = item.GetType().Name,
                        ItemName = item.Name,
                        LibraryId = library != null ? EmbyAdapter.ItemId(library) : null,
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
                        SourceBitrate = e.MediaSource?.Bitrate,
                    });
                }
            }
            catch (Exception ex)
            {
                _logger.ErrorException("MediaStats: failed to queue playback event", ex);
            }
        }

        private void OnSessionStarted(object sender, SessionEventArgs e)
        {
            var s = e.SessionInfo;
            if (s == null || string.IsNullOrEmpty(s.UserId)) return;
            Engine?.Tracker.RecordUserActive(s.UserId, s.UserName, s.Client, s.DeviceName);
        }

        private static bool IsCatalogue(BaseItem item) => item != null && !item.IsVirtualItem && EmbyAdapter.CatalogueTypes.Contains(item.GetType().Name);

        private void OnItemAdded(object sender, ItemChangeEventArgs e)
        {
            var item = e.Item;
            if (!IsCatalogue(item)) return;
            Engine?.Library.OnItemAdded(() => _adapter.Map(item, includePeople: false));
        }

        private void OnItemUpdated(object sender, ItemChangeEventArgs e)
        {
            var item = e.Item;
            if (!IsCatalogue(item)) return;
            Engine?.Library.OnItemUpdated(() => _adapter.Map(item, includePeople: false));
        }

        private void OnItemRemoved(object sender, ItemChangeEventArgs e)
        {
            if (e.Item != null) Engine?.Library.OnItemRemoved(EmbyAdapter.ItemId(e.Item));
        }

        public void Dispose()
        {
            _sessions.PlaybackStart -= OnPlaybackStart;
            _sessions.PlaybackProgress -= OnPlaybackProgress;
            _sessions.PlaybackStopped -= OnPlaybackStopped;
            _sessions.SessionStarted -= OnSessionStarted;
            _library.ItemAdded -= OnItemAdded;
            _library.ItemUpdated -= OnItemUpdated;
            _library.ItemRemoved -= OnItemRemoved;
            Engine?.Dispose();
            Engine = null;
        }

        private sealed class LoggerBridge : IStatsLogger
        {
            private readonly ILogger _l;

            public LoggerBridge(ILogger l) { _l = l; }

            public void Debug(string message) => _l.Debug(message);

            public void Info(string message) => _l.Info(message);

            public void Warn(string message) => _l.Warn(message);

            public void Error(string message, Exception ex = null)
            {
                if (ex != null) _l.ErrorException(message, ex);
                else _l.Error(message);
            }
        }
    }
}
