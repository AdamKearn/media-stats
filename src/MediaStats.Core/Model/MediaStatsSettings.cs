using System;
using System.Collections.Generic;
using System.Linq;

namespace MediaStats.Core.Model
{
    /// <summary>
    /// User-configurable settings. Persisted by each host inside its standard plugin configuration
    /// file so they survive plugin updates and are included in server configuration backups.
    /// </summary>
    public class MediaStatsSettings
    {
        // ---- Data collection
        public bool CollectionEnabled { get; set; } = true;

        /// <summary>How often in-progress playback state is written to the database.</summary>
        public int ProgressPersistIntervalSeconds { get; set; } = 60;

        /// <summary>A session with no events for this long is closed as timed out.</summary>
        public int SessionTimeoutMinutes { get; set; } = 10;

        /// <summary>Sessions with less actual play time than this are discarded (accidental clicks, previews).</summary>
        public int MinimumPlaySeconds { get; set; } = 30;

        /// <summary>A playback is considered complete when it ends at or beyond this percentage of the runtime.</summary>
        public int CompletionThresholdPercent { get; set; } = 90;

        public bool CollectDeviceInfo { get; set; } = true;

        /// <summary>How often the library is scanned and a snapshot recorded.</summary>
        public int LibrarySnapshotIntervalHours { get; set; } = 24;

        // ---- Retention (0 = keep forever)
        public int SessionRetentionDays { get; set; }

        public int ActivityRetentionDays { get; set; } = 365;

        public int SnapshotRetentionDays { get; set; }

        // ---- Privacy
        public string[] ExcludedUserIds { get; set; } = Array.Empty<string>();

        public string[] ExcludedLibraryIds { get; set; } = Array.Empty<string>();

        public bool AnonymiseExports { get; set; }

        // ---- Missing content
        /// <summary>
        /// Optional TMDb API key (v3 key or v4 read access token). Only used to list the movies in
        /// collections you partly own. Empty = no requests are made to TMDb.
        /// </summary>
        public string TmdbApiKey { get; set; } = string.Empty;

        // ---- Database
        /// <summary>Optional override of the database directory. Empty = plugin data folder.</summary>
        public string DatabaseDirectory { get; set; } = string.Empty;

        public MediaStatsSettings Normalised()
        {
            var s = (MediaStatsSettings)MemberwiseClone();
            s.ProgressPersistIntervalSeconds = Clamp(s.ProgressPersistIntervalSeconds, 10, 600);
            s.SessionTimeoutMinutes = Clamp(s.SessionTimeoutMinutes, 2, 240);
            s.MinimumPlaySeconds = Clamp(s.MinimumPlaySeconds, 0, 600);
            s.CompletionThresholdPercent = Clamp(s.CompletionThresholdPercent, 50, 100);
            s.LibrarySnapshotIntervalHours = Clamp(s.LibrarySnapshotIntervalHours, 1, 24 * 7);
            s.SessionRetentionDays = Math.Max(0, s.SessionRetentionDays);
            s.ActivityRetentionDays = Math.Max(0, s.ActivityRetentionDays);
            s.SnapshotRetentionDays = Math.Max(0, s.SnapshotRetentionDays);
            s.ExcludedUserIds = Clean(s.ExcludedUserIds);
            s.ExcludedLibraryIds = Clean(s.ExcludedLibraryIds);
            s.DatabaseDirectory = (s.DatabaseDirectory ?? string.Empty).Trim();
            s.TmdbApiKey = (s.TmdbApiKey ?? string.Empty).Trim();
            return s;
        }

        public void CopyFrom(MediaStatsSettings o)
        {
            foreach (var p in typeof(MediaStatsSettings).GetProperties())
            {
                if (p.CanWrite) p.SetValue(this, p.GetValue(o));
            }
        }

        public bool IsUserExcluded(string userId) => userId != null && ExcludedUserIds != null && ExcludedUserIds.Contains(Ids.Normalise(userId), StringComparer.OrdinalIgnoreCase);

        public bool IsLibraryExcluded(string libraryId) => libraryId != null && ExcludedLibraryIds != null && ExcludedLibraryIds.Contains(Ids.Normalise(libraryId), StringComparer.OrdinalIgnoreCase);

        private static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;

        private static string[] Clean(IEnumerable<string> ids) => (ids ?? Enumerable.Empty<string>()).Where(x => !string.IsNullOrWhiteSpace(x)).Select(Ids.Normalise).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static class Ids
    {
        /// <summary>Normalises GUID-like ids to lowercase "N" format so Emby and Jellyfin ids compare consistently.</summary>
        public static string Normalise(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            id = id.Trim();
            return Guid.TryParse(id, out var g) ? g.ToString("N") : id.ToLowerInvariant();
        }

        public static string Normalise(Guid id) => id == Guid.Empty ? null : id.ToString("N");
    }
}
