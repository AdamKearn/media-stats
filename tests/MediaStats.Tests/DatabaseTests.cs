using MediaStats.Core.Data;
using MediaStats.Core.Util;
using Xunit;

namespace MediaStats.Tests;

public class DatabaseTests
{
    [Theory]
    [MemberData(nameof(Providers.All), MemberType = typeof(Providers))]
    public void Migrations_are_idempotent_and_versioned(string provider)
    {
        using var env = new TestEnv(provider);
        var db2 = new StatsDatabase(Providers.Create(provider), env.Dir, NullLogger.Instance);
        db2.Initialise(); // second run must be a no-op
        Assert.Equal(3, db2.SchemaVersion);
        var tables = db2.Read(c => c.QueryList("SELECT name FROM sqlite_master WHERE type='table'", null, r => r.GetString(0)));
        Assert.Contains("playback_sessions", tables);
        Assert.Contains("library_snapshots", tables);
        Assert.Contains("hourly_aggregates", tables);
        Assert.Contains("tmdb_cache", tables);
        Assert.DoesNotContain("tmdb_collections", tables);
        Assert.NotNull(db2.GetMetaLong("collection_started_at"));
    }

    [Theory]
    [MemberData(nameof(Providers.All), MemberType = typeof(Providers))]
    public void Data_persists_across_reopen(string provider)
    {
        using var env = new TestEnv(provider);
        env.Db.Write(c => Repositories.UpsertUser(c, "u1", "Alice", DateTime.UtcNow));
        env.Db.SetMeta("k", "v\"with'quotes;DROP TABLE users;--");

        var reopened = new StatsDatabase(Providers.Create(provider), env.Dir, NullLogger.Instance);
        reopened.Initialise();
        Assert.Equal("Alice", reopened.Read(c => c.Scalar("SELECT name FROM users WHERE user_id=@u", new SqlArgs { ["@u"] = "u1" })));
        Assert.Equal("v\"with'quotes;DROP TABLE users;--", reopened.GetMeta("k"));
        Assert.Equal(1L, reopened.Read(c => c.ScalarLong("SELECT COUNT(*) FROM users")));
    }

    [Theory]
    [MemberData(nameof(Providers.All), MemberType = typeof(Providers))]
    public void Supports_types_nulls_and_unicode(string provider)
    {
        using var env = new TestEnv(provider);
        env.Db.Write(c => c.Execute("CREATE TABLE t(a INTEGER, b REAL, c TEXT, d TEXT)"));
        env.Db.Write(c => c.Execute("INSERT INTO t VALUES(@a,@b,@c,@d)", new SqlArgs { ["@a"] = 9_000_000_000L, ["@b"] = 1.5, ["@c"] = "Amélie – 東京", ["@d"] = null }));
        var row = env.Db.Read(c => c.QueryList("SELECT a,b,c,d FROM t", null, r => (r.GetInt64(0), r.GetDouble(1), r.GetString(2), r.IsNull(3))).Single());
        Assert.Equal(9_000_000_000L, row.Item1);
        Assert.Equal(1.5, row.Item2);
        Assert.Equal("Amélie – 東京", row.Item3);
        Assert.True(row.Item4);
    }

    [Theory]
    [MemberData(nameof(Providers.All), MemberType = typeof(Providers))]
    public void Failed_transaction_rolls_back(string provider)
    {
        using var env = new TestEnv(provider);
        Assert.ThrowsAny<Exception>(() => env.Db.Write(c =>
        {
            Repositories.UpsertUser(c, "u1", "Alice", DateTime.UtcNow);
            c.Execute("INSERT INTO no_such_table VALUES(1)");
        }));
        Assert.Equal(0L, env.Db.Read(c => c.ScalarLong("SELECT COUNT(*) FROM users")));
    }

    [Theory]
    [MemberData(nameof(Providers.All), MemberType = typeof(Providers))]
    public void Backup_produces_a_readable_copy(string provider)
    {
        using var env = new TestEnv(provider);
        env.Db.Write(c => Repositories.UpsertUser(c, "u1", "Alice", DateTime.UtcNow));
        var target = Path.Combine(env.Dir, "backup", "copy.db");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        env.Db.BackupTo(target);
        var copy = new StatsDatabase(Providers.Create(provider), Path.GetDirectoryName(target)!, NullLogger.Instance);
        File.Move(target, copy.FilePath);
        copy.Initialise();
        Assert.Equal(1L, copy.Read(c => c.ScalarLong("SELECT COUNT(*) FROM users")));
    }

    [Fact]
    public void Native_provider_reports_library()
    {
        var p = new NativeSqliteProvider();
        Assert.StartsWith("native:", p.Name);
    }
}
