using MediaStats.Core.Missing;
using MediaStats.Core.Model;
using MediaStats.Core.Util;
using Xunit;

namespace MediaStats.Tests;

public sealed class FakeTmdb : ITmdbClient
{
    public Dictionary<string, TmdbCollection> Collections { get; } = new();

    public List<string> Requests { get; } = new();

    public Exception Throw { get; set; }

    public TmdbCollection GetCollection(string collectionId, string apiKey, CancellationToken cancellationToken)
    {
        Requests.Add(collectionId + "|" + apiKey);
        if (Throw != null) throw Throw;
        return Collections.TryGetValue(collectionId, out var c) ? c : null;
    }
}

public class MissingTests
{
    private const string Show = "50000000000000000000000000000001";
    private const string Other = "50000000000000000000000000000002";

    private static MediaItemInfo Series(string id, string name, string lib = "lib-tv") => new() { Id = id, Type = "Series", Name = name, LibraryId = lib };

    private static MediaItemInfo Ep(string series, int season, int ep, string lib = "lib-tv") => new() { Id = "e" + series.Substring(1, 20) + season.ToString("00") + ep.ToString("000"), Type = "Episode", Name = "Ep", SeriesId = series, SeasonNumber = season, EpisodeNumber = ep, LibraryId = lib };

    private static MissingEpisodeInfo Virtual(EngineEnv env, string series, int season, int ep, int daysAgo = 30) => new()
    {
        Id = "v" + season + "-" + ep, SeriesId = series, SeriesName = "Server name", SeasonNumber = season, EpisodeNumber = ep, Name = "Missing " + ep,
        PremiereDate = daysAgo == int.MinValue ? null : env.Clock.UtcNow.AddDays(-daysAgo),
    };

    private static List<Dictionary<string, object>> Rows(Dictionary<string, object> r, string key) => ((System.Collections.IEnumerable)r[key]).Cast<Dictionary<string, object>>().ToList();

    [Fact]
    public void Tv_groups_missing_episodes_by_season_and_skips_noise()
    {
        using var env = new EngineEnv();
        env.Adapter.Items.AddRange(new[] { Series(Show, "The Show"), Ep(Show, 1, 1), Ep(Show, 1, 2), Ep(Show, 2, 1) });
        env.Engine.Library.FullScan(CancellationToken.None);
        env.Adapter.MissingEpisodes.AddRange(new[]
        {
            Virtual(env, Show, 1, 3), Virtual(env, Show, 1, 4),          // gaps in a season you have
            Virtual(env, Show, 3, 1), Virtual(env, Show, 3, 2),          // a whole season missing
            Virtual(env, Show, 1, 2),                                     // stale virtual next to a real file
            Virtual(env, Show, 2, 9, daysAgo: -10),                       // not aired yet
            Virtual(env, Show, 2, 8, daysAgo: int.MinValue),              // no air date
            Virtual(env, Show, 0, 1),                                     // special
            Virtual(env, Other, 1, 1),                                    // series not in the library index
        });

        var r = env.Engine.Missing.Tv(includeSpecials: false);
        var series = Assert.Single(Rows(r, "series"));
        Assert.Equal("The Show", series["name"]); // library name wins over the virtual item's
        Assert.Equal(4, series["missingEpisodes"]);
        Assert.Equal(1, series["wholeSeasons"]);
        var seasons = Rows(series, "seasons");
        Assert.Equal(new[] { 1, 3 }, seasons.Select(s => (int)s["season"]));
        Assert.Equal(2, seasons[0]["owned"]);
        Assert.Equal(4, seasons[0]["total"]);
        Assert.False((bool)seasons[0]["whole"]);
        Assert.True((bool)seasons[1]["whole"]);
        Assert.Equal(new int?[] { 1, 2 }, Rows(seasons[1], "episodes").Select(e => (int?)e["episode"]));
        var totals = (Dictionary<string, object>)r["totals"];
        Assert.Equal(4, totals["episodes"]);
        Assert.Equal(2, totals["upcoming"]);

        var withSpecials = env.Engine.Missing.Tv(includeSpecials: true);
        Assert.Equal(new[] { 0, 1, 3 }, Rows(Rows(withSpecials, "series")[0], "seasons").Select(s => (int)s["season"]));
    }

    [Fact]
    public void Tv_respects_excluded_libraries()
    {
        using var env = new EngineEnv();
        env.Adapter.Items.AddRange(new[] { Series(Show, "The Show"), Ep(Show, 1, 1) });
        env.Engine.Library.FullScan(CancellationToken.None);
        env.Adapter.MissingEpisodes.Add(Virtual(env, Show, 1, 2));
        Assert.Single(Rows(env.Engine.Missing.Tv(false), "series"));

        env.Settings.ExcludedLibraryIds = new[] { "lib-tv" };
        env.Adapter.Items.Add(Series(Other, "Kept", "lib-other"));
        env.Engine.Library.FullScan(CancellationToken.None);
        Assert.Empty(Rows(env.Engine.Missing.Tv(false), "series"));
    }

    [Fact]
    public void Movies_without_a_tmdb_key_make_no_requests()
    {
        using var env = new EngineEnv();
        var tmdb = new FakeTmdb();
        env.Engine.Missing.Tmdb = tmdb;
        env.Adapter.CollectionMovies.Add(new CollectionMovieInfo { Id = "m1", Name = "Part One", TmdbId = "11", TmdbCollectionId = "100", LibraryId = "lib-movies" });

        var r = env.Engine.Missing.Movies();
        Assert.False((bool)r["configured"]);
        Assert.Equal(1, r["collectionsDetected"]);
        Assert.Empty(tmdb.Requests);
    }

    [Fact]
    public void Movies_lists_released_collection_parts_you_do_not_own()
    {
        using var env = new EngineEnv(new MediaStatsSettings { TmdbApiKey = "test-key" });
        var tmdb = new FakeTmdb();
        tmdb.Collections["100"] = new TmdbCollection
        {
            Id = "100", Name = "The Saga Collection",
            Parts =
            {
                new TmdbPart { Id = "11", Title = "Part One", ReleaseDate = "2001-05-01" },
                new TmdbPart { Id = "12", Title = "Part Two", ReleaseDate = "2004-05-01", PosterPath = "/p2.jpg" },
                new TmdbPart { Id = "13", Title = "Part Three", ReleaseDate = "2099-01-01" },
                new TmdbPart { Id = "14", Title = "Untitled", ReleaseDate = null },
            },
        };
        tmdb.Collections["200"] = new TmdbCollection { Id = "200", Name = "Complete Duology", Parts = { new TmdbPart { Id = "21", Title = "A", ReleaseDate = "2010-01-01" } } };
        env.Engine.Missing.Tmdb = tmdb;
        env.Adapter.CollectionMovies.AddRange(new[]
        {
            new CollectionMovieInfo { Id = "m1", Name = "Part One", ProductionYear = 2001, TmdbId = "11", TmdbCollectionId = "100", LibraryId = "lib-movies" },
            new CollectionMovieInfo { Id = "m2", Name = "A", TmdbId = "21", TmdbCollectionId = "200", LibraryId = "lib-movies" },
            new CollectionMovieInfo { Id = "m3", Name = "No collection", TmdbId = "99", LibraryId = "lib-movies" },
        });

        var first = env.Engine.Missing.Movies(); // starts the background fetch
        Assert.True((bool)first["configured"]);
        env.Engine.Missing.WaitForRefresh(TimeSpan.FromSeconds(10));

        var r = env.Engine.Missing.Movies();
        var c = Assert.Single(Rows(r, "collections"));
        Assert.Equal("The Saga Collection", c["name"]);
        Assert.Equal(1, c["owned"]);
        Assert.Equal(2, c["released"]);
        Assert.Equal(2, c["upcoming"]);
        var missing = Assert.Single(Rows(c, "missing"));
        Assert.Equal("Part Two", missing["title"]);
        Assert.Equal("/p2.jpg", missing["posterPath"]);
        Assert.Equal(1, r["complete"]);
        Assert.Equal(2, r["collectionsChecked"]);

        // Cached: a second read within the cache age does not call TMDb again.
        var calls = tmdb.Requests.Count;
        env.Engine.Missing.Movies();
        env.Engine.Missing.WaitForRefresh(TimeSpan.FromSeconds(10));
        Assert.Equal(calls, tmdb.Requests.Count);
        Assert.All(tmdb.Requests, x => Assert.EndsWith("|test-key", x));

        // After the cache age the listings are fetched again.
        env.Clock.UtcNow = env.Clock.UtcNow + MissingService.CollectionCacheAge + TimeSpan.FromHours(1);
        env.Engine.Missing.Movies();
        env.Engine.Missing.WaitForRefresh(TimeSpan.FromSeconds(10));
        Assert.Equal(calls * 2, tmdb.Requests.Count);
    }

    [Fact]
    public void Movies_reports_a_rejected_key_without_logging_errors()
    {
        using var env = new EngineEnv(new MediaStatsSettings { TmdbApiKey = "bad" });
        env.Engine.Missing.Tmdb = new FakeTmdb { Throw = new TmdbException("TMDb rejected the API key. Check it in Settings.", fatal: true) };
        env.Adapter.CollectionMovies.Add(new CollectionMovieInfo { Id = "m1", Name = "One", TmdbId = "11", TmdbCollectionId = "100" });
        env.Engine.Missing.Movies();
        env.Engine.Missing.WaitForRefresh(TimeSpan.FromSeconds(10));
        Assert.Contains("rejected", (string)env.Engine.Missing.Movies()["error"]);
    }

    [Fact]
    public void Tmdb_key_is_never_returned_and_blank_saves_keep_it()
    {
        using var env = new EngineEnv(new MediaStatsSettings { TmdbApiKey = "secret-key" });
        var get = env.Engine.Api.Handle("GET", "settings", null, null, true);
        Assert.DoesNotContain("secret-key", get.Body);
        Assert.Contains("\"tmdbApiKeySet\":true", get.Body);

        Assert.Equal(200, env.Engine.Api.Handle("POST", "settings", null, "{\"tmdbApiKey\":\"\",\"minimumPlaySeconds\":40}", true).Status);
        Assert.Equal("secret-key", env.Settings.TmdbApiKey);
        Assert.Equal(200, env.Engine.Api.Handle("POST", "settings", null, "{\"tmdbApiKey\":\" new-key \"}", true).Status);
        Assert.Equal("new-key", env.Settings.TmdbApiKey);
        Assert.Equal(400, env.Engine.Api.Handle("POST", "settings", null, "{\"tmdbApiKey\":\"has spaces in it\"}", true).Status);
        Assert.Equal(200, env.Engine.Api.Handle("POST", "settings", null, "{\"tmdbApiKey\":null}", true).Status);
        Assert.Equal(string.Empty, env.Settings.TmdbApiKey);
    }

    [Fact]
    public void Tmdb_collection_response_is_parsed()
    {
        var c = TmdbClient.Parse("10", "{\"id\":10,\"name\":\"Star Collection\",\"parts\":[{\"id\":11,\"title\":\"First\",\"release_date\":\"1977-05-25\",\"poster_path\":\"/a.jpg\"},{\"id\":12,\"title\":\"Next\",\"release_date\":\"\"}]}");
        Assert.Equal("Star Collection", c.Name);
        Assert.Equal(new[] { "11", "12" }, c.Parts.Select(p => p.Id));
        Assert.Equal("1977-05-25", c.Parts[0].ReleaseDate);
        Assert.Null(c.Parts[1].ReleaseDate);
    }

    [Fact]
    public void Missing_endpoints_return_json()
    {
        using var env = new EngineEnv();
        foreach (var ep in new[] { "missing/tv", "missing/movies" })
        {
            var r = env.Engine.Api.Handle("GET", ep, null, null, true);
            Assert.Equal(200, r.Status);
            Assert.NotNull(Json.Parse(r.Body));
        }

        Assert.Equal(400, env.Engine.Api.Handle("POST", "missing/refresh", null, "{}", true).Status);
    }
}
