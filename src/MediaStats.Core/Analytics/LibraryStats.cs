using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MediaStats.Core.Data;
using MediaStats.Core.Util;

namespace MediaStats.Core.Analytics
{
    public sealed partial class StatsService
    {
        /// <summary>Resolution bucket from width/height (width first, so 2.39:1 films are classified correctly).</summary>
        internal const string ResolutionSql =
            "CASE WHEN {w} IS NULL AND {h} IS NULL THEN 'Unknown' " +
            "WHEN COALESCE({w},0) >= 3200 OR COALESCE({h},0) >= 1800 THEN '4K' " +
            "WHEN COALESCE({w},0) >= 1700 OR COALESCE({h},0) >= 1000 THEN '1080p' " +
            "WHEN COALESCE({w},0) >= 1200 OR COALESCE({h},0) >= 700 THEN '720p' ELSE 'SD' END";

        internal static string Resolution(string w, string h) => ResolutionSql.Replace("{w}", w).Replace("{h}", h);

        private const string WatchedSql = "(COALESCE(li.played_users,0) > 0 OR EXISTS (SELECT 1 FROM playback_sessions ps WHERE ps.item_id = li.item_id AND ps.completed = 1))";

        private string LibraryFilter(SqlArgs a, string alias = "li")
        {
            var ex = S.ExcludedLibraryIds;
            return ex.Length == 0 ? " WHERE 1=1" : " WHERE COALESCE(" + alias + ".library_id,'') NOT IN (" + StatsQuery.InList(a, "@xl", ex) + ")";
        }

        public Dictionary<string, object> LibraryOverview() => Cached("library:overview", () => _db.Read(c =>
        {
            var a = new SqlArgs();
            var f = LibraryFilter(a);
            var libraries = c.QueryList(
                "SELECT COALESCE(library_id,''), MAX(library_name), COUNT(*), COALESCE(SUM(size_bytes),0), SUM(item_type='Movie'), SUM(item_type='Series'), SUM(item_type='Episode'), SUM(item_type='Audio'), SUM(item_type='MusicAlbum')" +
                " FROM library_items li" + f + " GROUP BY COALESCE(library_id,'') ORDER BY 4 DESC",
                a,
                r => new Dictionary<string, object>
                {
                    ["id"] = r.Str(0), ["name"] = r.Str(1) ?? "Unassigned", ["items"] = r.Long(2), ["sizeBytes"] = r.Long(3), ["movies"] = r.Long(4), ["series"] = r.Long(5), ["episodes"] = r.Long(6), ["tracks"] = r.Long(7), ["albums"] = r.Long(8),
                });
            return new Dictionary<string, object>
            {
                ["libraries"] = libraries,
                ["totalItems"] = c.ScalarLong("SELECT COUNT(*) FROM library_items li" + f + " AND item_type IN ('Movie','Episode','Audio','MusicVideo')", a),
                ["totalSizeBytes"] = c.ScalarLong("SELECT COALESCE(SUM(size_bytes),0) FROM library_items li" + f, a),
                ["totalRuntimeTicks"] = c.ScalarLong("SELECT COALESCE(SUM(runtime_ticks),0) FROM library_items li" + f + " AND item_type IN ('Movie','Episode','Audio','MusicVideo')", a),
                ["data"] = DataInfo(),
            };
        }));

        public Dictionary<string, object> Movies() => Cached("library:movies", () => _db.Read(c =>
        {
            var a = new SqlArgs();
            var f = LibraryFilter(a) + " AND li.item_type='Movie'";
            var d = new Dictionary<string, object>();
            c.Query("SELECT COUNT(*), COALESCE(SUM(size_bytes),0), COALESCE(SUM(runtime_ticks),0), AVG(runtime_ticks), SUM(" + WatchedSql + "), MIN(date_added) FROM library_items li" + f, a, r =>
            {
                d["count"] = r.Long(0);
                d["sizeBytes"] = r.Long(1);
                d["runtimeTicks"] = r.Long(2);
                d["avgRuntimeTicks"] = r.IsNull(3) ? 0 : (long)r.Dbl(3);
                d["watched"] = r.Long(4);
                d["unwatched"] = r.Long(0) - r.Long(4);
            });
            d["recentlyAdded"] = ItemList(c, "SELECT li.item_id,li.name,li.production_year,li.date_added,li.runtime_ticks FROM library_items li" + f + " ORDER BY li.date_added DESC LIMIT 12", a);
            d["neverWatched"] = ItemList(c, "SELECT li.item_id,li.name,li.production_year,li.date_added,li.runtime_ticks FROM library_items li" + f + " AND NOT " + WatchedSql + " AND NOT EXISTS (SELECT 1 FROM playback_sessions ps WHERE ps.item_id=li.item_id) ORDER BY li.date_added ASC LIMIT 12", a);
            d["neverWatchedCount"] = c.ScalarLong("SELECT COUNT(*) FROM library_items li" + f + " AND NOT " + WatchedSql + " AND NOT EXISTS (SELECT 1 FROM playback_sessions ps WHERE ps.item_id=li.item_id)", a);
            d["oldest"] = ItemList(c, "SELECT li.item_id,li.name,li.production_year,li.date_added,li.runtime_ticks FROM library_items li" + f + " AND li.production_year IS NOT NULL ORDER BY li.production_year ASC, li.premiere_date ASC LIMIT 8", a);
            d["newest"] = ItemList(c, "SELECT li.item_id,li.name,li.production_year,li.date_added,li.runtime_ticks FROM library_items li" + f + " AND li.production_year IS NOT NULL ORDER BY li.production_year DESC, li.premiere_date DESC LIMIT 8", a);
            d["breakdowns"] = Breakdowns(c, f, a, true);
            return d;
        }));

        public Dictionary<string, object> Tv() => Cached("library:tv", () => _db.Read(c =>
        {
            var a = new SqlArgs();
            var lf = LibraryFilter(a);
            var d = new Dictionary<string, object>
            {
                ["series"] = c.ScalarLong("SELECT COUNT(*) FROM library_items li" + lf + " AND item_type='Series'", a),
                ["seasons"] = c.ScalarLong("SELECT COUNT(*) FROM library_items li" + lf + " AND item_type='Season'", a),
            };
            var ef = lf + " AND li.item_type='Episode'";
            c.Query("SELECT COUNT(*), COALESCE(SUM(size_bytes),0), COALESCE(SUM(runtime_ticks),0), SUM(" + WatchedSql + ") FROM library_items li" + ef, a, r =>
            {
                d["episodes"] = r.Long(0);
                d["sizeBytes"] = r.Long(1);
                d["runtimeTicks"] = r.Long(2);
                d["watchedEpisodes"] = r.Long(3);
                d["unwatchedEpisodes"] = r.Long(0) - r.Long(3);
            });
            var series = (long)d["series"];
            d["avgEpisodesPerSeries"] = series > 0 ? Math.Round((long)d["episodes"] / (double)series, 1) : 0;
            d["mostEpisodes"] = c.QueryList("SELECT li.series_id, MAX(li.series_name), COUNT(*) n, COUNT(DISTINCT li.season_number) FROM library_items li" + ef + " AND li.series_id IS NOT NULL GROUP BY li.series_id ORDER BY n DESC LIMIT 10", a, r => new Dictionary<string, object> { ["id"] = r.Str(0), ["name"] = r.Str(1), ["episodes"] = r.Long(2), ["seasons"] = r.Long(3) });
            d["mostSeasons"] = c.QueryList("SELECT li.series_id, MAX(li.series_name), COUNT(DISTINCT li.season_number) n, COUNT(*) FROM library_items li" + ef + " AND li.series_id IS NOT NULL AND COALESCE(li.season_number,0) > 0 GROUP BY li.series_id ORDER BY n DESC, 4 DESC LIMIT 10", a, r => new Dictionary<string, object> { ["id"] = r.Str(0), ["name"] = r.Str(1), ["seasons"] = r.Long(2), ["episodes"] = r.Long(3) });
            d["mostUnwatched"] = c.QueryList("SELECT li.series_id, MAX(li.series_name), SUM(NOT " + WatchedSql + ") n, COUNT(*) FROM library_items li" + ef + " AND li.series_id IS NOT NULL GROUP BY li.series_id HAVING n > 0 ORDER BY n DESC LIMIT 10", a, r => new Dictionary<string, object> { ["id"] = r.Str(0), ["name"] = r.Str(1), ["unwatched"] = r.Long(2), ["episodes"] = r.Long(3) });
            d["recentSeries"] = ItemList(c, "SELECT li.item_id,li.name,li.production_year,li.date_added,li.runtime_ticks FROM library_items li" + lf + " AND li.item_type='Series' ORDER BY li.date_added DESC LIMIT 12", a);
            d["recentEpisodes"] = c.QueryList("SELECT li.item_id, li.name, li.series_id, li.series_name, li.season_number, li.episode_number, li.date_added FROM library_items li" + ef + " ORDER BY li.date_added DESC LIMIT 12", a, r => new Dictionary<string, object>
            {
                ["id"] = r.Str(0), ["name"] = r.Str(1), ["seriesId"] = r.Str(2), ["seriesName"] = r.Str(3), ["season"] = r.LongN(4), ["episode"] = r.LongN(5), ["dateAdded"] = r.LongN(6),
            });
            var sf = lf + " AND li.item_type='Series'";
            var genres = c.QueryList("SELECT g.genre, COUNT(*) FROM library_items li JOIN library_item_genres g ON g.item_id=li.item_id" + sf + " GROUP BY g.genre ORDER BY 2 DESC LIMIT 15", a, r => Bucket(r.Str(0), r.Long(1), 0));
            var episodeBreakdowns = Breakdowns(c, ef, a, false);
            episodeBreakdowns["genre"] = genres;
            d["breakdowns"] = episodeBreakdowns;
            return d;
        }));

        public Dictionary<string, object> Music() => Cached("library:music", () => _db.Read(c =>
        {
            var a = new SqlArgs();
            var lf = LibraryFilter(a);
            var d = new Dictionary<string, object>
            {
                ["artists"] = c.ScalarLong("SELECT COUNT(*) FROM library_items li" + lf + " AND item_type='MusicArtist'", a),
                ["albums"] = c.ScalarLong("SELECT COUNT(*) FROM library_items li" + lf + " AND item_type='MusicAlbum'", a),
            };
            var tf = lf + " AND li.item_type='Audio'";
            c.Query("SELECT COUNT(*), COALESCE(SUM(runtime_ticks),0), COALESCE(SUM(size_bytes),0), COUNT(DISTINCT album_artist) FROM library_items li" + tf, a, r =>
            {
                d["tracks"] = r.Long(0);
                d["runtimeTicks"] = r.Long(1);
                d["sizeBytes"] = r.Long(2);
                d["trackArtists"] = r.Long(3);
            });
            d["genres"] = c.QueryList("SELECT g.genre, COUNT(*) FROM library_items li JOIN library_item_genres g ON g.item_id=li.item_id" + tf + " GROUP BY g.genre ORDER BY 2 DESC LIMIT 15", a, r => Bucket(r.Str(0), r.Long(1), 0));
            d["codecs"] = c.QueryList("SELECT COALESCE(li.audio_codec, li.container, 'Unknown'), COUNT(*), COALESCE(SUM(size_bytes),0) FROM library_items li" + tf + " GROUP BY 1 ORDER BY 2 DESC LIMIT 10", a, r => Bucket(r.Str(0), r.Long(1), r.Long(2)));
            return d;
        }));

        /// <summary>Items added per period (from server "date added" metadata) and library size over time (from snapshots).</summary>
        public Dictionary<string, object> Growth(StatsQuery q, string bucket)
        {
            bucket = bucket == "day" || bucket == "week" ? bucket : "month";
            return Cached(q.CacheKey("growth:" + bucket), () => _db.Read(c =>
            {
                var a = new SqlArgs { ["@from"] = q.From, ["@to"] = q.To, ["@tz"] = q.TzOffsetSeconds };
                var f = LibraryFilter(a) + " AND li.date_added >= @from AND li.date_added < @to AND li.item_type IN ('Movie','Episode','Series','Audio','MusicAlbum','MusicVideo')";
                var added = new SortedDictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
                c.Query("SELECT (li.date_added+@tz)/86400 d, li.item_type, COUNT(*), COALESCE(SUM(li.size_bytes),0) FROM library_items li" + f + " GROUP BY d, li.item_type", a, r =>
                {
                    var day = Time.Epoch.AddDays(r.Long(0));
                    string key;
                    if (bucket == "day") key = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    else if (bucket == "week") key = day.AddDays(-(((int)day.DayOfWeek + 6) % 7)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    else key = day.ToString("yyyy-MM", CultureInfo.InvariantCulture) + "-01";
                    if (!added.TryGetValue(key, out var p)) added[key] = p = new Dictionary<string, object> { ["date"] = key, ["sizeBytes"] = 0L };
                    var t = r.Str(1);
                    p[t] = (p.TryGetValue(t, out var existing) ? (long)existing : 0L) + r.Long(2);
                    p["sizeBytes"] = (long)p["sizeBytes"] + r.Long(3);
                });

                var sa = new SqlArgs { ["@fromDay"] = q.From / 86400, ["@toDay"] = q.To / 86400 };
                var sx = S.ExcludedLibraryIds.Length == 0 ? string.Empty : " AND library_id NOT IN (" + StatsQuery.InList(sa, "@xl", S.ExcludedLibraryIds) + ")";
                var snaps = new SortedDictionary<long, Dictionary<string, object>>();
                c.Query("SELECT snapshot_day, item_type, SUM(item_count), SUM(size_bytes), SUM(runtime_ticks) FROM library_snapshots WHERE snapshot_day >= @fromDay AND snapshot_day <= @toDay" + sx + " GROUP BY snapshot_day, item_type", sa, r =>
                {
                    var day = r.Long(0);
                    if (!snaps.TryGetValue(day, out var p)) snaps[day] = p = new Dictionary<string, object> { ["day"] = day * 86400, ["sizeBytes"] = 0L, ["runtimeTicks"] = 0L };
                    p[r.Str(1)] = r.Long(2);
                    p["sizeBytes"] = (long)p["sizeBytes"] + r.Long(3);
                    p["runtimeTicks"] = (long)p["runtimeTicks"] + r.Long(4);
                });

                return new Dictionary<string, object>
                {
                    ["bucket"] = bucket,
                    ["added"] = added.Values.ToList(),
                    ["snapshots"] = snaps.Values.ToList(),
                    ["data"] = DataInfo(),
                };
            }));
        }

        private static List<Dictionary<string, object>> ItemList(ISqlConnection c, string sql, SqlArgs a) =>
            c.QueryList(sql, a, r => new Dictionary<string, object> { ["id"] = r.Str(0), ["name"] = r.Str(1), ["year"] = r.LongN(2), ["dateAdded"] = r.LongN(3), ["runtimeTicks"] = r.LongN(4) });

        private static Dictionary<string, object> Bucket(string name, long count, long size) => new Dictionary<string, object> { ["name"] = name, ["count"] = count, ["sizeBytes"] = size };

        private Dictionary<string, object> Breakdowns(ISqlConnection c, string where, SqlArgs a, bool movies)
        {
            List<Dictionary<string, object>> G(string expr, int limit = 12, string order = "2 DESC") =>
                c.QueryList("SELECT " + expr + " k, COUNT(*), COALESCE(SUM(li.size_bytes),0) FROM library_items li" + where + " GROUP BY k ORDER BY " + order + " LIMIT " + limit.ToString(CultureInfo.InvariantCulture), a, r => Bucket(r.Str(0) ?? "Unknown", r.Long(1), r.Long(2)));

            var d = new Dictionary<string, object>
            {
                ["resolution"] = G(Resolution("li.width", "li.height"), 6),
                ["videoCodec"] = G("COALESCE(li.video_codec,'Unknown')"),
                ["audioCodec"] = G("COALESCE(li.audio_codec,'Unknown')"),
                ["container"] = G("COALESCE(li.container,'Unknown')"),
                ["language"] = G("COALESCE(li.audio_language,'Unknown')"),
                ["videoRange"] = G("COALESCE(li.video_range,'Unknown')", 8),
            };
            if (movies)
            {
                d["genre"] = c.QueryList("SELECT g.genre, COUNT(*), COALESCE(SUM(li.size_bytes),0) FROM library_items li JOIN library_item_genres g ON g.item_id=li.item_id" + where + " GROUP BY g.genre ORDER BY 2 DESC LIMIT 15", a, r => Bucket(r.Str(0), r.Long(1), r.Long(2)));
                d["certification"] = G("COALESCE(li.official_rating,'Unrated')");
                d["decade"] = G("CASE WHEN li.production_year IS NULL THEN 'Unknown' ELSE CAST((li.production_year/10)*10 AS TEXT) || 's' END", 15, "1 ASC");
                d["year"] = G("COALESCE(CAST(li.production_year AS TEXT),'Unknown')", 150, "1 ASC");
            }

            return d;
        }
    }
}
