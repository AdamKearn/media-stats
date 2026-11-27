using System;
using System.Globalization;
using System.IO;
using System.Threading;
using MediaStats.Core.Util;

namespace MediaStats.Core.Data
{
    /// <summary>
    /// Owns the MediaStats SQLite database: location, migrations and connection lifetime.
    /// Writes are serialised in-process; reads run concurrently thanks to WAL mode.
    /// </summary>
    public sealed class StatsDatabase
    {
        public const string FileName = "mediastats.db";

        private readonly ISqliteProvider _provider;
        private readonly object _writeLock = new object();
        private readonly IStatsLogger _log;
        private int _migrated;

        public StatsDatabase(ISqliteProvider provider, string directory, IStatsLogger log)
        {
            _provider = provider ?? throw new ArgumentNullException(nameof(provider));
            _log = log ?? NullLogger.Instance;
            Directory.CreateDirectory(directory);
            DirectoryPath = Path.GetFullPath(directory);
            FilePath = Path.Combine(DirectoryPath, FileName);
        }

        public string DirectoryPath { get; }

        public string FilePath { get; }

        public string ProviderName => _provider.Name;

        public int SchemaVersion { get; private set; }

        public void Initialise() => Initialise(DateTime.UtcNow);

        public void Initialise(DateTime nowUtc)
        {
            using (var c = OpenRaw())
            {
                c.Execute("PRAGMA journal_mode=WAL;");
                var version = (int)c.ScalarLong("PRAGMA user_version;");
                for (var v = version; v < Schema.Migrations.Length; v++)
                {
                    _log.Info("MediaStats: applying database migration " + (v + 1));
                    var target = v + 1;
                    c.InTransaction(() =>
                    {
                        c.Execute(Schema.Migrations[v]);
                        c.Execute("PRAGMA user_version = " + target.ToString(CultureInfo.InvariantCulture) + ";");
                    });
                }

                SchemaVersion = (int)c.ScalarLong("PRAGMA user_version;");
                if (string.IsNullOrEmpty(GetMeta(c, "collection_started_at")))
                {
                    SetMeta(c, "collection_started_at", Time.ToUnixSeconds(nowUtc).ToString(CultureInfo.InvariantCulture));
                }
            }

            Interlocked.Exchange(ref _migrated, 1);
        }

        private ISqlConnection OpenRaw()
        {
            var c = _provider.Open(FilePath);
            c.Execute("PRAGMA synchronous=NORMAL; PRAGMA temp_store=MEMORY; PRAGMA foreign_keys=OFF;");
            return c;
        }

        public T Read<T>(Func<ISqlConnection, T> work)
        {
            EnsureInitialised();
            using (var c = OpenRaw())
            {
                return work(c);
            }
        }

        public void Write(Action<ISqlConnection> work, bool transaction = true)
        {
            EnsureInitialised();
            lock (_writeLock)
            {
                using (var c = OpenRaw())
                {
                    if (transaction) c.InTransaction(() => work(c));
                    else work(c);
                }
            }
        }

        public T Write<T>(Func<ISqlConnection, T> work)
        {
            T result = default;
            Write(c => { result = work(c); });
            return result;
        }

        private void EnsureInitialised()
        {
            if (Volatile.Read(ref _migrated) == 0) throw new InvalidOperationException("Database has not been initialised.");
        }

        public long FileSizeBytes
        {
            get
            {
                long total = 0;
                foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
                {
                    var f = new FileInfo(FilePath + suffix);
                    if (f.Exists) total += f.Length;
                }

                return total;
            }
        }

        public static string GetMeta(ISqlConnection c, string key)
        {
            var v = c.Scalar("SELECT value FROM meta WHERE key=@k", new SqlArgs { ["@k"] = key });
            return v as string;
        }

        public static void SetMeta(ISqlConnection c, string key, string value)
        {
            c.Execute("INSERT INTO meta(key,value) VALUES(@k,@v) ON CONFLICT(key) DO UPDATE SET value=excluded.value", new SqlArgs { ["@k"] = key, ["@v"] = value });
        }

        public string GetMeta(string key) => Read(c => GetMeta(c, key));

        public void SetMeta(string key, string value) => Write(c => SetMeta(c, key, value), transaction: false);

        public long? GetMetaLong(string key)
        {
            var s = GetMeta(key);
            return long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : (long?)null;
        }

        /// <summary>Writes a consistent copy of the database to <paramref name="destinationPath"/> (VACUUM INTO).</summary>
        public void BackupTo(string destinationPath)
        {
            if (File.Exists(destinationPath)) File.Delete(destinationPath);
            Read(c => c.Execute("VACUUM INTO @p", new SqlArgs { ["@p"] = destinationPath }));
        }

        public void Vacuum()
        {
            Write(c =>
            {
                c.Execute("PRAGMA wal_checkpoint(TRUNCATE);");
                c.Execute("VACUUM;");
                c.Execute("PRAGMA optimize;");
            }, transaction: false);
        }
    }
}
