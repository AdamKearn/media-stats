using MediaStats.Core.Util;
using Xunit;

namespace MediaStats.Tests;

public class TaskTests
{
    private static Dictionary<string, object> Task(Dictionary<string, object> snap, string name) => (Dictionary<string, object>)snap[name];

    [Theory]
    [InlineData("scan", "Indexed")]
    [InlineData("maintenance", "Removed")]
    [InlineData("vacuum", "compacted")]
    [InlineData("rebuild", "Rebuilt")]
    public void Maintenance_tasks_run_in_the_background_and_report_results(string name, string expected)
    {
        using var env = new EngineEnv();
        var start = env.Engine.Api.Handle("POST", "task", null, "{\"name\":\"" + name + "\"}", true);
        Assert.Equal(200, start.Status);
        env.Engine.Tasks.WaitAll(TimeSpan.FromSeconds(20));

        var snap = (Dictionary<string, object>)Json.Parse(env.Engine.Api.Handle("GET", "tasks", null, null, true).Body)!;
        var t = Task(snap, name);
        Assert.False((bool)t["running"]);
        Assert.Null(t["error"]);
        Assert.Contains(expected, (string)t["message"]);
        Assert.Equal(1.0, (double)t["progress"]);
        Assert.NotNull(t["finishedAt"]);
    }

    [Fact]
    public void Unknown_tasks_and_tmdb_without_a_key_are_rejected()
    {
        using var env = new EngineEnv();
        Assert.Equal(400, env.Engine.Api.Handle("POST", "task", null, "{\"name\":\"drop\"}", true).Status);
        Assert.Equal(400, env.Engine.Api.Handle("POST", "task", null, "{}", true).Status);
        Assert.Equal(400, env.Engine.Api.Handle("POST", "task", null, "{\"name\":\"tmdb\"}", true).Status);
        Assert.Equal(403, env.Engine.Api.Handle("POST", "task", null, "{\"name\":\"scan\"}", false).Status);
    }
}
