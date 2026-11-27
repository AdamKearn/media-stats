using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using MediaStats.Core.Analytics;
using MediaStats.Core.Data;
using MediaStats.Core.Util;

namespace MediaStats.Core.Export
{
    /// <summary>A generated export, written to a temp file inside the data directory.</summary>
    public sealed class ExportFile
    {
        public string Path { get; set; }

        public string FileName { get; set; }

        public string ContentType { get; set; }
    }

    /// <summary>Tabular data: column names plus rows of primitive values.</summary>
    public sealed class Table
    {
        public Table(string name, params string[] columns)
        {
            Name = name;
            Columns = columns;
        }

        public string Name { get; }

        public string[] Columns { get; }

        public List<object[]> Rows { get; } = new List<object[]>();

        public List<Dictionary<string, object>> AsObjects() => Rows.Select(r =>
        {
            var d = new Dictionary<string, object>();
            for (var i = 0; i < Columns.Length; i++) d[Columns[i]] = r[i];
            return d;
        }).ToList();
    }

    public sealed class ExportService
    {
        public static readonly string[] Datasets = { "users", "history", "library", "popular", "growth", "activity", "report" };

        private readonly MediaStatsEngine _engine;

        public ExportService(MediaStatsEngine engine)
        {
            _engine = engine;
        }

        public ExportFile Export(string dataset, string format, StatsQuery q, bool anonymise)
        {
            if (!Datasets.Contains(dataset)) throw new BadRequestException("Unknown dataset. Allowed: " + string.Join(", ", Datasets));
            if (format != "csv" && format != "json") throw new BadRequestException("Format must be csv or json.");
            var names = new Pseudonyms(anonymise);
            var tables = dataset == "report"
                ? new List<Table> { Users(q, names), History(q, names), Popular(q), Library(), Growth(q), Activity(q, names) }
                : new List<Table> { Build(dataset, q, names) };

            var stamp = _engine.Clock.UtcNow.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
            var scope = q.UserId != null ? "-user-" + names.IdFor(q.UserId) : string.Empty;
            var baseName = "mediastats-" + dataset + scope + "-" + stamp;

            if (format == "json")
            {
                var path = _engine.TempFile(".json");
                var payload = new Dictionary<string, object>
                {
                    ["generatedAt"] = _engine.Clock.UtcNow,
                    ["platform"] = _engine.Adapter.PlatformName,
                    ["range"] = new { from = q.AllTime ? (long?)null : q.From, to = q.To },
                    ["userId"] = q.UserId != null ? names.IdFor(q.UserId) : null,
                    ["anonymised"] = anonymise,
                };
                foreach (var t in tables) payload[t.Name] = t.AsObjects();
                File.WriteAllText(path, Json.Serialize(payload), new UTF8Encoding(false));
                return new ExportFile { Path = path, FileName = baseName + ".json", ContentType = "application/json" };
            }

            if (tables.Count == 1)
            {
                var path = _engine.TempFile(".csv");
                using (var w = new StreamWriter(path, false, new UTF8Encoding(true))) WriteCsv(w, tables[0]);
                return new ExportFile { Path = path, FileName = baseName + ".csv", ContentType = "text/csv; charset=utf-8" };
            }

            var zipPath = _engine.TempFile(".zip");
            using (var fs = File.Create(zipPath))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                foreach (var t in tables)
                {
                    using (var w = new StreamWriter(zip.CreateEntry(t.Name + ".csv").Open(), new UTF8Encoding(true))) WriteCsv(w, t);
                }
            }

            return new ExportFile { Path = zipPath, FileName = baseName + ".zip", ContentType = "application/zip" };
        }

        /// <summary>Consistent copy of the SQLite database (VACUUM INTO).</summary>
        public ExportFile DatabaseBackup()
        {
            var path = _engine.TempFile(".db");
            _engine.Database.BackupTo(path);
            return new ExportFile { Path = path, FileName = "mediastats-backup-" + _engine.Clock.UtcNow.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture) + ".db", ContentType = "application/vnd.sqlite3" };
        }

        private Table Build(string dataset, StatsQuery q, Pseudonyms names)
        {
            switch (dataset)
            {
                case "users": return Users(q, names);
                case "history": return History(q, names);
                case "library": return Library();
                case "popular": return Popular(q);
                case "growth": return Growth(q);
                case "activity": return Activity(q, names);
                default: throw new BadRequestException("Unknown dataset.");
            }
        }

        private Table Users(StatsQuery q, Pseudonyms names)
        {
            var t = new Table("users", "user_id", "user_name", "plays", "watch_hours", "avg_session_minutes", "movie_plays", "episode_plays", "completed", "active_days", "favourite_type", "top_genre", "last_played_utc");
            foreach (var u in _engine.Stats.Users(q, _engine.Adapter.GetUsers()))
            {
                if (q.UserId != null && u.Id != q.UserId) continue;
                t.Rows.Add(new object[] { names.IdFor(u.Id), names.NameFor(u.Id, u.Name), u.Plays, Math.Round(u.WatchSeconds / 3600, 2), Math.Round(u.AvgSessionSeconds / 60, 1), u.MoviePlays, u.EpisodePlays, u.Completed, u.ActiveDays, u.FavouriteType, u.TopGenre, Iso(u.LastPlayed) });
            }

            return t;
        }

        private Table History(StatsQuery q, Pseudonyms names)
        {
            var t = new Table("history", "session_id", "started_utc", "ended_utc", "user_id", "user_name", "item_type", "title", "series", "season", "episode", "play_minutes", "paused_minutes", "progress_pct", "completed", "end_reason", "client", "device", "play_method", "transcode_reasons", "source_resolution_height", "source_video_codec");
            var settings = _engine.Settings;
            _engine.Database.Read(c =>
            {
                var a = new SqlArgs();
                var w = q.Where(a, settings);
                c.Query(
                    "SELECT s.id,s.started_at,s.ended_at,s.user_id,u.name,s.item_type,i.name,i.series_name,i.season_number,i.episode_number,s.play_seconds,s.paused_seconds,s.progress_pct,s.completed,s.end_reason,s.client,s.device_name,s.play_method,s.transcode_reasons,s.source_height,s.source_video_codec" +
                    " FROM playback_sessions s LEFT JOIN items i ON i.item_id=s.item_id LEFT JOIN users u ON u.user_id=s.user_id" + w + " ORDER BY s.started_at",
                    a,
                    r => t.Rows.Add(new object[]
                    {
                        r.Long(0), Iso(r.Long(1)), Iso(r.LongN(2)), names.IdFor(r.Str(3)), names.NameFor(r.Str(3), r.Str(4)), r.Str(5), r.Str(6), r.Str(7), r.LongN(8), r.LongN(9),
                        Math.Round(r.Dbl(10) / 60, 2), Math.Round(r.Dbl(11) / 60, 2), r.IsNull(12) ? (object)null : Math.Round(r.Dbl(12), 1), r.Bool(13), r.Str(14),
                        names.Anonymise ? null : r.Str(15), names.Anonymise ? null : r.Str(16), r.Str(17), r.Str(18), r.LongN(19), r.Str(20),
                    }));
                return 0;
            });
            return t;
        }

        private Table Popular(StatsQuery q)
        {
            var t = new Table("popular", "category", "rank", "id", "name", "series", "plays", "unique_viewers", "watch_hours", "completion_rate_pct");
            foreach (var kind in new[] { "movies", "series", "episodes", "music", "genres", "actors", "directors" })
            {
                var rank = 0;
                foreach (var r in _engine.Stats.TopContent(q, kind, "plays", 50))
                {
                    rank++;
                    t.Rows.Add(new object[] { kind, rank, Get(r, "id"), Get(r, "name"), Get(r, "seriesName"), Get(r, "plays"), Get(r, "viewers"), Math.Round(Convert.ToDouble(Get(r, "seconds") ?? 0.0, CultureInfo.InvariantCulture) / 3600, 2), Get(r, "completionRate") });
                }
            }

            return t;
        }

        private Table Library()
        {
            var t = new Table("library", "item_id", "type", "name", "library", "series", "season", "episode", "year", "genres", "runtime_minutes", "size_bytes", "container", "video_codec", "audio_codec", "width", "height", "video_range", "audio_language", "date_added_utc", "played_users");
            var settings = _engine.Settings;
            _engine.Database.Read(c =>
            {
                var a = new SqlArgs();
                var f = settings.ExcludedLibraryIds.Length == 0 ? string.Empty : " WHERE COALESCE(library_id,'') NOT IN (" + StatsQuery.InList(a, "@xl", settings.ExcludedLibraryIds) + ")";
                c.Query(
                    "SELECT item_id,item_type,name,library_name,series_name,season_number,episode_number,production_year,genres,runtime_ticks,size_bytes,container,video_codec,audio_codec,width,height,video_range,audio_language,date_added,played_users FROM library_items" + f + " ORDER BY item_type, series_name, season_number, episode_number, name",
                    a,
                    r => t.Rows.Add(new object[]
                    {
                        r.Str(0), r.Str(1), r.Str(2), r.Str(3), r.Str(4), r.LongN(5), r.LongN(6), r.LongN(7), r.Str(8)?.Replace("|", "; "), r.IsNull(9) ? (object)null : Math.Round(Time.TicksToSeconds(r.Long(9)) / 60, 1),
                        r.LongN(10), r.Str(11), r.Str(12), r.Str(13), r.LongN(14), r.LongN(15), r.Str(16), r.Str(17), Iso(r.LongN(18)), r.LongN(19),
                    }));
                return 0;
            });
            return t;
        }

        private Table Growth(StatsQuery q)
        {
            var t = new Table("library_growth", "date", "kind", "item_type", "count", "size_bytes");
            var g = _engine.Stats.Growth(q, "month");
            foreach (Dictionary<string, object> p in (IEnumerable)g["added"])
            {
                foreach (var kv in p.Where(kv => kv.Key != "date" && kv.Key != "sizeBytes")) t.Rows.Add(new object[] { p["date"], "added", kv.Key, kv.Value, null });
            }

            foreach (Dictionary<string, object> p in (IEnumerable)g["snapshots"])
            {
                var date = Iso((long)p["day"])?.Substring(0, 10);
                foreach (var kv in p.Where(kv => kv.Key != "day" && kv.Key != "sizeBytes" && kv.Key != "runtimeTicks")) t.Rows.Add(new object[] { date, "snapshot", kv.Key, kv.Value, null });
                t.Rows.Add(new object[] { date, "snapshot", "all", null, p["sizeBytes"] });
            }

            return t;
        }

        private Table Activity(StatsQuery q, Pseudonyms names)
        {
            var t = new Table("activity", "id", "time_utc", "kind", "user_id", "user_name", "item_type", "title");
            var settings = _engine.Settings;
            _engine.Database.Read(c =>
            {
                var a = new SqlArgs { ["@from"] = q.From, ["@to"] = q.To };
                var w = " WHERE a.ts >= @from AND a.ts < @to";
                if (q.UserId != null) { a["@user"] = q.UserId; w += " AND a.user_id=@user"; }
                if (settings.ExcludedUserIds.Length > 0) w += " AND (a.user_id IS NULL OR a.user_id NOT IN (" + StatsQuery.InList(a, "@xu", settings.ExcludedUserIds) + "))";
                c.Query("SELECT a.id,a.ts,a.kind,a.user_id,u.name,a.item_type,a.title FROM activity a LEFT JOIN users u ON u.user_id=a.user_id" + w + " ORDER BY a.id", a, r =>
                {
                    var uid = r.Str(3);
                    var title = r.Str(6);
                    if (r.Str(2) == "user_active") title = null; // title is the user name for this kind
                    t.Rows.Add(new object[] { r.Long(0), Iso(r.Long(1)), r.Str(2), uid == null ? null : names.IdFor(uid), uid == null ? null : names.NameFor(uid, r.Str(4)), r.Str(5), title });
                });
                return 0;
            });
            return t;
        }

        private static object Get(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) ? v : null;

        private static string Iso(long? unix) => unix.HasValue && unix.Value > 0 ? Time.FromUnixSeconds(unix.Value).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) : null;

        internal static void WriteCsv(TextWriter w, Table t)
        {
            w.Write(string.Join(",", t.Columns.Select(Csv)));
            w.Write("\r\n");
            foreach (var row in t.Rows)
            {
                w.Write(string.Join(",", row.Select(v => Csv(Format(v)))));
                w.Write("\r\n");
            }
        }

        private static string Format(object v)
        {
            switch (v)
            {
                case null: return string.Empty;
                case bool b: return b ? "true" : "false";
                case double d: return d.ToString("0.##", CultureInfo.InvariantCulture);
                case IFormattable f: return f.ToString(null, CultureInfo.InvariantCulture);
                default: return v.ToString();
            }
        }

        /// <summary>RFC 4180 quoting, plus neutralising spreadsheet formula injection.</summary>
        internal static string Csv(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            if ("=+-@\t\r".IndexOf(s[0]) >= 0 && !double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) s = "'" + s;
            return s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }

        /// <summary>Stable per-export pseudonyms ("User 1", "User 2" ...) when anonymising.</summary>
        private sealed class Pseudonyms
        {
            private readonly Dictionary<string, int> _map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            public Pseudonyms(bool anonymise) { Anonymise = anonymise; }

            public bool Anonymise { get; }

            private int Index(string id)
            {
                if (!_map.TryGetValue(id, out var n)) _map[id] = n = _map.Count + 1;
                return n;
            }

            public string IdFor(string id) => id == null ? null : Anonymise ? "user-" + Index(id).ToString(CultureInfo.InvariantCulture) : id;

            public string NameFor(string id, string name) => id == null ? name : Anonymise ? "User " + Index(id).ToString(CultureInfo.InvariantCulture) : name;
        }
    }
}
