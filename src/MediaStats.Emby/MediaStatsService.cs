using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Services;
using MediaStats.Core.Api;

namespace MediaStats.Emby
{
    [Route("/MediaStats/Api", "GET", IsHidden = true)]
    [Authenticated(Roles = "Admin")]
    public sealed class ApiGetRequest
    {
        public string Endpoint { get; set; }
    }

    [Route("/MediaStats/Api", "POST", IsHidden = true)]
    [Authenticated(Roles = "Admin")]
    public sealed class ApiPostRequest : IRequiresRequestStream
    {
        public string Endpoint { get; set; }

        public Stream RequestStream { get; set; }
    }

    public sealed class MediaStatsService : IService, IRequiresRequest
    {
        private const int MaxBodyBytes = 256 * 1024;
        private readonly IHttpResultFactory _results;
        private readonly IAuthorizationContext _auth;
        private readonly ILogger _log;

        public MediaStatsService(IHttpResultFactory results, IAuthorizationContext auth, ILogManager logManager)
        {
            _results = results;
            _auth = auth;
            _log = logManager.GetLogger("MediaStats");
        }

        public IRequest Request { get; set; }

        public object Get(ApiGetRequest request) => Safe(() => Respond(Handle("GET", request.Endpoint, null)));

        public async Task<object> Post(ApiPostRequest request)
        {
            try
            {
                string body = null;
                if (request.RequestStream != null)
                {
                    // Must be asynchronous: Emby's HTTP stack disallows synchronous request-body reads,
                    // and a synchronous read throws before MediaStats can produce a proper response.
                    using (var reader = new StreamReader(request.RequestStream, Encoding.UTF8))
                    {
                        var buffer = new char[MaxBodyBytes + 1];
                        var total = 0;
                        int read;
                        while (total < buffer.Length && (read = await reader.ReadAsync(buffer, total, buffer.Length - total).ConfigureAwait(false)) > 0) total += read;
                        if (total > MaxBodyBytes) return Respond(ApiResponse.Error(413, "Request body too large."));
                        body = new string(buffer, 0, total);
                    }
                }

                return Respond(Handle("POST", request.Endpoint, body));
            }
            catch (Exception ex)
            {
                return Failure(ex);
            }
        }

        private object Safe(Func<object> work)
        {
            try
            {
                return work();
            }
            catch (Exception ex)
            {
                return Failure(ex);
            }
        }

        /// <summary>Logs the failure and returns a readable JSON error instead of a bare server 500.</summary>
        private object Failure(Exception ex)
        {
            _log.ErrorException("MediaStats: request failed", ex);
            return Respond(ApiResponse.Error(500, "MediaStats request failed: " + ex.Message));
        }

        private ApiResponse Handle(string method, string endpoint, string body)
        {
            var engine = EntryPoint.Engine;
            if (engine == null) return ApiResponse.Error(503, "MediaStats is starting.");

            // Defence in depth: [Authenticated(Roles = "Admin")] already guards these routes.
            var user = _auth.GetAuthorizationInfo(Request)?.User;
            var isAdmin = user?.Policy?.IsAdministrator ?? false;
            var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var key in Request.QueryString.Keys)
            {
                if (key != null) query[key] = Request.QueryString.Get(key);
            }

            return engine.Api.Handle(method, endpoint, query, body, isAdmin);
        }

        private object Respond(ApiResponse r)
        {
            var headers = new Dictionary<string, string>
            {
                ["X-Content-Type-Options"] = "nosniff",
                ["Cache-Control"] = r.Cacheable ? "public, max-age=300" : "no-store",
            };
            Request.Response.StatusCode = r.Status;
            if (r.FilePath != null)
            {
                headers["Content-Disposition"] = "attachment; filename=\"" + r.DownloadName + "\"";
                var stream = new FileStream(r.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920, FileOptions.DeleteOnClose | FileOptions.SequentialScan);
                return _results.GetResult(Request, stream, r.ContentType, headers);
            }

            var bytes = r.Bytes ?? Encoding.UTF8.GetBytes(r.Body ?? string.Empty);
            return _results.GetResult(Request, new ReadOnlyMemory<byte>(bytes), r.ContentType, headers);
        }
    }
}
