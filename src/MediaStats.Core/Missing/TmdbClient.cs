using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using MediaStats.Core.Util;

namespace MediaStats.Core.Missing
{
    public sealed class TmdbCollection
    {
        public string Id { get; set; }

        public string Name { get; set; }

        public List<TmdbPart> Parts { get; set; } = new List<TmdbPart>();
    }

    public sealed class TmdbPart
    {
        public string Id { get; set; }

        public string Title { get; set; }

        /// <summary>yyyy-MM-dd, or null when TMDb has no date.</summary>
        public string ReleaseDate { get; set; }

        public string PosterPath { get; set; }
    }

    public sealed class TmdbException : Exception
    {
        public TmdbException(string message, bool fatal) : base(message)
        {
            Fatal = fatal;
        }

        /// <summary>True when retrying other collections is pointless (bad key, network down).</summary>
        public bool Fatal { get; }
    }

    /// <summary>Source of TMDb collection listings; replaced by a fake in tests.</summary>
    public interface ITmdbClient
    {
        /// <summary>Returns the collection, or null when TMDb does not know the id.</summary>
        TmdbCollection GetCollection(string collectionId, string apiKey, CancellationToken cancellationToken);
    }

    /// <summary>
    /// Minimal TMDb v3 client. Only called when an administrator has entered their own API key.
    /// Accepts either a v3 API key or a v4 read access token.
    /// </summary>
    public sealed class TmdbClient : ITmdbClient
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };

        public TmdbCollection GetCollection(string collectionId, string apiKey, CancellationToken cancellationToken)
        {
            if (!long.TryParse(collectionId, NumberStyles.None, CultureInfo.InvariantCulture, out _)) return null;
            var isToken = apiKey.StartsWith("eyJ", StringComparison.Ordinal);
            var url = "https://api.themoviedb.org/3/collection/" + collectionId + (isToken ? string.Empty : "?api_key=" + Uri.EscapeDataString(apiKey));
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
                    if ((int)res.StatusCode == 429) throw new TmdbException("TMDb rate limit reached; try again later.", fatal: true);
                    if (!res.IsSuccessStatusCode) throw new TmdbException("TMDb returned HTTP " + (int)res.StatusCode + ".", fatal: false);
                    var body = res.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    return Parse(collectionId, body);
                }
            }
        }

        internal static TmdbCollection Parse(string collectionId, string json)
        {
            var root = Json.Parse(json) as Dictionary<string, object>;
            if (root == null) throw new TmdbException("Unexpected response from TMDb.", fatal: false);
            var c = new TmdbCollection { Id = collectionId, Name = Str(root, "name") };
            if (root.TryGetValue("parts", out var p) && p is List<object> parts)
            {
                foreach (var o in parts)
                {
                    if (!(o is Dictionary<string, object> d)) continue;
                    var id = d.TryGetValue("id", out var idv) && idv is double dv ? ((long)dv).ToString(CultureInfo.InvariantCulture) : null;
                    if (id == null) continue;
                    var date = Str(d, "release_date");
                    c.Parts.Add(new TmdbPart { Id = id, Title = Str(d, "title"), ReleaseDate = string.IsNullOrEmpty(date) ? null : date, PosterPath = Str(d, "poster_path") });
                }
            }

            return c;
        }

        private static string Str(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) ? v as string : null;
    }
}
