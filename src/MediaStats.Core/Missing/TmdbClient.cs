using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using MediaStats.Core.Util;

namespace MediaStats.Core.Missing
{
    public sealed class TmdbException : Exception
    {
        public TmdbException(string message, bool fatal) : base(message)
        {
            Fatal = fatal;
        }

        /// <summary>True when carrying on with other requests is pointless (bad key, network down).</summary>
        public bool Fatal { get; }
    }

    /// <summary>Raw TMDb v3 access; replaced by a fake in tests and the dev server.</summary>
    public interface ITmdbClient
    {
        /// <summary>GETs a v3 path such as "movie/603" and returns the JSON body, or null on 404.</summary>
        string Get(string path, string apiKey, CancellationToken cancellationToken);
    }

    /// <summary>
    /// Minimal TMDb v3 client. Only called when an administrator has entered their own API key.
    /// Accepts either a v3 API key or a v4 read access token.
    /// </summary>
    public sealed class TmdbClient : ITmdbClient
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };

        public string Get(string path, string apiKey, CancellationToken cancellationToken)
        {
            for (var attempt = 0; ; attempt++)
            {
                var isToken = apiKey.StartsWith("eyJ", StringComparison.Ordinal);
                var url = "https://api.themoviedb.org/3/" + path + (isToken ? string.Empty : (path.Contains("?") ? "&" : "?") + "api_key=" + Uri.EscapeDataString(apiKey));
                using (var req = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                    if (isToken) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                    HttpResponseMessage res;
                    try
                    {
                        res = Http.SendAsync(req, cancellationToken).GetAwaiter().GetResult();
                    }
                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                    {
                        throw new TmdbException("TMDb did not respond in time.", fatal: true);
                    }
                    catch (HttpRequestException ex)
                    {
                        throw new TmdbException("Could not reach TMDb: " + ex.Message, fatal: true);
                    }

                    using (res)
                    {
                        if (res.StatusCode == HttpStatusCode.NotFound) return null;
                        if (res.StatusCode == HttpStatusCode.Unauthorized) throw new TmdbException("TMDb rejected the API key. Check it in Settings.", fatal: true);
                        if ((int)res.StatusCode == 429)
                        {
                            if (attempt < 3)
                            {
                                Thread.Sleep(TimeSpan.FromSeconds(2 * (attempt + 1)));
                                continue;
                            }

                            throw new TmdbException("TMDb rate limit reached; try again later.", fatal: true);
                        }

                        if (!res.IsSuccessStatusCode) throw new TmdbException("TMDb returned HTTP " + (int)res.StatusCode + " for " + path.Split('?')[0] + ".", fatal: false);
                        return res.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    }
                }
            }
        }
    }

    /// <summary>
    /// Turns TMDb responses into the small JSON documents MediaStats caches. Keys are request paths:
    /// find/{id}?external_source=..., movie/{id}, collection/{id}, tv/{id}, tv/{id}/season/{n}.
    /// </summary>
    internal static class TmdbData
    {
        public static string Path(string kind, string id) => kind + "/" + id;

        public static string FindImdb(string imdbId) => "find/" + Uri.EscapeDataString(imdbId) + "?external_source=imdb_id";

        public static string FindTvdb(string tvdbId) => "find/" + Uri.EscapeDataString(tvdbId) + "?external_source=tvdb_id";

        public static string Season(string tvId, int season) => "tv/" + tvId + "/season/" + season.ToString(CultureInfo.InvariantCulture);

        /// <summary>How long a cached response is trusted, by request kind.</summary>
        public static TimeSpan MaxAge(string key)
        {
            if (key.StartsWith("find/", StringComparison.Ordinal)) return TimeSpan.FromDays(90);
            if (key.StartsWith("movie/", StringComparison.Ordinal)) return TimeSpan.FromDays(30);
            return TimeSpan.FromDays(7); // collections, shows and seasons gain new entries
        }

        /// <summary>Only numeric TMDb ids and well-formed external ids are ever put in a request path.</summary>
        public static bool IsTmdbId(string s) => !string.IsNullOrEmpty(s) && s.Length <= 12 && s.All(char.IsDigit);

        public static bool IsImdbId(string s) => !string.IsNullOrEmpty(s) && s.Length <= 16 && s.StartsWith("tt", StringComparison.Ordinal) && s.Substring(2).All(char.IsDigit);

        /// <summary>Extracts what MediaStats needs from a raw TMDb response for <paramref name="key"/>.</summary>
        public static Dictionary<string, object> Extract(string key, string json)
        {
            if (json == null) return null;
            var root = Json.Parse(json) as Dictionary<string, object>;
            if (root == null) throw new TmdbException("Unexpected response from TMDb.", fatal: false);
            if (key.StartsWith("find/", StringComparison.Ordinal))
            {
                return new Dictionary<string, object> { ["movie"] = FirstId(root, "movie_results"), ["tv"] = FirstId(root, "tv_results") };
            }

            if (key.StartsWith("movie/", StringComparison.Ordinal))
            {
                var c = root.TryGetValue("belongs_to_collection", out var bc) ? bc as Dictionary<string, object> : null;
                return new Dictionary<string, object> { ["collectionId"] = c != null ? Id(c) : null, ["collectionName"] = c != null ? Str(c, "name") : null };
            }

            if (key.StartsWith("collection/", StringComparison.Ordinal))
            {
                return new Dictionary<string, object>
                {
                    ["name"] = Str(root, "name"),
                    ["parts"] = List(root, "parts").Select(p => new Dictionary<string, object> { ["id"] = Id(p), ["title"] = Str(p, "title"), ["releaseDate"] = Date(p, "release_date"), ["posterPath"] = Str(p, "poster_path") }).Where(p => p["id"] != null).ToList(),
                };
            }

            if (key.Contains("/season/"))
            {
                return new Dictionary<string, object>
                {
                    ["episodes"] = List(root, "episodes").Select(e => new Dictionary<string, object> { ["episode"] = Int(e, "episode_number"), ["name"] = Str(e, "name"), ["airDate"] = Date(e, "air_date") }).Where(e => e["episode"] != null).ToList(),
                };
            }

            if (key.StartsWith("tv/", StringComparison.Ordinal))
            {
                return new Dictionary<string, object>
                {
                    ["name"] = Str(root, "name"),
                    ["seasons"] = List(root, "seasons").Select(s => new Dictionary<string, object> { ["season"] = Int(s, "season_number"), ["episodes"] = Int(s, "episode_count") ?? 0, ["airDate"] = Date(s, "air_date") }).Where(s => s["season"] != null).ToList(),
                };
            }

            return null;
        }

        private static IEnumerable<Dictionary<string, object>> List(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v is List<object> l ? l.OfType<Dictionary<string, object>>() : Enumerable.Empty<Dictionary<string, object>>();

        private static string FirstId(Dictionary<string, object> d, string k) => List(d, k).Select(Id).FirstOrDefault(x => x != null);

        private static string Id(Dictionary<string, object> d) => d.TryGetValue("id", out var v) && v is double n ? ((long)n).ToString(CultureInfo.InvariantCulture) : null;

        private static int? Int(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v is double n ? (int)n : (int?)null;

        private static string Str(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) ? v as string : null;

        private static string Date(Dictionary<string, object> d, string k)
        {
            var s = Str(d, k);
            return string.IsNullOrEmpty(s) || s.Length < 10 ? null : s.Substring(0, 10);
        }
    }
}
