using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using MediaStats.Core.Analytics;
using MediaStats.Core.Model;
using MediaStats.Core.Util;

namespace MediaStats.Core.Api
{
    public sealed class ApiResponse
    {
        public int Status { get; set; } = 200;

        public string ContentType { get; set; } = "application/json; charset=utf-8";

        public string Body { get; set; }

        public byte[] Bytes { get; set; }

        /// <summary>When set, the host streams this file and then deletes it.</summary>
        public string FilePath { get; set; }

        public string DownloadName { get; set; }

        public bool Cacheable { get; set; }

        public static ApiResponse Json(object o) => new ApiResponse { Body = Util.Json.Serialize(o) };

        public static ApiResponse Error(int status, string message) => new ApiResponse { Status = status, Body = Util.Json.Serialize(new { error = message }) };
    }

    /// <summary>
    /// Platform-neutral request router behind each host's administrator-only route
    /// GET/POST {base}/MediaStats/Api?endpoint=... (enforced by the host AND re-checked here).
    /// </summary>
    public sealed class ApiRouter
    {
        private readonly MediaStatsEngine _e;

        public ApiRouter(MediaStatsEngine engine)
        {
            _e = engine;
        }

        public ApiResponse Handle(string method, string endpoint, IDictionary<string, string> query, string body, bool callerIsAdministrator)
        {
            if (!callerIsAdministrator) return ApiResponse.Error(403, "MediaStats is only available to server administrators.");
            query = query ?? new Dictionary<string, string>();
            endpoint = (endpoint ?? string.Empty).Trim('/').ToLowerInvariant();
            try
            {
                return string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase) ? Post(endpoint, query, body) : Get(endpoint, query);
            }
            catch (BadRequestException ex)
            {
                return ApiResponse.Error(400, ex.Message);
            }
            catch (FormatException ex)
            {
                return ApiResponse.Error(400, ex.Message);
            }
            catch (Exception ex)
            {
                _e.Log.Error("MediaStats: API request '" + endpoint + "' failed", ex);
                return ApiResponse.Error(500, "Internal error while computing statistics. See the server log for details.");
            }
        }

        private StatsQuery Q(IDictionary<string, string> q) => StatsQuery.Parse(q, _e.Stats.NowUnix);

        private ApiResponse Get(string endpoint, IDictionary<string, string> q)
        {
            var stats = _e.Stats;
            switch (endpoint)
            {
                case "status": return ApiResponse.Json(Status());
                case "overview": return ApiResponse.Json(stats.Overview(Q(q)));
                case "series": return ApiResponse.Json(stats.ActivitySeries(Q(q)));
                case "patterns": return ApiResponse.Json(stats.TimePatterns(Q(q)));
                case "types": return ApiResponse.Json(stats.TypeBreakdown(Q(q)));
                case "top":
                    return ApiResponse.Json(stats.TopContent(
                        Q(q),
                        StatsQuery.OneOf(q, "kind", "titles", "movies", "series", "episodes", "titles", "music", "albums", "artists", "genres", "actors", "directors", "all"),
                        StatsQuery.OneOf(q, "metric", "plays", "plays", "watch", "viewers", "completion", "rewatch", "abandoned"),
                        StatsQuery.GetInt(q, "limit", 10, 1, 100)));
                case "item": return ApiResponse.Json(stats.ItemDetail(Q(q), StatsQuery.Get(q, "itemId")));
                case "users": return ApiResponse.Json(stats.Users(Q(q), _e.Adapter.GetUsers()));
                case "user": return ApiResponse.Json(stats.UserDetail(Q(q), StatsQuery.Get(q, "userId"), _e.Adapter.GetUsers()));
                case "leaderboard":
                    return ApiResponse.Json(stats.Leaderboard(Q(q), _e.Adapter.GetUsers(), StatsQuery.OneOf(q, "metric", "watch", "watch", "plays", "movies", "tv", "music", "avgSession", "recent", "completion", "activeDays"), StatsQuery.GetInt(q, "limit", 25, 1, 200)));
                case "history": return ApiResponse.Json(stats.History(Q(q), q));
                case "session": return ApiResponse.Json(stats.SessionDetail(StatsQuery.GetLong(q, "id", 0)));
                case "activity": return ApiResponse.Json(stats.Activity(Q(q), q));
                case "library": return ApiResponse.Json(stats.LibraryOverview());
                case "library/movies": return ApiResponse.Json(stats.Movies());
                case "library/tv": return ApiResponse.Json(stats.Tv());
                case "library/music": return ApiResponse.Json(stats.Music());
                case "growth": return ApiResponse.Json(stats.Growth(Q(q), StatsQuery.OneOf(q, "bucket", "month", "day", "week", "month")));
                case "playback": return ApiResponse.Json(stats.Playback(Q(q)));
                case "live": return ApiResponse.Json(stats.LiveSessions(_e.Adapter.GetLiveSessions(), _e.Tracker.ActiveSessions));
                case "missing/tv": return ApiResponse.Json(_e.Missing.Tv(StatsQuery.Get(q, "specials") == "1"));
                case "missing/movies": return ApiResponse.Json(_e.Missing.Movies());
                case "tasks": return ApiResponse.Json(_e.Tasks.Snapshot());
                case "settings": return ApiResponse.Json(SettingsPayload());
                case "export":
                {
                    var settings = _e.Settings;
                    var anonymise = settings.AnonymiseExports || StatsQuery.Get(q, "anonymise") == "1";
                    var file = _e.Exports.Export(
                        StatsQuery.OneOf(q, "dataset", "report", ExportServiceDatasets()),
                        StatsQuery.OneOf(q, "format", "json", "csv", "json"),
                        Q(q),
                        anonymise);
                    return new ApiResponse { FilePath = file.Path, ContentType = file.ContentType, DownloadName = file.FileName };
                }

                case "backup":
                {
                    var file = _e.Exports.DatabaseBackup();
                    return new ApiResponse { FilePath = file.Path, ContentType = file.ContentType, DownloadName = file.FileName };
                }

                default: return ApiResponse.Error(404, "Unknown endpoint.");
            }
        }

        private static string[] ExportServiceDatasets() => Export.ExportService.Datasets;

        private ApiResponse Post(string endpoint, IDictionary<string, string> q, string body)
        {
            var payload = string.IsNullOrWhiteSpace(body) ? new Dictionary<string, object>() : Util.Json.Parse(body) as Dictionary<string, object>;
            if (payload == null) throw new BadRequestException("Request body must be a JSON object.");
            switch (endpoint)
            {
                case "settings":
                    var s = ApplySettings(_e.Settings, payload);
                    _e.SaveSettings(s);
                    return ApiResponse.Json(SettingsPayload());

                case "scan":
                    if (!_e.Tasks.Start("scan")) return ApiResponse.Error(409, "A library scan is already running.");
                    return ApiResponse.Json(new { started = true });

                case "task":
                {
                    var name = payload.TryGetValue("name", out var n) ? n as string : null;
                    if (name == null || !Maintenance.TaskRunner.Names.Contains(name)) throw new BadRequestException("Unknown task.");
                    if (!_e.Tasks.Start(name)) return ApiResponse.Error(409, "That task, or another database task, is already running.");
                    return ApiResponse.Json(_e.Tasks.Snapshot());
                }

                case "missing/refresh":
                    return ApiResponse.Json(new { started = _e.Missing.RefreshAll() });

                case "maintenance":
                    var vacuum = payload.TryGetValue("vacuum", out var v) && v is bool b && b;
                    return ApiResponse.Json(_e.RunMaintenance(vacuum));

                case "rebuild":
                    var rows = _e.Database.Write(c => Data.Repositories.RebuildAggregates(c));
                    _e.Stats.InvalidateCache();
                    return ApiResponse.Json(new { aggregateRows = rows });

                case "clear":
                    // Destructive: require an explicit typed confirmation from the UI.
                    if (!(payload.TryGetValue("confirm", out var conf) && conf as string == "DELETE")) throw new BadRequestException("Confirmation text 'DELETE' is required.");
                    _e.Database.Write(c => Data.Repositories.ClearHistory(c, _e.Clock.UtcNow));
                    _e.Stats.InvalidateCache();
                    _e.Log.Warn("MediaStats: all collected history was cleared by an administrator");
                    return ApiResponse.Json(new { cleared = true });

                default: return ApiResponse.Error(404, "Unknown endpoint.");
            }
        }

        private Dictionary<string, object> Status()
        {
            var db = _e.Database;
            var counts = db.Read(c => new Dictionary<string, object>
            {
                ["sessions"] = Data.SqlConnectionExtensions.ScalarLong(c, "SELECT COUNT(*) FROM playback_sessions"),
                ["activeSessions"] = Data.SqlConnectionExtensions.ScalarLong(c, "SELECT COUNT(*) FROM playback_sessions WHERE state='active'"),
                ["activity"] = Data.SqlConnectionExtensions.ScalarLong(c, "SELECT COUNT(*) FROM activity"),
                ["libraryItems"] = Data.SqlConnectionExtensions.ScalarLong(c, "SELECT COUNT(*) FROM library_items"),
                ["snapshots"] = Data.SqlConnectionExtensions.ScalarLong(c, "SELECT COUNT(DISTINCT snapshot_day) FROM library_snapshots"),
                ["aggregateRows"] = Data.SqlConnectionExtensions.ScalarLong(c, "SELECT COUNT(*) FROM hourly_aggregates"),
                ["lastMaintenanceAt"] = long.TryParse(Data.StatsDatabase.GetMeta(c, "last_maintenance_at"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var m) ? m : (long?)null,
            });
            return new Dictionary<string, object>
            {
                ["version"] = MediaStatsEngine.Version,
                ["platform"] = _e.Adapter.PlatformName,
                ["serverVersion"] = _e.Adapter.ServerVersion,
                ["serverName"] = _e.Adapter.ServerName,
                ["startedAt"] = Time.ToUnixSeconds(_e.StartedAtUtc),
                ["database"] = new Dictionary<string, object>
                {
                    // The directory is shown to administrators only (this endpoint is admin-only) so they can back it up.
                    ["path"] = db.FilePath,
                    ["sizeBytes"] = db.FileSizeBytes,
                    ["provider"] = db.ProviderName,
                    ["schemaVersion"] = db.SchemaVersion,
                },
                ["counts"] = counts,
                ["data"] = _e.Stats.DataInfo(),
                ["trackingNow"] = _e.Tracker.ActiveSessions.Count,
                ["queuePending"] = _e.Queue.Pending,
                ["scanning"] = _e.Library.IsScanning,
                ["collectionEnabled"] = _e.Settings.CollectionEnabled,
            };
        }

        private Dictionary<string, object> SettingsPayload() => new Dictionary<string, object>
        {
            ["settings"] = MaskedSettings(),
            ["tmdbApiKeySet"] = !string.IsNullOrEmpty(_e.Settings.TmdbApiKey),
            ["defaultDatabaseDirectory"] = _e.DefaultDataDirectory,
            ["activeDatabaseDirectory"] = _e.Database.DirectoryPath,
            ["users"] = _e.Adapter.GetUsers().Select(u => new { id = Ids.Normalise(u.Id), name = u.Name }).OrderBy(u => u.name, StringComparer.OrdinalIgnoreCase),
            ["libraries"] = _e.Adapter.GetLibraries().Select(l => new { id = Ids.Normalise(l.Id), name = l.Name, type = l.CollectionType }).OrderBy(l => l.name, StringComparer.OrdinalIgnoreCase),
        };

        /// <summary>The TMDb key is write-only: the dashboard only learns whether one is set.</summary>
        private MediaStatsSettings MaskedSettings()
        {
            var s = _e.Settings;
            s.TmdbApiKey = string.Empty;
            return s;
        }

        /// <summary>Applies known, type-checked fields from a JSON payload onto a copy of the current settings.</summary>
        internal static MediaStatsSettings ApplySettings(MediaStatsSettings current, Dictionary<string, object> payload)
        {
            var s = current.Normalised();
            var props = typeof(MediaStatsSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance).ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
            foreach (var kv in payload)
            {
                if (!props.TryGetValue(kv.Key, out var p) || !p.CanWrite) continue;
                var v = kv.Value;
                if (p.Name == nameof(MediaStatsSettings.TmdbApiKey))
                {
                    // "" keeps the stored key (the field is never sent back to the browser); null removes it.
                    if (v == null) s.TmdbApiKey = string.Empty;
                    else if (!(v is string key)) throw new BadRequestException("'" + kv.Key + "' must be text.");
                    else if (key.Trim().Length > 0)
                    {
                        key = key.Trim();
                        if (key.Length > 1024 || key.Any(ch => ch <= ' ' || ch > '~')) throw new BadRequestException("That does not look like a TMDb API key.");
                        s.TmdbApiKey = key;
                    }

                    continue;
                }

                if (p.PropertyType == typeof(bool))
                {
                    if (!(v is bool bv)) throw new BadRequestException("'" + kv.Key + "' must be true or false.");
                    p.SetValue(s, bv);
                }
                else if (p.PropertyType == typeof(int))
                {
                    if (!(v is double dv) || dv != Math.Floor(dv) || dv < 0 || dv > 100000) throw new BadRequestException("'" + kv.Key + "' must be a whole number.");
                    p.SetValue(s, (int)dv);
                }
                else if (p.PropertyType == typeof(string))
                {
                    if (v != null && !(v is string)) throw new BadRequestException("'" + kv.Key + "' must be text.");
                    var str = (string)v ?? string.Empty;
                    if (p.Name == nameof(MediaStatsSettings.DatabaseDirectory) && str.Length > 0 && !Path.IsPathRooted(str)) throw new BadRequestException("Database directory must be an absolute path.");
                    p.SetValue(s, str);
                }
                else if (p.PropertyType == typeof(string[]))
                {
                    if (!(v is List<object> list) || list.Any(x => !(x is string))) throw new BadRequestException("'" + kv.Key + "' must be a list of ids.");
                    p.SetValue(s, list.Cast<string>().ToArray());
                }
            }

            return s.Normalised();
        }
    }
}
