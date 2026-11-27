using System;
using System.Collections.Generic;
using System.Linq;
using MediaStats.Core.Data;
using MediaStats.Core.Model;
using MediaStats.Core.Util;

namespace MediaStats.Core.Analytics
{
    public sealed partial class StatsService
    {
        public Dictionary<string, object> Playback(StatsQuery q) => Cached(q.CacheKey("playback"), () => _db.Read(c =>
        {
            var a = new SqlArgs();
            var w = q.Where(a, S);
            var d = new Dictionary<string, object>();

            d["methods"] = c.QueryList("SELECT COALESCE(play_method,'Unknown'), COUNT(*), COALESCE(SUM(play_seconds),0) FROM playback_sessions s" + w + " GROUP BY 1 ORDER BY 2 DESC", a, r => new Dictionary<string, object>
            {
                ["name"] = r.Str(0), ["plays"] = r.Long(1), ["seconds"] = r.Dbl(2),
            });

            c.Query(
                "SELECT COUNT(*), SUM(play_method IS NOT NULL), SUM(is_transcode), SUM(is_transcode=1 AND video_direct=0), SUM(is_transcode=1 AND video_direct=1 AND audio_direct=0), SUM(hw_accel IS NOT NULL AND is_transcode=1)" +
                " FROM playback_sessions s" + w,
                a,
                r =>
                {
                    var known = r.Long(1);
                    d["totals"] = new Dictionary<string, object>
                    {
                        ["sessions"] = r.Long(0),
                        ["knownMethod"] = known,
                        ["transcodes"] = r.Long(2),
                        ["transcodePct"] = known > 0 ? Math.Round(r.Long(2) * 100.0 / known, 1) : (object)null,
                        ["videoTranscodes"] = r.Long(3),
                        ["audioOnlyTranscodes"] = r.Long(4),
                        ["hardwareTranscodes"] = r.Long(5),
                    };
                });

            // Transcode reasons are stored comma-separated; count per reason.
            var reasons = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            c.Query("SELECT transcode_reasons FROM playback_sessions s" + w + " AND transcode_reasons IS NOT NULL", a, r =>
            {
                foreach (var x in r.Str(0).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var k = x.Trim();
                    reasons[k] = reasons.TryGetValue(k, out var n) ? n + 1 : 1;
                }
            });
            d["transcodeReasons"] = reasons.OrderByDescending(kv => kv.Value).Take(12).Select(kv => new Dictionary<string, object> { ["name"] = kv.Key, ["plays"] = kv.Value }).ToList();

            var mostTranscoded = c.QueryList("SELECT s.item_id, COUNT(*), COALESCE(SUM(play_seconds),0), COUNT(DISTINCT user_id), 0, 0, MAX(started_at) FROM playback_sessions s" + w + " AND is_transcode=1 GROUP BY s.item_id ORDER BY 2 DESC LIMIT 10", a, r => new Dictionary<string, object>
            {
                ["id"] = r.Str(0), ["plays"] = r.Long(1), ["seconds"] = r.Dbl(2), ["viewers"] = r.Long(3), ["lastPlayed"] = r.Long(6),
            });
            AttachItemNames(c, mostTranscoded);
            d["mostTranscoded"] = mostTranscoded;

            List<Dictionary<string, object>> G(string expr, string extraWhere = "", int limit = 10) => c.QueryList(
                "SELECT " + expr + " k, COUNT(*), COALESCE(SUM(play_seconds),0), SUM(is_transcode) FROM playback_sessions s" + w + extraWhere + " GROUP BY k ORDER BY 2 DESC LIMIT " + limit,
                a,
                r => new Dictionary<string, object> { ["name"] = r.Str(0) ?? "Unknown", ["plays"] = r.Long(1), ["seconds"] = r.Dbl(2), ["transcodes"] = r.Long(3) });

            var videoTypes = " AND s.item_type IN ('Movie','Episode','MusicVideo','Video','TvChannel','Recording','Trailer')";
            d["sourceResolution"] = G(Resolution("source_width", "source_height"), videoTypes);
            d["deliveredResolution"] = G("CASE WHEN is_transcode=1 AND video_direct=0 AND transcode_height IS NOT NULL THEN " + Resolution("NULL", "transcode_height") + " ELSE " + Resolution("source_width", "source_height") + " END", videoTypes);
            d["dynamicRange"] = G("CASE WHEN video_range IS NULL THEN 'Unknown' WHEN UPPER(video_range)='SDR' THEN 'SDR' ELSE 'HDR' END", videoTypes);
            d["videoRangeDetail"] = G("COALESCE(video_range,'Unknown')", videoTypes);
            d["sourceVideoCodec"] = G("COALESCE(source_video_codec,'Unknown')", videoTypes);
            d["sourceAudioCodec"] = G("COALESCE(source_audio_codec,'Unknown')");
            d["transcodeVideoCodec"] = G("COALESCE(transcode_video_codec,'Unknown')", " AND is_transcode=1 AND video_direct=0");
            d["hardwareAcceleration"] = G("COALESCE(hw_accel,'Software / unknown')", " AND is_transcode=1");
            d["bitrate"] = G(
                "CASE WHEN source_bitrate IS NULL OR source_bitrate <= 0 THEN 'Unknown' WHEN source_bitrate < 4000000 THEN '< 4 Mbps' WHEN source_bitrate < 10000000 THEN '4–10 Mbps' " +
                "WHEN source_bitrate < 20000000 THEN '10–20 Mbps' WHEN source_bitrate < 40000000 THEN '20–40 Mbps' ELSE '40+ Mbps' END",
                videoTypes);

            d["clients"] = GroupBy(c, q, "client", 15);
            d["devices"] = GroupBy(c, q, "device_name", 15);
            d["appVersions"] = GroupBy(c, q, "app_version", 10);

            // Browser vs native app: inferred from the client name the server reports (e.g. "Jellyfin Web", "Emby Web").
            d["platformKind"] = c.QueryList(
                "SELECT CASE WHEN client IS NULL THEN 'Unknown' WHEN LOWER(client) LIKE '%web%' OR LOWER(client) LIKE '%browser%' THEN 'Browser' ELSE 'App' END k, COUNT(*), COALESCE(SUM(play_seconds),0)," +
                " SUM(CASE WHEN play_method IN ('DirectPlay','DirectStream') THEN 1 ELSE 0 END), SUM(play_method IS NOT NULL) FROM playback_sessions s" + w + " GROUP BY k ORDER BY 2 DESC",
                a,
                r => new Dictionary<string, object> { ["name"] = r.Str(0), ["plays"] = r.Long(1), ["seconds"] = r.Dbl(2), ["directPct"] = r.Long(4) > 0 ? Math.Round(r.Long(3) * 100.0 / r.Long(4), 1) : (object)null });

            // Daily direct vs transcode sessions for a stacked trend.
            var trend = new SortedDictionary<long, Dictionary<string, object>>();
            c.Query("SELECT (started_at+@tz)/86400 d, COALESCE(play_method,'Unknown'), COUNT(*) FROM playback_sessions s" + w + " GROUP BY d, 2", a, r =>
            {
                var day = r.Long(0);
                if (!trend.TryGetValue(day, out var p)) trend[day] = p = new Dictionary<string, object> { ["t"] = day * 86400 };
                p[r.Str(1)] = r.Long(2);
            });
            d["methodTrend"] = trend.Values.ToList();
            return d;
        }));

        /// <summary>Currently active sessions: live server state merged with MediaStats tracking state.</summary>
        public List<Dictionary<string, object>> LiveSessions(IReadOnlyList<LiveSession> live, IReadOnlyList<Collection.TrackedSession> tracked)
        {
            var settings = S;
            return live.Where(l => !string.IsNullOrEmpty(l.ItemId) && !settings.IsUserExcluded(l.UserId)).Select(l =>
            {
                var uid = Ids.Normalise(l.UserId);
                var iid = Ids.Normalise(l.ItemId);
                var t = tracked.FirstOrDefault(x => x.UserId == uid && x.ItemId == iid && (x.ServerSessionId == null || x.ServerSessionId == l.SessionId));
                return new Dictionary<string, object>
                {
                    ["sessionId"] = l.SessionId, ["userId"] = uid, ["userName"] = l.UserName, ["client"] = l.Client, ["appVersion"] = l.AppVersion, ["device"] = l.DeviceName, ["deviceType"] = l.DeviceType,
                    ["itemId"] = iid, ["itemName"] = l.ItemName, ["itemType"] = l.ItemType, ["seriesName"] = l.SeriesName, ["seriesId"] = Ids.Normalise(l.SeriesId), ["season"] = l.SeasonNumber, ["episode"] = l.EpisodeNumber,
                    ["runtimeTicks"] = l.RuntimeTicks, ["positionTicks"] = l.PositionTicks, ["isPaused"] = l.IsPaused, ["playMethod"] = l.PlayMethod, ["transcode"] = l.Transcode,
                    ["sourceVideoCodec"] = l.SourceVideoCodec, ["sourceAudioCodec"] = l.SourceAudioCodec, ["sourceHeight"] = l.SourceHeight, ["videoRange"] = l.SourceVideoRange,
                    ["startedAt"] = t != null ? Time.ToUnixSeconds(t.StartedAt) : (long?)null,
                    ["watchedSeconds"] = t != null ? Math.Round(t.PlaySeconds) : (double?)null,
                    ["lastActivity"] = l.LastActivityUtc.HasValue ? Time.ToUnixSeconds(l.LastActivityUtc.Value) : (long?)null,
                };
            }).ToList();
        }
    }
}
