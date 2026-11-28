using MediaStats.Core.Missing;
using MediaStats.Core.Model;
using MediaStats.Core.Util;
using Xunit;

namespace MediaStats.Tests;

/// <summary>Serves canned TMDb JSON by request path and records every request.</summary>
public sealed class FakeTmdb : ITmdbClient
{
    public Dictionary<string, string> Responses { get; } = new();

    public List<string> Requests { get; } = new();

    public Exception Throw { get; set; }

    public string Get(string path, string apiKey, CancellationToken cancellationToken)
    {
        lock (Requests) Requests.Add(path + "|" + apiKey);
        if (Throw != null) throw Throw;
        return Responses.TryGetValue(path, out var json) ? json : null;
    }
}

public class MissingTests
{
    private static List<Dictionary<string, object>> Rows(Dictionary<string, object> r, string key) => ((System.Collections.IEnumerable)r[key]).Cast<Dictionary<string, object>>().ToList();

    private static Dictionary<string, object> Settle(EngineEnv env, Func<Dictionary<string, object>> read)
    {
        read(); // starts the background TMDb sync
        env.Engine.Missing.WaitForRefresh(TimeSpan.FromSeconds(20));
        return read();
    }

    private static FakeTmdb TvFixture(EngineEnv env)
    {
        var tmdb = new FakeTmdb();
        // Season 3 has not started; season 2 has one episode still to air.
        tmdb.Responses["tv/100"] = "{\"name\":\"Show\",\"seasons\":[{\"season_number\":0,\"episode_count\":1,\"air_date\":\"2010-01-01\"},{\"season_number\":1,\"episode_count\":4,\"air_date\":\"2011-01-01\"},{\"season_number\":2,\"episode_count\":3,\"air_date\":\"2012-01-01\"},{\"season_number\":3,\"episode_count\":6,\"air_date\":\"2099-01-01\"}]}";
        tmdb.Responses["tv/100/season/0"] = "{\"episodes\":[{\"episode_number\":1,\"name\":\"Special\",\"air_date\":\"2010-01-01\"}]}";
        tmdb.Responses["tv/100/season/1"] = "{\"episodes\":[{\"episode_number\":1,\"air_date\":\"2011-01-01\"},{\"episode_number\":2,\"air_date\":\"2011-01-08\"},{\"episode_number\":3,\"air_date\":\"2011-01-15\"},{\"episode_number\":4,\"name\":\"Four\",\"air_date\":\"2011-01-22\"}]}";
        tmdb.Responses["tv/100/season/2"] = "{\"episodes\":[{\"episode_number\":1,\"air_date\":\"2012-01-01\"},{\"episode_number\":2,\"air_date\":\"2012-01-08\"},{\"episode_number\":3,\"air_date\":\"2099-01-01\"}]}";
        tmdb.Responses["find/81189?external_source=tvdb_id"] = "{\"movie_results\":[],\"tv_results\":[{\"id\":200}]}";
        tmdb.Responses["tv/200"] = "{\"name\":\"Other\",\"seasons\":[{\"season_number\":1,\"episode_count\":2,\"air_date\":\"2015-01-01\"}]}";
        env.Engine.Missing.Tmdb = tmdb;
        env.Adapter.Series.Add(new SeriesInfo
        {
            Id = "s1", Name = "The Show", LibraryId = "lib-tv", TmdbId = "100",
            Episodes = { new OwnedEpisode { Season = 1, Episode = 1 }, new OwnedEpisode { Season = 1, Episode = 2, EpisodeEnd = 3 } }, // E02-E03 is one file
        });
        env.Adapter.Series.Add(new SeriesInfo { Id = "s2", Name = "Complete", LibraryId = "lib-tv", TvdbId = "81189", Episodes = { new OwnedEpisode { Season = 1, Episode = 1 }, new OwnedEpisode { Season = 1, Episode = 2 } } });
        env.Adapter.Series.Add(new SeriesInfo { Id = "s3", Name = "No ids", LibraryId = "lib-tv" });
        return tmdb;
    }

    [Fact]
    public void Tv_compares_owned_episodes_with_tmdb_seasons()
    {
        using var env = new EngineEnv(new MediaStatsSettings { TmdbApiKey = "k" });
        var tmdb = TvFixture(env);

        var r = Settle(env, () => env.Engine.Missing.Tv(includeSpecials: false));
        Assert.Equal("tmdb", r["source"]);
        Assert.Equal(1, r["unmatched"]);
        Assert.Equal(0, r["pending"]);
        var series = Assert.Single(Rows(r, "series"));
        Assert.Equal("The Show", series["name"]);
        var seasons = Rows(series, "seasons");
        Assert.Equal(new[] { 1, 2 }, seasons.Select(s => (int)s["season"]));
        Assert.Equal(1, seasons[0]["missing"]);   // only E04: E03 is covered by the E02-E03 file
        Assert.Equal(4, seasons[0]["total"]);
        Assert.False((bool)seasons[0]["whole"]);
        Assert.Equal("Four", Rows(seasons[0], "episodes").Single()["name"]);
        Assert.True((bool)seasons[1]["whole"]);
        Assert.Equal(2, seasons[1]["total"]);      // E03 has not aired
        var totals = (Dictionary<string, object>)r["totals"];
        Assert.Equal(3, totals["episodes"]);
        Assert.Equal(7, totals["upcoming"]);       // season 3 (6) + S02E03

        Assert.Contains(tmdb.Requests, x => x.StartsWith("find/81189"));
        Assert.DoesNotContain(tmdb.Requests, x => x.StartsWith("tv/200/season/")); // complete by count, no season lookup

        var withSpecials = env.Engine.Missing.Tv(includeSpecials: true);
        Assert.Equal(new[] { 0, 1, 2 }, Rows(Rows(withSpecials, "series")[0], "seasons").Select(s => (int)s["season"]));
    }

    [Fact]
    public void Tmdb_responses_are_cached_and_refetched_when_stale_or_forced()
    {
        using var env = new EngineEnv(new MediaStatsSettings { TmdbApiKey = "k" });
        var tmdb = TvFixture(env);
        Settle(env, () => env.Engine.Missing.Tv(false));
        var first = tmdb.Requests.Count;
        Assert.True(first > 0);
        Assert.All(tmdb.Requests, x => Assert.EndsWith("|k", x));

        Settle(env, () => env.Engine.Missing.Tv(false));
        Assert.Equal(first, tmdb.Requests.Count);

        env.Clock.UtcNow = env.Clock.UtcNow.AddDays(8); // shows and seasons are trusted for 7 days, find lookups for 90
        Settle(env, () => env.Engine.Missing.Tv(false));
        var afterStale = tmdb.Requests.Count;
        Assert.True(afterStale > first);
        Assert.DoesNotContain(tmdb.Requests.Skip(first), x => x.StartsWith("find/"));

        Assert.True(env.Engine.Missing.RefreshAll());
        env.Engine.Missing.WaitForRefresh(TimeSpan.FromSeconds(20));
        Assert.Contains(tmdb.Requests.Skip(afterStale), x => x.StartsWith("find/"));
    }

    [Fact]
    public void Movies_find_collections_through_tmdb_and_list_released_gaps()
    {
        using var env = new EngineEnv(new MediaStatsSettings { TmdbApiKey = "k" });
        var tmdb = new FakeTmdb();
        tmdb.Responses["movie/11"] = "{\"id\":11,\"belongs_to_collection\":{\"id\":100,\"name\":\"The Saga Collection\"}}";
        tmdb.Responses["find/tt0000021?external_source=imdb_id"] = "{\"movie_results\":[{\"id\":21}],\"tv_results\":[]}";
        tmdb.Responses["movie/21"] = "{\"id\":21,\"belongs_to_collection\":{\"id\":200,\"name\":\"Duology\"}}";
        tmdb.Responses["movie/99"] = "{\"id\":99,\"belongs_to_collection\":null}";
        tmdb.Responses["collection/100"] = "{\"name\":\"The Saga Collection\",\"parts\":[{\"id\":11,\"title\":\"Part One\",\"release_date\":\"2001-05-01\"},{\"id\":12,\"title\":\"Part Two\",\"release_date\":\"2004-05-01\",\"poster_path\":\"/p2.jpg\"},{\"id\":13,\"title\":\"Part Three\",\"release_date\":\"2099-01-01\"},{\"id\":14,\"title\":\"Untitled\",\"release_date\":\"\"}]}";
        tmdb.Responses["collection/200"] = "{\"name\":\"Duology\",\"parts\":[{\"id\":21,\"title\":\"A\",\"release_date\":\"2010-01-01\"}]}";
        tmdb.Responses["collection/300"] = "{\"name\":\"Server Known\",\"parts\":[{\"id\":31,\"title\":\"X\",\"release_date\":\"2010-01-01\"},{\"id\":32,\"title\":\"Y\",\"release_date\":\"2011-01-01\"}]}";
        env.Engine.Missing.Tmdb = tmdb;
        env.Adapter.CollectionMovies.AddRange(new[]
        {
            new CollectionMovieInfo { Id = "m1", Name = "Part One", ProductionYear = 2001, TmdbId = "11", LibraryId = "lib-movies" },
            new CollectionMovieInfo { Id = "m2", Name = "A", ImdbId = "tt0000021", LibraryId = "lib-movies" },
            new CollectionMovieInfo { Id = "m3", Name = "No collection", TmdbId = "99", LibraryId = "lib-movies" },
            new CollectionMovieInfo { Id = "m4", Name = "X", TmdbId = "31", TmdbCollectionId = "300", LibraryId = "lib-movies" }, // Jellyfin stores the collection id
            new CollectionMovieInfo { Id = "m5", Name = "No ids", LibraryId = "lib-movies" },
        });

        var r = Settle(env, () => env.Engine.Missing.Movies());
        Assert.True((bool)r["configured"]);
        Assert.Equal(1, r["unmatched"]);
        Assert.Equal(3, r["collectionsChecked"]);
        Assert.Equal(1, r["complete"]);
        var cols = Rows(r, "collections");
        Assert.Equal(new[] { "The Saga Collection", "Server Known" }, cols.Select(c => (string)c["name"]));
        var saga = cols[0];
        Assert.Equal(1, saga["owned"]);
        Assert.Equal(2, saga["released"]);
        Assert.Equal(2, saga["upcoming"]);
        var gap = Assert.Single(Rows(saga, "missing"));
        Assert.Equal("Part Two", gap["title"]);
        Assert.Equal("/p2.jpg", gap["posterPath"]);
        Assert.DoesNotContain(tmdb.Requests, x => x.StartsWith("movie/31|")); // server already knew its collection
    }

    [Fact]
    public void Without_a_key_nothing_is_requested_and_tv_uses_the_server()
    {
        using var env = new EngineEnv();
        var tmdb = new FakeTmdb();
        env.Engine.Missing.Tmdb = tmdb;
        env.Adapter.CollectionMovies.Add(new CollectionMovieInfo { Id = "m1", Name = "One", TmdbId = "11" });
        env.Adapter.Series.Add(new SeriesInfo { Id = "s1", Name = "Show", TmdbId = "100" });

        Assert.False((bool)env.Engine.Missing.Movies()["configured"]);
        Assert.Equal("server", env.Engine.Missing.Tv(false)["source"]);
        env.Engine.Missing.WaitForRefresh(TimeSpan.FromSeconds(5));
        Assert.Empty(tmdb.Requests);
        Assert.Equal(400, env.Engine.Api.Handle("POST", "missing/refresh", null, "{}", true).Status);
    }

    [Fact]
    public void Server_fallback_groups_virtual_episodes_by_season()
    {
        const string show = "50000000000000000000000000000001";
        using var env = new EngineEnv();
        env.Adapter.Items.AddRange(new[]
        {
            new MediaItemInfo { Id = show, Type = "Series", Name = "The Show", LibraryId = "lib-tv" },
            new MediaItemInfo { Id = "e1", Type = "Episode", SeriesId = show, SeasonNumber = 1, EpisodeNumber = 1, LibraryId = "lib-tv" },
            new MediaItemInfo { Id = "e2", Type = "Episode", SeriesId = show, SeasonNumber = 1, EpisodeNumber = 2, LibraryId = "lib-tv" },
        });
        env.Engine.Library.FullScan(CancellationToken.None);
        MissingEpisodeInfo V(int s, int e, int? daysAgo) => new() { Id = "v" + s + e, SeriesId = show, SeasonNumber = s, EpisodeNumber = e, PremiereDate = daysAgo == null ? null : env.Clock.UtcNow.AddDays(-daysAgo.Value) };
        env.Adapter.MissingEpisodes.AddRange(new[] { V(1, 3, 30), V(1, 2, 30), V(2, 1, 30), V(2, 2, -5), V(2, 3, null) });

        var r = env.Engine.Missing.Tv(false);
        var series = Assert.Single(Rows(r, "series"));
        Assert.Equal(new[] { 1, 2 }, Rows(series, "seasons").Select(s => (int)s["season"]));
        Assert.Equal(2, series["missingEpisodes"]); // S01E02 has a file; unaired / undated ones are skipped
        Assert.Equal(2, ((Dictionary<string, object>)r["totals"])["upcoming"]);
    }

    [Fact]
    public void A_rejected_key_is_reported_and_retries_pause()
    {
        using var env = new EngineEnv(new MediaStatsSettings { TmdbApiKey = "bad" });
        var tmdb = new FakeTmdb { Throw = new TmdbException("TMDb rejected the API key. Check it in Settings.", fatal: true) };
        env.Engine.Missing.Tmdb = tmdb;
        env.Adapter.CollectionMovies.Add(new CollectionMovieInfo { Id = "m1", Name = "One", TmdbId = "11" });

        var r = Settle(env, () => env.Engine.Missing.Movies());
        Assert.Contains("rejected", (string)r["error"]);
        var calls = tmdb.Requests.Count;
        Settle(env, () => env.Engine.Missing.Movies());
        Assert.Equal(calls, tmdb.Requests.Count); // no hammering TMDb with a bad key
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
    public void Tmdb_responses_are_trimmed_to_what_is_needed()
    {
        var c = TmdbData.Extract("collection/10", "{\"id\":10,\"name\":\"Star Collection\",\"overview\":\"long\",\"parts\":[{\"id\":11,\"title\":\"First\",\"release_date\":\"1977-05-25\",\"poster_path\":\"/a.jpg\"},{\"id\":12,\"title\":\"Next\",\"release_date\":\"\"}]}")!;
        Assert.Equal("Star Collection", c["name"]);
        var parts = Rows(c, "parts");
        Assert.Equal(new[] { "11", "12" }, parts.Select(p => (string)p["id"]));
        Assert.Null(parts[1]["releaseDate"]);
        Assert.False(c.ContainsKey("overview"));
        Assert.Null(TmdbData.Extract("movie/1", null));
        Assert.Null(TmdbData.Extract("movie/1", "{\"belongs_to_collection\":null}")!["collectionId"]);
        Assert.False(TmdbData.IsImdbId("tt12/../x"));
        Assert.False(TmdbData.IsTmdbId("12?a=b"));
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
    }
}
