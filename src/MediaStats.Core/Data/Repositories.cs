using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MediaStats.Core.Collection;
using MediaStats.Core.Model;
using MediaStats.Core.Util;

namespace MediaStats.Core.Data
{
    /// <summary>Write-side persistence used by the collectors.</summary>
    public static class Repositories
    {
        // ------------------------------------------------------------------ sessions
        private const string SessionColumns =
            "session_key,user_id,item_id,item_type,series_id,library_id,started_at,ended_at,last_event_at,play_seconds,paused_seconds," +
            "start_position_ticks,position_ticks,max_position_ticks,runtime_ticks,progress_pct,completed,state,end_reason,pause_count,seek_count," +
            "client,app_version,device_name,device_id,play_method,is_transcode,video_direct,audio_direct,transcode_reasons,transcode_video_codec," +
            "transcode_audio_codec,transcode_container,transcode_height,transcode_bitrate,hw_accel,source_video_codec,source_audio_codec," +
            "source_container,source_width,source_height,source_bitrate,video_range";

        private static readonly string[] SessionColumnList = SessionColumns.Split(',');

        private static SqlArgs SessionArgs(TrackedSession s) => new SqlArgs
        {
            ["@session_key"] = s.Key,
            ["@user_id"] = s.UserId,
            ["@item_id"] = s.ItemId,
            ["@item_type"] = s.ItemType,
            ["@series_id"] = s.SeriesId,
            ["@library_id"] = s.LibraryId,
            ["@started_at"] = Time.ToUnixSeconds(s.StartedAt),
            ["@ended_at"] = s.EndedAt.HasValue ? Time.ToUnixSeconds(s.EndedAt.Value) : (object)null,
            ["@last_event_at"] = Time.ToUnixSeconds(s.LastEventAt),
            ["@play_seconds"] = Math.Round(s.PlaySeconds, 1),
            ["@paused_seconds"] = Math.Round(s.PausedSeconds, 1),
            ["@start_position_ticks"] = s.StartPositionTicks,
            ["@position_ticks"] = s.PositionTicks,
            ["@max_position_ticks"] = s.MaxPositionTicks,
            ["@runtime_ticks"] = s.RuntimeTicks,
            ["@progress_pct"] = s.ProgressPct,
            ["@completed"] = s.Completed,
            ["@state"] = s.State,
            ["@end_reason"] = s.EndReason,
            ["@pause_count"] = s.PauseCount,
            ["@seek_count"] = s.SeekCount,
            ["@client"] = s.Client,
            ["@app_version"] = s.AppVersion,
            ["@device_name"] = s.DeviceName,
            ["@device_id"] = s.DeviceId,
            ["@play_method"] = s.PlayMethod,
            ["@is_transcode"] = s.IsTranscode,
            ["@video_direct"] = s.VideoDirect,
            ["@audio_direct"] = s.AudioDirect,
            ["@transcode_reasons"] = s.TranscodeReasons,
            ["@transcode_video_codec"] = s.TranscodeVideoCodec,
            ["@transcode_audio_codec"] = s.TranscodeAudioCodec,
            ["@transcode_container"] = s.TranscodeContainer,
            ["@transcode_height"] = s.TranscodeHeight,
            ["@transcode_bitrate"] = s.TranscodeBitrate,
            ["@hw_accel"] = s.HardwareAcceleration,
            ["@source_video_codec"] = s.SourceVideoCodec,
            ["@source_audio_codec"] = s.SourceAudioCodec,
            ["@source_container"] = s.SourceContainer,
            ["@source_width"] = s.SourceWidth,
            ["@source_height"] = s.SourceHeight,
            ["@source_bitrate"] = s.SourceBitrate,
            ["@video_range"] = s.VideoRange,
        };

        /// <summary>Inserts a session; returns the existing row id if the key is already present (duplicate start).</summary>
        public static long InsertSession(ISqlConnection c, TrackedSession s)
        {
            var existing = c.Scalar("SELECT id FROM playback_sessions WHERE session_key=@k", new SqlArgs { ["@k"] = s.Key });
            if (existing != null) return Convert.ToInt64(existing, CultureInfo.InvariantCulture);
            var sql = "INSERT INTO playback_sessions(" + SessionColumns + ") VALUES(" + string.Join(",", SessionColumnList.Select(x => "@" + x)) + ")";
            c.Execute(sql, SessionArgs(s));
            return c.ScalarLong("SELECT last_insert_rowid()");
        }

        public static void UpdateSession(ISqlConnection c, TrackedSession s)
        {
            var sets = string.Join(",", SessionColumnList.Where(x => x != "session_key" && x != "started_at").Select(x => x + "=@" + x));
            var args = SessionArgs(s);
            args["@id"] = s.RowId;
            c.Execute("UPDATE playback_sessions SET " + sets + " WHERE id=@id", args);
        }

        public static void DeleteSession(ISqlConnection c, long rowId)
        {
            var a = new SqlArgs { ["@id"] = rowId };
            c.Execute("DELETE FROM activity WHERE session_id=@id", a);
            c.Execute("DELETE FROM playback_sessions WHERE id=@id", a);
        }

        /// <summary>
        /// Closes sessions left 'active' by an unclean shutdown. Their watch time is what was last
        /// persisted, and they end at their last recorded event. Returns the number recovered.
        /// </summary>
        public static int RecoverOrphanedSessions(ISqlConnection c, double minimumPlaySeconds, double completionPct)
        {
            var a = new SqlArgs { ["@min"] = minimumPlaySeconds, ["@pct"] = completionPct };
            c.Execute("DELETE FROM activity WHERE session_id IN (SELECT id FROM playback_sessions WHERE state='active' AND play_seconds < @min)", a);
            c.Execute("DELETE FROM playback_sessions WHERE state='active' AND play_seconds < @min", a);
            return c.Execute(
                "UPDATE playback_sessions SET state='closed', end_reason='server_restart', ended_at=last_event_at, " +
                "completed = CASE WHEN completed=1 OR (progress_pct IS NOT NULL AND progress_pct >= @pct) THEN 1 ELSE 0 END " +
                "WHERE state='active'", a);
        }

        // ------------------------------------------------------------------ users & items
        public static void UpsertUser(ISqlConnection c, string userId, string name, DateTime seenAt)
        {
            if (string.IsNullOrEmpty(userId)) return;
            c.Execute(
                "INSERT INTO users(user_id,name,first_seen,last_seen) VALUES(@id,@n,@t,@t) " +
                "ON CONFLICT(user_id) DO UPDATE SET name=COALESCE(excluded.name, users.name), last_seen=MAX(COALESCE(users.last_seen,0), excluded.last_seen)",
                new SqlArgs { ["@id"] = userId, ["@n"] = name, ["@t"] = Time.ToUnixSeconds(seenAt) });
        }

        public static void UpsertItem(ISqlConnection c, MediaItemInfo i, DateTime now)
        {
            if (i == null || string.IsNullOrEmpty(i.Id)) return;
            c.Execute(
                "INSERT INTO items(item_id,item_type,name,series_id,series_name,season_number,episode_number,album,album_id,artist,production_year,runtime_ticks,library_id,library_name,official_rating,updated_at) " +
                "VALUES(@id,@type,@name,@sid,@sname,@season,@ep,@album,@albumId,@artist,@year,@rt,@lib,@libname,@rating,@now) " +
                "ON CONFLICT(item_id) DO UPDATE SET item_type=excluded.item_type,name=excluded.name,series_id=excluded.series_id,series_name=excluded.series_name," +
                "season_number=excluded.season_number,episode_number=excluded.episode_number,album=excluded.album,album_id=excluded.album_id,artist=excluded.artist," +
                "production_year=excluded.production_year,runtime_ticks=COALESCE(excluded.runtime_ticks,items.runtime_ticks),library_id=COALESCE(excluded.library_id,items.library_id)," +
                "library_name=COALESCE(excluded.library_name,items.library_name),official_rating=excluded.official_rating,updated_at=excluded.updated_at",
                new SqlArgs
                {
                    ["@id"] = i.Id,
                    ["@type"] = i.Type,
                    ["@name"] = i.Name,
                    ["@sid"] = i.SeriesId,
                    ["@sname"] = i.SeriesName,
                    ["@season"] = i.SeasonNumber,
                    ["@ep"] = i.EpisodeNumber,
                    ["@album"] = i.Album,
                    ["@albumId"] = i.AlbumId,
                    ["@artist"] = i.AlbumArtist ?? i.Artists?.FirstOrDefault(),
                    ["@year"] = i.ProductionYear,
                    ["@rt"] = i.RuntimeTicks,
                    ["@lib"] = i.LibraryId,
                    ["@libname"] = i.LibraryName,
                    ["@rating"] = i.OfficialRating,
                    ["@now"] = Time.ToUnixSeconds(now),
                });

            var idArg = new SqlArgs { ["@id"] = i.Id };
            c.Execute("DELETE FROM item_genres WHERE item_id=@id", idArg);
            foreach (var g in Distinct(i.Genres))
            {
                c.Execute("INSERT OR IGNORE INTO item_genres(item_id,genre) VALUES(@id,@g)", new SqlArgs { ["@id"] = i.Id, ["@g"] = g });
            }

            // Cast is stored against the series for episodes (servers model regular cast at series level).
            var peopleKey = string.IsNullOrEmpty(i.SeriesId) ? i.Id : i.SeriesId;
            if (Distinct(i.Actors).Any() || Distinct(i.Directors).Any() || peopleKey == i.Id) c.Execute("DELETE FROM item_people WHERE item_id=@id", new SqlArgs { ["@id"] = peopleKey });
            foreach (var p in Distinct(i.Actors).Take(15))
            {
                c.Execute("INSERT OR IGNORE INTO item_people(item_id,person,role) VALUES(@id,@p,'Actor')", new SqlArgs { ["@id"] = peopleKey, ["@p"] = p });
            }

            foreach (var p in Distinct(i.Directors).Take(5))
            {
                c.Execute("INSERT OR IGNORE INTO item_people(item_id,person,role) VALUES(@id,@p,'Director')", new SqlArgs { ["@id"] = peopleKey, ["@p"] = p });
            }

            // Series / album roll-ups get their own item rows so names resolve even after deletion.
            if (!string.IsNullOrEmpty(i.SeriesId))
            {
                c.Execute(
                    "INSERT INTO items(item_id,item_type,name,library_id,library_name,updated_at) VALUES(@id,'Series',@n,@lib,@libname,@now) " +
                    "ON CONFLICT(item_id) DO UPDATE SET name=COALESCE(excluded.name,items.name),updated_at=excluded.updated_at",
                    new SqlArgs { ["@id"] = i.SeriesId, ["@n"] = i.SeriesName, ["@lib"] = i.LibraryId, ["@libname"] = i.LibraryName, ["@now"] = Time.ToUnixSeconds(now) });
                foreach (var g in Distinct(i.Genres))
                {
                    c.Execute("INSERT OR IGNORE INTO item_genres(item_id,genre) VALUES(@id,@g)", new SqlArgs { ["@id"] = i.SeriesId, ["@g"] = g });
                }
            }
        }

        private static IEnumerable<string> Distinct(IEnumerable<string> values) =>
            (values ?? Enumerable.Empty<string>()).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase);

        // ------------------------------------------------------------------ activity
        public static void InsertActivity(ISqlConnection c, DateTime ts, string kind, string userId, string itemId, string itemType, long? sessionId, string title, string detail)
        {
            c.Execute(
                "INSERT INTO activity(ts,kind,user_id,item_id,item_type,session_id,title,detail) VALUES(@ts,@k,@u,@i,@t,@s,@title,@d)",
                new SqlArgs { ["@ts"] = Time.ToUnixSeconds(ts), ["@k"] = kind, ["@u"] = userId, ["@i"] = itemId, ["@t"] = itemType, ["@s"] = sessionId, ["@title"] = title, ["@d"] = detail });
        }

        // ------------------------------------------------------------------ library
        public static void UpsertLibraryItem(ISqlConnection c, MediaItemInfo i, long scanId)
        {
            c.Execute(
                "INSERT INTO library_items(item_id,item_type,name,library_id,library_name,series_id,series_name,season_number,episode_number,album,album_id,album_artist," +
                "production_year,premiere_date,official_rating,genres,runtime_ticks,size_bytes,container,video_codec,audio_codec,width,height,video_range,audio_language," +
                "bitrate,date_added,played_users,scan_id) VALUES(@id,@type,@name,@lib,@libname,@sid,@sname,@season,@ep,@album,@albumId,@aartist,@year,@premiere,@rating," +
                "@genres,@rt,@size,@container,@vc,@ac,@w,@h,@range,@lang,@br,@added,@played,@scan) " +
                "ON CONFLICT(item_id) DO UPDATE SET item_type=excluded.item_type,name=excluded.name,library_id=excluded.library_id,library_name=excluded.library_name," +
                "series_id=excluded.series_id,series_name=excluded.series_name,season_number=excluded.season_number,episode_number=excluded.episode_number,album=excluded.album," +
                "album_id=excluded.album_id,album_artist=excluded.album_artist,production_year=excluded.production_year,premiere_date=excluded.premiere_date," +
                "official_rating=excluded.official_rating,genres=excluded.genres,runtime_ticks=excluded.runtime_ticks,size_bytes=excluded.size_bytes,container=excluded.container," +
                "video_codec=excluded.video_codec,audio_codec=excluded.audio_codec,width=excluded.width,height=excluded.height,video_range=excluded.video_range," +
                "audio_language=excluded.audio_language,bitrate=excluded.bitrate,date_added=COALESCE(excluded.date_added,library_items.date_added)," +
                "played_users=COALESCE(excluded.played_users,library_items.played_users),scan_id=excluded.scan_id",
                new SqlArgs
                {
                    ["@id"] = i.Id,
                    ["@type"] = i.Type,
                    ["@name"] = i.Name,
                    ["@lib"] = i.LibraryId,
                    ["@libname"] = i.LibraryName,
                    ["@sid"] = i.SeriesId,
                    ["@sname"] = i.SeriesName,
                    ["@season"] = i.SeasonNumber,
                    ["@ep"] = i.EpisodeNumber,
                    ["@album"] = i.Album,
                    ["@albumId"] = i.AlbumId,
                    ["@aartist"] = i.AlbumArtist ?? i.Artists?.FirstOrDefault(),
                    ["@year"] = i.ProductionYear,
                    ["@premiere"] = Time.ToUnixSeconds(i.PremiereDate),
                    ["@rating"] = i.OfficialRating,
                    ["@genres"] = i.Genres != null && i.Genres.Length > 0 ? string.Join("|", Distinct(i.Genres)) : null,
                    ["@rt"] = i.RuntimeTicks,
                    ["@size"] = i.SizeBytes,
                    ["@container"] = Lower(i.Container),
                    ["@vc"] = Lower(i.VideoCodec),
                    ["@ac"] = Lower(i.AudioCodec),
                    ["@w"] = i.Width,
                    ["@h"] = i.Height,
                    ["@range"] = i.VideoRange,
                    ["@lang"] = Lower(i.AudioLanguage),
                    ["@br"] = i.Bitrate,
                    ["@added"] = Time.ToUnixSeconds(i.DateAdded),
                    ["@played"] = i.PlayedUserCount,
                    ["@scan"] = scanId,
                });

            var idArg = new SqlArgs { ["@id"] = i.Id };
            c.Execute("DELETE FROM library_item_genres WHERE item_id=@id", idArg);
            foreach (var g in Distinct(i.Genres))
            {
                c.Execute("INSERT OR IGNORE INTO library_item_genres(item_id,genre) VALUES(@id,@g)", new SqlArgs { ["@id"] = i.Id, ["@g"] = g });
            }
        }

        public static void DeleteLibraryItem(ISqlConnection c, string itemId)
        {
            var a = new SqlArgs { ["@id"] = itemId };
            c.Execute("DELETE FROM library_item_genres WHERE item_id=@id", a);
            c.Execute("DELETE FROM library_items WHERE item_id=@id", a);
        }

        /// <summary>Removes catalogue rows not seen by the completed full scan <paramref name="scanId"/>.</summary>
        public static int PruneLibrary(ISqlConnection c, long scanId)
        {
            var a = new SqlArgs { ["@s"] = scanId };
            c.Execute("DELETE FROM library_item_genres WHERE item_id IN (SELECT item_id FROM library_items WHERE scan_id <> @s)", a);
            return c.Execute("DELETE FROM library_items WHERE scan_id <> @s", a);
        }

        /// <summary>Records today's totals per library and item type from the current catalogue.</summary>
        public static int WriteSnapshot(ISqlConnection c, DateTime nowUtc)
        {
            var day = Time.ToUnixSeconds(nowUtc.Date) / 86400;
            var a = new SqlArgs { ["@day"] = day, ["@now"] = Time.ToUnixSeconds(nowUtc) };
            c.Execute("DELETE FROM library_snapshots WHERE snapshot_day=@day", a);
            return c.Execute(
                "INSERT INTO library_snapshots(snapshot_day,library_id,library_name,item_type,item_count,size_bytes,runtime_ticks,taken_at) " +
                "SELECT @day, COALESCE(library_id,''), MAX(library_name), item_type, COUNT(*), COALESCE(SUM(size_bytes),0), COALESCE(SUM(runtime_ticks),0), @now " +
                "FROM library_items GROUP BY COALESCE(library_id,''), item_type", a);
        }

        private static string Lower(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().ToLowerInvariant();

        // ------------------------------------------------------------------ aggregates & maintenance
        /// <summary>
        /// Rebuilds hourly aggregates for every hour that still has raw session data. Hours whose raw
        /// sessions were purged by retention keep their existing aggregate rows.
        /// </summary>
        public static int RebuildAggregates(ISqlConnection c)
        {
            c.Execute("DELETE FROM hourly_aggregates WHERE hour >= (SELECT COALESCE(MIN(started_at),9223372036854775807)/3600 FROM playback_sessions)");
            return c.Execute(
                "INSERT INTO hourly_aggregates(hour,user_id,item_type,plays,completed,play_seconds) " +
                "SELECT started_at/3600, user_id, COALESCE(item_type,'Unknown'), COUNT(*), SUM(completed), SUM(play_seconds) " +
                "FROM playback_sessions WHERE state='closed' GROUP BY started_at/3600, user_id, COALESCE(item_type,'Unknown')");
        }

        public sealed class PurgeResult
        {
            public int Sessions { get; set; }

            public int Activity { get; set; }

            public int Snapshots { get; set; }
        }

        /// <summary>Applies the configured retention periods. A value of 0 days keeps data forever.</summary>
        public static PurgeResult ApplyRetention(ISqlConnection c, MediaStatsSettings s, DateTime nowUtc)
        {
            var r = new PurgeResult();
            var now = Time.ToUnixSeconds(nowUtc);
            if (s.SessionRetentionDays > 0)
            {
                // Make sure the roll-up is complete before raw rows disappear.
                RebuildAggregates(c);
                // Hour-aligned so an hour is either entirely raw or entirely aggregated.
                var cutoff = new SqlArgs { ["@c"] = (now - (s.SessionRetentionDays * 86400L)) / 3600 * 3600 };
                c.Execute("DELETE FROM activity WHERE session_id IN (SELECT id FROM playback_sessions WHERE state='closed' AND started_at < @c)", cutoff);
                r.Sessions = c.Execute("DELETE FROM playback_sessions WHERE state='closed' AND started_at < @c", cutoff);
                if (r.Sessions > 0) StatsDatabase.SetMeta(c, "sessions_purged_before", cutoff["@c"].ToString());
            }

            if (s.ActivityRetentionDays > 0)
            {
                r.Activity = c.Execute("DELETE FROM activity WHERE ts < @c", new SqlArgs { ["@c"] = now - (s.ActivityRetentionDays * 86400L) });
            }

            if (s.SnapshotRetentionDays > 0)
            {
                r.Snapshots = c.Execute("DELETE FROM library_snapshots WHERE snapshot_day < @d", new SqlArgs { ["@d"] = (now / 86400) - s.SnapshotRetentionDays });
            }

            return r;
        }

        /// <summary>Deletes all collected history. Library catalogue is kept (it is re-derived from the server).</summary>
        public static void ClearHistory(ISqlConnection c, DateTime nowUtc)
        {
            c.Execute("DELETE FROM activity; DELETE FROM playback_sessions; DELETE FROM hourly_aggregates; DELETE FROM library_snapshots; DELETE FROM item_people; DELETE FROM item_genres; DELETE FROM items; DELETE FROM users;");
            c.Execute("DELETE FROM meta WHERE key IN ('sessions_purged_before')");
            StatsDatabase.SetMeta(c, "collection_started_at", Time.ToUnixSeconds(nowUtc).ToString(CultureInfo.InvariantCulture));
        }
    }
}
