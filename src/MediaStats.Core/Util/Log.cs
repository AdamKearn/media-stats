using System;

namespace MediaStats.Core.Util
{
    /// <summary>Logging abstraction bridged to each host's logger.</summary>
    public interface IStatsLogger
    {
        void Debug(string message);

        void Info(string message);

        void Warn(string message);

        void Error(string message, Exception ex = null);
    }

    public sealed class NullLogger : IStatsLogger
    {
        public static readonly NullLogger Instance = new NullLogger();

        public void Debug(string message) { }

        public void Info(string message) { }

        public void Warn(string message) { }

        public void Error(string message, Exception ex = null) { }
    }
}
