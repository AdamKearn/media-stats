using Xunit;
using MediaStats.Core.Collection;
using MediaStats.Core.Data;
using MediaStats.Core.Model;
using MediaStats.Core.Util;
using MediaStats.Jellyfin.Data;

namespace MediaStats.Tests;

public sealed class FakeClock : IClock
{
    public DateTime UtcNow { get; set; } = new DateTime(2026, 3, 10, 18, 0, 0, DateTimeKind.Utc);

    public void Advance(double seconds) => UtcNow = UtcNow.AddSeconds(seconds);
}

public static class Providers
{
    public static ISqliteProvider Create(string name) => name switch
    {
        "microsoft" => new MicrosoftSqliteProvider(),
        "native" => new NativeSqliteProvider(),
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    public static IEnumerable<object[]> All => new[] { new object[] { "microsoft" }, new object[] { "native" } };
}

/// <summary>A temporary database directory plus a tracker wired to a fake clock, running inline.</summary>
public sealed class TestEnv : IDisposable
{
    public TestEnv(string provider = "microsoft", MediaStatsSettings settings = null)
    {
        Dir = Path.Combine(Path.GetTempPath(), "mediastats-tests", Guid.NewGuid().ToString("N"));
        Settings = settings ?? new MediaStatsSettings();
        Db = new StatsDatabase(Providers.Create(provider), Dir, NullLogger.Instance);
        Db.Initialise();
        Queue = new WorkQueue(Log, inline: true);
        Tracker = new PlaybackTracker(Db, Queue, () => Settings.Normalised(), Clock, Log);
    }

    public CapturingLogger Log { get; } = new CapturingLogger();

    public string Dir { get; }

    public FakeClock Clock { get; } = new FakeClock();

    public MediaStatsSettings Settings { get; }

    public StatsDatabase Db { get; }

    public WorkQueue Queue { get; }

    public PlaybackTracker Tracker { get; }

    public const long TicksPerSecond = TimeSpan.TicksPerSecond;

    public static readonly MediaItemInfo Movie = new MediaItemInfo
    {
        Id = "11111111111111111111111111111111", Type = "Movie", Name = "Test Movie", RuntimeTicks = 6000 * TicksPerSecond,
        Genres = new[] { "Drama", "Thriller" }, Actors = new[] { "Actor A", "Actor B" }, Directors = new[] { "Director X" },
        ProductionYear = 2020, VideoCodec = "hevc", AudioCodec = "eac3", Height = 2160, Width = 3840, VideoRange = "HDR10", LibraryId = "lib-movies",
    };

    public static readonly MediaItemInfo Episode = new MediaItemInfo
    {
        Id = "22222222222222222222222222222222", Type = "Episode", Name = "Pilot", RuntimeTicks = 2700 * TicksPerSecond,
        SeriesId = "33333333333333333333333333333333", SeriesName = "Test Show", SeasonNumber = 1, EpisodeNumber = 1, Genres = new[] { "Comedy" }, LibraryId = "lib-tv",
    };

    public PlaybackEvent Ev(PlaybackEventKind kind, MediaItemInfo item, double positionSeconds, bool paused = false, string user = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", string session = "sess1", bool completed = false, string method = "DirectPlay")
    {
        return new PlaybackEvent
        {
            Kind = kind,
            TimestampUtc = Clock.UtcNow,
            ServerSessionId = session,
            UserId = user,
            UserName = "user-" + user.Substring(0, 4),
            ItemId = item.Id,
            ItemType = item.Type,
            ItemName = item.Name,
            RuntimeTicks = item.RuntimeTicks,
            ResolveItem = () => Clone(item),
            PositionTicks = (long)(positionSeconds * TicksPerSecond),
            IsPaused = paused,
            PlayedToCompletion = completed,
            Client = "Jellyfin Web",
            DeviceName = "Firefox",
            DeviceId = "dev-" + session,
            PlayMethod = method,
        };
    }

    private static MediaItemInfo Clone(MediaItemInfo i) => (MediaItemInfo)typeof(MediaItemInfo).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(i, null)!;

    /// <summary>Simulates continuous playback with progress events every <paramref name="interval"/> seconds.</summary>
    public double Play(MediaItemInfo item, double fromSeconds, double seconds, double interval = 10, string user = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", string session = "sess1")
    {
        var pos = fromSeconds;
        var elapsed = 0.0;
        while (elapsed < seconds)
        {
            var step = Math.Min(interval, seconds - elapsed);
            Clock.Advance(step);
            elapsed += step;
            pos += step;
            Tracker.Enqueue(Ev(PlaybackEventKind.Progress, item, pos, user: user, session: session));
        }

        return pos;
    }

    public List<Dictionary<string, object>> Sessions() => Db.Read(c => c.QueryList("SELECT * FROM playback_sessions ORDER BY id", null, r =>
    {
        var d = new Dictionary<string, object>();
        for (var i = 0; i < r.FieldCount; i++) d[r.GetName(i)] = r.IsNull(i) ? null : r.GetString(i);
        return d;
    }));

    public void Dispose()
    {
        Assert.Empty(Log.Errors);
        try { Directory.Delete(Dir, true); } catch { /* best effort */ }
    }
}

/// <summary>Logger that records errors so tests fail loudly instead of silently swallowing background failures.</summary>
public sealed class CapturingLogger : MediaStats.Core.Util.IStatsLogger
{
    public List<string> Errors { get; } = new();

    public void Debug(string message) { }

    public void Info(string message) { }

    public void Warn(string message) { }

    public void Error(string message, Exception ex = null)
    {
        lock (Errors) Errors.Add(message + (ex != null ? ": " + ex : string.Empty));
    }
}
