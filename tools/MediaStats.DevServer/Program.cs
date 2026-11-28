#nullable enable
// MediaStats development server.
// Runs the real MediaStats engine over a temporary database, simulates ~90 days of playback by
// feeding synthetic start/progress/stop events through the real PlaybackTracker, then serves the
// real API router over HTTP inside an emulation of the Emby/Jellyfin web client: a host page with a
// stub ApiClient, the real Jellyfin plugin page and the standard configurationpage endpoint, so the
// dashboard loads exactly as it does inside a server. For UI development only — never shipped.
//
//   dotnet run --project tools/MediaStats.DevServer [-- --port 8099 --days 90 --theme light]
using System.Net;
using System.Text;
using MediaStats.Core;
using MediaStats.Core.Api;
using MediaStats.Core.Model;
using MediaStats.Core.Platform;
using MediaStats.Core.Util;
using MediaStats.Jellyfin.Data;

var port = ArgInt("--port", 8099);
var days = ArgInt("--days", 90);
var repo = FindRepoRoot();
var webDir = Path.Combine(repo, "src", "MediaStats.Core", "Web"); // read from disk: edits need only a refresh
var hostPage = Path.Combine(repo, "src", "MediaStats.Jellyfin", "Pages", "host.html");
var pages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
{
    ["MediaStats"] = hostPage,
    ["mediastatsjs"] = Path.Combine(webDir, "app.js"),
    ["mediastatschartsjs"] = Path.Combine(webDir, "charts.js"),
    ["mediastatscss"] = Path.Combine(webDir, "app.css"),
};
var dir = Path.Combine(Path.GetTempPath(), "mediastats-dev", DateTime.UtcNow.ToString("yyyyMMddHHmmss") + "-" + port); // one database per instance
var clock = new SimClock(DateTime.UtcNow.AddDays(-days));
var adapter = new DemoAdapter(clock);
var settings = new MediaStatsSettings { ProgressPersistIntervalSeconds = 600 };
var engine = new MediaStatsEngine(adapter, new MicrosoftSqliteProvider(), () => settings, s => settings.CopyFrom(s), dir, new ConsoleLog(), clock, inlineQueue: true);
engine.Start();
engine.Missing.Tmdb = new DemoTmdb(adapter); // simulated collections, no network
settings.TmdbApiKey = "demo-key";

Console.WriteLine($"Simulating {days} days of playback into {dir} ...");
var sw = System.Diagnostics.Stopwatch.StartNew();
if (days > 0) new Simulator(engine, adapter, clock, new Random(7)).Run(days); // --days 0 = brand-new empty server
clock.Live = true;
settings.ProgressPersistIntervalSeconds = 60;
Console.WriteLine($"Simulation finished in {sw.Elapsed.TotalSeconds:0.0}s");

var listener = new HttpListener();
listener.Prefixes.Add($"http://localhost:{port}/");
listener.Start();
Console.WriteLine($"Dashboard: http://localhost:{port}/web/index.html (add ?theme=light for a light server theme)");
while (true)
{
    var ctx = await listener.GetContextAsync();
    _ = Task.Run(() => Serve(ctx));
}

void Serve(HttpListenerContext ctx)
{
    try
    {
        var path = ctx.Request.Url!.AbsolutePath;
        ApiResponse r;
        if (path.Equals("/web/index.html", StringComparison.OrdinalIgnoreCase) || path == "/") r = Shell(ctx.Request.QueryString["theme"] == "light", ctx.Request.QueryString["bg"], ctx.Request.QueryString["path"], ctx.Request.QueryString["accent"], int.TryParse(ctx.Request.QueryString["scroll"], out var sc) ? sc : 0, ctx.Request.QueryString["click"], ctx.Request.QueryString["hostile"] == "1");
        else if (path.Equals("/web/configurationpage", StringComparison.OrdinalIgnoreCase)) r = ConfigurationPage(ctx.Request.QueryString["name"]);
        else if (path.Equals("/MediaStats/Api", StringComparison.OrdinalIgnoreCase))
        {
            var q = ctx.Request.QueryString.AllKeys.Where(k => k != null).ToDictionary(k => k!, k => ctx.Request.QueryString[k]!, StringComparer.OrdinalIgnoreCase);
            string? body = null;
            if (ctx.Request.HttpMethod == "POST") using (var rd = new StreamReader(ctx.Request.InputStream)) body = rd.ReadToEnd();
            q.TryGetValue("endpoint", out var ep);
            r = engine.Api.Handle(ctx.Request.HttpMethod, ep, q, body, callerIsAdministrator: true);
        }
        else if (path.StartsWith("/Items/", StringComparison.OrdinalIgnoreCase)) r = Poster(path);
        else r = ApiResponse.Error(404, "Not found");

        ctx.Response.StatusCode = r.Status;
        ctx.Response.ContentType = r.ContentType;
        if (r.FilePath != null)
        {
            ctx.Response.AddHeader("Content-Disposition", $"attachment; filename=\"{r.DownloadName}\"");
            using var fs = File.OpenRead(r.FilePath);
            fs.CopyTo(ctx.Response.OutputStream);
        }
        else
        {
            var bytes = r.Bytes ?? Encoding.UTF8.GetBytes(r.Body ?? string.Empty);
            ctx.Response.OutputStream.Write(bytes);
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine(ex);
    }
    finally
    {
        ctx.Response.Close();
    }
}

// Simple generated SVG "poster" so layouts can be judged with artwork present.
ApiResponse Poster(string path)
{
    var id = path.Split('/')[2];
    var item = adapter.Items.FirstOrDefault(i => i.Id == id);
    if (item == null || id.EndsWith('7')) return ApiResponse.Error(404, "no image"); // some items intentionally lack art
    var h = Math.Abs(id.GetHashCode()) % 360;
    var title = WebUtility.HtmlEncode(item.SeriesName ?? item.Album ?? item.Name ?? "");
    var svg = $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 200 300'><defs><linearGradient id='g' x1='0' y1='0' x2='1' y2='1'><stop offset='0' stop-color='hsl({h},45%,38%)'/><stop offset='1' stop-color='hsl({(h + 40) % 360},55%,16%)'/></linearGradient></defs><rect width='200' height='300' fill='url(#g)'/><text x='16' y='258' font-family='Segoe UI,Arial' font-size='19' font-weight='700' fill='white' opacity='.92'>{title}</text></svg>";
    return new ApiResponse { Bytes = Encoding.UTF8.GetBytes(svg), ContentType = "image/svg+xml", Cacheable = true };
}

// Emulates a server web client page: themed background, a stub ApiClient and the plugin page markup.
ApiResponse Shell(bool light, string? customBg, string? startPath, string? accent, int scroll = 0, string? click = null, bool hostile = false)
{
    // ?hostile=1 adds aggressive host rules (like Emby's) to check the dashboard's CSS cannot be overridden.
    var hostileCss = hostile ? "<style>h1,h2,h3,p,td,span,div,label,li,dt,dd,section{text-align:center} body .card h2, [data-role=page] .row, .content-primary td, .content-primary .card, .content-primary div div{text-align:center}</style>" : "";
    // ?click=<css selector> clicks an element after the dashboard has loaded (for screenshots of drawers).
    var clickScript = string.IsNullOrEmpty(click) ? "" : "<script>setTimeout(function () { var el = document.querySelector(" + System.Text.Json.JsonSerializer.Serialize(click) + "); if (el) el.click(); }, 4000);</script>";
    var scrollScript = scroll > 0 ? $"<script>setTimeout(function () {{ window.scrollTo(0, {scroll}); }}, 4000);</script>" : "";
    // Like a server theme, colour primary ("submit") buttons with the accent; MediaStats reads it from there.
    var accentCss = accent != null && System.Text.RegularExpressions.Regex.IsMatch(accent, "^#[0-9a-fA-F]{6}$") ? $"<style>.button-submit{{background:{accent}}}</style>" : "";
    var bg = !string.IsNullOrEmpty(customBg) && System.Text.RegularExpressions.Regex.IsMatch(customBg, "^#[0-9a-fA-F]{6}$") ? customBg : light ? "#f2f2f2" : "#181818";
    var pathScript = startPath != null && System.Text.RegularExpressions.Regex.IsMatch(startPath, "^[a-z/0-9]+$") ? $"<script>sessionStorage.setItem('mediastats.path', '{startPath}');</script>" : "";
    var fg = light ? "#202020" : "#e8e8e8";
    var html = $@"<!doctype html><html><head><meta charset=""utf-8""><meta name=""viewport"" content=""width=device-width, initial-scale=1""><title>Media server (emulated)</title>
<style>body{{margin:0;background:{bg};color:{fg};font-family:'Segoe UI',Roboto,sans-serif}}.srv-head{{height:56px;display:flex;align-items:center;padding:0 24px;font-size:20px;border-bottom:1px solid rgba(128,128,128,.25)}}.content-primary{{padding:16px 24px}}</style>
<script>window.ApiClient = {{ accessToken: function () {{ return 'dev-token'; }}, getUrl: function (p, q) {{ var s = Object.keys(q || {{}}).map(function (k) {{ return encodeURIComponent(k) + '=' + encodeURIComponent(q[k]); }}).join('&'); return '/' + p + (s ? '?' + s : ''); }} }};</script>
{pathScript}{accentCss}{scrollScript}{clickScript}{hostileCss}</head><body><div class=""srv-head skinHeader"" style=""position:sticky;top:0;background:{bg};z-index:50"">&#8592;&nbsp; Plugins</div>{File.ReadAllText(hostPage)}</body></html>";
    return new ApiResponse { Body = html, ContentType = "text/html; charset=utf-8" };
}

ApiResponse ConfigurationPage(string? name)
{
    if (name == null || !pages.TryGetValue(name, out var file)) return ApiResponse.Error(404, "Not found");
    var type = Path.GetExtension(file) switch { ".css" => "text/css", ".js" => "text/javascript", _ => "text/html" };
    return new ApiResponse { Bytes = File.ReadAllBytes(file), ContentType = type + "; charset=utf-8" };
}

static string FindRepoRoot()
{
    for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d != null; d = d.Parent)
    {
        if (File.Exists(Path.Combine(d.FullName, "MediaStats.slnx"))) return d.FullName;
    }

    throw new InvalidOperationException("Run from inside the MediaStats repository.");
}

int ArgInt(string name, int dflt)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length && int.TryParse(args[i + 1], out var v) ? v : dflt;
}

sealed class SimClock : IClock
{
    private DateTime _t;

    public SimClock(DateTime start) { _t = start; }

    public bool Live { get; set; }

    public DateTime UtcNow => Live ? DateTime.UtcNow : _t;

    public void Set(DateTime t) => _t = t;
}

sealed class ConsoleLog : IStatsLogger
{
    public void Debug(string message) { }

    public void Info(string message) => Console.WriteLine("[info] " + message);

    public void Warn(string message) => Console.WriteLine("[warn] " + message);

    public void Error(string message, Exception? ex = null) => Console.WriteLine("[error] " + message + " " + ex);
}

sealed class DemoAdapter : IMediaServerAdapter
{
    private readonly SimClock _clock;

    public DemoAdapter(SimClock clock)
    {
        _clock = clock;
        Users = new List<ServerUser>
        {
            new() { Id = "a1000000000000000000000000000001", Name = "Alex", IsAdministrator = true },
            new() { Id = "a1000000000000000000000000000002", Name = "Sam" },
            new() { Id = "a1000000000000000000000000000003", Name = "Jordan" },
            new() { Id = "a1000000000000000000000000000004", Name = "Riley" },
            new() { Id = "a1000000000000000000000000000005", Name = "Casey" },
            new() { Id = "a1000000000000000000000000000006", Name = "Morgan", IsDisabled = true },
        };
    }

    public List<ServerUser> Users { get; }

    public List<MediaItemInfo> Items { get; } = new();

    public List<LiveSession> Live { get; } = new();

    public string PlatformName => "Jellyfin";

    public string ServerVersion => "12.4.0 (simulated)";

    public string ServerName => "Dev server (simulated data)";

    public IReadOnlyList<ServerUser> GetUsers() => Users;

    public IReadOnlyList<LibraryInfo> GetLibraries() => new[]
    {
        new LibraryInfo { Id = "11110000000000000000000000000001", Name = "Movies", CollectionType = "movies" },
        new LibraryInfo { Id = "11110000000000000000000000000002", Name = "TV Shows", CollectionType = "tvshows" },
        new LibraryInfo { Id = "11110000000000000000000000000003", Name = "Music", CollectionType = "music" },
    };

    public IReadOnlyList<LiveSession> GetLiveSessions() => Live;

    public List<MissingEpisodeInfo> MissingEpisodes { get; } = new();

    public List<CollectionMovieInfo> CollectionMovies { get; } = new();

    public IReadOnlyList<MissingEpisodeInfo> GetMissingEpisodes(CancellationToken ct) => MissingEpisodes;

    public IReadOnlyList<CollectionMovieInfo> GetCollectionMovies(CancellationToken ct) => CollectionMovies;

    public List<SeriesInfo> Series { get; } = new();

    public IReadOnlyList<SeriesInfo> GetSeries(CancellationToken ct) => Series;

    public IEnumerable<MediaItemInfo> EnumerateLibrary(CancellationToken ct) => Items.Where(i => i.DateAdded <= _clock.UtcNow).Select(i => Copy(i)).ToList();

    public static MediaItemInfo Copy(MediaItemInfo i) => (MediaItemInfo)typeof(MediaItemInfo).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(i, null)!;
}

sealed class Simulator
{
    private const long Tps = TimeSpan.TicksPerSecond;
    private readonly MediaStatsEngine _e;
    private readonly DemoAdapter _a;
    private readonly SimClock _clock;
    private readonly Random _r;
    private int _ids;

    private static readonly string[] Genres = { "Drama", "Comedy", "Action", "Thriller", "Science Fiction", "Animation", "Documentary", "Horror", "Romance", "Crime", "Fantasy", "Adventure" };
    private static readonly string[] Words = { "Silent", "Northern", "Last", "Hidden", "Golden", "Broken", "Midnight", "Electric", "Distant", "Paper", "Iron", "Glass", "Wild", "Lost", "Crimson", "Quiet" };
    private static readonly string[] Nouns = { "Harbor", "Signal", "Garden", "Empire", "Voyage", "Letters", "Horizon", "Machine", "Orchard", "River", "Kingdom", "Echo", "Summer", "Atlas", "Frontier", "Lighthouse" };
    private static readonly string[] Actors = { "Ana Torres", "Ben Okafor", "Chloe Martin", "Dev Patel", "Elena Rossi", "Felix Wagner", "Grace Lee", "Hugo Silva", "Iris Novak", "Jonas Berg" };
    private static readonly string[] Directors = { "M. Harlow", "K. Ishikawa", "R. Delgado", "S. Brennan", "L. Okoye" };
    private static readonly (string client, string device, string method)[] Clients =
    {
        ("Jellyfin Web", "Chrome", "DirectPlay"), ("Jellyfin Web", "Firefox", "Transcode"), ("Jellyfin Android TV", "Living Room TV", "DirectPlay"),
        ("Swiftfin", "iPhone", "DirectStream"), ("Jellyfin Media Player", "Desktop PC", "DirectPlay"), ("Findroid", "Pixel 8", "Transcode"), ("Infuse", "Apple TV", "DirectPlay"),
    };

    public Simulator(MediaStatsEngine e, DemoAdapter a, SimClock clock, Random r)
    {
        _e = e;
        _a = a;
        _clock = clock;
        _r = r;
    }

    private string Id(char prefix) => prefix + (++_ids).ToString("x31");

    private string Title() => (_r.Next(3) == 0 ? "The " : string.Empty) + Words[_r.Next(Words.Length)] + " " + Nouns[_r.Next(Nouns.Length)];

    private DateTime Added(DateTime simStart, int daysBack) => simStart.AddDays(-_r.Next(0, daysBack)).AddMinutes(_r.Next(1440));

    public void Run(int days)
    {
        var start = _clock.UtcNow;
        BuildCatalogue(start, days);
        BuildMissing(DateTime.UtcNow);
        var userWeights = new[] { 1.4, 1.0, 0.8, 0.5, 0.3, 0.1 };
        var lastDay = -1;
        for (var d = 0; d < days; d++)
        {
            var dayStart = start.Date.AddDays(d);
            _clock.Set(dayStart.AddHours(3));
            _e.Library.FullScan(CancellationToken.None); // daily snapshot, picks up items "added" so far
            var sessions = new List<(DateTime at, int user)>();
            for (var u = 0; u < _a.Users.Count; u++)
            {
                var weekend = dayStart.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
                var n = Poisson(userWeights[u] * (weekend ? 2.2 : 1.3) * (1 + d / (double)days * 0.4));
                for (var k = 0; k < n; k++)
                {
                    var hour = Pick(new[] { 7, 8, 12, 13, 17, 18, 19, 19, 20, 20, 20, 21, 21, 21, 22, 22, 23, weekend ? 14 : 20, weekend ? 15 : 21 });
                    sessions.Add((dayStart.AddHours(hour - 1).AddMinutes(_r.Next(60)), u));
                }
            }

            foreach (var s in sessions.OrderBy(x => x.at))
            {
                if (s.at < _clock.UtcNow) continue;
                _clock.Set(s.at);
                Watch(_a.Users[s.user], d);
            }

            lastDay = d;
        }

        _clock.Set(DateTime.UtcNow.AddMinutes(-1));
        _e.Library.FullScan(CancellationToken.None);
        _e.RunMaintenance(false);

        // A couple of "now playing" sessions for the live view (live state + tracked).
        var ep = _a.Items.First(i => i.Type == "Episode");
        var mv = _a.Items.First(i => i.Type == "Movie" && i.Height >= 2000);
        _a.Live.Add(new LiveSession { SessionId = "live1", UserId = _a.Users[0].Id, UserName = _a.Users[0].Name, Client = "Jellyfin Android TV", DeviceName = "Living Room TV", ItemId = mv.Id, ItemName = mv.Name, ItemType = "Movie", RuntimeTicks = mv.RuntimeTicks, PositionTicks = mv.RuntimeTicks / 3, PlayMethod = "DirectPlay", SourceVideoCodec = "hevc", SourceHeight = mv.Height, SourceVideoRange = "HDR10" });
        _a.Live.Add(new LiveSession { SessionId = "live2", UserId = _a.Users[2].Id, UserName = _a.Users[2].Name, Client = "Jellyfin Web", DeviceName = "Firefox", ItemId = ep.Id, ItemName = ep.Name, ItemType = "Episode", SeriesName = ep.SeriesName, SeriesId = ep.SeriesId, SeasonNumber = ep.SeasonNumber, EpisodeNumber = ep.EpisodeNumber, RuntimeTicks = ep.RuntimeTicks, PositionTicks = ep.RuntimeTicks * 3 / 4, IsPaused = true, PlayMethod = "Transcode", Transcode = new TranscodeDetails { IsVideoDirect = false, IsAudioDirect = true, VideoCodec = "h264", Height = 1080, HardwareAcceleration = "nvenc" }, SourceVideoCodec = "hevc", SourceHeight = 2160 });
    }

    private int Poisson(double lambda)
    {
        var l = Math.Exp(-lambda);
        var k = 0;
        var p = 1.0;
        do { k++; p *= _r.NextDouble(); } while (p > l);
        return k - 1;
    }

    private T Pick<T>(IList<T> list) => list[_r.Next(list.Count)];

    /// <summary>Simulated missing episodes (virtual items) and TMDb collection ids, for the Missing page.</summary>
    private void BuildMissing(DateTime now)
    {
        var series = _a.Items.Where(i => i.Type == "Series").ToList();
        for (var s = 0; s < series.Count; s++)
        {
            var sr = series[s];
            var eps = _a.Items.Where(i => i.Type == "Episode" && i.SeriesId == sr.Id).ToList();
            var lastSeason = eps.Max(e => e.SeasonNumber ?? 1);
            void Add(int season, int ep, double daysAgo) => _a.MissingEpisodes.Add(new MissingEpisodeInfo
            {
                Id = Id('v'), SeriesId = sr.Id, SeriesName = sr.Name, SeasonNumber = season, EpisodeNumber = ep,
                Name = Pick(Words) + " " + Pick(Nouns), PremiereDate = now.AddDays(-daysAgo),
            });
            if (s % 3 == 0) // a whole newer season is missing
            {
                for (var e = 1; e <= 8; e++) Add(lastSeason + 1, e, 200 - e * 7);
            }

            if (s % 2 == 0) // a few gaps in season 1
            {
                var max = eps.Where(e => e.SeasonNumber == 1).Max(e => e.EpisodeNumber ?? 0);
                for (var e = 1; e <= 2 + s % 3; e++) Add(1, max + e, 3000 - e * 7);
            }

            if (s % 4 == 1) Add(0, 1, 900); // a special
            if (s % 5 == 0) Add(lastSeason + (s % 3 == 0 ? 2 : 1), 1, -20); // not aired yet
        }

        for (var s = 0; s < series.Count; s++)
        {
            var sr = series[s];
            _a.Series.Add(new SeriesInfo
            {
                Id = sr.Id, Name = sr.Name, LibraryId = sr.LibraryId, TmdbId = (7000 + s).ToString(),
                Episodes = _a.Items.Where(e => e.Type == "Episode" && e.SeriesId == sr.Id).Select(e => new OwnedEpisode { Season = e.SeasonNumber ?? 1, Episode = e.EpisodeNumber ?? 1 }).ToList(),
            });
        }

        var movies = _a.Items.Where(i => i.Type == "Movie").ToList();
        for (var i = 0; i < movies.Count; i++)
        {
            var m = movies[i];
            _a.CollectionMovies.Add(new CollectionMovieInfo { Id = m.Id, Name = m.Name, ProductionYear = m.ProductionYear, LibraryId = m.LibraryId, TmdbId = (1000 + i).ToString() });
        }
    }

    private void BuildCatalogue(DateTime start, int days)
    {
        var libs = _a.GetLibraries();
        for (var i = 0; i < 140; i++)
        {
            var res = _r.Next(10);
            var (w, h) = res < 3 ? (3840, 1600 + _r.Next(2) * 560) : res < 8 ? (1920, 800 + _r.Next(2) * 280) : res < 9 ? (1280, 720) : (720, 480);
            _a.Items.Add(new MediaItemInfo
            {
                Id = Id('m'), Type = "Movie", Name = Title(), ProductionYear = 1955 + (int)(Math.Pow(_r.NextDouble(), 0.4) * 70), RuntimeTicks = (80 + _r.Next(80)) * 60 * Tps,
                Genres = new[] { Pick(Genres), Pick(Genres) }.Distinct().ToArray(), Actors = Enumerable.Range(0, 3).Select(_ => Pick(Actors)).Distinct().ToArray(), Directors = new[] { Pick(Directors) },
                LibraryId = libs[0].Id, LibraryName = libs[0].Name, OfficialRating = Pick(new[] { "PG", "PG-13", "R", "12", "15", "18", "U" }),
                Width = w, Height = h, VideoCodec = w >= 3840 ? "hevc" : Pick(new[] { "h264", "h264", "hevc", "av1" }), AudioCodec = Pick(new[] { "eac3", "aac", "truehd", "dts", "ac3" }),
                VideoRange = w >= 3840 ? Pick(new[] { "HDR10", "DOVI", "SDR", "HDR10Plus" }) : "SDR", Container = Pick(new[] { "mkv", "mkv", "mp4" }), AudioLanguage = Pick(new[] { "eng", "eng", "eng", "fre", "jpn", "spa", "ger" }),
                Bitrate = (w >= 3840 ? 25_000_000 : 8_000_000) + _r.Next(10_000_000), SizeBytes = (long)((w >= 3840 ? 30L : 8L) * 1_000_000_000 * (0.5 + _r.NextDouble())),
                DateAdded = i < 110 ? Added(start, 1400) : start.AddDays(_r.Next(days)), PlayedUserCount = _r.Next(3) == 0 ? 1 : 0,
            });
        }

        for (var s = 0; s < 14; s++)
        {
            var sid = Id('s');
            var name = Title();
            var genres = new[] { Pick(Genres), Pick(Genres) }.Distinct().ToArray();
            var cast = Enumerable.Range(0, 4).Select(_ => Pick(Actors)).Distinct().ToArray();
            var added = s < 10 ? Added(start, 1200) : start.AddDays(_r.Next(days));
            _a.Items.Add(new MediaItemInfo { Id = sid, Type = "Series", Name = name, Genres = genres, LibraryId = libs[1].Id, LibraryName = libs[1].Name, DateAdded = added, ProductionYear = 2000 + _r.Next(25) });
            var seasons = 1 + _r.Next(6);
            for (var se = 1; se <= seasons; se++)
            {
                _a.Items.Add(new MediaItemInfo { Id = Id('t'), Type = "Season", Name = "Season " + se, SeriesId = sid, SeriesName = name, SeasonNumber = se, LibraryId = libs[1].Id, LibraryName = libs[1].Name, DateAdded = added });
                var eps = 6 + _r.Next(8);
                for (var e = 1; e <= eps; e++)
                {
                    _a.Items.Add(new MediaItemInfo
                    {
                        Id = Id('e'), Type = "Episode", Name = Pick(Nouns) + " " + Pick(new[] { "Part I", "Returns", "Rising", "Falls", "Begins", "" }).Trim(), SeriesId = sid, SeriesName = name, SeasonNumber = se, EpisodeNumber = e,
                        RuntimeTicks = (22 + _r.Next(2) * 22 + _r.Next(8)) * 60 * Tps, Genres = genres, Actors = cast, LibraryId = libs[1].Id, LibraryName = libs[1].Name, Width = 1920, Height = 1080,
                        VideoCodec = Pick(new[] { "h264", "hevc" }), AudioCodec = Pick(new[] { "eac3", "aac" }), VideoRange = "SDR", Container = "mkv", AudioLanguage = "eng", SizeBytes = 1_500_000_000 + _r.Next(1_000_000_000),
                        DateAdded = added.AddDays(se * 7 + e), PlayedUserCount = _r.Next(2),
                    });
                }
            }
        }

        var artists = new[] { "Aurora Lane", "The Parallels", "Kiko Mendes", "Low Tide", "Orchestra Nova", "Velvet Static" };
        foreach (var artist in artists)
        {
            _a.Items.Add(new MediaItemInfo { Id = Id('r'), Type = "MusicArtist", Name = artist, LibraryId = libs[2].Id, LibraryName = libs[2].Name, DateAdded = Added(start, 900) });
            for (var al = 0; al < 2 + _r.Next(3); al++)
            {
                var aid = Id('b');
                var album = Title();
                var added = Added(start, 900);
                var genre = Pick(new[] { "Rock", "Electronic", "Jazz", "Pop", "Classical", "Indie" });
                _a.Items.Add(new MediaItemInfo { Id = aid, Type = "MusicAlbum", Name = album, AlbumArtist = artist, Genres = new[] { genre }, LibraryId = libs[2].Id, LibraryName = libs[2].Name, DateAdded = added });
                for (var t = 0; t < 8 + _r.Next(6); t++)
                {
                    _a.Items.Add(new MediaItemInfo { Id = Id('a'), Type = "Audio", Name = Pick(Words) + " " + Pick(Nouns), Album = album, AlbumId = aid, AlbumArtist = artist, Artists = new[] { artist }, Genres = new[] { genre }, RuntimeTicks = (150 + _r.Next(150)) * Tps, LibraryId = libs[2].Id, LibraryName = libs[2].Name, Container = Pick(new[] { "flac", "mp3", "m4a" }), AudioCodec = Pick(new[] { "flac", "mp3", "aac" }), SizeBytes = 8_000_000 + _r.Next(30_000_000), DateAdded = added });
                }
            }
        }
    }

    private void Watch(ServerUser user, int day)
    {
        var now = _clock.UtcNow;
        var available = _a.Items.Where(i => i.DateAdded <= now).ToList();
        var roll = _r.NextDouble();
        var userIndex = _a.Users.IndexOf(user);
        var tvBias = userIndex is 1 or 3 ? 0.65 : 0.4;
        var musicBias = userIndex == 2 ? 0.25 : 0.05;
        List<MediaItemInfo> queue;
        if (roll < musicBias)
        {
            var album = Pick(available.Where(i => i.Type == "MusicAlbum").ToList());
            queue = available.Where(i => i.AlbumId == album.Id).Take(3 + _r.Next(6)).ToList();
        }
        else if (roll < musicBias + tvBias)
        {
            var series = available.Where(i => i.Type == "Series").ToList();
            var favourite = series[(userIndex * 3 + day / 20) % series.Count];
            var show = _r.Next(3) == 0 ? Pick(series) : favourite;
            var eps = available.Where(i => i.SeriesId == show.Id && i.Type == "Episode").OrderBy(i => i.SeasonNumber).ThenBy(i => i.EpisodeNumber).ToList();
            if (eps.Count == 0) return;
            var startIdx = _r.Next(eps.Count);
            queue = eps.Skip(startIdx).Take(1 + _r.Next(3)).ToList();
        }
        else
        {
            var movies = available.Where(i => i.Type == "Movie").ToList();
            var recent = movies.Where(m => m.DateAdded > now.AddDays(-30)).ToList();
            queue = new List<MediaItemInfo> { recent.Count > 0 && _r.Next(3) == 0 ? Pick(recent) : movies[(int)(Math.Pow(_r.NextDouble(), 2.2) * movies.Count)] };
        }

        var client = Clients[(userIndex * 2 + (_r.Next(4) == 0 ? _r.Next(Clients.Length) : 0)) % Clients.Length];
        var session = "sess-" + user.Id + "-" + client.device;
        foreach (var item in queue) PlayOne(user, item, client, session);
    }

    private void PlayOne(ServerUser user, MediaItemInfo item, (string client, string device, string method) c, string session)
    {
        var runtime = item.RuntimeTicks!.Value / (double)Tps;
        var resume = item.Type != "Audio" && _r.Next(6) == 0 ? runtime * _r.NextDouble() * 0.6 : 0;
        var fate = _r.NextDouble();
        var watch = fate < 0.72 ? runtime - resume - _r.Next(30) : (runtime - resume) * (0.05 + _r.NextDouble() * 0.6);
        var transcode = c.method == "Transcode" || (item.Height >= 2000 && _r.Next(3) == 0);
        var method = transcode ? "Transcode" : c.method;
        TranscodeDetails? tc = transcode ? new TranscodeDetails
        {
            IsVideoDirect = _r.Next(5) == 0, IsAudioDirect = _r.Next(2) == 0, VideoCodec = "h264", AudioCodec = "aac", Height = item.Height >= 2000 ? 1080 : 720, Bitrate = 8_000_000,
            HardwareAcceleration = _r.Next(3) == 0 ? null : "nvenc",
            Reasons = new[] { Pick(new[] { "VideoCodecNotSupported", "AudioCodecNotSupported", "ContainerBitrateExceedsLimit", "VideoRangeTypeNotSupported", "SubtitleCodecNotSupported" }) },
        } : null;
        PlaybackEvent Ev(PlaybackEventKind k, double pos, bool paused = false) => new()
        {
            Kind = k, TimestampUtc = _clock.UtcNow, ServerSessionId = session, UserId = user.Id, UserName = user.Name, ItemId = item.Id, ItemType = item.Type, ItemName = item.Name,
            RuntimeTicks = item.RuntimeTicks, ResolveItem = () => DemoAdapter.Copy(item), PositionTicks = (long)(pos * Tps), IsPaused = paused, Client = c.client, DeviceName = c.device,
            DeviceId = "dev-" + c.device, AppVersion = "10." + (_r.Next(3) + 9) + ".0", PlayMethod = method, Transcode = tc, SourceBitrate = item.Bitrate,
        };
        _e.Tracker.Enqueue(Ev(PlaybackEventKind.Start, resume));
        var pos = resume;
        var watched = 0.0;
        var step = item.Type == "Audio" ? 30 : 60;
        while (watched < watch)
        {
            var dt = Math.Min(step, watch - watched);
            Advance(dt);
            pos += dt;
            watched += dt;
            if (_r.Next(150) == 0)
            {
                _e.Tracker.Enqueue(Ev(PlaybackEventKind.Progress, pos, paused: true));
                Advance(60 + _r.Next(600));
                _e.Tracker.Enqueue(Ev(PlaybackEventKind.Progress, pos, paused: true));
            }

            _e.Tracker.Enqueue(Ev(PlaybackEventKind.Progress, pos));
        }

        var stop = Ev(PlaybackEventKind.Stop, pos);
        stop.PlayedToCompletion = pos >= runtime * 0.92;
        _e.Tracker.Enqueue(stop);
        Advance(5 + _r.Next(40));
    }

    private void Advance(double seconds) => _clock.Set(_clock.UtcNow.AddSeconds(seconds));
}

/// <summary>
/// Stands in for TMDb in the dev server: fictional collections around the simulated movies and
/// season listings around the simulated series, with a few gaps. Never touches the network.
/// </summary>
sealed class DemoTmdb : MediaStats.Core.Missing.ITmdbClient
{
    private static readonly string[] Extra = { "Reckoning", "Origins", "Legacy", "Homecoming", "Resurgence", "The Final Chapter" };
    private readonly DemoAdapter _a;

    public DemoTmdb(DemoAdapter a) { _a = a; }

    public string? Get(string path, string apiKey, CancellationToken ct)
    {
        Thread.Sleep(15);
        var p = path.Split('/');
        var movies = _a.CollectionMovies;
        if (p[0] == "movie")
        {
            var i = int.Parse(p[1]) - 1000;
            return i < 36 ? "{\"belongs_to_collection\":{\"id\":" + (500 + i / 3) + "}}" : "{\"belongs_to_collection\":null}";
        }

        if (p[0] == "collection")
        {
            var n = int.Parse(p[1]) - 500;
            var owned = movies.Where((m, i) => i < 36 && i / 3 == n).ToList();
            if (owned.Count == 0) return null;
            var parts = owned.Select(m => Part(m.TmdbId!, m.Name!, (m.ProductionYear ?? 2000) + "-06-01")).ToList();
            var year = owned.Max(m => m.ProductionYear ?? 2000);
            for (var k = 0; k < n % 4; k++) parts.Add(Part((9000 + n * 10 + k).ToString(), owned[0].Name + ": " + Extra[(n + k) % Extra.Length], Math.Min(year + 2 + k * 3, 2024) + "-03-15"));
            if (n % 5 == 2) parts.Add(Part((9900 + n).ToString(), owned[0].Name + ": Untitled Sequel", ""));
            return "{\"name\":" + Q(owned[0].Name + " Collection") + ",\"parts\":[" + string.Join(",", parts) + "]}";
        }

        if (p[0] == "tv")
        {
            var s = int.Parse(p[1]) - 7000;
            var series = _a.Series.FirstOrDefault(x => x.TmdbId == p[1]);
            if (series == null) return null;
            var seasons = Seasons(series, s);
            if (p.Length == 2)
            {
                return "{\"name\":" + Q(series.Name!) + ",\"seasons\":[" + string.Join(",", seasons.Select(x => "{\"season_number\":" + x.Key + ",\"episode_count\":" + x.Value.Count + ",\"air_date\":\"" + x.Value[0] + "\"}")) + "]}";
            }

            var n = int.Parse(p[3]);
            if (!seasons.TryGetValue(n, out var dates)) return null;
            return "{\"episodes\":[" + string.Join(",", dates.Select((d, i) => "{\"episode_number\":" + (i + 1) + ",\"name\":" + Q("Episode " + (i + 1)) + ",\"air_date\":\"" + d + "\"}")) + "]}";
        }

        return null;
    }

    /// <summary>Season -> episode air dates: the owned seasons, plus gaps on some series.</summary>
    private static SortedDictionary<int, List<string>> Seasons(MediaStats.Core.Model.SeriesInfo series, int s)
    {
        var result = new SortedDictionary<int, List<string>>();
        var bySeason = series.Episodes.GroupBy(e => e.Season).ToDictionary(g => g.Key, g => g.Max(e => e.Episode));
        var last = bySeason.Count == 0 ? 0 : bySeason.Keys.Max();
        string Date(int season, int ep) => new DateTime(2008 + season, 1, 1).AddDays(ep * 7).ToString("yyyy-MM-dd");
        foreach (var kv in bySeason)
        {
            var count = kv.Value + (kv.Key == 1 && s % 2 == 0 ? 2 + s % 3 : 0);
            result[kv.Key] = Enumerable.Range(1, count).Select(e => Date(kv.Key, e)).ToList();
        }

        if (s % 3 == 0) result[last + 1] = Enumerable.Range(1, 8).Select(e => Date(last + 1, e)).ToList();
        if (s % 5 == 0) result[last + (s % 3 == 0 ? 2 : 1)] = Enumerable.Range(1, 6).Select(e => DateTime.UtcNow.AddDays(20 + e * 7).ToString("yyyy-MM-dd")).ToList();
        if (s % 4 == 1) result[0] = new List<string> { "2012-12-24" };
        return result;
    }

    private static string Part(string id, string title, string date) => "{\"id\":" + id + ",\"title\":" + Q(title) + ",\"release_date\":\"" + date + "\"}";

    private static string Q(string s) => System.Text.Json.JsonSerializer.Serialize(s);
}
