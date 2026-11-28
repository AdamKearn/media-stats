using System.IO.Compression;
using MediaStats.Core.Api;
using MediaStats.Core.Export;
using MediaStats.Core.Model;
using MediaStats.Core.Util;
using Xunit;

namespace MediaStats.Tests;

public class ApiAndExportTests
{
    private static readonly MediaItemInfo Movie = new() { Id = "a0000000000000000000000000000009", Type = "Movie", Name = "=HYPERLINK(\"evil\"), \"quoted\"", RuntimeTicks = 3600 * TimeSpan.TicksPerSecond, LibraryId = "lib-movies" };

    private static EngineEnv Seeded()
    {
        var env = new EngineEnv();
        env.Watch(EngineEnv.Alice, Movie, 900);
        env.Watch(EngineEnv.Bob, Movie, 600);
        return env;
    }

    [Fact]
    public void Non_administrators_are_rejected()
    {
        using var env = Seeded();
        var r = env.Engine.Api.Handle("GET", "overview", null, null, callerIsAdministrator: false);
        Assert.Equal(403, r.Status);
        Assert.DoesNotContain("plays", r.Body);
    }

    [Theory]
    [InlineData("status")]
    [InlineData("overview")]
    [InlineData("series")]
    [InlineData("patterns")]
    [InlineData("types")]
    [InlineData("top")]
    [InlineData("users")]
    [InlineData("leaderboard")]
    [InlineData("history")]
    [InlineData("activity")]
    [InlineData("library")]
    [InlineData("library/movies")]
    [InlineData("library/tv")]
    [InlineData("library/music")]
    [InlineData("growth")]
    [InlineData("playback")]
    [InlineData("live")]
    [InlineData("settings")]
    public void Every_get_endpoint_returns_valid_json(string endpoint)
    {
        using var env = Seeded();
        var r = env.Engine.Api.Handle("GET", endpoint, new Dictionary<string, string> { ["from"] = "0" }, null, true);
        Assert.Equal(200, r.Status);
        Assert.NotNull(Json.Parse(r.Body));
    }

    [Theory]
    [InlineData("top", "kind", "'; DROP TABLE playback_sessions; --")]
    [InlineData("top", "metric", "plays DESC; --")]
    [InlineData("overview", "from", "1 OR 1=1")]
    [InlineData("overview", "type", "Movie' OR '1'='1")]
    [InlineData("export", "dataset", "../../etc/passwd")]
    [InlineData("growth", "bucket", "year")]
    public void Invalid_parameters_are_rejected_with_400(string endpoint, string key, string value)
    {
        using var env = Seeded();
        var r = env.Engine.Api.Handle("GET", endpoint, new Dictionary<string, string> { [key] = value }, null, true);
        Assert.Equal(400, r.Status);
        Assert.Equal(2L, env.Engine.Database.Read(c => MediaStats.Core.Data.SqlConnectionExtensions.ScalarLong(c, "SELECT COUNT(*) FROM playback_sessions")));
    }

    [Fact]
    public void Unknown_endpoint_is_404()
    {
        using var env = Seeded();
        Assert.Equal(404, env.Engine.Api.Handle("GET", "nope", null, null, true).Status);
    }

    [Fact]
    public void Dashboard_is_a_mountable_component_without_standalone_routes()
    {
        var web = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "MediaStats.Core", "Web");
        var app = File.ReadAllText(Path.Combine(web, "app.js"));
        Assert.Contains("window.MediaStatsApp = { mount: mount", app);
        Assert.DoesNotContain("MediaStats/Ui", app);
        Assert.DoesNotContain("location.hash", app); // the server owns URL routing
        Assert.False(File.Exists(Path.Combine(web, "index.html")));
        Assert.DoesNotContain("[d.]+", app); // colour parsing regex must keep its \d (digit) escape
        var css = File.ReadAllText(Path.Combine(web, "app.css"));
        Assert.Contains(".ms-root.ms-root.ms-root *:not(button)", css); // host stylesheets must not re-align dashboard text
        foreach (var line in css.Split('\n').Select(l => l.Trim()).Where(l => l.EndsWith("{") && !l.StartsWith("@") && !l.StartsWith("/*")))
        {
            Assert.True(line.StartsWith(".ms-root"), "Unscoped CSS rule would leak into the server UI: " + line);
        }
    }

    [Fact]
    public void Settings_are_validated_and_saved()
    {
        using var env = Seeded();
        var ok = env.Engine.Api.Handle("POST", "settings", null, "{\"sessionRetentionDays\":90,\"excludedUserIds\":[\"BBBBBBBB-BBBB-BBBB-BBBB-BBBBBBBBBBBB\"],\"minimumPlaySeconds\":5000}", true);
        Assert.Equal(200, ok.Status);
        Assert.Equal(90, env.Settings.SessionRetentionDays);
        Assert.Equal(new[] { EngineEnv.Bob }, env.Settings.ExcludedUserIds);
        Assert.Equal(600, env.Settings.MinimumPlaySeconds); // clamped

        Assert.Equal(400, env.Engine.Api.Handle("POST", "settings", null, "{\"collectionEnabled\":\"yes\"}", true).Status);
        Assert.Equal(400, env.Engine.Api.Handle("POST", "settings", null, "{\"databaseDirectory\":\"relative/path\"}", true).Status);
        Assert.Equal(400, env.Engine.Api.Handle("POST", "settings", null, "not json", true).Status);
    }

    [Fact]
    public void Dashboard_locals_do_not_shadow_helper_functions()
    {
        // A local "var byId = {}" once hid the byId() helper for a whole page ("byId is not a function").
        var app = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "MediaStats.Core", "Web", "app.js"));
        var helpers = System.Text.RegularExpressions.Regex.Matches(app, @"^  function ([A-Za-z]+)\(",System.Text.RegularExpressions.RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value).ToHashSet();
        var shadows = System.Text.RegularExpressions.Regex.Matches(app, @"\b(?:var|let|const) ([A-Za-z]+)\b")
            .Select(m => m.Groups[1].Value).Where(helpers.Contains).Distinct().ToList();
        Assert.Empty(shadows);
    }

    [Theory]
    [InlineData("users", "csv")]
    [InlineData("history", "csv")]
    [InlineData("library", "csv")]
    [InlineData("popular", "json")]
    [InlineData("growth", "json")]
    [InlineData("activity", "csv")]
    public void Exports_produce_files(string dataset, string format)
    {
        using var env = Seeded();
        var r = env.Engine.Api.Handle("GET", "export", new Dictionary<string, string> { ["dataset"] = dataset, ["format"] = format, ["from"] = "0" }, null, true);
        Assert.Equal(200, r.Status);
        Assert.True(File.Exists(r.FilePath));
        Assert.EndsWith("." + format, r.DownloadName);
        var text = File.ReadAllText(r.FilePath);
        if (format == "json") Assert.NotNull(Json.Parse(text));
        else Assert.Contains(",", text.Split('\n')[0]);
        File.Delete(r.FilePath);
    }

    [Fact]
    public void Csv_export_escapes_and_neutralises_formulas()
    {
        using var env = Seeded();
        var r = env.Engine.Api.Handle("GET", "export", new Dictionary<string, string> { ["dataset"] = "history", ["format"] = "csv", ["from"] = "0" }, null, true);
        var text = File.ReadAllText(r.FilePath);
        Assert.Contains("\"'=HYPERLINK(\"\"evil\"\"), \"\"quoted\"\"\"", text);
        Assert.Equal(3, text.Trim().Split("\r\n").Length);
    }

    [Fact]
    public void Anonymised_exports_hide_user_names_and_ids()
    {
        using var env = Seeded();
        var r = env.Engine.Api.Handle("GET", "export", new Dictionary<string, string> { ["dataset"] = "history", ["format"] = "json", ["from"] = "0", ["anonymise"] = "1" }, null, true);
        var text = File.ReadAllText(r.FilePath);
        Assert.DoesNotContain("Alice", text);
        Assert.DoesNotContain(EngineEnv.Alice, text);
        Assert.DoesNotContain("Chrome", text);
        Assert.Contains("User 1", text);
    }

    [Fact]
    public void Per_user_export_only_contains_that_user()
    {
        using var env = Seeded();
        var r = env.Engine.Api.Handle("GET", "export", new Dictionary<string, string> { ["dataset"] = "history", ["format"] = "json", ["from"] = "0", ["userId"] = EngineEnv.Bob }, null, true);
        var root = (Dictionary<string, object>)Json.Parse(File.ReadAllText(r.FilePath))!;
        var rows = (List<object>)root["history"];
        var row = (Dictionary<string, object>)Assert.Single(rows);
        Assert.Equal("Bob", row["user_name"]);
    }

    [Fact]
    public void Full_report_csv_is_a_zip_of_tables()
    {
        using var env = Seeded();
        var r = env.Engine.Api.Handle("GET", "export", new Dictionary<string, string> { ["dataset"] = "report", ["format"] = "csv", ["from"] = "0" }, null, true);
        using var zip = ZipFile.OpenRead(r.FilePath);
        Assert.Equal(new[] { "activity.csv", "history.csv", "library.csv", "library_growth.csv", "popular.csv", "users.csv" }, zip.Entries.Select(e => e.Name).OrderBy(x => x, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void Database_backup_is_a_valid_sqlite_file()
    {
        using var env = Seeded();
        var r = env.Engine.Api.Handle("GET", "backup", null, null, true);
        var header = File.ReadAllBytes(r.FilePath).Take(15).ToArray();
        Assert.Equal("SQLite format 3", System.Text.Encoding.ASCII.GetString(header));
    }

    [Fact]
    public void Json_round_trips_and_escapes_html()
    {
        var s = Json.Serialize(new Dictionary<string, object> { ["a"] = "<script>\"x\"</script>", ["b"] = new[] { 1.5, double.NaN }, ["c"] = null, ["d"] = true });
        Assert.DoesNotContain("<script>", s);
        var back = (Dictionary<string, object>)Json.Parse(s)!;
        Assert.Equal("<script>\"x\"</script>", back["a"]);
        Assert.Null(((List<object>)back["b"])[1]);
        Assert.Throws<FormatException>(() => Json.Parse("{\"a\":1}trailing"));
    }

    [Fact]
    public void Csv_quoting_rules()
    {
        Assert.Equal("plain", ExportService.Csv("plain"));
        Assert.Equal("\"a,b\"", ExportService.Csv("a,b"));
        Assert.Equal("'@cmd", ExportService.Csv("@cmd"));
        Assert.Equal("-5", ExportService.Csv("-5"));
    }
}
