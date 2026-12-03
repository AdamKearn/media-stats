using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MediaStats.Core.Data;
using MediaStats.Core.Model;
using MediaStats.Core.Util;

namespace MediaStats.Core.Analytics
{
    /// <summary>
    /// Read-side analytics. Every figure is computed from collected data; nothing is estimated.
    /// Results are cached briefly and the cache is invalidated whenever a session closes.
    /// </summary>
    public sealed partial class StatsService
    {
        private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(30);
        private readonly StatsDatabase _db;
        private readonly Func<MediaStatsSettings> _settings;
        private readonly IClock _clock;
        private readonly ConcurrentDictionary<string, KeyValuePair<DateTime, object>> _cache = new ConcurrentDictionary<string, KeyValuePair<DateTime, object>>();

        public StatsService(StatsDatabase db, Func<MediaStatsSettings> settings, IClock clock)
        {
            _db = db;
            _settings = settings;
            _clock = clock ?? SystemClock.Instance;
        }

        public long NowUnix => Time.ToUnixSeconds(_clock.UtcNow);

        public void InvalidateCache() => _cache.Clear();

        private T Cached<T>(string key, Func<T> compute) where T : class
        {
            var now = _clock.UtcNow;
            if (_cache.TryGetValue(key, out var hit) && now - hit.Key < CacheTtl) return (T)hit.Value;
            var v = compute();
            if (_cache.Count > 500) _cache.Clear();
            _cache[key] = new KeyValuePair<DateTime, object>(now, v);
            return v;
        }

        private MediaStatsSettings S => _settings();

        // ================================================================== data availability

        public Dictionary<string, object> DataInfo() => _db.Read(c => new Dictionary<string, object>
        {
            ["collectionStartedAt"] = LongMeta(c, "collection_started_at"),
            ["firstSessionAt"] = NullIfZero(c.ScalarLong("SELECT MIN(started_at) FROM playback_sessions")),
            ["sessionsPurgedBefore"] = LongMeta(c, "sessions_purged_before"),
            ["firstLibraryScanAt"] = LongMeta(c, "first_library_scan_at"),
            ["lastLibraryScanAt"] = LongMeta(c, "last_library_scan_at"),
            ["lastCollectionAt"] = LongMeta(c, "last_collection_at"),
            ["firstSnapshotDay"] = NullIfZero(c.ScalarLong("SELECT MIN(snapshot_day) FROM library_snapshots")),
        });

        private static long? LongMeta(ISqlConnection c, string key) =>
            long.TryParse(StatsDatabase.GetMeta(c, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : (long?)null;

        private static long? NullIfZero(long v) => v == 0 ? (long?)null : v;

        // ================================================================== overview

        public sealed class Summary
        {
            public long Plays { get; set; }

            public double WatchSeconds { get; set; }

            public long ActiveUsers { get; set; }

            public long MoviesWatched { get; set; }

            public long EpisodesWatched { get; set; }

            public long MoviePlays { get; set; }

            public long EpisodePlays { get; set; }

            public long Completed { get; set; }

            public long ActiveDays { get; set; }

            public double AvgSessionSeconds { get; set; }

            public double AvgDailySeconds { get; set; }

            public double Days { get; set; }

            /// <summary>True when part of the range comes from long-term aggregates (raw sessions purged).</summary>
            public bool IncludesAggregates { get; set; }
        }

        public Summary GetSummary(StatsQuery q) => Cached(q.CacheKey("summary"), () => _db.Read(c => SummaryCore(c, q)));

        private Summary SummaryCore(ISqlConnection c, StatsQuery q)
        {
            var a = new SqlArgs();
            var w = q.Where(a, S);
            var r = new Summary();
            c.Query(
                "SELECT COUNT(*), COALESCE(SUM(play_seconds),0), COUNT(DISTINCT user_id)," +
                " COUNT(DISTINCT CASE WHEN item_type='Movie' THEN item_id END), COUNT(DISTINCT CASE WHEN item_type='Episode' THEN item_id END)," +
                " COALESCE(SUM(item_type='Movie'),0), COALESCE(SUM(item_type='Episode'),0), COALESCE(SUM(completed),0), COUNT(DISTINCT (started_at+@tz)/86400)" +
                " FROM playback_sessions s" + w,
                a,
                row =>
                {
                    r.Plays = row.Long(0);
                    r.WatchSeconds = row.Dbl(1);
                    r.ActiveUsers = row.Long(2);
                    r.MoviesWatched = row.Long(3);
                    r.EpisodesWatched = row.Long(4);
                    r.MoviePlays = row.Long(5);
                    r.EpisodePlays = row.Long(6);
                    r.Completed = row.Long(7);
                    r.ActiveDays = row.Long(8);
                });

            // Blend in the long-term roll-up for any part of the range whose raw sessions were purged.
            var purged = LongMeta(c, "sessions_purged_before");
            if (purged.HasValue && q.From < purged.Value)
            {
                var aa = new SqlArgs { ["@from"] = q.From / 3600, ["@to"] = Math.Min(q.To, purged.Value) / 3600 };
                var userFilter = q.UserId != null ? " AND user_id=@user" : string.Empty;
                if (q.UserId != null) aa["@user"] = q.UserId;
                c.Query("SELECT COALESCE(SUM(plays),0), COALESCE(SUM(play_seconds),0), COALESCE(SUM(completed),0), COALESCE(SUM(CASE WHEN item_type='Movie' THEN plays END),0), COALESCE(SUM(CASE WHEN item_type='Episode' THEN plays END),0) FROM hourly_aggregates WHERE hour >= @from AND hour < @to" + userFilter, aa, row =>
                {
                    r.Plays += row.Long(0);
                    r.WatchSeconds += row.Dbl(1);
                    r.Completed += row.Long(2);
                    r.MoviePlays += row.Long(3);
                    r.EpisodePlays += row.Long(4);
                });
                r.IncludesAggregates = true;
            }

            r.AvgSessionSeconds = r.Plays > 0 ? r.WatchSeconds / r.Plays : 0;
            r.Days = EffectiveDays(c, q);
            r.AvgDailySeconds = r.Days > 0 ? r.WatchSeconds / r.Days : 0;
            return r;
        }

        /// <summary>Days in the range that MediaStats could actually have observed (bounded by when collection started and now).</summary>
        private double EffectiveDays(ISqlConnection c, StatsQuery q)
        {
            var start = q.From;
            var started = LongMeta(c, "collection_started_at") ?? NowUnix;
            var earliest = Math.Min(started, c.ScalarLong("SELECT COALESCE(MIN(started_at), 9223372036854775807) FROM playback_sessions"));
            var purged = LongMeta(c, "sessions_purged_before");
            if (!purged.HasValue) start = Math.Max(start, earliest);
            var end = Math.Min(q.To, NowUnix);
            return end <= start ? 0 : Math.Max(1, Math.Ceiling((end - start) / 86400.0));
        }

        public Dictionary<string, object> Overview(StatsQuery q)
        {
            return Cached(q.CacheKey("overview"), () =>
            {
                var prev = q.Previous();
                var cur = GetSummary(q);
                var before = prev != null ? GetSummary(prev) : null;
                var top = TopContent(q, "titles", "plays", 1).FirstOrDefault();
                return new Dictionary<string, object>
                {
                    ["current"] = cur,
                    ["previous"] = before,
                    ["topTitle"] = top,
                    ["range"] = new { from = q.From, to = q.To, allTime = q.AllTime },
                    ["data"] = DataInfo(),
                };
            });
        }

        // ================================================================== time series

        /// <summary>Plays and watch time per bucket for the range and (aligned) previous period.</summary>
        public Dictionary<string, object> ActivitySeries(StatsQuery q)
        {
            return Cached(q.CacheKey("series"), () =>
            {
                var bucket = ChooseBucket(q);
                var prev = q.Previous();
                return new Dictionary<string, object>
                {
                    ["bucket"] = bucket,
                    ["current"] = _db.Read(c => Series(c, q, bucket)),
                    ["previous"] = prev == null ? null : _db.Read(c => Series(c, prev, bucket)),
                };
            });
        }

        private string ChooseBucket(StatsQuery q)
        {
            var from = q.From;
            if (q.AllTime) from = _db.Read(c => c.ScalarLong("SELECT COALESCE(MIN(started_at), @now) FROM playback_sessions", new SqlArgs { ["@now"] = NowUnix }));
            var days = (Math.Min(q.To, NowUnix) - from) / 86400.0;
            return days > 3 * 366 ? "month" : days > 200 ? "week" : "day";
        }

        public sealed class SeriesPoint
        {
            /// <summary>Bucket start as local-date unix seconds (midnight in the viewer's timezone, expressed as UTC).</summary>
            public long T { get; set; }

            public long Plays { get; set; }

            public double Seconds { get; set; }

            public long Users { get; set; }
        }

        private List<SeriesPoint> Series(ISqlConnection c, StatsQuery q, string bucket)
        {
            var a = new SqlArgs();
            var w = q.Where(a, S);
            var byDay = new Dictionary<long, SeriesPoint>();
            var usersByDay = new Dictionary<long, HashSet<string>>();
            c.Query("SELECT (started_at+@tz)/86400 d, COUNT(*), COALESCE(SUM(play_seconds),0) FROM playback_sessions s" + w + " GROUP BY d", a, r =>
                byDay[r.Long(0)] = new SeriesPoint { T = r.Long(0), Plays = r.Long(1), Seconds = r.Dbl(2) });
            c.Query("SELECT DISTINCT (started_at+@tz)/86400 d, user_id FROM playback_sessions s" + w, a, r =>
            {
                var d = r.Long(0);
                if (!usersByDay.TryGetValue(d, out var set)) usersByDay[d] = set = new HashSet<string>();
                set.Add(r.Str(1));
            });

            var purged = LongMeta(c, "sessions_purged_before");
            if (purged.HasValue && q.From < purged.Value)
            {
                var aa = new SqlArgs { ["@from"] = q.From / 3600, ["@to"] = Math.Min(q.To, purged.Value) / 3600, ["@tz"] = q.TzOffsetSeconds };
                var uf = q.UserId != null ? " AND user_id=@user" : string.Empty;
                if (q.UserId != null) aa["@user"] = q.UserId;
                c.Query("SELECT (hour*3600+@tz)/86400 d, SUM(plays), SUM(play_seconds), COUNT(DISTINCT user_id) FROM hourly_aggregates WHERE hour>=@from AND hour<@to" + uf + " GROUP BY d", aa, r =>
                {
                    var d = r.Long(0);
                    if (!byDay.TryGetValue(d, out var p)) byDay[d] = p = new SeriesPoint { T = d };
                    p.Plays += r.Long(1);
                    p.Seconds += r.Dbl(2);
                    p.Users = Math.Max(p.Users, r.Long(3));
                });
            }

            foreach (var kv in usersByDay)
            {
                if (byDay.TryGetValue(kv.Key, out var p)) p.Users = Math.Max(p.Users, kv.Value.Count);
            }

            // Dense series over the requested range (in local days), then roll up into buckets.
            var firstDay = (q.From + q.TzOffsetSeconds) / 86400;
            if (q.AllTime) firstDay = byDay.Count > 0 ? byDay.Keys.Min() : (NowUnix + q.TzOffsetSeconds) / 86400;
            var lastDay = (Math.Min(q.To, NowUnix + 1) - 1 + q.TzOffsetSeconds) / 86400;
            var result = new List<SeriesPoint>();
            SeriesPoint current = null;
            string currentKey = null;
            HashSet<string> bucketUsers = null;
            for (var d = firstDay; d <= lastDay; d++)
            {
                var date = Time.Epoch.AddDays(d);
                string key;
                long start;
                switch (bucket)
                {
                    case "week":
                        var offset = (d - firstDay) / 7;
                        key = offset.ToString(CultureInfo.InvariantCulture);
                        start = firstDay + (offset * 7);
                        break;
                    case "month":
                        key = date.ToString("yyyy-MM", CultureInfo.InvariantCulture);
                        start = (long)(new DateTime(date.Year, date.Month, 1, 0, 0, 0, DateTimeKind.Utc) - Time.Epoch).TotalDays;
                        break;
                    default:
                        key = d.ToString(CultureInfo.InvariantCulture);
                        start = d;
                        break;
                }

                if (key != currentKey)
                {
                    current = new SeriesPoint { T = start * 86400 };
                    bucketUsers = new HashSet<string>();
                    result.Add(current);
                    currentKey = key;
                }

                if (byDay.TryGetValue(d, out var p))
                {
                    current.Plays += p.Plays;
                    current.Seconds += p.Seconds;
                    if (usersByDay.TryGetValue(d, out var us)) bucketUsers.UnionWith(us);
                    current.Users = Math.Max(bucketUsers.Count, Math.Max(current.Users, p.Users));
                }
            }

            return result;
        }

        /// <summary>Hour-of-day, day-of-week and the 7x24 heatmap, in the viewer's local time.</summary>
        public Dictionary<string, object> TimePatterns(StatsQuery q)
        {
            return Cached(q.CacheKey("patterns"), () => _db.Read(c =>
            {
                var a = new SqlArgs();
                var w = q.Where(a, S);
                var heatPlays = new long[7, 24];
                var heatSeconds = new double[7, 24];
                // 1970-01-01 was a Thursday; +4 maps day numbers to 0=Sunday.
                c.Query("SELECT (((started_at+@tz)/86400)+4)%7 dow, ((started_at+@tz)%86400)/3600 h, COUNT(*), SUM(play_seconds) FROM playback_sessions s" + w + " GROUP BY dow, h", a, r =>
                {
                    var dow = (int)r.Long(0);
                    var h = (int)r.Long(1);
                    if (dow < 0 || dow > 6 || h < 0 || h > 23) return;
                    heatPlays[dow, h] = r.Long(2);
                    heatSeconds[dow, h] = r.Dbl(3);
                });
                var hours = Enumerable.Range(0, 24).Select(h => new { hour = h, plays = Enumerable.Range(0, 7).Sum(d => heatPlays[d, h]), seconds = Enumerable.Range(0, 7).Sum(d => heatSeconds[d, h]) }).ToList();
                var days = Enumerable.Range(0, 7).Select(d => new { day = d, plays = Enumerable.Range(0, 24).Sum(h => heatPlays[d, h]), seconds = Enumerable.Range(0, 24).Sum(h => heatSeconds[d, h]) }).ToList();
                var heat = Enumerable.Range(0, 7).Select(d => Enumerable.Range(0, 24).Select(h => new object[] { heatPlays[d, h], Math.Round(heatSeconds[d, h]) }).ToList()).ToList();
                return new Dictionary<string, object> { ["hours"] = hours, ["days"] = days, ["heatmap"] = heat };
            }));
        }

        /// <summary>Plays and watch time by media type.</summary>
        public List<Dictionary<string, object>> TypeBreakdown(StatsQuery q)
        {
            return Cached(q.CacheKey("types"), () => _db.Read(c =>
            {
                var a = new SqlArgs();
                var w = q.Where(a, S, applyType: false);
                return c.QueryList("SELECT COALESCE(item_type,'Unknown') t, COUNT(*), COALESCE(SUM(play_seconds),0), COUNT(DISTINCT item_id), COUNT(DISTINCT COALESCE(series_id,item_id)) FROM playback_sessions s" + w + " GROUP BY t ORDER BY 3 DESC", a, r => new Dictionary<string, object>
                {
                    ["type"] = r.Str(0),
                    ["plays"] = r.Long(1),
                    ["seconds"] = r.Dbl(2),
                    ["items"] = r.Long(3),
                    ["titles"] = r.Long(4),
                });
            }));
        }

        // ================================================================== popularity

        private static readonly string[] Metrics = { "plays", "watch", "viewers", "completion", "rewatch", "abandoned" };

        /// <summary>
        /// Ranked content. <paramref name="kind"/>: movies, series, episodes, titles (movies + series), music, albums,
        /// artists, genres, actors, directors, all. <paramref name="metric"/>: plays, watch, viewers, completion, rewatch, abandoned.
        /// "viewers" separates a title watched 100 times by one person from one watched once by 100 people.
        /// </summary>
        public List<Dictionary<string, object>> TopContent(StatsQuery q, string kind, string metric, int limit)
        {
            if (!Metrics.Contains(metric)) throw new BadRequestException("Unknown metric.");
            return Cached(q.CacheKey("top:" + kind + ":" + metric + ":" + limit), () => _db.Read(c => TopCore(c, q, kind, metric, limit)));
        }

        private List<Dictionary<string, object>> TopCore(ISqlConnection c, StatsQuery q, string kind, string metric, int limit)
        {
            var a = new SqlArgs { ["@limit"] = limit };
            var w = q.Where(a, S, applyType: false);
            string key, join = string.Empty, typeFilter;
            switch (kind)
            {
                case "movies": key = "s.item_id"; typeFilter = " AND s.item_type='Movie'"; break;
                case "episodes": key = "s.item_id"; typeFilter = " AND s.item_type='Episode'"; break;
                case "series": key = "s.series_id"; typeFilter = " AND s.item_type='Episode' AND s.series_id IS NOT NULL"; break;
                case "titles": key = "COALESCE(s.series_id, s.item_id)"; typeFilter = " AND s.item_type IN ('Movie','Episode')"; break;
                case "music": key = "s.item_id"; typeFilter = " AND s.item_type='Audio'"; break;
                case "albums": key = "i.album_id"; join = " JOIN items i ON i.item_id=s.item_id"; typeFilter = " AND s.item_type='Audio' AND i.album_id IS NOT NULL"; break;
                case "artists": key = "i.artist"; join = " JOIN items i ON i.item_id=s.item_id"; typeFilter = " AND s.item_type='Audio' AND i.artist IS NOT NULL"; break;
                case "genres": key = "g.genre"; join = " JOIN item_genres g ON g.item_id=s.item_id"; typeFilter = string.Empty; break;
                case "actors": key = "p.person"; join = " JOIN item_people p ON p.item_id=COALESCE(s.series_id,s.item_id) AND p.role='Actor'"; typeFilter = string.Empty; break;
                case "directors": key = "p.person"; join = " JOIN item_people p ON p.item_id=COALESCE(s.series_id,s.item_id) AND p.role='Director'"; typeFilter = string.Empty; break;
                case "all": key = "s.item_id"; typeFilter = string.Empty; break;
                default: throw new BadRequestException("Unknown content kind.");
            }

            if (q.ItemType != null && (kind == "genres" || kind == "actors" || kind == "directors" || kind == "all"))
            {
                a["@itype"] = q.ItemType;
                typeFilter += " AND s.item_type=@itype";
            }

            var isNameKey = kind == "genres" || kind == "actors" || kind == "directors" || kind == "artists";
            string sql;
            switch (metric)
            {
                case "rewatch":
                    sql = "SELECT k, SUM(n-1) score, SUM(n) plays, 0, COUNT(*) viewers, 0, 0 FROM (SELECT " + key + " k, s.user_id, COUNT(*) n FROM playback_sessions s" + join + w + typeFilter +
                          " AND s.completed=1 GROUP BY k, s.user_id HAVING n > 1) GROUP BY k ORDER BY score DESC, plays DESC LIMIT @limit";
                    break;
                case "abandoned":
                    sql = "SELECT k, COUNT(*) score, SUM(n) plays, 0, COUNT(*) viewers, 0, AVG(pct) FROM (SELECT " + key + " k, s.user_id, COUNT(*) n, MAX(s.completed) done, MAX(s.progress_pct) pct FROM playback_sessions s" + join + w + typeFilter +
                          " GROUP BY k, s.user_id) WHERE done=0 GROUP BY k ORDER BY score DESC, plays DESC LIMIT @limit";
                    break;
                default:
                    var order = metric == "watch" ? "secs DESC" : metric == "viewers" ? "viewers DESC, plays DESC" : metric == "completion" ? "(CAST(done AS REAL)/plays) DESC, plays DESC" : "plays DESC, secs DESC";
                    var having = metric == "completion" ? " HAVING plays >= 2" : string.Empty;
                    sql = "SELECT " + key + " k, COUNT(*) plays, COUNT(*) plays2, COALESCE(SUM(s.play_seconds),0) secs, COUNT(DISTINCT s.user_id) viewers, SUM(s.completed) done, MAX(s.started_at) last FROM playback_sessions s" + join + w + typeFilter +
                          " AND " + key + " IS NOT NULL GROUP BY k" + having + " ORDER BY " + order + " LIMIT @limit";
                    break;
            }

            var rows = c.QueryList(sql, a, r => new Dictionary<string, object>
            {
                ["id"] = r.Str(0),
                ["score"] = metric == "rewatch" || metric == "abandoned" ? r.Long(1) : (object)null,
                ["plays"] = r.Long(2),
                ["seconds"] = r.Dbl(3),
                ["viewers"] = r.Long(4),
                ["completed"] = metric == "rewatch" || metric == "abandoned" ? (object)null : r.Long(5),
                ["lastPlayed"] = metric == "rewatch" ? null : metric == "abandoned" ? null : (object)r.Long(6),
                ["avgProgress"] = metric == "abandoned" && !r.IsNull(6) ? Math.Round(r.Dbl(6), 1) : (object)null,
            });

            foreach (var row in rows)
            {
                var plays = (long)row["plays"];
                if (row["completed"] is long done && plays > 0) row["completionRate"] = Math.Round(done * 100.0 / plays, 1);
                if (isNameKey)
                {
                    row["name"] = row["id"];
                    row["id"] = null;
                }
            }

            if (kind == "albums") AttachAlbumNames(c, rows);
            else if (!isNameKey) AttachItemNames(c, rows);

            // Rewatch/abandoned only computed a subset: fill watch time for display.
            return rows;
        }

        /// <summary>Albums are not indexed as items themselves, so their name and artist come from their tracks.</summary>
        private static void AttachAlbumNames(ISqlConnection c, List<Dictionary<string, object>> rows)
        {
            if (rows.Count == 0) return;
            var a = new SqlArgs();
            var ids = rows.Select(r => (string)r["id"]).Where(x => x != null).Distinct().ToList();
            var map = new Dictionary<string, (string Album, string Artist)>();
            c.Query("SELECT album_id, MAX(album), MAX(artist) FROM items WHERE album_id IN (" + StatsQuery.InList(a, "@i", ids) + ") GROUP BY album_id", a, r => map[r.Str(0)] = (r.Str(1), r.Str(2)));
            foreach (var row in rows)
            {
                var found = row["id"] is string id && map.TryGetValue(id, out var m) ? m : default;
                row["type"] = "MusicAlbum";
                row["name"] = found.Album ?? "Unknown album";
                row["album"] = found.Album;
                row["artist"] = found.Artist;
            }
        }

        private static void AttachItemNames(ISqlConnection c, List<Dictionary<string, object>> rows)
        {
            if (rows.Count == 0) return;
            var a = new SqlArgs();
            var ids = rows.Select(r => (string)r["id"]).Where(x => x != null).Distinct().ToList();
            var map = new Dictionary<string, Dictionary<string, object>>();
            c.Query("SELECT item_id,item_type,name,series_id,series_name,season_number,episode_number,production_year,album,artist,runtime_ticks FROM items WHERE item_id IN (" + StatsQuery.InList(a, "@i", ids) + ")", a, r =>
                map[r.Str(0)] = new Dictionary<string, object>
                {
                    ["type"] = r.Str(1),
                    ["name"] = r.Str(2),
                    ["seriesId"] = r.Str(3),
                    ["seriesName"] = r.Str(4),
                    ["season"] = r.LongN(5),
                    ["episode"] = r.LongN(6),
                    ["year"] = r.LongN(7),
                    ["album"] = r.Str(8),
                    ["artist"] = r.Str(9),
                    ["runtimeTicks"] = r.LongN(10),
                });
            foreach (var row in rows)
            {
                if (row["id"] is string id && map.TryGetValue(id, out var meta))
                {
                    foreach (var kv in meta) row[kv.Key] = kv.Value;
                }
                else
                {
                    // Played item no longer in the library (deleted since it was watched).
                    row["name"] = row.TryGetValue("name", out var n) && n != null ? n : "Unknown item";
                }
            }
        }

        /// <summary>Per-title popularity detail: daily plays and who watched.</summary>
        public Dictionary<string, object> ItemDetail(StatsQuery q, string itemId)
        {
            itemId = Ids.Normalise(itemId) ?? throw new BadRequestException("itemId is required.");
            return _db.Read(c =>
            {
                var a = new SqlArgs { ["@item"] = itemId };
                var w = q.Where(a, S, applyType: false) + " AND (s.item_id=@item OR s.series_id=@item)";
                var info = new List<Dictionary<string, object>> { new Dictionary<string, object> { ["id"] = itemId } };
                AttachItemNames(c, info);
                var viewers = c.QueryList("SELECT s.user_id, u.name, COUNT(*), SUM(s.play_seconds), SUM(s.completed), MAX(s.started_at) FROM playback_sessions s LEFT JOIN users u ON u.user_id=s.user_id" + w + " GROUP BY s.user_id ORDER BY 4 DESC LIMIT 50", a, r => new Dictionary<string, object>
                {
                    ["userId"] = r.Str(0), ["userName"] = r.Str(1), ["plays"] = r.Long(2), ["seconds"] = r.Dbl(3), ["completed"] = r.Long(4), ["lastPlayed"] = r.Long(5),
                });
                var genres = c.QueryList("SELECT genre FROM item_genres WHERE item_id=@item ORDER BY genre", a, r => r.Str(0));
                var people = c.QueryList("SELECT person, role FROM item_people WHERE item_id=@item ORDER BY role, person", a, r => new { name = r.Str(0), role = r.Str(1) });
                return new Dictionary<string, object> { ["item"] = info[0], ["viewers"] = viewers, ["genres"] = genres, ["people"] = people, ["summary"] = SummaryForItem(c, q, itemId) };
            });
        }

        private Dictionary<string, object> SummaryForItem(ISqlConnection c, StatsQuery q, string itemId)
        {
            var a = new SqlArgs { ["@item"] = itemId };
            var w = q.Where(a, S, applyType: false) + " AND (s.item_id=@item OR s.series_id=@item)";
            Dictionary<string, object> d = null;
            c.Query("SELECT COUNT(*), COALESCE(SUM(play_seconds),0), COUNT(DISTINCT user_id), COALESCE(SUM(completed),0), MIN(started_at), MAX(started_at) FROM playback_sessions s" + w, a, r =>
                d = new Dictionary<string, object> { ["plays"] = r.Long(0), ["seconds"] = r.Dbl(1), ["viewers"] = r.Long(2), ["completed"] = r.Long(3), ["firstPlayed"] = r.LongN(4), ["lastPlayed"] = r.LongN(5) });
            return d;
        }

        // ================================================================== history & activity

        public Dictionary<string, object> History(StatsQuery q, IDictionary<string, string> p)
        {
            var limit = StatsQuery.GetInt(p, "limit", 50, 1, 500);
            var offset = StatsQuery.GetInt(p, "offset", 0, 0, int.MaxValue);
            var search = StatsQuery.Get(p, "search");
            var method = StatsQuery.Get(p, "playMethod");
            var client = StatsQuery.Get(p, "client");
            return _db.Read(c =>
            {
                var a = new SqlArgs { ["@limit"] = limit, ["@offset"] = offset };
                var w = q.Where(a, S);
                if (search != null)
                {
                    a["@search"] = "%" + search.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
                    w += " AND (i.name LIKE @search ESCAPE '\\' OR i.series_name LIKE @search ESCAPE '\\' OR u.name LIKE @search ESCAPE '\\')";
                }

                if (method != null)
                {
                    a["@method"] = method;
                    w += " AND s.play_method=@method";
                }

                if (client != null)
                {
                    a["@client"] = client;
                    w += " AND s.client=@client";
                }

                const string from = " FROM playback_sessions s LEFT JOIN items i ON i.item_id=s.item_id LEFT JOIN users u ON u.user_id=s.user_id";
                var total = c.ScalarLong("SELECT COUNT(*)" + from + w, a);
                var rows = c.QueryList(
                    "SELECT s.id,s.user_id,u.name,s.item_id,s.item_type,i.name,i.series_id,i.series_name,i.season_number,i.episode_number,s.started_at,s.ended_at,s.play_seconds,s.paused_seconds," +
                    "s.progress_pct,s.completed,s.state,s.end_reason,s.client,s.device_name,s.play_method,s.is_transcode,s.transcode_reasons,s.source_height,s.transcode_height,s.app_version,i.artist,i.album" +
                    from + w + " ORDER BY s.started_at DESC LIMIT @limit OFFSET @offset",
                    a,
                    r => new Dictionary<string, object>
                    {
                        ["id"] = r.Long(0), ["userId"] = r.Str(1), ["userName"] = r.Str(2), ["itemId"] = r.Str(3), ["type"] = r.Str(4), ["name"] = r.Str(5),
                        ["seriesId"] = r.Str(6), ["seriesName"] = r.Str(7), ["season"] = r.LongN(8), ["episode"] = r.LongN(9), ["startedAt"] = r.Long(10), ["endedAt"] = r.LongN(11),
                        ["playSeconds"] = r.Dbl(12), ["pausedSeconds"] = r.Dbl(13), ["progressPct"] = r.IsNull(14) ? (object)null : Math.Round(r.Dbl(14), 1), ["completed"] = r.Bool(15),
                        ["state"] = r.Str(16), ["endReason"] = r.Str(17), ["client"] = r.Str(18), ["device"] = r.Str(19), ["playMethod"] = r.Str(20), ["transcode"] = r.Bool(21),
                        ["transcodeReasons"] = r.Str(22), ["sourceHeight"] = r.LongN(23), ["transcodeHeight"] = r.LongN(24), ["appVersion"] = r.Str(25), ["artist"] = r.Str(26), ["album"] = r.Str(27),
                    });
                return new Dictionary<string, object> { ["total"] = total, ["offset"] = offset, ["limit"] = limit, ["items"] = rows };
            });
        }

        public Dictionary<string, object> Activity(StatsQuery q, IDictionary<string, string> p)
        {
            var limit = StatsQuery.GetInt(p, "limit", 50, 1, 200);
            var before = StatsQuery.GetLong(p, "before", long.MaxValue);
            var kind = StatsQuery.Get(p, "kind");
            if (kind != null && !ActivityKinds.All.Contains(kind)) throw new BadRequestException("Unknown activity kind.");
            return _db.Read(c =>
            {
                var a = new SqlArgs { ["@from"] = q.From, ["@to"] = q.To, ["@limit"] = limit, ["@before"] = before };
                var w = " WHERE a.ts >= @from AND a.ts < @to AND a.id < @before";
                if (q.UserId != null) { a["@user"] = q.UserId; w += " AND a.user_id=@user"; }
                if (q.ItemType != null) { a["@itype"] = q.ItemType; w += " AND a.item_type=@itype"; }
                if (kind != null) { a["@kind"] = kind; w += " AND a.kind=@kind"; }
                foreach (var x in StatsQuery.Exclusions(a, S, "a").Where(x => x.Contains("user_id"))) w += " AND (a.user_id IS NULL OR " + x + ")";
                var rows = c.QueryList(
                    "SELECT a.id,a.ts,a.kind,a.user_id,u.name,a.item_id,a.item_type,a.session_id,a.title,a.detail,i.series_id FROM activity a LEFT JOIN users u ON u.user_id=a.user_id LEFT JOIN items i ON i.item_id=a.item_id" +
                    w + " ORDER BY a.id DESC LIMIT @limit",
                    a,
                    r => new Dictionary<string, object>
                    {
                        ["id"] = r.Long(0), ["ts"] = r.Long(1), ["kind"] = r.Str(2), ["userId"] = r.Str(3), ["userName"] = r.Str(4), ["itemId"] = r.Str(5), ["itemType"] = r.Str(6),
                        ["sessionId"] = r.LongN(7), ["title"] = r.Str(8), ["detail"] = SafeParse(r.Str(9)), ["seriesId"] = r.Str(10),
                    });
                return new Dictionary<string, object> { ["items"] = rows, ["next"] = rows.Count == limit ? rows.Last()["id"] : null };
            });
        }

        private static object SafeParse(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try { return Json.Parse(json); } catch { return null; }
        }

        public Dictionary<string, object> SessionDetail(long id)
        {
            return _db.Read(c =>
            {
                Dictionary<string, object> d = null;
                c.Query("SELECT s.*, u.name AS user_name, i.name AS item_name, i.series_name, i.season_number, i.episode_number FROM playback_sessions s LEFT JOIN users u ON u.user_id=s.user_id LEFT JOIN items i ON i.item_id=s.item_id WHERE s.id=@id", new SqlArgs { ["@id"] = id }, r =>
                {
                    d = new Dictionary<string, object>();
                    for (var i = 0; i < r.FieldCount; i++)
                    {
                        var name = r.GetName(i);
                        if (name == "session_key" || name == "device_id") continue; // internal identifiers
                        d[ToCamel(name)] = r.IsNull(i) ? null : (object)r.GetString(i);
                    }
                });
                if (d == null) throw new BadRequestException("Session not found.");
                return d;
            });
        }

        private static string ToCamel(string snake)
        {
            var parts = snake.Split('_');
            return parts[0] + string.Concat(parts.Skip(1).Select(x => x.Length == 0 ? x : char.ToUpperInvariant(x[0]) + x.Substring(1)));
        }
    }
}
