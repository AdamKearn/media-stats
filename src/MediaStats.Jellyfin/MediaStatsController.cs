using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Mime;
using System.Text;
using System.Threading.Tasks;
using MediaBrowser.Common.Api;
using MediaStats.Core.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace MediaStats.Jellyfin
{
    /// <summary>
    /// HTTP surface. Data endpoints require an administrator (Jellyfin's RequiresElevation policy);
    /// the static dashboard assets contain no data and are served anonymously so the page can load
    /// before it authenticates its API calls.
    /// </summary>
    [ApiController]
    [Route("MediaStats")]
    public sealed class MediaStatsController : ControllerBase
    {
        private const long MaxBodyBytes = 256 * 1024;
        private readonly EngineHost _host;

        public MediaStatsController(EngineHost host)
        {
            _host = host;
        }

        [HttpGet("Api")]
        [HttpGet("Api/{**endpoint}")]
        [Authorize(Policy = Policies.RequiresElevation)]
        [Produces(MediaTypeNames.Application.Json)]
        public IActionResult ApiGet([FromRoute] string endpoint) => Respond(_host.Engine.Api.Handle("GET", endpoint ?? Request.Query["endpoint"].ToString(), QueryDictionary(), null, callerIsAdministrator: true));

        [HttpPost("Api")]
        [HttpPost("Api/{**endpoint}")]
        [Authorize(Policy = Policies.RequiresElevation)]
        [Produces(MediaTypeNames.Application.Json)]
        public async Task<IActionResult> ApiPost([FromRoute] string endpoint)
        {
            if (Request.ContentLength > MaxBodyBytes) return StatusCode(413);
            string body;
            using (var reader = new StreamReader(Request.Body, Encoding.UTF8))
            {
                var buffer = new char[MaxBodyBytes + 1];
                var read = await reader.ReadBlockAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
                if (read > MaxBodyBytes) return StatusCode(413);
                body = new string(buffer, 0, read);
            }

            return Respond(_host.Engine.Api.Handle("POST", endpoint ?? Request.Query["endpoint"].ToString(), QueryDictionary(), body, callerIsAdministrator: true));
        }

        [HttpGet("Ui/{**path}")]
        [AllowAnonymous]
        public IActionResult Ui([FromRoute] string path) => Respond(ApiRouter.Asset(path));

        private Dictionary<string, string> QueryDictionary() =>
            Request.Query.ToDictionary(kv => kv.Key, kv => kv.Value.ToString(), StringComparer.OrdinalIgnoreCase);

        private IActionResult Respond(ApiResponse r)
        {
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            Response.Headers["Cache-Control"] = r.Cacheable ? "public, max-age=300" : "no-store";
            if (r.FilePath != null)
            {
                var stream = new FileStream(r.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920, FileOptions.DeleteOnClose | FileOptions.SequentialScan);
                return File(stream, r.ContentType, r.DownloadName);
            }

            if (r.Bytes != null) return File(r.Bytes, r.ContentType);
            return new ContentResult { StatusCode = r.Status, ContentType = r.ContentType, Content = r.Body };
        }
    }
}
