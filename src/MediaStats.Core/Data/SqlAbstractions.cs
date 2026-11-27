using System;
using System.Collections.Generic;

namespace MediaStats.Core.Data
{
    /// <summary>
    /// Minimal SQLite access abstraction. Each host supplies an implementation backed by
    /// whatever SQLite engine is reliably available in that host process.
    /// All SQL in MediaStats is parameterised through <see cref="SqlArgs"/>; values are never
    /// concatenated into SQL text.
    /// </summary>
    public interface ISqliteProvider
    {
        string Name { get; }

        ISqlConnection Open(string databasePath);
    }

    public interface ISqlConnection : IDisposable
    {
        int Execute(string sql, SqlArgs args = null);

        object Scalar(string sql, SqlArgs args = null);

        void Query(string sql, SqlArgs args, Action<ISqlRow> onRow);
    }

    public interface ISqlRow
    {
        int FieldCount { get; }

        string GetName(int ordinal);

        bool IsNull(int ordinal);

        long GetInt64(int ordinal);

        double GetDouble(int ordinal);

        string GetString(int ordinal);
    }

    /// <summary>Named SQL parameters. Keys include the prefix, e.g. "@userId".</summary>
    public sealed class SqlArgs : Dictionary<string, object>
    {
        public SqlArgs() : base(StringComparer.Ordinal)
        {
        }

        public SqlArgs Add2(string name, object value)
        {
            this[name] = value;
            return this;
        }

        /// <summary>Normalises CLR values to the SQLite storage classes we bind.</summary>
        public static object Normalise(object value)
        {
            switch (value)
            {
                case null: return null;
                case bool b: return b ? 1L : 0L;
                case int i: return (long)i;
                case long l: return l;
                case short s: return (long)s;
                case byte by: return (long)by;
                case uint ui: return (long)ui;
                case float f: return (double)f;
                case double d: return d;
                case decimal m: return (double)m;
                case DateTime dt: return Util.Time.ToUnixSeconds(dt);
                case DateTimeOffset dto: return dto.ToUnixTimeSeconds();
                case Guid g: return g.ToString("N");
                case string str: return str;
                case Enum e: return e.ToString();
                default: return value.ToString();
            }
        }
    }

    public static class SqlConnectionExtensions
    {
        public static List<T> QueryList<T>(this ISqlConnection c, string sql, SqlArgs args, Func<ISqlRow, T> map)
        {
            var list = new List<T>();
            c.Query(sql, args, r => list.Add(map(r)));
            return list;
        }

        public static long ScalarLong(this ISqlConnection c, string sql, SqlArgs args = null)
        {
            var v = c.Scalar(sql, args);
            if (v == null || v is DBNull) return 0;
            return Convert.ToInt64(v, System.Globalization.CultureInfo.InvariantCulture);
        }

        public static double ScalarDouble(this ISqlConnection c, string sql, SqlArgs args = null)
        {
            var v = c.Scalar(sql, args);
            if (v == null || v is DBNull) return 0;
            return Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>Runs <paramref name="work"/> inside an IMMEDIATE transaction.</summary>
        public static void InTransaction(this ISqlConnection c, Action work)
        {
            c.Execute("BEGIN IMMEDIATE");
            try
            {
                work();
                c.Execute("COMMIT");
            }
            catch
            {
                try { c.Execute("ROLLBACK"); } catch { /* connection may already be rolled back */ }
                throw;
            }
        }

        public static string Str(this ISqlRow r, int i) => r.IsNull(i) ? null : r.GetString(i);

        public static long Long(this ISqlRow r, int i) => r.IsNull(i) ? 0 : r.GetInt64(i);

        public static long? LongN(this ISqlRow r, int i) => r.IsNull(i) ? (long?)null : r.GetInt64(i);

        public static double Dbl(this ISqlRow r, int i) => r.IsNull(i) ? 0 : r.GetDouble(i);

        public static bool Bool(this ISqlRow r, int i) => !r.IsNull(i) && r.GetInt64(i) != 0;
    }
}
