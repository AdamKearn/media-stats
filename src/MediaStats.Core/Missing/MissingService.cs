using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediaStats.Core.Data;
using MediaStats.Core.Model;
using MediaStats.Core.Util;

namespace MediaStats.Core.Missing
{
    /// <summary>
    /// "What's missing" reports. TV gaps come from the server's own virtual (missing) episodes.
    /// Collection gaps compare owned movies against TMDb collection listings, which are only
    /// fetched when the administrator has entered a TMDb API key.
    /// </summary>
    public sealed class MissingService : IDisposable
    {
        /// <summary>How long a cached TMDb collection listing is trusted before it is fetched again.</summary>
        internal static readonly TimeSpan CollectionCacheAge = TimeSpan.FromDays(7);

        private readonly MediaStatsEngine _e;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly object _gate = new object();
        private Task _refresh;
        private int _done;
        private int _total;
        private string _error;
        private long? _lastRefreshAt;
        private string _blockedKey;
        private DateTime _blockedUntil;

        public MissingService(MediaStatsEngine engine, ITmdbClient tmdb)
        {
            _e = engine;
            Tmdb = tmdb ?? new TmdbClient();
        }

        public ITmdbClient Tmdb { get; set; }

        public bool IsRefreshing
        {
            get
            {
                lock (_gate) return _refresh != null && !_refresh.IsCompleted;
            }
        }

        // ------------------------------------------------------------------ TV

        public Dictionary<string, object> Tv(bool includeSpecials)
        {
            var now = _e.Clock.UtcNow;
            var all = _e.Adapter.GetMissingEpisodes(_cts.Token) ?? Array.Empty<MissingEpisodeInfo>();
            var settings = _e.Settings;

            // Owned series and episode numbers from the library index (respects excluded libraries).
            var series = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var owned = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
            var ownedCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            _e.Database.Read(c =>
            {
                c.Query("SELECT item_id, name, library_id FROM library_items WHERE item_type='Series'", null, r =>
                {
                    if (!settings.IsLibraryExcluded(r.Str(2))) series[Ids.Normalise(r.Str(0)) ?? string.Empty] = r.Str(1);
                });
                c.Query("SELECT series_id, season_number, episode_number, library_id FROM library_items WHERE item_type='Episode' AND series_id IS NOT NULL AND season_number IS NOT NULL", null, r =>
                {
                    if (settings.IsLibraryExcluded(r.Str(3))) return;
                    var key = SeasonKey(Ids.Normalise(r.Str(0)), (int)r.Long(1));
                    ownedCount[key] = ownedCount.TryGetValue(key, out var n) ? n + 1 : 1;
                    if (r.IsNull(2)) return;
                    if (!owned.TryGetValue(key, out var set)) owned[key] = set = new HashSet<int>();
                    set.Add((int)r.Long(2));
                });
                return 0;
            });

            var indexed = series.Count > 0;
            var upcoming = 0;
            var gaps = new List<MissingEpisodeInfo>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var ep in all)
            {
                var sid = Ids.Normalise(ep.SeriesId);
                if (sid == null || ep.SeasonNumber == null) continue;
                if (indexed && !series.ContainsKey(sid)) continue;
                if (!includeSpecials && ep.SeasonNumber == 0) continue;
                if (ep.PremiereDate == null || ep.PremiereDate.Value > now)
                {
                    upcoming++;
                    continue;
                }

                var key = SeasonKey(sid, ep.SeasonNumber.Value);
                // The server can keep a virtual record next to a real file; trust the file.
                if (ep.EpisodeNumber != null && owned.TryGetValue(key, out var have) && have.Contains(ep.EpisodeNumber.Value)) continue;
                if (ep.EpisodeNumber != null && !seen.Add(key + "|" + ep.EpisodeNumber.Value)) continue;
                gaps.Add(ep);
            }

            var rows = gaps
                .GroupBy(g => Ids.Normalise(g.SeriesId), StringComparer.OrdinalIgnoreCase)
                .Select(g =>
                {
                    var seasons = g.GroupBy(x => x.SeasonNumber.Value).OrderBy(s => s.Key).Select(s =>
                    {
                        var have = ownedCount.TryGetValue(SeasonKey(g.Key, s.Key), out var n) ? n : 0;
                        var missing = s.Count();
                        return new Dictionary<string, object>
                        {
                            ["season"] = s.Key,
                            ["owned"] = have,
                            ["missing"] = missing,
                            ["total"] = have + missing,
                            ["whole"] = have == 0,
                            ["episodes"] = s.OrderBy(x => x.EpisodeNumber ?? int.MaxValue).Select(x => new Dictionary<string, object>
                            {
                                ["id"] = x.Id,
                                ["episode"] = x.EpisodeNumber,
                                ["name"] = x.Name,
                                ["airDate"] = Time.ToUnixSeconds(x.PremiereDate),
                            }).ToList(),
                        };
                    }).ToList();
                    var name = series.TryGetValue(g.Key, out var sn) && !string.IsNullOrEmpty(sn) ? sn : g.First().SeriesName;
                    return new Dictionary<string, object>
                    {
                        ["id"] = g.First().SeriesId,
                        ["name"] = name ?? "Unknown series",
                        ["missingEpisodes"] = g.Count(),
                        ["wholeSeasons"] = seasons.Count(s => (bool)s["whole"]),
                        ["seasons"] = seasons,
                    };
                })
                .OrderBy(r => SortName((string)r["name"]), StringComparer.OrdinalIgnoreCase)
                .ToList();

            return new Dictionary<string, object>
            {
                ["serverTracksMissing"] = all.Count > 0,
                ["indexed"] = indexed,
                ["includeSpecials"] = includeSpecials,
                ["totals"] = new Dictionary<string, object>
                {
                    ["series"] = rows.Count,
                    ["seasons"] = rows.Sum(r => ((List<Dictionary<string, object>>)r["seasons"]).Count),
                    ["wholeSeasons"] = rows.Sum(r => (int)r["wholeSeasons"]),
                    ["episodes"] = gaps.Count,
                    ["upcoming"] = upcoming,
                },
                ["series"] = rows,
                ["data"] = _e.Stats.DataInfo(),
            };
        }

        private static string SeasonKey(string seriesId, int season) => seriesId + "|" + season.ToString(CultureInfo.InvariantCulture);

        private static string SortName(string name) => name.StartsWith("The ", StringComparison.OrdinalIgnoreCase) ? name.Substring(4) : name;

        // ------------------------------------------------------------------ Movies (collections)

        public Dictionary<string, object> Movies()
        {
            var settings = _e.Settings;
            var movies = (_e.Adapter.GetCollectionMovies(_cts.Token) ?? Array.Empty<CollectionMovieInfo>())
                .Where(m => !settings.IsLibraryExcluded(m.LibraryId))
                .ToList();
            var byCollection = movies.Where(m => !string.IsNullOrEmpty(m.TmdbCollectionId))
                .GroupBy(m => m.TmdbCollectionId)
                .ToDictionary(g => g.Key, g => g.ToList());
            var result = new Dictionary<string, object>
            {
                ["configured"] = !string.IsNullOrEmpty(settings.TmdbApiKey),
                ["moviesWithCollection"] = byCollection.Values.Sum(v => v.Count),
                ["collectionsDetected"] = byCollection.Count,
            };
            if (string.IsNullOrEmpty(settings.TmdbApiKey)) return result;

            var cache = ReadCache();
            var cutoff = Time.ToUnixSeconds(_e.Clock.UtcNow - CollectionCacheAge);
            var stale = byCollection.Keys.Where(id => !cache.TryGetValue(id, out var c) || c.FetchedAt < cutoff).ToList();
            if (stale.Count > 0 && !IsBlocked(settings.TmdbApiKey)) StartRefresh(stale);

            var ownedTmdb = new HashSet<string>(movies.Where(m => !string.IsNullOrEmpty(m.TmdbId)).Select(m => m.TmdbId));
            var today = _e.Clock.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var collections = new List<Dictionary<string, object>>();
            var complete = 0;
            foreach (var kv in byCollection)
            {
                if (!cache.TryGetValue(kv.Key, out var entry) || entry.Parts.Count == 0) continue;
                var released = entry.Parts.Where(p => p.ReleaseDate != null && string.CompareOrdinal(p.ReleaseDate, today) <= 0).ToList();
                var missing = released.Where(p => !ownedTmdb.Contains(p.Id)).OrderBy(p => p.ReleaseDate, StringComparer.Ordinal).ToList();
                var upcoming = entry.Parts.Count(p => !ownedTmdb.Contains(p.Id) && (p.ReleaseDate == null || string.CompareOrdinal(p.ReleaseDate, today) > 0));
                if (missing.Count == 0)
                {
                    complete++;
                    continue;
                }

                collections.Add(new Dictionary<string, object>
                {
                    ["id"] = kv.Key,
                    ["name"] = entry.Name ?? "Collection " + kv.Key,
                    ["owned"] = released.Count(p => ownedTmdb.Contains(p.Id)),
                    ["released"] = released.Count,
                    ["upcoming"] = upcoming,
                    ["ownedMovies"] = kv.Value.OrderBy(m => m.ProductionYear ?? 9999).Select(m => new Dictionary<string, object> { ["id"] = m.Id, ["name"] = m.Name, ["year"] = m.ProductionYear }).ToList(),
                    ["missing"] = missing.Select(p => new Dictionary<string, object>
                    {
                        ["tmdbId"] = p.Id,
                        ["title"] = p.Title,
                        ["releaseDate"] = p.ReleaseDate,
                        ["posterPath"] = p.PosterPath,
                    }).ToList(),
                });
            }

            lock (_gate)
            {
                result["refreshing"] = _refresh != null && !_refresh.IsCompleted;
                result["progress"] = new Dictionary<string, object> { ["done"] = _done, ["total"] = _total };
                result["error"] = _error;
            }

            result["lastRefreshAt"] = _lastRefreshAt ?? cache.Values.Select(c => (long?)c.FetchedAt).Max();
            result["collectionsChecked"] = byCollection.Keys.Count(cache.ContainsKey);
            result["complete"] = complete;
            result["missingMovies"] = collections.Sum(c => ((List<Dictionary<string, object>>)c["missing"]).Count);
            result["collections"] = collections.OrderBy(c => SortName((string)c["name"]), StringComparer.OrdinalIgnoreCase).ToList();
            return result;
        }

        /// <summary>Re-fetches every collection the library uses, ignoring the cache age.</summary>
        public bool RefreshAll()
        {
            if (string.IsNullOrEmpty(_e.Settings.TmdbApiKey)) throw new Analytics.BadRequestException("Add a TMDb API key in Settings first.");
            var ids = (_e.Adapter.GetCollectionMovies(_cts.Token) ?? Array.Empty<CollectionMovieInfo>())
                .Where(m => !string.IsNullOrEmpty(m.TmdbCollectionId))
                .Select(m => m.TmdbCollectionId)
                .Distinct()
                .ToList();
            return StartRefresh(ids);
        }

        /// <summary>After a fatal TMDb error (bad key, network down) automatic refreshes pause for a while.</summary>
        private bool IsBlocked(string key)
        {
            lock (_gate) return _blockedKey == key && _e.Clock.UtcNow < _blockedUntil;
        }

        private bool StartRefresh(List<string> ids)
        {
            lock (_gate)
            {
                if (_refresh != null && !_refresh.IsCompleted) return false;
                _done = 0;
                _total = ids.Count;
                _error = null;
                var key = _e.Settings.TmdbApiKey;
                var token = _cts.Token;
                _refresh = Task.Run(() => Refresh(ids, key, token));
                return true;
            }
        }

        private void Refresh(List<string> ids, string apiKey, CancellationToken ct)
        {
            try
            {
                foreach (var id in ids)
                {
                    ct.ThrowIfCancellationRequested();
                    TmdbCollection c;
                    try
                    {
                        c = Tmdb.GetCollection(id, apiKey, ct);
                    }
                    catch (TmdbException ex) when (!ex.Fatal)
                    {
                        _e.Log.Warn("MediaStats: TMDb collection " + id + " could not be fetched: " + ex.Message);
                        Interlocked.Increment(ref _done);
                        continue;
                    }

                    WriteCache(id, c);
                    Interlocked.Increment(ref _done);
                    if (ids.Count > 1) Task.Delay(120, ct).GetAwaiter().GetResult(); // stay well inside TMDb's rate limit
                }

                _lastRefreshAt = Time.ToUnixSeconds(_e.Clock.UtcNow);
            }
            catch (OperationCanceledException)
            {
                // shutting down
            }
            catch (TmdbException ex)
            {
                lock (_gate) {
                    _error = ex.Message;
                    _blockedKey = apiKey;
                    _blockedUntil = _e.Clock.UtcNow.AddMinutes(15);
                }
                _e.Log.Warn("MediaStats: TMDb collection refresh stopped: " + ex.Message);
            }
            catch (Exception ex)
            {
                lock (_gate) _error = "Collection refresh failed. See the server log for details.";
                _e.Log.Error("MediaStats: TMDb collection refresh failed", ex);
            }
        }

        private sealed class CacheEntry
        {
            public string Name;
            public long FetchedAt;
            public List<TmdbPart> Parts = new List<TmdbPart>();
        }

        private Dictionary<string, CacheEntry> ReadCache() => _e.Database.Read(c =>
        {
            var d = new Dictionary<string, CacheEntry>(StringComparer.Ordinal);
            c.Query("SELECT collection_id, name, parts_json, fetched_at FROM tmdb_collections", null, r =>
            {
                var e = new CacheEntry { Name = r.Str(1), FetchedAt = r.Long(3) };
                if (Json.Parse(r.Str(2) ?? "[]") is List<object> parts)
                {
                    foreach (var o in parts.OfType<Dictionary<string, object>>())
                    {
                        e.Parts.Add(new TmdbPart { Id = o.TryGetValue("id", out var i) ? i as string : null, Title = o.TryGetValue("title", out var t) ? t as string : null, ReleaseDate = o.TryGetValue("releaseDate", out var rd) ? rd as string : null, PosterPath = o.TryGetValue("posterPath", out var pp) ? pp as string : null });
                    }
                }

                d[r.Str(0)] = e;
            });
            return d;
        });

        private void WriteCache(string id, TmdbCollection c) => _e.Database.Write(db => db.Execute(
            "INSERT INTO tmdb_collections(collection_id,name,parts_json,fetched_at) VALUES(@id,@n,@p,@t) ON CONFLICT(collection_id) DO UPDATE SET name=excluded.name, parts_json=excluded.parts_json, fetched_at=excluded.fetched_at",
            new SqlArgs { ["@id"] = id, ["@n"] = c?.Name, ["@p"] = Json.Serialize(c?.Parts ?? new List<TmdbPart>()), ["@t"] = Time.ToUnixSeconds(_e.Clock.UtcNow) }), transaction: false);

        /// <summary>Waits for a running refresh (tests and shutdown).</summary>
        internal void WaitForRefresh(TimeSpan timeout)
        {
            Task t;
            lock (_gate) t = _refresh;
            t?.Wait(timeout);
        }

        public void Dispose()
        {
            _cts.Cancel();
            try { WaitForRefresh(TimeSpan.FromSeconds(5)); } catch { /* cancelled */ }
            _cts.Dispose();
        }
    }
}
