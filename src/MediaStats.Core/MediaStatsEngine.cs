using System;
using System.IO;
using System.Threading;
using MediaStats.Core.Collection;
using MediaStats.Core.Data;
using MediaStats.Core.Model;
using MediaStats.Core.Platform;
using MediaStats.Core.Util;

namespace MediaStats.Core
{
    /// <summary>
    /// Composition root shared by both hosts. A host creates one engine at startup, forwards server
    /// events to <see cref="Tracker"/> / <see cref="Library"/>, and routes HTTP requests to <see cref="Api"/>.
    /// </summary>
    public sealed class MediaStatsEngine : IDisposable
    {
        /// <summary>Plugin version (major.minor.patch), taken from the built assembly so it always matches the DLL.</summary>
        public static readonly string Version = typeof(MediaStatsEngine).Assembly.GetName().Version is System.Version v ? v.ToString(3) : "unknown";

        private readonly Func<MediaStatsSettings> _getSettings;
        private readonly Action<MediaStatsSettings> _saveSettings;
        private readonly IStatsLogger _log;
        private Timer _timer;
        private int _started;

        public MediaStatsEngine(
            IMediaServerAdapter adapter,
            ISqliteProvider sqlite,
            Func<MediaStatsSettings> getSettings,
            Action<MediaStatsSettings> saveSettings,
            string defaultDataDirectory,
            IStatsLogger log,
            IClock clock = null,
            bool inlineQueue = false)
        {
            Adapter = adapter ?? throw new ArgumentNullException(nameof(adapter));
            _getSettings = getSettings ?? throw new ArgumentNullException(nameof(getSettings));
            _saveSettings = saveSettings;
            _log = log ?? NullLogger.Instance;
            Clock = clock ?? SystemClock.Instance;
            DefaultDataDirectory = defaultDataDirectory;

            var configured = Settings.DatabaseDirectory;
            var dir = string.IsNullOrWhiteSpace(configured) ? defaultDataDirectory : configured;
            Database = new StatsDatabase(sqlite, dir, _log);
            Queue = new WorkQueue(_log, inlineQueue);
            Tracker = new PlaybackTracker(Database, Queue, () => Settings, Clock, _log);
            Library = new LibraryCollector(Database, Queue, adapter, () => Settings, Clock, _log);
            Stats = new Analytics.StatsService(Database, () => Settings, Clock);
            Exports = new Export.ExportService(this);
            Missing = new Missing.MissingService(this, null);
            Tasks = new Maintenance.TaskRunner(this);
            Api = new Api.ApiRouter(this);
            Tracker.SessionClosed += _ => Stats.InvalidateCache();
            Library.LibraryChanged += () => Stats.InvalidateCache();
        }

        public IMediaServerAdapter Adapter { get; }

        public IClock Clock { get; }

        public string DefaultDataDirectory { get; }

        public StatsDatabase Database { get; }

        public WorkQueue Queue { get; }

        public PlaybackTracker Tracker { get; }

        public LibraryCollector Library { get; }

        public Analytics.StatsService Stats { get; }

        public Export.ExportService Exports { get; }

        public Missing.MissingService Missing { get; }

        public Maintenance.TaskRunner Tasks { get; }

        public Api.ApiRouter Api { get; }

        public IStatsLogger Log => _log;

        public DateTime StartedAtUtc { get; private set; }

        /// <summary>Normalised current settings.</summary>
        public MediaStatsSettings Settings => (_getSettings() ?? new MediaStatsSettings()).Normalised();

        public void SaveSettings(MediaStatsSettings settings)
        {
            if (_saveSettings == null) throw new InvalidOperationException("Settings are read-only in this host.");
            _saveSettings(settings.Normalised());
            Stats.InvalidateCache();
        }

        public void Start()
        {
            if (Interlocked.Exchange(ref _started, 1) == 1) return;
            StartedAtUtc = Clock.UtcNow;
            Database.Initialise(Clock.UtcNow);
            _log.Info("MediaStats " + Version + " started on " + Adapter.PlatformName + " using " + Database.ProviderName + " at " + Database.FilePath);
            Tracker.RecoverOnStartup();
            _timer = new Timer(_ => SafeTick(), null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15));
        }

        private void SafeTick()
        {
            try
            {
                Tracker.Tick();
            }
            catch (Exception ex)
            {
                _log.Error("MediaStats: tick failed", ex);
            }
        }

        /// <summary>Daily maintenance: retention, aggregate rebuild and database optimisation.</summary>
        public Repositories.PurgeResult RunMaintenance(bool vacuum, Action<double, string> step = null)
        {
            var settings = Settings;
            step?.Invoke(0.05, "Applying retention settings");
            var result = Database.Write(c =>
            {
                var r = Repositories.ApplyRetention(c, settings, Clock.UtcNow);
                step?.Invoke(vacuum ? 0.3 : 0.5, "Rebuilding long-term aggregates");
                Repositories.RebuildAggregates(c);
                StatsDatabase.SetMeta(c, "last_maintenance_at", Time.ToUnixSeconds(Clock.UtcNow).ToString(System.Globalization.CultureInfo.InvariantCulture));
                return r;
            });
            if (vacuum)
            {
                step?.Invoke(0.6, "Compacting the database file");
                Database.Vacuum();
            }

            Stats.InvalidateCache();
            _log.Info("MediaStats: maintenance removed " + result.Sessions + " sessions, " + result.Activity + " activity rows, " + result.Snapshots + " snapshots past retention");
            return result;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _started, 0) == 0) return;
            _timer?.Dispose();
            Missing.Dispose();
            Tracker.Shutdown();
            Queue.Flush(TimeSpan.FromSeconds(10));
            Queue.Dispose();
        }

        /// <summary>Resolves a writable temp file path inside the data directory (never exposed to clients).</summary>
        internal string TempFile(string extension)
        {
            var dir = Path.Combine(Database.DirectoryPath, "tmp");
            Directory.CreateDirectory(dir);
            foreach (var old in Directory.GetFiles(dir))
            {
                try { if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddHours(-1)) File.Delete(old); } catch { /* in use */ }
            }

            return Path.Combine(dir, Guid.NewGuid().ToString("N") + extension);
        }
    }
}
