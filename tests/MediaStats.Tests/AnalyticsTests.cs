using System.IO.Compression;
using MediaStats.Core;
using MediaStats.Core.Analytics;
using MediaStats.Core.Data;
using MediaStats.Core.Model;
using MediaStats.Core.Platform;
using MediaStats.Core.Util;
using MediaStats.Jellyfin.Data;
using Xunit;
using static MediaStats.Core.Model.PlaybackEventKind;

namespace MediaStats.Tests;

public sealed class FakeAdapter : IMediaServerAdapter
{
    public List<ServerUser> Users { get; } = new();

    public List<MediaItemInfo> Items { get; } = new();

    public string PlatformName => "Test";

    public string ServerVersion => "1.0";

    public string ServerName => "Test server";

    public IReadOnlyList<ServerUser> GetUsers() => Users;

    public IReadOnlyList<LibraryInfo> GetLibraries() => new[] { new LibraryInfo { Id = "lib-movies", Name = "Movies" }, new LibraryInfo { Id = "lib-tv", Name = "TV" } };

    public IReadOnlyList<LiveSession> GetLiveSessions() => Array.Empty<LiveSession>();

    public List<MissingEpisodeInfo> MissingEpisodes { get; } = new();

    public List<CollectionMovieInfo> CollectionMovies { get; } = new();

    public IReadOnlyList<MissingEpisodeInfo> GetMissingEpisodes(CancellationToken ct) => MissingEpisodes;

    public IReadOnlyList<CollectionMovieInfo> GetCollectionMovies(CancellationToken ct) => CollectionMovies;

    public List<SeriesInfo> Series { get; } = new();

    public IReadOnlyList<SeriesInfo> GetSeries(CancellationToken ct) => Series;

    public IEnumerable<MediaItemInfo> EnumerateLibrary(CancellationToken ct) => Items.Select(i => (MediaItemInfo)typeof(MediaItemInfo).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(i, null)!);
}

/// <summary>Full engine over a temp database with an inline queue and a fake clock.</summary>
public sealed class EngineEnv : IDisposable
{
    public const string Alice = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    public const string Bob = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    public const string Carol = "cccccccccccccccccccccccccccccccc";

    public EngineEnv(MediaStatsSettings settings = null)
    {
        Dir = Path.Combine(Path.GetTempPath(), "mediastats-tests", Guid.NewGuid().ToString("N"));
        Settings = settings ?? new MediaStatsSettings();
        Adapter.Users.AddRange(new[]
        {
            new ServerUser { Id = Alice, Name = "Alice", IsAdministrator = true },
            new ServerUser { Id = Bob, Name = "Bob" },
            new ServerUser { Id = Carol, Name = "Carol" },
        });
        Engine = new MediaStatsEngine(Adapter, new MicrosoftSqliteProvider(), () => Settings, s => Settings.CopyFrom(s), Dir, Log, Clock, inlineQueue: true);
        Engine.Start();
        T = new TestEnvShim(this);
    }

    public CapturingLogger Log { get; } = new();

    public string Dir { get; }

    public FakeClock Clock { get; } = new();

    public FakeAdapter Adapter { get; } = new();

    public MediaStatsSettings Settings { get; }

    public MediaStatsEngine Engine { get; }

    public TestEnvShim T { get; }

    public long Now => Time.ToUnixSeconds(Clock.UtcNow);

    /// <summary>Plays <paramref name="seconds"/> of <paramref name="item"/> starting at the current clock.</summary>
    public void Watch(string user, MediaItemInfo item, double seconds, double from = 0, bool complete = false, string session = null)
    {
        session ??= "s-" + user;
        Engine.Tracker.Enqueue(T.Ev(Start, item, from, user, session));
        var pos = from;
        var left = seconds;
        while (left > 0)
        {
            var step = Math.Min(10, left);
            Clock.Advance(step);
            pos += step;
            left -= step;
            Engine.Tracker.Enqueue(T.Ev(Progress, item, pos, user, session));
        }

        var stop = T.Ev(Stop, item, pos, user, session);
        stop.PlayedToCompletion = complete;
        Engine.Tracker.Enqueue(stop);
        Engine.Stats.InvalidateCache();
    }

    public StatsQuery Range(long from, long to, int tz = 0) => StatsQuery.Parse(new Dictionary<string, string> { ["from"] = from.ToString(), ["to"] = to.ToString(), ["tz"] = tz.ToString() }, Now);

    public void Dispose()
    {
        Engine.Dispose();
        Assert.Empty(Log.Errors);
        try { Directory.Delete(Dir, true); } catch { }
    }

    public sealed class TestEnvShim
    {
        private readonly EngineEnv _e;

        public TestEnvShim(EngineEnv e) { _e = e; }

        public PlaybackEvent Ev(PlaybackEventKind kind, MediaItemInfo item, double pos, string user, string session) => new()
        {
            Kind = kind, TimestampUtc = _e.Clock.UtcNow, ServerSessionId = session, UserId = user, UserName = _e.Adapter.Users.First(u => u.Id == user).Name,
            ItemId = item.Id, ItemType = item.Type, ItemName = item.Name, RuntimeTicks = item.RuntimeTicks, ResolveItem = () => item, PositionTicks = (long)(pos * TimeSpan.TicksPerSecond),
            Client = user == EngineEnv.Bob ? "Jellyfin Android" : "Jellyfin Web", DeviceName = user == EngineEnv.Bob ? "Pixel" : "Chrome", PlayMethod = user == EngineEnv.Bob ? "Transcode" : "DirectPlay",
            Transcode = user == EngineEnv.Bob ? new TranscodeDetails { IsVideoDirect = false, IsAudioDirect = true, VideoCodec = "h264", Height = 720, Reasons = new[] { "VideoCodecNotSupported" } } : null,
        };
    }
}

public class AnalyticsTests
{
    private static readonly MediaItemInfo MovieA = new() { Id = "a0000000000000000000000000000001", Type = "Movie", Name = "Alpha", RuntimeTicks = 3600 * TimeSpan.TicksPerSecond, Genres = new[] { "Drama" }, Actors = new[] { "Ann Actor" }, Directors = new[] { "Dee Director" }, LibraryId = "lib-movies", Width = 3840, Height = 1600, VideoRange = "HDR10", VideoCodec = "hevc" };
    private static readonly MediaItemInfo MovieB = new() { Id = "a0000000000000000000000000000002", Type = "Movie", Name = "Bravo", RuntimeTicks = 3600 * TimeSpan.TicksPerSecond, Genres = new[] { "Comedy" }, LibraryId = "lib-movies", Width = 1920, Height = 1080, VideoRange = "SDR", VideoCodec = "h264" };
    private static readonly MediaItemInfo Ep1 = new() { Id = "e0000000000000000000000000000001", Type = "Episode", Name = "Ep 1", SeriesId = "50000000000000000000000000000001", SeriesName = "Show", SeasonNumber = 1, EpisodeNumber = 1, RuntimeTicks = 1800 * TimeSpan.TicksPerSecond, Genres = new[] { "Comedy" }, Actors = new[] { "Sam Series" }, LibraryId = "lib-tv" };
    private static readonly MediaItemInfo Ep2 = new() { Id = "e0000000000000000000000000000002", Type = "Episode", Name = "Ep 2", SeriesId = "50000000000000000000000000000001", SeriesName = "Show", SeasonNumber = 1, EpisodeNumber = 2, RuntimeTicks = 1800 * TimeSpan.TicksPerSecond, Genres = new[] { "Comedy" }, LibraryId = "lib-tv" };

    /// <summary>
    /// Day 1: Alice watches MovieA fully (complete) twice; Bob watches MovieA once (abandoned, 10 min).
    /// Day 2: Carol watches Ep1 and Ep2 (complete); Alice watches MovieB 20 min.
    /// </summary>
    private static (EngineEnv env, long day1, long day2End) Seed()
    {
        var env = new EngineEnv();
        var day1 = env.Now;
        env.Watch(EngineEnv.Alice, MovieA, 3500, complete: true);
        env.Clock.Advance(3600);
        env.Watch(EngineEnv.Alice, MovieA, 3500, complete: true);
        env.Clock.Advance(600);
        env.Watch(EngineEnv.Bob, MovieA, 600);
        env.Clock.UtcNow = env.Clock.UtcNow.Date.AddDays(1).AddHours(20);
        env.Watch(EngineEnv.Carol, Ep1, 1750, complete: true);
        env.Watch(EngineEnv.Carol, Ep2, 1750, complete: true);
        env.Watch(EngineEnv.Alice, MovieB, 1200);
        env.Clock.Advance(60);
        return (env, day1, env.Now);
    }

    [Fact]
    public void Summary_counts_plays_users_and_distinct_titles()
    {
        var (env, day1, end) = Seed();
        using var _ = env;
        var s = env.Engine.Stats.GetSummary(env.Range(day1 - 10, end));
        Assert.Equal(6, s.Plays);
        Assert.Equal(3, s.ActiveUsers);
        Assert.Equal(2, s.MoviesWatched);  // distinct movies
        Assert.Equal(4, s.MoviePlays);
        Assert.Equal(2, s.EpisodesWatched);
        Assert.Equal(3500 * 2 + 600 + 1750 * 2 + 1200, s.WatchSeconds, 0);
        Assert.Equal(4, s.Completed);
        Assert.Equal(2, s.ActiveDays);
        Assert.Equal(s.WatchSeconds / 6, s.AvgSessionSeconds, 3);
    }

    [Fact]
    public void Date_range_filtering_and_previous_period()
    {
        var (env, day1, end) = Seed();
        using var _ = env;
        var day2Start = Time.ToUnixSeconds(Time.FromUnixSeconds(day1).Date.AddDays(1));
        var day2 = env.Engine.Stats.GetSummary(env.Range(day2Start, day2Start + 86400));
        Assert.Equal(3, day2.Plays);
        Assert.Equal(2, day2.ActiveUsers);

        var q = env.Range(day2Start, day2Start + 86400);
        var prev = q.Previous()!;
        Assert.Equal(day2Start - 86400, prev.From);
        Assert.Equal(3, env.Engine.Stats.GetSummary(prev).Plays);

        Assert.Throws<BadRequestException>(() => env.Range(100, 50));
        Assert.Throws<BadRequestException>(() => StatsQuery.Parse(new Dictionary<string, string> { ["from"] = "abc" }, env.Now));
    }

    [Fact]
    public void Timezone_offset_moves_sessions_between_days()
    {
        var (env, day1, end) = Seed();
        using var _ = env;
        // Day-2 sessions start at 20:00 UTC; at UTC+5 they fall on the next local day.
        var utc = (List<StatsService.SeriesPoint>)env.Engine.Stats.ActivitySeries(env.Range(day1 - 10, end + 86400 * 2))["current"];
        var plus5 = (List<StatsService.SeriesPoint>)env.Engine.Stats.ActivitySeries(env.Range(day1 - 10, end + 86400 * 2, tz: 300))["current"];
        Assert.Equal(6, utc.Sum(p => p.Plays));
        Assert.Equal(6, plus5.Sum(p => p.Plays));
        Assert.NotEqual(utc.FindIndex(p => p.Plays == 3), plus5.FindIndex(p => p.Plays == 3));
    }

    [Fact]
    public void Popularity_distinguishes_plays_from_unique_viewers()
    {
        var (env, day1, end) = Seed();
        using var _ = env;
        var q = env.Range(day1 - 10, end);
        var byPlays = env.Engine.Stats.TopContent(q, "movies", "plays", 10);
        Assert.Equal("Alpha", byPlays[0]["name"]);
        Assert.Equal(3L, byPlays[0]["plays"]);
        Assert.Equal(2L, byPlays[0]["viewers"]);

        var rewatch = env.Engine.Stats.TopContent(q, "movies", "rewatch", 10);
        Assert.Equal("Alpha", Assert.Single(rewatch)["name"]);
        Assert.Equal(1L, rewatch[0]["score"]);

        var abandoned = env.Engine.Stats.TopContent(q, "all", "abandoned", 10);
        Assert.Contains(abandoned, r => (string)r["name"] == "Alpha" && (long)r["score"] == 1); // Bob
        Assert.Contains(abandoned, r => (string)r["name"] == "Bravo");                           // Alice, 33%

        var series = Assert.Single(env.Engine.Stats.TopContent(q, "series", "plays", 10));
        Assert.Equal("Show", series["name"]);
        Assert.Equal(2L, series["plays"]);
        Assert.Equal(1L, series["viewers"]);

        var genres = env.Engine.Stats.TopContent(q, "genres", "plays", 10);
        Assert.Equal("Drama", genres[0]["name"]);
        Assert.Equal("Sam Series", Assert.Single(env.Engine.Stats.TopContent(q, "actors", "plays", 10), r => (string)r["name"] == "Sam Series")["name"]);
        Assert.Equal("Dee Director", Assert.Single(env.Engine.Stats.TopContent(q, "directors", "plays", 10))["name"]);
    }

    [Fact]
    public void Top_albums_are_named_from_their_tracks()
    {
        using var env = new EngineEnv();
        var from = env.Now;
        MediaItemInfo Track(int n) => new() { Id = "d000000000000000000000000000000" + n, Type = "Audio", Name = "Track " + n, Album = "Night Drive", AlbumId = "b0000000000000000000000000000001", AlbumArtist = "Low Tide", Artists = new[] { "Low Tide" }, RuntimeTicks = 240 * TimeSpan.TicksPerSecond, LibraryId = "lib-music" };
        env.Watch(EngineEnv.Alice, Track(1), 230, complete: true);
        env.Clock.Advance(300);
        env.Watch(EngineEnv.Alice, Track(2), 230, complete: true);

        var album = Assert.Single(env.Engine.Stats.TopContent(env.Range(from - 10, env.Now), "albums", "plays", 10));
        Assert.Equal("Night Drive", album["name"]);
        Assert.Equal("Low Tide", album["artist"]);
        Assert.Equal(2L, album["plays"]);
    }

    [Fact]
    public void Popularity_survives_items_removed_from_the_library()
    {
        var (env, day1, end) = Seed();
        using var _ = env;
        env.Engine.Database.Write(c => c.Execute("DELETE FROM items WHERE name='Alpha'"));
        var top = env.Engine.Stats.TopContent(env.Range(day1 - 10, end), "movies", "plays", 10);
        Assert.Contains(top, r => (string)r["name"] == "Unknown item" && (long)r["plays"] == 3);
    }

    [Fact]
    public void User_statistics_and_leaderboards()
    {
        var (env, day1, end) = Seed();
        using var _ = env;
        var q = env.Range(day1 - 10, end);
        var users = env.Engine.Stats.Users(q, env.Adapter.Users);
        var alice = users.Single(u => u.Name == "Alice");
        Assert.Equal(3, alice.Plays);
        Assert.Equal(3500 * 2 + 1200, alice.WatchSeconds, 0);
        Assert.Equal("Movie", alice.FavouriteType);
        Assert.Equal("Drama", alice.TopGenre);
        Assert.Equal(2, alice.ActiveDays);
        var carol = users.Single(u => u.Name == "Carol");
        Assert.Equal("Episode", carol.FavouriteType);
        Assert.Equal("Alice", users[0].Name); // sorted by watch time

        Assert.Equal("Carol", env.Engine.Stats.Leaderboard(q, env.Adapter.Users, "tv", 10)[0]["name"]);
        Assert.Equal("Alice", env.Engine.Stats.Leaderboard(q, env.Adapter.Users, "movies", 10)[0]["name"]);
        Assert.Equal("Alice", env.Engine.Stats.Leaderboard(q, env.Adapter.Users, "avgSession", 10)[0]["name"]);
        Assert.Throws<BadRequestException>(() => env.Engine.Stats.Leaderboard(q, env.Adapter.Users, "nonsense", 10));

        var detail = env.Engine.Stats.UserDetail(q, EngineEnv.Bob, env.Adapter.Users);
        var bobSummary = (StatsService.Summary)detail["summary"];
        Assert.Equal(1, bobSummary.Plays);
        Assert.Equal(1L, (long)((List<Dictionary<string, object>>)detail["clients"])[0]["plays"]);
    }

    [Fact]
    public void Excluded_users_are_hidden_from_existing_statistics()
    {
        var (env, day1, end) = Seed();
        using var _ = env;
        env.Settings.ExcludedUserIds = new[] { EngineEnv.Alice };
        env.Engine.Stats.InvalidateCache();
        var q = env.Range(day1 - 10, end);
        Assert.Equal(3, env.Engine.Stats.GetSummary(q).Plays);
        Assert.DoesNotContain(env.Engine.Stats.Users(q, env.Adapter.Users), u => u.Name == "Alice");
    }

    [Fact]
    public void Playback_analytics_reports_methods_quality_and_clients()
    {
        var (env, day1, end) = Seed();
        using var _ = env;
        var p = env.Engine.Stats.Playback(env.Range(day1 - 10, end));
        var totals = (Dictionary<string, object>)p["totals"];
        Assert.Equal(1L, totals["transcodes"]);
        Assert.Equal(Math.Round(100.0 / 6, 1), totals["transcodePct"]);
        var reasons = (List<Dictionary<string, object>>)p["transcodeReasons"];
        Assert.Equal("VideoCodecNotSupported", reasons.Single()["name"]);
        var res = (List<Dictionary<string, object>>)p["sourceResolution"];
        Assert.Contains(res, r => (string)r["name"] == "4K" && (long)r["plays"] == 3); // 3840x1600 is 4K by width
        var range = (List<Dictionary<string, object>>)p["dynamicRange"];
        Assert.Contains(range, r => (string)r["name"] == "HDR" && (long)r["plays"] == 3);
        var clients = (List<Dictionary<string, object>>)p["clients"];
        Assert.Equal(0.0, clients.Single(c => (string)c["name"] == "Jellyfin Android")["directPct"]);
        var kinds = (List<Dictionary<string, object>>)p["platformKind"];
        Assert.Contains(kinds, k => (string)k["name"] == "Browser" && (long)k["plays"] == 5);
    }

    [Fact]
    public void Time_patterns_bucket_by_hour_and_weekday()
    {
        var (env, day1, end) = Seed();
        using var _ = env;
        var p = env.Engine.Stats.TimePatterns(env.Range(day1 - 10, end));
        var heat = (List<List<object[]>>)p["heatmap"];
        Assert.Equal(7, heat.Count);
        Assert.All(heat, row => Assert.Equal(24, row.Count));
        Assert.Equal(6L, heat.SelectMany(r => r).Sum(c => (long)c[0]));
        // 2026-03-11 is a Wednesday (3); day-2 sessions start at 20:00 UTC.
        Assert.True((long)heat[3][20][0] >= 1);
    }

    [Fact]
    public void Activity_feed_and_history_are_filterable_and_paged()
    {
        var (env, day1, end) = Seed();
        using var _ = env;
        var q = env.Range(day1 - 10, end + 10);
        var completed = env.Engine.Stats.Activity(q, new Dictionary<string, string> { ["kind"] = "playback_completed" });
        Assert.Equal(4, ((List<Dictionary<string, object>>)completed["items"]).Count);
        var page = env.Engine.Stats.Activity(q, new Dictionary<string, string> { ["limit"] = "2" });
        var items = (List<Dictionary<string, object>>)page["items"];
        Assert.Equal(2, items.Count);
        var page2 = env.Engine.Stats.Activity(q, new Dictionary<string, string> { ["limit"] = "2", ["before"] = page["next"]!.ToString()! });
        Assert.True((long)((List<Dictionary<string, object>>)page2["items"])[0]["id"] < (long)items[1]["id"]);
        Assert.Throws<BadRequestException>(() => env.Engine.Stats.Activity(q, new Dictionary<string, string> { ["kind"] = "x' OR 1=1 --" }));

        var history = env.Engine.Stats.History(q, new Dictionary<string, string> { ["search"] = "bra", ["limit"] = "10" });
        Assert.Equal(1L, history["total"]);
        var injection = env.Engine.Stats.History(q, new Dictionary<string, string> { ["search"] = "%' OR '1'='1" });
        Assert.Equal(0L, injection["total"]);
        var sessionId = (long)((List<Dictionary<string, object>>)history["items"])[0]["id"];
        var detail = env.Engine.Stats.SessionDetail(sessionId);
        Assert.False(detail.ContainsKey("sessionKey"));
        Assert.Equal("Bravo", detail["itemName"]);
    }

    [Fact]
    public void Library_scan_snapshots_and_growth()
    {
        using var env = new EngineEnv();
        var added = env.Clock.UtcNow.AddDays(-40);
        env.Adapter.Items.AddRange(new[]
        {
            Clone(MovieA, a => { a.DateAdded = added; a.SizeBytes = 4_000_000_000; a.PlayedUserCount = 1; a.ProductionYear = 1999; a.OfficialRating = "R"; a.AudioLanguage = "eng"; }),
            Clone(MovieB, b => { b.DateAdded = env.Clock.UtcNow.AddDays(-2); b.SizeBytes = 2_000_000_000; b.PlayedUserCount = 0; b.ProductionYear = 2024; }),
            new MediaItemInfo { Id = "50000000000000000000000000000001", Type = "Series", Name = "Show", LibraryId = "lib-tv", DateAdded = added, Genres = new[] { "Comedy" } },
            Clone(Ep1, e => { e.DateAdded = added; e.SizeBytes = 500_000_000; e.PlayedUserCount = 2; }),
            Clone(Ep2, e => { e.DateAdded = added; e.SizeBytes = 500_000_000; e.PlayedUserCount = 0; }),
        });
        var result = env.Engine.Library.FullScan(CancellationToken.None);
        Assert.Equal(5, result.Items);

        var movies = env.Engine.Stats.Movies();
        Assert.Equal(2L, movies["count"]);
        Assert.Equal(6_000_000_000L, movies["sizeBytes"]);
        Assert.Equal(1L, movies["watched"]);
        Assert.Equal(1L, movies["neverWatchedCount"]);
        var breakdowns = (Dictionary<string, object>)movies["breakdowns"];
        Assert.Contains((List<Dictionary<string, object>>)breakdowns["resolution"], r => (string)r["name"] == "4K");
        Assert.Contains((List<Dictionary<string, object>>)breakdowns["decade"], r => (string)r["name"] == "1990s");

        var tv = env.Engine.Stats.Tv();
        Assert.Equal(1L, tv["series"]);
        Assert.Equal(2L, tv["episodes"]);
        Assert.Equal(1L, tv["unwatchedEpisodes"]);

        // Second scan a day later after one movie was deleted: pruned, and a second snapshot recorded.
        env.Clock.Advance(86400);
        env.Adapter.Items.RemoveAll(i => i.Id == MovieB.Id);
        env.Engine.Stats.InvalidateCache();
        var r2 = env.Engine.Library.FullScan(CancellationToken.None);
        Assert.Equal(1, r2.Removed);
        Assert.Equal(1L, env.Engine.Stats.Movies()["count"]);

        var growth = env.Engine.Stats.Growth(env.Range(0, env.Now + 10), "month");
        var snaps = (List<Dictionary<string, object>>)growth["snapshots"];
        Assert.Equal(2, snaps.Count);
        Assert.Equal(2L, snaps[0]["Movie"]);
        Assert.Equal(1L, snaps[1]["Movie"]);
        var addedSeries = (List<Dictionary<string, object>>)growth["added"];
        Assert.Equal(2L, addedSeries.Sum(p => p.TryGetValue("Episode", out var v) ? (long)v : 0));
        Assert.False(env.Engine.Library.ScanDue());
    }

    [Fact]
    public void Incremental_library_events_update_catalogue_and_activity()
    {
        using var env = new EngineEnv();
        env.Engine.Library.OnItemAdded(() => Clone(MovieA, a => a.DateAdded = env.Clock.UtcNow));
        env.Engine.Library.OnItemUpdated(() => Clone(MovieA, a => a.Name = "Alpha (Director's Cut)"));
        Assert.Equal("Alpha (Director's Cut)", env.Engine.Database.Read(c => c.Scalar("SELECT name FROM library_items")));
        Assert.Equal(1L, env.Engine.Database.Read(c => c.ScalarLong("SELECT COUNT(*) FROM activity WHERE kind='item_added'")));
        env.Engine.Library.OnItemAdded(() => Clone(MovieA, _ => { })); // re-add of existing: no duplicate announcement
        Assert.Equal(1L, env.Engine.Database.Read(c => c.ScalarLong("SELECT COUNT(*) FROM activity WHERE kind='item_added'")));
        env.Engine.Library.OnItemRemoved(MovieA.Id);
        Assert.Equal(0L, env.Engine.Database.Read(c => c.ScalarLong("SELECT COUNT(*) FROM library_items")));
    }

    [Fact]
    public void Aggregates_rebuild_and_retention_preserve_long_term_totals()
    {
        var (env, day1, end) = Seed();
        using var _ = env;
        var all = env.Range(0, end + 10);
        var before = env.Engine.Stats.GetSummary(all);
        Assert.Equal(6, before.Plays);

        // Rebuilt aggregates match the incrementally maintained ones.
        var incremental = env.Engine.Database.Read(c => c.ScalarLong("SELECT SUM(plays) FROM hourly_aggregates"));
        env.Engine.Database.Write(c => Repositories.RebuildAggregates(c));
        Assert.Equal(incremental, env.Engine.Database.Read(c => c.ScalarLong("SELECT SUM(plays) FROM hourly_aggregates")));

        // 40 days later with 30-day raw retention: raw rows go, totals survive via aggregates.
        env.Clock.Advance(40 * 86400);
        env.Settings.SessionRetentionDays = 30;
        var purge = env.Engine.RunMaintenance(vacuum: true);
        Assert.Equal(6, purge.Sessions);
        Assert.Equal(0L, env.Engine.Database.Read(c => c.ScalarLong("SELECT COUNT(*) FROM playback_sessions")));
        var after = env.Engine.Stats.GetSummary(env.Range(0, env.Now));
        Assert.Equal(6, after.Plays);
        Assert.Equal(before.WatchSeconds, after.WatchSeconds, 0);
        Assert.True(after.IncludesAggregates);
        var series = (List<StatsService.SeriesPoint>)env.Engine.Stats.ActivitySeries(env.Range(day1 - 86400, end + 86400))["current"];
        Assert.Equal(6, series.Sum(p => p.Plays));
    }

    [Fact]
    public void Retention_zero_never_deletes()
    {
        var (env, _, _) = Seed();
        using var __ = env;
        env.Clock.Advance(5 * 365 * 86400.0);
        env.Settings.SessionRetentionDays = 0;
        env.Settings.ActivityRetentionDays = 0;
        var r = env.Engine.RunMaintenance(vacuum: false);
        Assert.Equal(0, r.Sessions + r.Activity + r.Snapshots);
        Assert.Equal(6L, env.Engine.Database.Read(c => c.ScalarLong("SELECT COUNT(*) FROM playback_sessions")));
    }

    [Fact]
    public void Clear_history_requires_confirmation()
    {
        var (env, _, _) = Seed();
        using var __ = env;
        var refused = env.Engine.Api.Handle("POST", "clear", null, "{}", true);
        Assert.Equal(400, refused.Status);
        Assert.Equal(6L, env.Engine.Database.Read(c => c.ScalarLong("SELECT COUNT(*) FROM playback_sessions")));
        var ok = env.Engine.Api.Handle("POST", "clear", null, "{\"confirm\":\"DELETE\"}", true);
        Assert.Equal(200, ok.Status);
        Assert.Equal(0L, env.Engine.Database.Read(c => c.ScalarLong("SELECT COUNT(*) FROM playback_sessions")));
    }

    internal static MediaItemInfo Clone(MediaItemInfo i, Action<MediaItemInfo> edit)
    {
        var c = (MediaItemInfo)typeof(MediaItemInfo).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(i, null)!;
        edit(c);
        return c;
    }
}
