using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.Tasks;

namespace MediaStats.Jellyfin
{
    /// <summary>
    /// Scans the library catalogue and records the daily snapshot. Runs hourly but only does work
    /// when the configured snapshot interval has elapsed (or when triggered manually).
    /// </summary>
    public sealed class LibrarySnapshotTask : IScheduledTask
    {
        private readonly EngineHost _host;

        public LibrarySnapshotTask(EngineHost host)
        {
            _host = host;
        }

        public string Name => "MediaStats: library snapshot";

        public string Key => "MediaStatsLibrarySnapshot";

        public string Description => "Indexes library contents and records a snapshot used for MediaStats library growth charts.";

        public string Category => "MediaStats";

        public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
        {
            var engine = _host.Engine;
            // The task fires hourly; the configured snapshot interval decides whether a scan is due.
            // "Scan library now" in the MediaStats settings page forces a scan.
            if (!engine.Settings.CollectionEnabled || engine.Library.IsScanning || !engine.Library.ScanDue()) return Task.CompletedTask;
            return Task.Run(() => engine.Library.FullScan(cancellationToken, progress), cancellationToken);
        }

        public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
        {
            yield return new TaskTriggerInfo { Type = TaskTriggerInfoType.StartupTrigger };
            yield return new TaskTriggerInfo { Type = TaskTriggerInfoType.IntervalTrigger, IntervalTicks = TimeSpan.FromHours(1).Ticks };
        }
    }

    /// <summary>Applies retention settings, rebuilds long-term aggregates and optimises the database.</summary>
    public sealed class MaintenanceTask : IScheduledTask
    {
        private readonly EngineHost _host;

        public MaintenanceTask(EngineHost host)
        {
            _host = host;
        }

        public string Name => "MediaStats: database maintenance";

        public string Key => "MediaStatsMaintenance";

        public string Description => "Applies MediaStats retention settings, rebuilds aggregates and optimises the statistics database.";

        public string Category => "MediaStats";

        public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
        {
            var engine = _host.Engine;
            return Task.Run(
                () =>
                {
                    // Vacuum weekly (Sundays) to keep the file compact without rewriting it every night.
                    engine.RunMaintenance(vacuum: DateTime.UtcNow.DayOfWeek == DayOfWeek.Sunday);
                    progress.Report(100);
                },
                cancellationToken);
        }

        public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
        {
            yield return new TaskTriggerInfo { Type = TaskTriggerInfoType.DailyTrigger, TimeOfDayTicks = TimeSpan.FromHours(3.5).Ticks };
        }
    }
}
