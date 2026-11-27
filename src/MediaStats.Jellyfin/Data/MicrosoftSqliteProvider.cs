using System;
using MediaStats.Core.Data;
using Microsoft.Data.Sqlite;

namespace MediaStats.Jellyfin.Data
{
    /// <summary>
    /// SQLite provider backed by Microsoft.Data.Sqlite, which the Jellyfin server already ships and
    /// initialises (via its EF Core SQLite provider). MediaStats references it compile-time only.
    /// </summary>
    public sealed class MicrosoftSqliteProvider : ISqliteProvider
    {
        public string Name => "Microsoft.Data.Sqlite";

        public ISqlConnection Open(string databasePath)
        {
            var csb = new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Cache = SqliteCacheMode.Private,
                Pooling = true,
                DefaultTimeout = 30,
            };
            var conn = new SqliteConnection(csb.ToString());
            conn.Open();
            return new Connection(conn);
        }

        private sealed class Connection : ISqlConnection
        {
            private readonly SqliteConnection _c;

            public Connection(SqliteConnection c)
            {
                _c = c;
                using (var cmd = _c.CreateCommand())
                {
                    cmd.CommandText = "PRAGMA busy_timeout=10000;";
                    cmd.ExecuteNonQuery();
                }
            }

            private SqliteCommand Cmd(string sql, SqlArgs args)
            {
                var cmd = _c.CreateCommand();
                cmd.CommandText = sql;
                if (args != null)
                {
                    foreach (var kv in args)
                    {
                        // Microsoft.Data.Sqlite requires every declared parameter to be bound; unused extras are harmless.
                        cmd.Parameters.AddWithValue(kv.Key, SqlArgs.Normalise(kv.Value) ?? DBNull.Value);
                    }
                }

                return cmd;
            }

            public int Execute(string sql, SqlArgs args = null)
            {
                using (var cmd = Cmd(sql, args)) return cmd.ExecuteNonQuery();
            }

            public object Scalar(string sql, SqlArgs args = null)
            {
                using (var cmd = Cmd(sql, args))
                {
                    var v = cmd.ExecuteScalar();
                    return v is DBNull ? null : v;
                }
            }

            public void Query(string sql, SqlArgs args, Action<ISqlRow> onRow)
            {
                using (var cmd = Cmd(sql, args))
                using (var reader = cmd.ExecuteReader())
                {
                    var row = new Row(reader);
                    do
                    {
                        while (reader.Read()) onRow(row);
                    }
                    while (reader.NextResult());
                }
            }

            public void Dispose() => _c.Dispose();
        }

        private sealed class Row : ISqlRow
        {
            private readonly SqliteDataReader _r;

            public Row(SqliteDataReader r) { _r = r; }

            public int FieldCount => _r.FieldCount;

            public string GetName(int ordinal) => _r.GetName(ordinal);

            public bool IsNull(int ordinal) => _r.IsDBNull(ordinal);

            public long GetInt64(int ordinal) => _r.GetInt64(ordinal);

            public double GetDouble(int ordinal) => _r.GetDouble(ordinal);

            public string GetString(int ordinal) => Convert.ToString(_r.GetValue(ordinal), System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
