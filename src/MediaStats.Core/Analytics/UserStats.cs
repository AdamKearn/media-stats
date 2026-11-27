using System;
using System.Collections.Generic;
using System.Linq;
using MediaStats.Core.Data;
using MediaStats.Core.Model;
using MediaStats.Core.Util;

namespace MediaStats.Core.Analytics
{
    public sealed partial class StatsService
    {
        public sealed class UserRow
        {
            public string Id { get; set; }

            public string Name { get; set; }

            public bool OnServer { get; set; }

            public bool IsAdministrator { get; set; }

            public bool IsDisabled { get; set; }

            public bool HasImage { get; set; }

            public string ImageTag { get; set; }

            public long? LastActive { get; set; }

            public long? LastPlayed { get; set; }

            public long Plays { get; set; }

            public double WatchSeconds { get; set; }

            public double AvgSessionSeconds { get; set; }

            public long MoviePlays { get; set; }

            public long EpisodePlays { get; set; }

            public double MovieSeconds { get; set; }

            public double EpisodeSeconds { get; set; }

            public double MusicSeconds { get; set; }

            public long Completed { get; set; }

            public long ActiveDays { get; set; }

            public string FavouriteType { get; set; }

            public string TopGenre { get; set; }

            public double RecentSeconds { get; set; }
        }

        /// <summary>All users (current server users plus users seen historically) with stats for the range.</summary>
        public List<UserRow> Users(StatsQuery q, IReadOnlyList<ServerUser> serverUsers)
        {
            var key = q.CacheKey("users") + "|" + string.Join(",", serverUsers.Select(u => u.Id + (u.LastActivityUtc?.Ticks ?? 0)));
            return Cached(key, () => _db.Read(c =>
            {
                var settings = S;
                var rows = new Dictionary<string, UserRow>(StringComparer.OrdinalIgnoreCase);
                foreach (var su in serverUsers)
                {
                    var id = Ids.Normalise(su.Id);
                    if (id == null || settings.IsUserExcluded(id)) continue;
                    rows[id] = new UserRow
                    {
                        Id = id, Name = su.Name, OnServer = true, IsAdministrator = su.IsAdministrator, IsDisabled = su.IsDisabled, HasImage = su.HasImage, ImageTag = su.ImageTag,
                        LastActive = su.LastActivityUtc.HasValue ? Time.ToUnixSeconds(su.LastActivityUtc.Value) : (long?)null,
                    };
                }

                var ua = new SqlArgs();
                var uw = string.Join(" AND ", StatsQuery.Exclusions(ua, settings, "users").Where(x => x.Contains("user_id")));
                c.Query("SELECT user_id, name, last_seen FROM users" + (uw.Length > 0 ? " WHERE " + uw : string.Empty), ua, r =>
                {
                    var id = r.Str(0);
                    if (!rows.TryGetValue(id, out var row)) rows[id] = row = new UserRow { Id = id, Name = r.Str(1) };
                    var seen = r.LongN(2);
                    if (seen.HasValue && (!row.LastActive.HasValue || seen > row.LastActive)) row.LastActive = seen;
                });

                var a = new SqlArgs();
                var w = q.Where(a, settings);
                c.Query(
                    "SELECT user_id, COUNT(*), SUM(play_seconds), SUM(item_type='Movie'), SUM(item_type='Episode'), SUM(CASE WHEN item_type='Movie' THEN play_seconds ELSE 0 END)," +
                    " SUM(CASE WHEN item_type='Episode' THEN play_seconds ELSE 0 END), SUM(CASE WHEN item_type='Audio' THEN play_seconds ELSE 0 END), SUM(completed), COUNT(DISTINCT (started_at+@tz)/86400), MAX(started_at)" +
                    " FROM playback_sessions s" + w + " GROUP BY user_id",
                    a,
                    r =>
                    {
                        if (!rows.TryGetValue(r.Str(0), out var row)) return;
                        row.Plays = r.Long(1);
                        row.WatchSeconds = r.Dbl(2);
                        row.MoviePlays = r.Long(3);
                        row.EpisodePlays = r.Long(4);
                        row.MovieSeconds = r.Dbl(5);
                        row.EpisodeSeconds = r.Dbl(6);
                        row.MusicSeconds = r.Dbl(7);
                        row.Completed = r.Long(8);
                        row.ActiveDays = r.Long(9);
                        row.LastPlayed = r.LongN(10);
                        row.AvgSessionSeconds = row.Plays > 0 ? row.WatchSeconds / row.Plays : 0;
                    });

                // Favourite media type by watch time.
                var best = new Dictionary<string, KeyValuePair<string, double>>();
                c.Query("SELECT user_id, COALESCE(item_type,'Unknown'), SUM(play_seconds) FROM playback_sessions s" + w + " GROUP BY user_id, item_type", a, r =>
                {
                    var u = r.Str(0);
                    if (!best.TryGetValue(u, out var cur) || r.Dbl(2) > cur.Value) best[u] = new KeyValuePair<string, double>(r.Str(1), r.Dbl(2));
                });
                foreach (var kv in best) if (rows.TryGetValue(kv.Key, out var row)) row.FavouriteType = kv.Value.Key;

                var bestGenre = new Dictionary<string, KeyValuePair<string, double>>();
                c.Query("SELECT s.user_id, g.genre, SUM(s.play_seconds) FROM playback_sessions s JOIN item_genres g ON g.item_id=s.item_id" + w + " GROUP BY s.user_id, g.genre", a, r =>
                {
                    var u = r.Str(0);
                    if (!bestGenre.TryGetValue(u, out var cur) || r.Dbl(2) > cur.Value) bestGenre[u] = new KeyValuePair<string, double>(r.Str(1), r.Dbl(2));
                });
                foreach (var kv in bestGenre) if (rows.TryGetValue(kv.Key, out var row)) row.TopGenre = kv.Value.Key;

                // "Recently active": watch time in the last 7 days regardless of selected range.
                var ra = new SqlArgs();
                var rq = q.WithRange(NowUnix - (7 * 86400), NowUnix + 1);
                var rw = rq.Where(ra, settings);
                c.Query("SELECT user_id, SUM(play_seconds) FROM playback_sessions s" + rw + " GROUP BY user_id", ra, r =>
                {
                    if (rows.TryGetValue(r.Str(0), out var row)) row.RecentSeconds = r.Dbl(1);
                });

                return rows.Values.OrderByDescending(x => x.WatchSeconds).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
            }));
        }

        private static readonly string[] LeaderboardMetrics = { "watch", "plays", "movies", "tv", "music", "avgSession", "recent", "completion", "activeDays" };

        public List<Dictionary<string, object>> Leaderboard(StatsQuery q, IReadOnlyList<ServerUser> serverUsers, string metric, int limit)
        {
            if (!LeaderboardMetrics.Contains(metric)) throw new BadRequestException("Unknown leaderboard metric.");
            Func<UserRow, double> value;
            switch (metric)
            {
                case "plays": value = u => u.Plays; break;
                case "movies": value = u => u.MovieSeconds; break;
                case "tv": value = u => u.EpisodeSeconds; break;
                case "music": value = u => u.MusicSeconds; break;
                case "avgSession": value = u => u.AvgSessionSeconds; break;
                case "recent": value = u => u.RecentSeconds; break;
                case "completion": value = u => u.Plays >= 3 ? u.Completed * 100.0 / u.Plays : 0; break;
                case "activeDays": value = u => u.ActiveDays; break;
                default: value = u => u.WatchSeconds; break;
            }

            return Users(q, serverUsers).Where(u => value(u) > 0).OrderByDescending(value).Take(limit).Select((u, i) => new Dictionary<string, object>
            {
                ["rank"] = i + 1, ["userId"] = u.Id, ["name"] = u.Name, ["hasImage"] = u.HasImage, ["imageTag"] = u.ImageTag, ["value"] = Math.Round(value(u), 1),
                ["plays"] = u.Plays, ["watchSeconds"] = u.WatchSeconds,
            }).ToList();
        }

        public Dictionary<string, object> UserDetail(StatsQuery q, string userId, IReadOnlyList<ServerUser> serverUsers)
        {
            userId = Ids.Normalise(userId) ?? throw new BadRequestException("userId is required.");
            if (S.IsUserExcluded(userId)) throw new BadRequestException("This user is excluded from analytics.");
            var uq = q.WithRange(q.From, q.To);
            uq.UserId = userId;
            var row = Users(q, serverUsers).FirstOrDefault(u => string.Equals(u.Id, userId, StringComparison.OrdinalIgnoreCase));
            if (row == null) throw new BadRequestException("Unknown user.");
            var prev = uq.Previous();
            return new Dictionary<string, object>
            {
                ["user"] = row,
                ["summary"] = GetSummary(uq),
                ["previous"] = prev != null ? GetSummary(prev) : null,
                ["series"] = ActivitySeries(uq),
                ["patterns"] = TimePatterns(uq),
                ["types"] = TypeBreakdown(uq),
                ["topMovies"] = TopContent(uq, "movies", "watch", 10),
                ["topSeries"] = TopContent(uq, "series", "watch", 10),
                ["topEpisodes"] = TopContent(uq, "episodes", "plays", 10),
                ["topMusic"] = TopContent(uq, "music", "plays", 10),
                ["genres"] = TopContent(uq, "genres", "watch", 10),
                ["actors"] = TopContent(uq, "actors", "watch", 10),
                ["directors"] = TopContent(uq, "directors", "watch", 10),
                ["clients"] = _db.Read(c => GroupBy(c, uq, "client", 10)),
                ["devices"] = _db.Read(c => GroupBy(c, uq, "device_name", 10)),
                ["firstPlayed"] = _db.Read(c => NullIfZero(c.ScalarLong("SELECT MIN(started_at) FROM playback_sessions WHERE user_id=@u", new SqlArgs { ["@u"] = userId }))),
            };
        }

        /// <summary>Simple GROUP BY on a whitelisted playback_sessions column.</summary>
        private List<Dictionary<string, object>> GroupBy(ISqlConnection c, StatsQuery q, string column, int limit)
        {
            if (!GroupableColumns.Contains(column)) throw new ArgumentOutOfRangeException(nameof(column));
            var a = new SqlArgs { ["@limit"] = limit };
            var w = q.Where(a, S);
            return c.QueryList(
                "SELECT COALESCE(" + column + ",'Unknown') k, COUNT(*), COALESCE(SUM(play_seconds),0), COUNT(DISTINCT user_id)," +
                " SUM(CASE WHEN play_method IN ('DirectPlay','DirectStream') THEN 1 ELSE 0 END), SUM(CASE WHEN play_method IS NOT NULL THEN 1 ELSE 0 END), SUM(is_transcode)" +
                " FROM playback_sessions s" + w + " GROUP BY k ORDER BY 2 DESC LIMIT @limit",
                a,
                r => new Dictionary<string, object>
                {
                    ["name"] = r.Str(0), ["plays"] = r.Long(1), ["seconds"] = r.Dbl(2), ["users"] = r.Long(3),
                    ["directPct"] = r.Long(5) > 0 ? Math.Round(r.Long(4) * 100.0 / r.Long(5), 1) : (object)null,
                    ["transcodes"] = r.Long(6),
                });
        }

        private static readonly HashSet<string> GroupableColumns = new HashSet<string>
        {
            "client", "device_name", "play_method", "source_video_codec", "source_audio_codec", "transcode_video_codec", "transcode_audio_codec", "hw_accel", "video_range", "source_container", "app_version",
        };
    }
}
