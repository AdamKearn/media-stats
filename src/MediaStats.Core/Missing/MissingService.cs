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
    /// "What's missing" reports.
    /// With a TMDb API key, owned series and movies are matched to TMDb (by TMDb, IMDb or TVDB id) and
    /// compared against TMDb's season and collection listings. Responses are cached and fetched by a
    /// background job; pages only ever read the cache. Without a key, TV gaps fall back to the
    /// server's own virtual (missing) episodes, and collections are unavailable.
    /// </summary>
    public sealed class MissingService : IDisposable
    {
        private const int Workers = 4;
        private static readonly TimeSpan InputCacheAge = TimeSpan.FromMinutes(2);

        private readonly MediaStatsEngine _e;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly object _gate = new object();
        private Task _job;
        private int _done;
        private int _total;
        private string _error;
        private long? _lastSyncAt;
        private string _blockedKey;
        private DateTime _blockedUntil;
        private Inputs _inputs;

        public MissingService(MediaStatsEngine engine, ITmdbClient tmdb)
        {
            _e = engine;
            Tmdb = tmdb ?? new TmdbClient();
        }

        public ITmdbClient Tmdb { get; set; }

        private sealed class Inputs
        {
            public DateTime At;
            public List<CollectionMovieInfo> Movies;
            public List<SeriesInfo> Series;
        }

        /// <summary>Owned movies and series from the server, briefly cached so page polling stays cheap.</summary>
        private Inputs Load(bool fresh)
        {
            var now = DateTime.UtcNow;
            lock (_gate)
            {
                if (!fresh && _inputs != null && now - _inputs.At < InputCacheAge) return _inputs;
            }

            var settings = _e.Settings;
            var inputs = new Inputs
            {
                At = now,
                Movies = (_e.Adapter.GetCollectionMovies(_cts.Token) ?? Array.Empty<CollectionMovieInfo>()).Where(m => !settings.IsLibraryExcluded(m.LibraryId)).ToList(),
                Series = (_e.Adapter.GetSeries(_cts.Token) ?? Array.Empty<SeriesInfo>()).Where(s => !settings.IsLibraryExcluded(s.LibraryId)).ToList(),
            };
            lock (_gate) _inputs = inputs;
            return inputs;
        }

        // ------------------------------------------------------------------ cache-backed resolver

        private sealed class CacheEntry
        {
            public Dictionary<string, object> Data;
            public long FetchedAt;
        }

        /// <summary>
        /// Looks TMDb data up in the cache and records every key that is missing or stale, so the same
        /// code both renders pages (from whatever is cached) and plans the background fetch.
        /// </summary>
        private sealed class Resolver
        {
            private readonly Dictionary<string, CacheEntry> _cache;
            private readonly DateTime _now;
            private readonly ISet<string> _forceUnless;

            public Resolver(Dictionary<string, CacheEntry> cache, DateTime now, ISet<string> forceUnless = null)
            {
                _cache = cache;
                _now = now;
                _forceUnless = forceUnless;
            }

            public HashSet<string> Needed { get; } = new HashSet<string>(StringComparer.Ordinal);

            /// <summary>True when the key has been fetched before; <paramref name="data"/> is null when TMDb had no entry.</summary>
            public bool TryGet(string key, out Dictionary<string, object> data)
            {
                data = null;
                var has = _cache.TryGetValue(key, out var e);
                var stale = !has || e.FetchedAt < Time.ToUnixSeconds(_now - TmdbData.MaxAge(key)) || (_forceUnless != null && !_forceUnless.Contains(key));
                if (stale) Needed.Add(key);
                if (!has) return false;
                data = e.Data;
                return true;
            }

            public string Today => _now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        private static string S(Dictionary<string, object> d, string k) => d != null && d.TryGetValue(k, out var v) ? v as string : null;

        private static int I(Dictionary<string, object> d, string k) => d != null && d.TryGetValue(k, out var v) && v is double n ? (int)n : 0;

        private static int? IN(Dictionary<string, object> d, string k) => d != null && d.TryGetValue(k, out var v) && v is double n ? (int)n : (int?)null;

        private static IEnumerable<Dictionary<string, object>> L(Dictionary<string, object> d, string k) => d != null && d.TryGetValue(k, out var v) && v is List<object> l ? l.OfType<Dictionary<string, object>>() : Enumerable.Empty<Dictionary<string, object>>();

        private static bool Aired(string date, string today) => date != null && string.CompareOrdinal(date, today) <= 0;

        /// <summary>Resolves a TMDb id from the server's TMDb id or, failing that, a TMDb "find" by IMDb/TVDB id.</summary>
        private static string ResolveId(Resolver r, string tmdbId, string imdbId, string tvdbId, string kind, out bool pending)
        {
            pending = false;
            if (TmdbData.IsTmdbId(tmdbId)) return tmdbId;
            foreach (var key in new[] { TmdbData.IsImdbId(imdbId) ? TmdbData.FindImdb(imdbId) : null, TmdbData.IsTmdbId(tvdbId) && kind == "tv" ? TmdbData.FindTvdb(tvdbId) : null })
            {
                if (key == null) continue;
                if (!r.TryGet(key, out var found))
                {
                    pending = true;
                    return null;
                }

                var id = S(found, kind);
                if (id != null) return id;
            }

            return null;
        }

        // ------------------------------------------------------------------ TV

        public Dictionary<string, object> Tv(bool includeSpecials)
        {
            var settings = _e.Settings;
            if (string.IsNullOrEmpty(settings.TmdbApiKey))
            {
                var fallback = ServerTv(includeSpecials);
                fallback["source"] = "server";
                return fallback;
            }

            var inputs = Load(false);
            var r = new Resolver(ReadCache(), _e.Clock.UtcNow);
            var result = ComputeTv(r, inputs.Series, includeSpecials);
            ComputeMovies(r, inputs.Movies); // plan the whole job, not just this page
            AfterRead(r, result);
            result["source"] = "tmdb";
            return result;
        }

        private Dictionary<string, object> ComputeTv(Resolver r, List<SeriesInfo> seriesList, bool includeSpecials)
        {
            var today = r.Today;
            var rows = new List<Dictionary<string, object>>();
            int upcoming = 0, unmatched = 0, pendingSeries = 0, missingEpisodes = 0;
            foreach (var s in seriesList)
            {
                var tmdb = ResolveId(r, s.TmdbId, s.ImdbId, s.TvdbId, "tv", out var waiting);
                if (tmdb == null)
                {
                    if (waiting) pendingSeries++;
                    else unmatched++;
                    continue;
                }

                if (!r.TryGet(TmdbData.Path("tv", tmdb), out var show))
                {
                    pendingSeries++;
                    continue;
                }

                if (show == null)
                {
                    unmatched++;
                    continue;
                }

                var owned = new Dictionary<int, HashSet<int>>();
                foreach (var ep in s.Episodes)
                {
                    if (!owned.TryGetValue(ep.Season, out var set)) owned[ep.Season] = set = new HashSet<int>();
                    var end = ep.EpisodeEnd.HasValue && ep.EpisodeEnd.Value >= ep.Episode && ep.EpisodeEnd.Value - ep.Episode < 50 ? ep.EpisodeEnd.Value : ep.Episode;
                    for (var n = ep.Episode; n <= end; n++) set.Add(n);
                }

                var seasons = new List<Dictionary<string, object>>();
                var waitingSeasons = false;
                foreach (var se in L(show, "seasons").OrderBy(x => I(x, "season")))
                {
                    var number = I(se, "season");
                    if (number == 0 && !includeSpecials) continue;
                    var count = I(se, "episodes");
                    if (count == 0) continue;
                    if (!Aired(S(se, "airDate"), today))
                    {
                        upcoming += count;
                        continue;
                    }

                    owned.TryGetValue(number, out var have);
                    if (have != null && have.Count >= count) continue; // every listed episode is on disk
                    if (!r.TryGet(TmdbData.Season(tmdb, number), out var detail))
                    {
                        waitingSeasons = true;
                        continue;
                    }

                    var eps = L(detail, "episodes").ToList();
                    var aired = eps.Where(e => Aired(S(e, "airDate"), today)).ToList();
                    upcoming += eps.Count - aired.Count;
                    var missing = aired.Where(e => have == null || !have.Contains(I(e, "episode"))).OrderBy(e => I(e, "episode")).ToList();
                    if (missing.Count == 0) continue;
                    seasons.Add(new Dictionary<string, object>
                    {
                        ["season"] = number,
                        ["owned"] = aired.Count - missing.Count,
                        ["missing"] = missing.Count,
                        ["total"] = aired.Count,
                        ["whole"] = missing.Count == aired.Count,
                        ["episodes"] = missing.Select(e => new Dictionary<string, object>
                        {
                            ["episode"] = IN(e, "episode"),
                            ["name"] = S(e, "name"),
                            ["airDate"] = UnixDate(S(e, "airDate")),
                        }).ToList(),
                    });
                }

                if (waitingSeasons) pendingSeries++;
                if (seasons.Count == 0) continue;
                var total = seasons.Sum(x => (int)x["missing"]);
                missingEpisodes += total;
                rows.Add(new Dictionary<string, object>
                {
                    ["id"] = s.Id,
                    ["name"] = s.Name ?? S(show, "name") ?? "Unknown series",
                    ["tmdbId"] = tmdb,
                    ["missingEpisodes"] = total,
                    ["wholeSeasons"] = seasons.Count(x => (bool)x["whole"]),
                    ["seasons"] = seasons,
                });
            }

            rows = rows.OrderBy(x => SortName((string)x["name"]), StringComparer.OrdinalIgnoreCase).ToList();
            return new Dictionary<string, object>
            {
                ["serverTracksMissing"] = true,
                ["indexed"] = true,
                ["includeSpecials"] = includeSpecials,
                ["seriesTotal"] = seriesList.Count,
                ["unmatched"] = unmatched,
                ["pending"] = pendingSeries,
                ["totals"] = new Dictionary<string, object>
                {
                    ["series"] = rows.Count,
                    ["seasons"] = rows.Sum(x => ((List<Dictionary<string, object>>)x["seasons"]).Count),
                    ["wholeSeasons"] = rows.Sum(x => (int)x["wholeSeasons"]),
                    ["episodes"] = missingEpisodes,
                    ["upcoming"] = upcoming,
                },
                ["series"] = rows,
            };
        }

        private static long? UnixDate(string date) =>
            date != null && DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? Time.ToUnixSeconds(d) : (long?)null;

        /// <summary>Fallback without a TMDb key: the server's own virtual (missing) episodes.</summary>
        private Dictionary<string, object> ServerTv(bool includeSpecials)
        {
            var now = _e.Clock.UtcNow;
            var all = _e.Adapter.GetMissingEpisodes(_cts.Token) ?? Array.Empty<MissingEpisodeInfo>();
            var settings = _e.Settings;
            var series = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var owned = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
            var ownedCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            _e.Database.Read(c =>
            {
                c.Query("SELECT item_id, name, library_id FROM library_items WHERE item_type='Series'", null, row =>
                {
                    if (!settings.IsLibraryExcluded(row.Str(2))) series[Ids.Normalise(row.Str(0)) ?? string.Empty] = row.Str(1);
                });
                c.Query("SELECT series_id, season_number, episode_number, library_id FROM library_items WHERE item_type='Episode' AND series_id IS NOT NULL AND season_number IS NOT NULL", null, row =>
                {
                    if (settings.IsLibraryExcluded(row.Str(3))) return;
                    var key = SeasonKey(Ids.Normalise(row.Str(0)), (int)row.Long(1));
                    ownedCount[key] = ownedCount.TryGetValue(key, out var n) ? n + 1 : 1;
                    if (row.IsNull(2)) return;
                    if (!owned.TryGetValue(key, out var set)) owned[key] = set = new HashSet<int>();
                    set.Add((int)row.Long(2));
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
                ["serverTracksMissing"] = all.Any(e => e.PremiereDate != null && e.PremiereDate.Value <= now),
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
            var inputs = Load(false);
            if (string.IsNullOrEmpty(settings.TmdbApiKey))
            {
                return new Dictionary<string, object> { ["configured"] = false, ["movies"] = inputs.Movies.Count };
            }

            var r = new Resolver(ReadCache(), _e.Clock.UtcNow);
            var result = ComputeMovies(r, inputs.Movies);
            ComputeTv(r, inputs.Series, includeSpecials: true); // plan the whole job, not just this page
            AfterRead(r, result);
            result["configured"] = true;
            return result;
        }

        private Dictionary<string, object> ComputeMovies(Resolver r, List<CollectionMovieInfo> movies)
        {
            var today = r.Today;
            var ownedTmdb = new HashSet<string>(StringComparer.Ordinal);
            var byCollection = new Dictionary<string, List<CollectionMovieInfo>>(StringComparer.Ordinal);
            int pendingMovies = 0, unmatched = 0;
            foreach (var m in movies)
            {
                var tmdb = ResolveId(r, m.TmdbId, m.ImdbId, null, "movie", out var waiting);
                if (tmdb != null) ownedTmdb.Add(tmdb);
                var collection = TmdbData.IsTmdbId(m.TmdbCollectionId) ? m.TmdbCollectionId : null;
                if (collection == null && tmdb != null)
                {
                    if (r.TryGet(TmdbData.Path("movie", tmdb), out var detail)) collection = S(detail, "collectionId");
                    else waiting = true;
                }

                if (tmdb == null && !waiting) unmatched++;
                if (waiting) pendingMovies++;
                if (collection == null) continue;
                if (!byCollection.TryGetValue(collection, out var list)) byCollection[collection] = list = new List<CollectionMovieInfo>();
                list.Add(m);
            }

            var collections = new List<Dictionary<string, object>>();
            int complete = 0, checkedCount = 0, pendingCollections = 0;
            foreach (var kv in byCollection)
            {
                if (!r.TryGet(TmdbData.Path("collection", kv.Key), out var c))
                {
                    pendingCollections++;
                    continue;
                }

                checkedCount++;
                var parts = L(c, "parts").ToList();
                var released = parts.Where(p => Aired(S(p, "releaseDate"), today)).ToList();
                var missing = released.Where(p => !ownedTmdb.Contains(S(p, "id"))).OrderBy(p => S(p, "releaseDate"), StringComparer.Ordinal).ToList();
                if (missing.Count == 0)
                {
                    complete++;
                    continue;
                }

                collections.Add(new Dictionary<string, object>
                {
                    ["id"] = kv.Key,
                    ["name"] = S(c, "name") ?? "Collection " + kv.Key,
                    ["owned"] = released.Count - missing.Count,
                    ["released"] = released.Count,
                    ["upcoming"] = parts.Count(p => !Aired(S(p, "releaseDate"), today) && !ownedTmdb.Contains(S(p, "id"))),
                    ["ownedMovies"] = kv.Value.OrderBy(m => m.ProductionYear ?? 9999).Select(m => new Dictionary<string, object> { ["id"] = m.Id, ["name"] = m.Name, ["year"] = m.ProductionYear }).ToList(),
                    ["missing"] = missing.Select(p => new Dictionary<string, object>
                    {
                        ["tmdbId"] = S(p, "id"),
                        ["title"] = S(p, "title"),
                        ["releaseDate"] = S(p, "releaseDate"),
                        ["posterPath"] = S(p, "posterPath"),
                    }).ToList(),
                });
            }

            return new Dictionary<string, object>
            {
                ["movies"] = movies.Count,
                ["unmatched"] = unmatched,
                ["moviesWithCollection"] = byCollection.Values.Sum(v => v.Count),
                ["collectionsDetected"] = byCollection.Count,
                ["collectionsChecked"] = checkedCount,
                ["pending"] = pendingMovies + pendingCollections,
                ["complete"] = complete,
                ["missingMovies"] = collections.Sum(x => ((List<Dictionary<string, object>>)x["missing"]).Count),
                ["collections"] = collections.OrderBy(x => SortName((string)x["name"]), StringComparer.OrdinalIgnoreCase).ToList(),
            };
        }

        // ------------------------------------------------------------------ background sync

        /// <summary>Adds job state to a page result and starts a sync when cached data is missing or stale.</summary>
        private void AfterRead(Resolver r, Dictionary<string, object> result)
        {
            var key = _e.Settings.TmdbApiKey;
            if (r.Needed.Count > 0 && !IsBlocked(key)) StartSync(false);
            lock (_gate)
            {
                result["refreshing"] = _job != null && !_job.IsCompleted;
                result["progress"] = new Dictionary<string, object> { ["done"] = _done, ["total"] = _total };
                result["error"] = _error;
            }

            result["lastRefreshAt"] = _lastSyncAt ?? _e.Database.Read(c => c.Scalar("SELECT MAX(fetched_at) FROM tmdb_cache") as long?);
        }

        /// <summary>State of the TMDb check for the Settings → Maintenance list.</summary>
        public Dictionary<string, object> Status()
        {
            var d = new Dictionary<string, object> { ["configured"] = !string.IsNullOrEmpty(_e.Settings.TmdbApiKey) };
            lock (_gate)
            {
                var running = _job != null && !_job.IsCompleted;
                d["running"] = running;
                d["progress"] = _total > 0 ? (double?)Math.Min(1, _done / (double)_total) : running ? (double?)null : 1;
                d["step"] = running ? (_total > 0 ? string.Format(CultureInfo.InvariantCulture, "{0:N0} of {1:N0} lookups", _done, _total) : "Working out what to check") : null;
                d["error"] = _error;
            }

            d["finishedAt"] = _lastSyncAt ?? _e.Database.Read(c => c.Scalar("SELECT MAX(fetched_at) FROM tmdb_cache") as long?);
            return d;
        }

        /// <summary>Re-fetches everything the library uses from TMDb, ignoring cache ages.</summary>
        public bool RefreshAll()
        {
            if (string.IsNullOrEmpty(_e.Settings.TmdbApiKey)) throw new Analytics.BadRequestException("Add a TMDb API key in Settings first.");
            lock (_gate) _blockedUntil = DateTime.MinValue;
            return StartSync(true);
        }

        public bool IsRefreshing
        {
            get
            {
                lock (_gate) return _job != null && !_job.IsCompleted;
            }
        }

        private bool IsBlocked(string key)
        {
            lock (_gate) return _blockedKey == key && _e.Clock.UtcNow < _blockedUntil;
        }

        private bool StartSync(bool force)
        {
            lock (_gate)
            {
                if (_job != null && !_job.IsCompleted) return false;
                _done = 0;
                _total = 0;
                _error = null;
                var key = _e.Settings.TmdbApiKey;
                var token = _cts.Token;
                _job = Task.Run(() => Sync(key, force, token));
                return true;
            }
        }

        private void Sync(string apiKey, bool force, CancellationToken ct)
        {
            try
            {
                var inputs = Load(true);
                var fetched = new HashSet<string>(StringComparer.Ordinal);
                // Each round resolves one more level: external ids -> movie/show details -> collections/seasons.
                for (var round = 0; round < 6; round++)
                {
                    var r = new Resolver(ReadCache(), _e.Clock.UtcNow, force ? fetched : null);
                    ComputeMovies(r, inputs.Movies);
                    ComputeTv(r, inputs.Series, includeSpecials: true);
                    var keys = r.Needed.Where(k => !fetched.Contains(k)).ToList();
                    if (keys.Count == 0) break;
                    Interlocked.Add(ref _total, keys.Count);
                    Fetch(keys, apiKey, fetched, ct);
                }

                _lastSyncAt = Time.ToUnixSeconds(_e.Clock.UtcNow);
            }
            catch (OperationCanceledException)
            {
                // shutting down
            }
            catch (TmdbException ex)
            {
                lock (_gate)
                {
                    _error = ex.Message;
                    _blockedKey = apiKey;
                    _blockedUntil = _e.Clock.UtcNow.AddMinutes(15);
                }

                _e.Log.Warn("MediaStats: TMDb sync stopped: " + ex.Message);
            }
            catch (Exception ex)
            {
                lock (_gate) _error = "Checking TMDb failed. See the server log for details.";
                _e.Log.Error("MediaStats: TMDb sync failed", ex);
            }
        }

        private void Fetch(List<string> keys, string apiKey, HashSet<string> fetched, CancellationToken ct)
        {
            var queue = new Queue<string>(keys);
            Exception fatal = null;
            var workers = Enumerable.Range(0, Math.Min(Workers, keys.Count)).Select(_ => Task.Run(() =>
            {
                while (true)
                {
                    string key;
                    lock (queue)
                    {
                        if (fatal != null || queue.Count == 0) return;
                        key = queue.Dequeue();
                    }

                    try
                    {
                        ct.ThrowIfCancellationRequested();
                        var data = TmdbData.Extract(key, Tmdb.Get(key, apiKey, ct));
                        WriteCache(key, data);
                    }
                    catch (TmdbException ex) when (!ex.Fatal)
                    {
                        _e.Log.Warn("MediaStats: TMDb request " + key.Split('?')[0] + " failed: " + ex.Message);
                    }
                    catch (Exception ex)
                    {
                        lock (queue) fatal = fatal ?? ex;
                        return;
                    }
                    finally
                    {
                        lock (fetched) fetched.Add(key);
                        Interlocked.Increment(ref _done);
                    }
                }
            })).ToArray();
            Task.WaitAll(workers);
            if (fatal != null) throw fatal;
        }

        private Dictionary<string, CacheEntry> ReadCache() => _e.Database.Read(c =>
        {
            var d = new Dictionary<string, CacheEntry>(StringComparer.Ordinal);
            c.Query("SELECT cache_key, data, fetched_at FROM tmdb_cache", null, row =>
            {
                d[row.Str(0)] = new CacheEntry { Data = row.IsNull(1) ? null : Json.Parse(row.Str(1)) as Dictionary<string, object>, FetchedAt = row.Long(2) };
            });
            return d;
        });

        private void WriteCache(string key, Dictionary<string, object> data) => _e.Database.Write(db => db.Execute(
            "INSERT INTO tmdb_cache(cache_key,data,fetched_at) VALUES(@k,@d,@t) ON CONFLICT(cache_key) DO UPDATE SET data=excluded.data, fetched_at=excluded.fetched_at",
            new SqlArgs { ["@k"] = key, ["@d"] = data == null ? null : Json.Serialize(data), ["@t"] = Time.ToUnixSeconds(_e.Clock.UtcNow) }), transaction: false);

        /// <summary>Waits for a running sync (tests and shutdown).</summary>
        internal void WaitForRefresh(TimeSpan timeout)
        {
            Task t;
            lock (_gate) t = _job;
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
