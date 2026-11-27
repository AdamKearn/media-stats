using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MediaStats.Core.Data;
using MediaStats.Core.Model;
using MediaStats.Core.Util;

namespace MediaStats.Core.Collection
{
    /// <summary>
    /// Turns raw start/progress/stop events into accurate, de-duplicated playback sessions.
    ///
    /// Watch time is wall-clock time spent un-paused between consecutive events. When a client
    /// goes quiet for longer than <see cref="GapCapSeconds"/> the elapsed time is not trusted and the
    /// change in playback position is counted instead, so clients that never report a pause (or
    /// disconnect) cannot inflate watch time. Seeking therefore never adds watch time either.
    ///
    /// All state mutations happen on the <see cref="WorkQueue"/> thread.
    /// </summary>
    public sealed class PlaybackTracker
    {
        public const double GapCapSeconds = 180;
        private const double SeekToleranceSeconds = 30;
        private static readonly TimeSpan RecentlyClosedWindow = TimeSpan.FromMinutes(2);
        private static readonly TimeSpan UserActiveThrottle = TimeSpan.FromMinutes(30);

        private readonly StatsDatabase _db;
        private readonly WorkQueue _queue;
        private readonly Func<MediaStatsSettings> _settings;
        private readonly IClock _clock;
        private readonly IStatsLogger _log;

        // Owned by the worker thread.
        private readonly Dictionary<string, TrackedSession> _active = new Dictionary<string, TrackedSession>(StringComparer.Ordinal);
        private readonly Dictionary<string, DateTime> _recentlyClosed = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        private readonly Dictionary<string, DateTime> _userActive = new Dictionary<string, DateTime>(StringComparer.Ordinal);

        // Snapshot readable from any thread.
        private volatile TrackedSession[] _snapshot = Array.Empty<TrackedSession>();

        public PlaybackTracker(StatsDatabase db, WorkQueue queue, Func<MediaStatsSettings> settings, IClock clock, IStatsLogger log)
        {
            _db = db;
            _queue = queue;
            _settings = settings;
            _clock = clock ?? SystemClock.Instance;
            _log = log ?? NullLogger.Instance;
        }

        /// <summary>Raised on the worker thread after a session is closed and persisted.</summary>
        public event Action<TrackedSession> SessionClosed;

        public DateTime? LastEventUtc { get; private set; }

        public IReadOnlyList<TrackedSession> ActiveSessions => _snapshot;

        // ------------------------------------------------------------------ public entry points (any thread)

        public void Enqueue(PlaybackEvent e)
        {
            if (e == null) return;
            if (e.TimestampUtc == default) e.TimestampUtc = _clock.UtcNow;
            _queue.Enqueue(() => Handle(e));
        }

        /// <summary>Periodic housekeeping: time out silent sessions and persist progress.</summary>
        public void Tick() => _queue.Enqueue(TickCore);

        public void RecordUserActive(string userId, string userName, string client, string deviceName)
        {
            var now = _clock.UtcNow;
            _queue.Enqueue(() => UserActiveCore(Ids.Normalise(userId), userName, client, deviceName, now));
        }

        /// <summary>Closes sessions left open by a previous unclean shutdown. Call once at startup.</summary>
        public void RecoverOnStartup()
        {
            _queue.Enqueue(() =>
            {
                var s = _settings();
                var n = _db.Write(c => Repositories.RecoverOrphanedSessions(c, s.MinimumPlaySeconds, s.CompletionThresholdPercent));
                if (n > 0) _log.Info("MediaStats: recovered " + n + " playback session(s) interrupted by a server restart");
            });
        }

        /// <summary>Closes every open session (graceful server shutdown).</summary>
        public void Shutdown()
        {
            _queue.Enqueue(() =>
            {
                foreach (var s in _active.Values.ToList()) Close(s, s.LastEventAt, "server_shutdown", false);
            });
        }

        // ------------------------------------------------------------------ worker-thread logic

        internal void Handle(PlaybackEvent e)
        {
            var settings = _settings();
            if (!settings.CollectionEnabled) return;

            e.UserId = Ids.Normalise(e.UserId);
            e.ItemId = Ids.Normalise(e.ItemId);
            e.LibraryId = Ids.Normalise(e.LibraryId);
            if (e.UserId == null || e.ItemId == null) return;
            if (settings.IsUserExcluded(e.UserId) || settings.IsLibraryExcluded(e.LibraryId)) return;
            if (!string.IsNullOrEmpty(e.ItemType) && !ItemTypes.Trackable.Contains(e.ItemType)) return;

            LastEventUtc = e.TimestampUtc;
            var key = BaseKey(e);
            _active.TryGetValue(key, out var s);

            switch (e.Kind)
            {
                case PlaybackEventKind.Start:
                    if (s != null)
                    {
                        // Duplicate/re-sent start for a playback we already track: continuation, not a new play.
                        Advance(s, e, settings);
                        break;
                    }

                    s = Create(e, key, settings);
                    break;

                case PlaybackEventKind.Progress:
                    if (s == null)
                    {
                        // Late progress after a stop must not resurrect the session.
                        if (_recentlyClosed.TryGetValue(key, out var closedAt) && e.TimestampUtc - closedAt < RecentlyClosedWindow) return;

                        // Missed start (e.g. plugin loaded mid-playback): begin tracking from now.
                        s = Create(e, key, settings);
                        break;
                    }

                    Advance(s, e, settings);
                    MaybePersist(s, settings, e.TimestampUtc);
                    break;

                case PlaybackEventKind.Stop:
                    if (s == null) return; // duplicate or unknown stop
                    Advance(s, e, settings);
                    Close(s, e.TimestampUtc, "stopped", e.PlayedToCompletion);
                    break;
            }

            PublishSnapshot();
        }

        private static string BaseKey(PlaybackEvent e)
        {
            // PlaySessionId is deliberately excluded: servers regenerate it when the audio track or quality
            // changes mid-playback, which would otherwise split one viewing into several sessions.
            var session = e.ServerSessionId ?? e.DeviceId ?? string.Empty;
            return session + "|" + e.UserId + "|" + e.ItemId;
        }

        private TrackedSession Create(PlaybackEvent e, string key, MediaStatsSettings settings)
        {
            // One server session plays one item at a time per user: anything else still open for it has ended.
            var sessionPrefix = (e.ServerSessionId ?? e.DeviceId ?? string.Empty) + "|" + e.UserId + "|";
            foreach (var other in _active.Values.Where(x => x.Key.StartsWith(sessionPrefix, StringComparison.Ordinal) && BaseKeyOf(x) != key).ToList())
            {
                Close(other, other.LastEventAt, "replaced", false);
            }

            MediaItemInfo item = null;
            try
            {
                item = e.ResolveItem?.Invoke();
            }
            catch (Exception ex)
            {
                _log.Warn("MediaStats: could not resolve metadata for item " + e.ItemId + ": " + ex.Message);
            }

            var t = e.TimestampUtc;
            var s = new TrackedSession
            {
                Key = key + "|" + Time.ToUnixSeconds(t).ToString(CultureInfo.InvariantCulture),
                ServerSessionId = e.ServerSessionId,
                UserId = e.UserId,
                UserName = e.UserName,
                ItemId = e.ItemId,
                ItemType = item?.Type ?? e.ItemType,
                ItemName = item?.Name ?? e.ItemName,
                SeriesId = Ids.Normalise(item?.SeriesId),
                SeriesName = item?.SeriesName,
                LibraryId = Ids.Normalise(item?.LibraryId) ?? e.LibraryId,
                StartedAt = t,
                LastEventAt = t,
                LastPersistAt = t,
                IsPaused = e.IsPaused,
                StartPositionTicks = e.PositionTicks,
                PositionTicks = e.PositionTicks,
                MaxPositionTicks = e.PositionTicks,
                RuntimeTicks = e.RuntimeTicks ?? item?.RuntimeTicks,
                SourceVideoCodec = Lower(item?.VideoCodec),
                SourceAudioCodec = Lower(item?.AudioCodec),
                SourceContainer = Lower(item?.Container),
                SourceWidth = item?.Width,
                SourceHeight = item?.Height,
                SourceBitrate = e.SourceBitrate ?? item?.Bitrate,
                VideoRange = item?.VideoRange,
            };
            if (settings.IsLibraryExcluded(s.LibraryId)) return null;
            ApplyClientInfo(s, e, settings);

            if (item != null)
            {
                item.Id = s.ItemId;
                item.SeriesId = s.SeriesId;
                item.LibraryId = s.LibraryId;
            }

            s.RowId = _db.Write(c =>
            {
                Repositories.UpsertUser(c, s.UserId, s.UserName, t);
                Repositories.UpsertItem(c, item ?? new MediaItemInfo { Id = s.ItemId, Type = s.ItemType, Name = s.ItemName, RuntimeTicks = s.RuntimeTicks, LibraryId = s.LibraryId }, t);
                var id = Repositories.InsertSession(c, s);
                Repositories.InsertActivity(c, t, ActivityKinds.PlaybackStarted, s.UserId, s.ItemId, s.ItemType, id, DisplayTitle(item, s), Json.Serialize(new Dictionary<string, object>
                {
                    ["client"] = s.Client,
                    ["device"] = s.DeviceName,
                    ["playMethod"] = s.PlayMethod,
                }));
                StatsDatabase.SetMeta(c, "last_collection_at", Time.ToUnixSeconds(t).ToString(CultureInfo.InvariantCulture));
                return id;
            });

            _active[key] = s;
            return s;
        }

        private static string BaseKeyOf(TrackedSession s) => s.Key.Substring(0, s.Key.LastIndexOf('|'));

        private static string DisplayTitle(MediaItemInfo item, TrackedSession s)
        {
            if (item != null && item.Type == ItemTypes.Episode && !string.IsNullOrEmpty(item.SeriesName))
            {
                var se = item.SeasonNumber.HasValue && item.EpisodeNumber.HasValue
                    ? string.Format(CultureInfo.InvariantCulture, " S{0:00}E{1:00}", item.SeasonNumber, item.EpisodeNumber)
                    : string.Empty;
                return item.SeriesName + se + " – " + item.Name;
            }

            if (item != null && item.Type == ItemTypes.Audio && !string.IsNullOrEmpty(item.AlbumArtist ?? item.Artists?.FirstOrDefault()))
            {
                return (item.AlbumArtist ?? item.Artists.First()) + " – " + item.Name;
            }

            return s.ItemName ?? item?.Name ?? s.ItemId;
        }

        private static void ApplyClientInfo(TrackedSession s, PlaybackEvent e, MediaStatsSettings settings)
        {
            if (settings.CollectDeviceInfo)
            {
                s.Client = e.Client ?? s.Client;
                s.AppVersion = e.AppVersion ?? s.AppVersion;
                s.DeviceName = e.DeviceName ?? s.DeviceName;
                s.DeviceId = e.DeviceId ?? s.DeviceId;
            }

            if (!string.IsNullOrEmpty(e.PlayMethod)) s.PlayMethod = MergePlayMethod(s.PlayMethod, e.PlayMethod);
            var tc = e.Transcode;
            if (tc != null && (string.Equals(e.PlayMethod, "Transcode", StringComparison.OrdinalIgnoreCase) || !tc.IsVideoDirect || !tc.IsAudioDirect))
            {
                s.IsTranscode = s.IsTranscode || string.Equals(e.PlayMethod, "Transcode", StringComparison.OrdinalIgnoreCase);
                s.VideoDirect = tc.IsVideoDirect;
                s.AudioDirect = tc.IsAudioDirect;
                s.TranscodeVideoCodec = Lower(tc.VideoCodec) ?? s.TranscodeVideoCodec;
                s.TranscodeAudioCodec = Lower(tc.AudioCodec) ?? s.TranscodeAudioCodec;
                s.TranscodeContainer = Lower(tc.Container) ?? s.TranscodeContainer;
                s.TranscodeHeight = tc.Height ?? s.TranscodeHeight;
                s.TranscodeBitrate = tc.Bitrate ?? s.TranscodeBitrate;
                s.HardwareAcceleration = tc.HardwareAcceleration ?? s.HardwareAcceleration;
                if (tc.Reasons != null && tc.Reasons.Length > 0)
                {
                    var merged = (s.TranscodeReasons ?? string.Empty).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Concat(tc.Reasons).Distinct(StringComparer.OrdinalIgnoreCase);
                    s.TranscodeReasons = string.Join(",", merged);
                }
            }
            else if (string.Equals(e.PlayMethod, "Transcode", StringComparison.OrdinalIgnoreCase))
            {
                s.IsTranscode = true;
            }
        }

        /// <summary>The "worst" method seen wins: a session that transcoded at any point is a transcode session.</summary>
        private static string MergePlayMethod(string current, string next)
        {
            int Rank(string m) => string.Equals(m, "Transcode", StringComparison.OrdinalIgnoreCase) ? 3 : string.Equals(m, "DirectStream", StringComparison.OrdinalIgnoreCase) ? 2 : string.Equals(m, "DirectPlay", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            return Rank(next) >= Rank(current) ? next : current;
        }

        private void Advance(TrackedSession s, PlaybackEvent e, MediaStatsSettings settings)
        {
            var t = e.TimestampUtc;
            var dt = (t - s.LastEventAt).TotalSeconds;
            if (dt < 0) dt = 0; // out-of-order event: never count negative time

            double? dpos = s.PositionTicks.HasValue && e.PositionTicks.HasValue
                ? Time.TicksToSeconds(e.PositionTicks.Value - s.PositionTicks.Value)
                : (double?)null;

            if (!s.IsPaused)
            {
                double counted;
                if (dt <= GapCapSeconds)
                {
                    counted = dt;
                    if (dpos.HasValue && Math.Abs(dpos.Value - dt) > Math.Max(SeekToleranceSeconds, dt * 0.5)) s.SeekCount++;
                }
                else
                {
                    // Silence too long to trust the clock (disconnect, unreported pause): count only real progress.
                    counted = dpos.HasValue ? Math.Max(0, Math.Min(dpos.Value, dt)) : 0;
                }

                s.PlaySeconds += counted;
            }
            else
            {
                s.PausedSeconds += dt;
                if (dpos.HasValue && Math.Abs(dpos.Value) > SeekToleranceSeconds) s.SeekCount++;
            }

            if (!s.IsPaused && e.IsPaused) s.PauseCount++;
            s.IsPaused = e.IsPaused;

            if (e.PositionTicks.HasValue)
            {
                s.PositionTicks = e.PositionTicks;
                if (!s.StartPositionTicks.HasValue) s.StartPositionTicks = e.PositionTicks;
                if (!s.MaxPositionTicks.HasValue || e.PositionTicks > s.MaxPositionTicks) s.MaxPositionTicks = e.PositionTicks;
            }

            if (e.RuntimeTicks > 0) s.RuntimeTicks = e.RuntimeTicks;
            if (e.SourceBitrate.HasValue) s.SourceBitrate = e.SourceBitrate;
            ApplyClientInfo(s, e, settings);
            if (t > s.LastEventAt) s.LastEventAt = t;
            s.Dirty = true;
        }

        private void MaybePersist(TrackedSession s, MediaStatsSettings settings, DateTime now)
        {
            if (!s.Dirty || (now - s.LastPersistAt).TotalSeconds < settings.ProgressPersistIntervalSeconds) return;
            _db.Write(c => Repositories.UpdateSession(c, s), transaction: false);
            s.LastPersistAt = now;
            s.Dirty = false;
        }

        private void Close(TrackedSession s, DateTime endedAt, string reason, bool playedToCompletion)
        {
            var settings = _settings();
            _active.Remove(BaseKeyOf(s));
            _recentlyClosed[BaseKeyOf(s)] = endedAt;

            s.EndedAt = endedAt < s.StartedAt ? s.StartedAt : endedAt;
            s.State = "closed";
            s.EndReason = reason;
            s.IsPaused = false;
            s.Completed = playedToCompletion || (s.ProgressPct.HasValue && s.ProgressPct.Value >= settings.CompletionThresholdPercent);

            if (s.PlaySeconds < settings.MinimumPlaySeconds)
            {
                _db.Write(c => Repositories.DeleteSession(c, s.RowId));
                PublishSnapshot();
                return;
            }

            _db.Write(c =>
            {
                Repositories.UpdateSession(c, s);
                Repositories.UpsertUser(c, s.UserId, s.UserName, s.EndedAt.Value);
                Repositories.InsertActivity(
                    c,
                    s.EndedAt.Value,
                    s.Completed ? ActivityKinds.PlaybackCompleted : ActivityKinds.PlaybackStopped,
                    s.UserId,
                    s.ItemId,
                    s.ItemType,
                    s.RowId,
                    c.Scalar("SELECT title FROM activity WHERE session_id=@id AND kind=@k ORDER BY id LIMIT 1", new SqlArgs { ["@id"] = s.RowId, ["@k"] = ActivityKinds.PlaybackStarted }) as string ?? s.ItemName,
                    Json.Serialize(new Dictionary<string, object>
                    {
                        ["playSeconds"] = Math.Round(s.PlaySeconds),
                        ["progressPct"] = s.ProgressPct.HasValue ? Math.Round(s.ProgressPct.Value, 1) : (double?)null,
                        ["reason"] = reason,
                        ["client"] = s.Client,
                        ["device"] = s.DeviceName,
                    }));
                c.Execute(
                    "INSERT INTO hourly_aggregates(hour,user_id,item_type,plays,completed,play_seconds) VALUES(@h,@u,@t,1,@c,@s) " +
                    "ON CONFLICT(hour,user_id,item_type) DO UPDATE SET plays=plays+1, completed=completed+excluded.completed, play_seconds=play_seconds+excluded.play_seconds",
                    new SqlArgs { ["@h"] = Time.ToUnixSeconds(s.StartedAt) / 3600, ["@u"] = s.UserId, ["@t"] = s.ItemType ?? "Unknown", ["@c"] = s.Completed, ["@s"] = s.PlaySeconds });
            });

            PublishSnapshot();
            try
            {
                SessionClosed?.Invoke(s);
            }
            catch (Exception ex)
            {
                _log.Warn("MediaStats: SessionClosed handler failed: " + ex.Message);
            }
        }

        private void TickCore()
        {
            var settings = _settings();
            var now = _clock.UtcNow;
            var timeout = TimeSpan.FromMinutes(settings.SessionTimeoutMinutes);
            foreach (var s in _active.Values.ToList())
            {
                if (now - s.LastEventAt > timeout)
                {
                    // Client vanished without a stop event: end the session at its last sign of life.
                    Close(s, s.LastEventAt, "timeout", false);
                }
                else
                {
                    MaybePersist(s, settings, now);
                }
            }

            foreach (var k in _recentlyClosed.Where(kv => now - kv.Value > RecentlyClosedWindow).Select(kv => kv.Key).ToList()) _recentlyClosed.Remove(k);
            PublishSnapshot();
        }

        private void UserActiveCore(string userId, string userName, string client, string device, DateTime now)
        {
            var settings = _settings();
            if (userId == null || !settings.CollectionEnabled || settings.IsUserExcluded(userId)) return;
            if (_userActive.TryGetValue(userId, out var last) && now - last < UserActiveThrottle) return;
            _userActive[userId] = now;
            _db.Write(c =>
            {
                Repositories.UpsertUser(c, userId, userName, now);
                Repositories.InsertActivity(c, now, ActivityKinds.UserActive, userId, null, null, null, userName,
                    settings.CollectDeviceInfo ? Json.Serialize(new Dictionary<string, object> { ["client"] = client, ["device"] = device }) : null);
            });
        }

        private void PublishSnapshot() => _snapshot = _active.Values.ToArray();

        private static string Lower(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().ToLowerInvariant();
    }
}
