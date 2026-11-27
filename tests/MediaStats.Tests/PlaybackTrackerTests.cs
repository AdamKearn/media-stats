using MediaStats.Core.Data;
using MediaStats.Core.Model;
using Xunit;
using static MediaStats.Core.Model.PlaybackEventKind;

namespace MediaStats.Tests;

public class PlaybackTrackerTests
{
    private static double PlaySeconds(Dictionary<string, object> row) => double.Parse((string)row["play_seconds"], System.Globalization.CultureInfo.InvariantCulture);

    [Theory]
    [MemberData(nameof(Providers.All), MemberType = typeof(Providers))]
    public void Start_progress_stop_creates_one_closed_session(string provider)
    {
        using var env = new TestEnv(provider);
        env.Tracker.Enqueue(env.Ev(Start, TestEnv.Movie, 0));
        var pos = env.Play(TestEnv.Movie, 0, 600);
        env.Tracker.Enqueue(env.Ev(Stop, TestEnv.Movie, pos));

        var rows = env.Sessions();
        var s = Assert.Single(rows);
        Assert.Equal("closed", s["state"]);
        Assert.Equal("stopped", s["end_reason"]);
        Assert.Equal(600, PlaySeconds(s), 1);
        Assert.Equal("0", s["completed"]);
        Assert.Equal("hevc", s["source_video_codec"]);
        Assert.Equal("2160", s["source_height"]);
        Assert.Equal("Jellyfin Web", s["client"]);
        Assert.Empty(env.Tracker.ActiveSessions);

        var kinds = env.Db.Read(c => c.QueryList("SELECT kind FROM activity ORDER BY id", null, r => r.GetString(0)));
        Assert.Equal(new[] { ActivityKinds.PlaybackStarted, ActivityKinds.PlaybackStopped }, kinds);
        Assert.Equal(2L, env.Db.Read(c => c.ScalarLong("SELECT COUNT(*) FROM item_genres WHERE item_id=@i", new SqlArgs { ["@i"] = TestEnv.Movie.Id })));
        Assert.Equal(1L, env.Db.Read(c => c.ScalarLong("SELECT plays FROM hourly_aggregates")));
    }

    [Fact]
    public void Progress_is_persisted_periodically_not_on_every_event()
    {
        using var env = new TestEnv(settings: new MediaStatsSettings { ProgressPersistIntervalSeconds = 60 });
        env.Tracker.Enqueue(env.Ev(Start, TestEnv.Movie, 0));
        env.Play(TestEnv.Movie, 0, 50);
        Assert.Equal(0, PlaySeconds(env.Sessions()[0]), 1); // not yet written
        env.Play(TestEnv.Movie, 50, 20);
        Assert.Equal(60, PlaySeconds(env.Sessions()[0]), 1); // written once, when the 60s interval elapsed
        env.Play(TestEnv.Movie, 70, 50);
        Assert.Equal(120, PlaySeconds(env.Sessions()[0]), 1); // and again at the next interval
        Assert.Equal("active", env.Sessions()[0]["state"]);
    }

    [Fact]
    public void Paused_time_is_not_counted_as_watch_time()
    {
        using var env = new TestEnv();
        env.Tracker.Enqueue(env.Ev(Start, TestEnv.Movie, 0));
        var pos = env.Play(TestEnv.Movie, 0, 120);
        env.Tracker.Enqueue(env.Ev(Progress, TestEnv.Movie, pos, paused: true));
        for (var i = 0; i < 30; i++) { env.Clock.Advance(10); env.Tracker.Enqueue(env.Ev(Progress, TestEnv.Movie, pos, paused: true)); }
        env.Clock.Advance(10);
        env.Tracker.Enqueue(env.Ev(Progress, TestEnv.Movie, pos, paused: false));
        pos = env.Play(TestEnv.Movie, pos, 60);
        env.Tracker.Enqueue(env.Ev(Stop, TestEnv.Movie, pos));

        var s = env.Sessions().Single();
        Assert.Equal(180, PlaySeconds(s), 1);
        Assert.Equal(310, double.Parse((string)s["paused_seconds"], System.Globalization.CultureInfo.InvariantCulture), 1);
        Assert.Equal("1", s["pause_count"]);
    }

    [Fact]
    public void Seeking_does_not_add_watch_time()
    {
        using var env = new TestEnv();
        env.Tracker.Enqueue(env.Ev(Start, TestEnv.Movie, 0));
        env.Play(TestEnv.Movie, 0, 100);
        env.Clock.Advance(5);
        env.Tracker.Enqueue(env.Ev(Progress, TestEnv.Movie, 4000)); // jump forward ~65 minutes
        var pos = env.Play(TestEnv.Movie, 4000, 100);
        env.Tracker.Enqueue(env.Ev(Stop, TestEnv.Movie, pos));

        var s = env.Sessions().Single();
        Assert.Equal(205, PlaySeconds(s), 1);
        Assert.Equal("1", s["seek_count"]);
    }

    [Fact]
    public void Duplicate_start_and_stop_events_are_not_double_counted()
    {
        using var env = new TestEnv();
        env.Tracker.Enqueue(env.Ev(Start, TestEnv.Movie, 0));
        env.Clock.Advance(1);
        env.Tracker.Enqueue(env.Ev(Start, TestEnv.Movie, 1)); // client re-sends start
        var pos = env.Play(TestEnv.Movie, 1, 300);
        env.Tracker.Enqueue(env.Ev(Stop, TestEnv.Movie, pos));
        env.Tracker.Enqueue(env.Ev(Stop, TestEnv.Movie, pos)); // duplicate stop
        env.Clock.Advance(5);
        env.Tracker.Enqueue(env.Ev(Progress, TestEnv.Movie, pos)); // straggling progress after stop

        var s = env.Sessions().Single();
        Assert.Equal(301, PlaySeconds(s), 1);
        Assert.Empty(env.Tracker.ActiveSessions);
        Assert.Equal(1L, env.Db.Read(c => c.ScalarLong("SELECT COUNT(*) FROM activity WHERE kind IN ('playback_stopped','playback_completed')")));
    }

    [Fact]
    public void Watching_again_later_creates_a_second_session()
    {
        using var env = new TestEnv();
        env.Tracker.Enqueue(env.Ev(Start, TestEnv.Movie, 0));
        var pos = env.Play(TestEnv.Movie, 0, 100);
        env.Tracker.Enqueue(env.Ev(Stop, TestEnv.Movie, pos));
        env.Clock.Advance(3600);
        env.Tracker.Enqueue(env.Ev(Start, TestEnv.Movie, pos));
        pos = env.Play(TestEnv.Movie, pos, 100);
        env.Tracker.Enqueue(env.Ev(Stop, TestEnv.Movie, pos));
        Assert.Equal(2, env.Sessions().Count);
    }

    [Fact]
    public void Client_that_never_sends_stop_is_closed_by_timeout_at_last_activity()
    {
        using var env = new TestEnv(settings: new MediaStatsSettings { SessionTimeoutMinutes = 10 });
        env.Tracker.Enqueue(env.Ev(Start, TestEnv.Movie, 0));
        env.Play(TestEnv.Movie, 0, 300);
        var lastEvent = env.Clock.UtcNow;
        env.Clock.Advance(9 * 60);
        env.Tracker.Tick();
        Assert.Single(env.Tracker.ActiveSessions);
        env.Clock.Advance(2 * 60);
        env.Tracker.Tick();
        Assert.Empty(env.Tracker.ActiveSessions);

        var s = env.Sessions().Single();
        Assert.Equal("timeout", s["end_reason"]);
        Assert.Equal(300, PlaySeconds(s), 1); // silent period not counted
        Assert.Equal(MediaStats.Core.Util.Time.ToUnixSeconds(lastEvent).ToString(), s["ended_at"]);
    }

    [Fact]
    public void Long_silence_counts_only_real_position_progress()
    {
        using var env = new TestEnv(settings: new MediaStatsSettings { SessionTimeoutMinutes = 60 });
        env.Tracker.Enqueue(env.Ev(Start, TestEnv.Movie, 0));
        var pos = env.Play(TestEnv.Movie, 0, 60);
        env.Clock.Advance(1800); // 30 minutes of silence (unreported pause / network loss) ...
        env.Tracker.Enqueue(env.Ev(Progress, TestEnv.Movie, pos + 120)); // ... but only 2 minutes of progress
        env.Tracker.Enqueue(env.Ev(Stop, TestEnv.Movie, pos + 120));
        Assert.Equal(180, PlaySeconds(env.Sessions().Single()), 1);
    }

    [Fact]
    public void Server_restart_recovers_orphaned_active_sessions()
    {
        using var env = new TestEnv(settings: new MediaStatsSettings { ProgressPersistIntervalSeconds = 30 });
        env.Tracker.Enqueue(env.Ev(Start, TestEnv.Movie, 0));
        env.Play(TestEnv.Movie, 0, 600);
        Assert.Equal("active", env.Sessions().Single()["state"]);

        // Simulate a crash: a new tracker instance over the same database.
        var tracker2 = new MediaStats.Core.Collection.PlaybackTracker(env.Db, env.Queue, () => env.Settings.Normalised(), env.Clock, null);
        tracker2.RecoverOnStartup();
        var s = env.Sessions().Single();
        Assert.Equal("closed", s["state"]);
        Assert.Equal("server_restart", s["end_reason"]);
        Assert.Equal(600, PlaySeconds(s), 1);
    }

    [Fact]
    public void Graceful_shutdown_closes_open_sessions()
    {
        using var env = new TestEnv();
        env.Tracker.Enqueue(env.Ev(Start, TestEnv.Movie, 0));
        env.Play(TestEnv.Movie, 0, 120);
        env.Tracker.Shutdown();
        var s = env.Sessions().Single();
        Assert.Equal("server_shutdown", s["end_reason"]);
        Assert.Equal(120, PlaySeconds(s), 1);
    }

    [Fact]
    public void Very_short_sessions_are_discarded()
    {
        using var env = new TestEnv(settings: new MediaStatsSettings { MinimumPlaySeconds = 30 });
        env.Tracker.Enqueue(env.Ev(Start, TestEnv.Movie, 0));
        var pos = env.Play(TestEnv.Movie, 0, 12);
        env.Tracker.Enqueue(env.Ev(Stop, TestEnv.Movie, pos));
        Assert.Empty(env.Sessions());
        Assert.Equal(0L, env.Db.Read(c => c.ScalarLong("SELECT COUNT(*) FROM activity")));
    }

    [Fact]
    public void Completion_uses_server_flag_or_threshold()
    {
        using var env = new TestEnv(settings: new MediaStatsSettings { CompletionThresholdPercent = 90 });
        // Ends at 95% of runtime: complete even without the server flag.
        env.Tracker.Enqueue(env.Ev(Start, TestEnv.Episode, 2400));
        var pos = env.Play(TestEnv.Episode, 2400, 165);
        env.Tracker.Enqueue(env.Ev(Stop, TestEnv.Episode, pos));
        // Stops at 20%, but server says played to completion (e.g. credits skipped).
        env.Clock.Advance(100);
        env.Tracker.Enqueue(env.Ev(Start, TestEnv.Movie, 0));
        pos = env.Play(TestEnv.Movie, 0, 1200);
        env.Tracker.Enqueue(env.Ev(Stop, TestEnv.Movie, pos, completed: true));
        // Abandoned at 10%.
        env.Clock.Advance(100);
        env.Tracker.Enqueue(env.Ev(Start, TestEnv.Episode, 0, session: "s2"));
        pos = env.Play(TestEnv.Episode, 0, 270, session: "s2");
        env.Tracker.Enqueue(env.Ev(Stop, TestEnv.Episode, pos, session: "s2"));

        var rows = env.Sessions();
        Assert.Equal(new[] { "1", "1", "0" }, rows.Select(r => (string)r["completed"]));
        Assert.Equal("33333333333333333333333333333333", rows[0]["series_id"]);
        Assert.Equal(1L, env.Db.Read(c => c.ScalarLong("SELECT COUNT(*) FROM activity WHERE kind='playback_stopped'")));
    }

    [Fact]
    public void Starting_a_new_item_on_the_same_session_closes_the_previous_one()
    {
        using var env = new TestEnv();
        env.Tracker.Enqueue(env.Ev(Start, TestEnv.Episode, 0));
        env.Play(TestEnv.Episode, 0, 120);
        env.Tracker.Enqueue(env.Ev(Start, TestEnv.Movie, 0)); // autoplay/next item, no stop for the first
        var rows = env.Sessions();
        Assert.Equal(2, rows.Count);
        Assert.Equal("replaced", rows[0]["end_reason"]);
        Assert.Single(env.Tracker.ActiveSessions);
    }

    [Fact]
    public void Concurrent_sessions_for_different_users_are_independent()
    {
        using var env = new TestEnv();
        const string u2 = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        env.Tracker.Enqueue(env.Ev(Start, TestEnv.Movie, 0));
        env.Tracker.Enqueue(env.Ev(Start, TestEnv.Movie, 0, user: u2, session: "sess2"));
        for (var i = 1; i <= 30; i++)
        {
            env.Clock.Advance(10);
            env.Tracker.Enqueue(env.Ev(Progress, TestEnv.Movie, i * 10));
            env.Tracker.Enqueue(env.Ev(Progress, TestEnv.Movie, i * 10, user: u2, session: "sess2"));
        }

        env.Tracker.Enqueue(env.Ev(Stop, TestEnv.Movie, 300));
        env.Tracker.Enqueue(env.Ev(Stop, TestEnv.Movie, 300, user: u2, session: "sess2"));
        var rows = env.Sessions();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal(300, PlaySeconds(r), 1));
    }

    [Fact]
    public void Missed_start_event_is_tracked_from_first_progress()
    {
        using var env = new TestEnv();
        var pos = env.Play(TestEnv.Movie, 1000, 200);
        env.Tracker.Enqueue(env.Ev(Stop, TestEnv.Movie, pos));
        var s = env.Sessions().Single();
        Assert.Equal(190, PlaySeconds(s), 1); // first progress opens the session
    }

    [Fact]
    public void Excluded_users_libraries_and_disabled_collection_are_ignored()
    {
        using var env = new TestEnv(settings: new MediaStatsSettings
        {
            ExcludedUserIds = new[] { "AAAAAAAA-AAAA-AAAA-AAAA-AAAAAAAAAAAA" },
            ExcludedLibraryIds = new[] { "lib-tv" },
        });
        env.Tracker.Enqueue(env.Ev(Start, TestEnv.Movie, 0));
        env.Play(TestEnv.Movie, 0, 100);
        env.Tracker.Enqueue(env.Ev(Start, TestEnv.Episode, 0, user: "cccccccccccccccccccccccccccccccc", session: "s3"));
        env.Play(TestEnv.Episode, 0, 100, user: "cccccccccccccccccccccccccccccccc", session: "s3");
        Assert.Empty(env.Sessions());

        env.Settings.ExcludedUserIds = Array.Empty<string>();
        env.Settings.CollectionEnabled = false;
        env.Tracker.Enqueue(env.Ev(Start, TestEnv.Movie, 0));
        Assert.Empty(env.Sessions());
    }

    [Fact]
    public void Transcode_details_are_captured_and_sticky()
    {
        using var env = new TestEnv();
        env.Tracker.Enqueue(env.Ev(Start, TestEnv.Movie, 0));
        env.Clock.Advance(10);
        var e = env.Ev(Progress, TestEnv.Movie, 10, method: "Transcode");
        e.Transcode = new TranscodeDetails { IsVideoDirect = false, IsAudioDirect = true, VideoCodec = "H264", Height = 1080, Bitrate = 8_000_000, Reasons = new[] { "VideoCodecNotSupported" }, HardwareAcceleration = "nvenc" };
        env.Tracker.Enqueue(e);
        env.Play(TestEnv.Movie, 10, 60);
        env.Clock.Advance(10);
        env.Tracker.Enqueue(env.Ev(Stop, TestEnv.Movie, 80, method: "DirectPlay"));
        var s = env.Sessions().Single();
        Assert.Equal("Transcode", s["play_method"]);
        Assert.Equal("1", s["is_transcode"]);
        Assert.Equal("h264", s["transcode_video_codec"]);
        Assert.Equal("VideoCodecNotSupported", s["transcode_reasons"]);
        Assert.Equal("1080", s["transcode_height"]);
    }

    [Fact]
    public void User_activity_is_throttled()
    {
        using var env = new TestEnv();
        env.Tracker.RecordUserActive("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "Alice", "Web", "Chrome");
        env.Clock.Advance(60);
        env.Tracker.RecordUserActive("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "Alice", "Web", "Chrome");
        env.Clock.Advance(3600);
        env.Tracker.RecordUserActive("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "Alice", "Web", "Chrome");
        Assert.Equal(2L, env.Db.Read(c => c.ScalarLong("SELECT COUNT(*) FROM activity WHERE kind='user_active'")));
    }
}
