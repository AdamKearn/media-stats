using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MediaStats.Core.Data;
using MediaStats.Core.Model;

namespace MediaStats.Core.Analytics
{
    /// <summary>Thrown for invalid client input; the API layer maps it to HTTP 400.</summary>
    public sealed class BadRequestException : Exception
    {
        public BadRequestException(string message) : base(message)
        {
        }
    }

    /// <summary>
    /// A validated, half-open time range [From, To) in UTC unix seconds, plus the viewer's UTC offset
    /// (minutes) used to bucket days and hours in the viewer's local time.
    /// </summary>
    public sealed class StatsQuery
    {
        public const long MaxSpanSeconds = 25L * 366 * 86400;

        public long From { get; private set; }

        public long To { get; private set; }

        public int TzOffsetMinutes { get; private set; }

        public long TzOffsetSeconds => TzOffsetMinutes * 60L;

        public bool AllTime { get; private set; }

        public string UserId { get; set; }

        public string ItemType { get; set; }

        public long Span => To - From;

        public static StatsQuery Parse(IDictionary<string, string> q, long nowUnix)
        {
            var r = new StatsQuery();
            r.TzOffsetMinutes = (int)Clamp(GetLong(q, "tz", 0), -14 * 60, 14 * 60);
            var from = GetLong(q, "from", -1);
            var to = GetLong(q, "to", -1);
            if (from < 0 && to < 0)
            {
                // Default: last 30 days.
                to = nowUnix;
                from = nowUnix - (30 * 86400);
            }

            if (to < 0) to = nowUnix;
            if (from < 0) from = 0;
            if (from == 0) r.AllTime = true;
            if (to <= from) throw new BadRequestException("'to' must be after 'from'.");
            if (to > nowUnix + (2 * 86400)) to = nowUnix + (2 * 86400);
            if (!r.AllTime && to - from > MaxSpanSeconds) throw new BadRequestException("Date range is too large.");
            r.From = from;
            r.To = to;
            r.UserId = Ids.Normalise(Get(q, "userId"));
            var type = Get(q, "type");
            if (!string.IsNullOrEmpty(type))
            {
                if (!type.All(char.IsLetter) || type.Length > 32) throw new BadRequestException("Invalid item type.");
                r.ItemType = type;
            }

            return r;
        }

        /// <summary>The previous period of equal length, or null for all-time ranges.</summary>
        public StatsQuery Previous()
        {
            if (AllTime) return null;
            var p = (StatsQuery)MemberwiseClone();
            p.To = From;
            p.From = From - Span;
            return p;
        }

        public StatsQuery WithRange(long from, long to)
        {
            var p = (StatsQuery)MemberwiseClone();
            p.From = from;
            p.To = to;
            return p;
        }

        public string CacheKey(string name) => string.Join("|", name, From, To, TzOffsetMinutes, UserId, ItemType);

        /// <summary>
        /// Builds the WHERE clause for playback_sessions aliased as <paramref name="a"/>, including range,
        /// optional user/type filters and privacy exclusions. Every value is parameterised.
        /// </summary>
        public string Where(SqlArgs args, MediaStatsSettings settings, string a = "s", bool applyType = true)
        {
            args["@from"] = From;
            args["@to"] = To;
            args["@tz"] = TzOffsetSeconds;
            var sb = new List<string> { a + ".started_at >= @from", a + ".started_at < @to" };
            if (UserId != null)
            {
                args["@user"] = UserId;
                sb.Add(a + ".user_id = @user");
            }

            if (applyType && ItemType != null)
            {
                args["@itype"] = ItemType;
                sb.Add(a + ".item_type = @itype");
            }

            sb.AddRange(Exclusions(args, settings, a));
            return " WHERE " + string.Join(" AND ", sb) + " ";
        }

        public static IEnumerable<string> Exclusions(SqlArgs args, MediaStatsSettings settings, string a)
        {
            if (settings.ExcludedUserIds.Length > 0)
            {
                yield return a + ".user_id NOT IN (" + InList(args, "@xu", settings.ExcludedUserIds) + ")";
            }

            if (settings.ExcludedLibraryIds.Length > 0)
            {
                yield return "COALESCE(" + a + ".library_id,'') NOT IN (" + InList(args, "@xl", settings.ExcludedLibraryIds) + ")";
            }
        }

        public static string InList(SqlArgs args, string prefix, IEnumerable<string> values)
        {
            var names = new List<string>();
            var i = 0;
            foreach (var v in values)
            {
                var n = prefix + i.ToString(CultureInfo.InvariantCulture);
                args[n] = v;
                names.Add(n);
                i++;
            }

            return names.Count == 0 ? "NULL" : string.Join(",", names);
        }

        public static string Get(IDictionary<string, string> q, string key) => q != null && q.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;

        public static long GetLong(IDictionary<string, string> q, string key, long dflt)
        {
            var s = Get(q, key);
            if (s == null) return dflt;
            if (!long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)) throw new BadRequestException("Invalid value for '" + key + "'.");
            return v;
        }

        public static int GetInt(IDictionary<string, string> q, string key, int dflt, int min, int max) => (int)Clamp(GetLong(q, key, dflt), min, max);

        public static long Clamp(long v, long lo, long hi) => v < lo ? lo : v > hi ? hi : v;

        public static string OneOf(IDictionary<string, string> q, string key, string dflt, params string[] allowed)
        {
            var v = Get(q, key);
            if (v == null) return dflt;
            var m = allowed.FirstOrDefault(a => string.Equals(a, v, StringComparison.OrdinalIgnoreCase));
            if (m == null) throw new BadRequestException("Invalid value for '" + key + "'. Allowed: " + string.Join(", ", allowed));
            return m;
        }
    }
}
