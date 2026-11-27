using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using MediaBrowser.Controller.Net;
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

    /// <summary>Static dashboard assets. They contain no statistics; every data call is authenticated.</summary>
    [Route("/MediaStats/Ui/{File}", "GET", IsHidden = true)]
    public sealed class UiRequest
    {
        public string File { get; set; }
    }

    public sealed class MediaStatsService : IService, IRequiresRequest
    {
        private const int MaxBodyBytes = 256 * 1024;
        private readonly IHttpResultFactory _results;
        private readonly IAuthorizationContext _auth;

        public MediaStatsService(IHttpResultFactory results, IAuthorizationContext auth)
        {
            _results = results;
            _auth = auth;
        }

        public IRequest Request { get; set; }

        public object Get(ApiGetRequest request) => Respond(Handle("GET", request.Endpoint, null));

        public object Post(ApiPostRequest request)
        {
            string body = null;
            if (request.RequestStream != null)
            {
                using (var reader = new StreamReader(request.RequestStream, Encoding.UTF8))
                {
                    var buffer = new char[MaxBodyBytes + 1];
                    var read = reader.ReadBlock(buffer, 0, buffer.Length);
                    if (read > MaxBodyBytes) return Respond(ApiResponse.Error(413, "Request body too large."));
                    body = new string(buffer, 0, read);
                }
            }

            return Respond(Handle("POST", request.Endpoint, body));
        }

        public object Get(UiRequest request) => Respond(ApiRouter.Asset(request.File));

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
