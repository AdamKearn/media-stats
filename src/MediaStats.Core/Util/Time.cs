using System;

namespace MediaStats.Core.Util
{
    public interface IClock
    {
        DateTime UtcNow { get; }
    }

    public sealed class SystemClock : IClock
    {
        public static readonly SystemClock Instance = new SystemClock();

        public DateTime UtcNow => DateTime.UtcNow;
    }

    public static class Time
    {
        public const long TicksPerSecond = TimeSpan.TicksPerSecond;

        public static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public static long ToUnixSeconds(DateTime dt)
        {
            if (dt.Kind == DateTimeKind.Local) dt = dt.ToUniversalTime();
            return (long)Math.Floor((dt - Epoch).TotalSeconds);
        }

        public static long? ToUnixSeconds(DateTime? dt) => dt.HasValue && dt.Value > DateTime.MinValue.AddDays(1) ? ToUnixSeconds(dt.Value) : (long?)null;

        public static DateTime FromUnixSeconds(long s) => Epoch.AddSeconds(s);

        public static double TicksToSeconds(long ticks) => ticks / (double)TicksPerSecond;
    }
}
