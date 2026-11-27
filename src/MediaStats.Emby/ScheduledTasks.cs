using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.Tasks;

namespace MediaStats.Emby
{
    public sealed class LibrarySnapshotTask : IScheduledTask
    {
        public string Name => "MediaStats: library snapshot";

        public string Key => "MediaStatsLibrarySnapshot";

        public string Description => "Indexes library contents and records a snapshot used for MediaStats library growth charts.";

        public string Category => "MediaStats";

        public Task Execute(CancellationToken cancellationToken, IProgress<double> progress)
        {
            var engine = EntryPoint.Engine;
            // Fires hourly; the configured snapshot interval decides whether a scan is due.
            if (engine == null || !engine.Settings.CollectionEnabled || engine.Library.IsScanning || !engine.Library.ScanDue()) return Task.CompletedTask;
            return Task.Run(() => engine.Library.FullScan(cancellationToken, progress), cancellationToken);
        }

        public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
        {
            yield return new TaskTriggerInfo { Type = TaskTriggerInfo.TriggerStartup };
            yield return new TaskTriggerInfo { Type = TaskTriggerInfo.TriggerInterval, IntervalTicks = TimeSpan.FromHours(1).Ticks };
        }
    }

    public sealed class MaintenanceTask : IScheduledTask
    {
        public string Name => "MediaStats: database maintenance";

        public string Key => "MediaStatsMaintenance";

        public string Description => "Applies MediaStats retention settings, rebuilds aggregates and optimises the statistics database.";

        public string Category => "MediaStats";

        public Task Execute(CancellationToken cancellationToken, IProgress<double> progress)
        {
            var engine = EntryPoint.Engine;
            if (engine == null) return Task.CompletedTask;
            return Task.Run(
                () =>
                {
                    engine.RunMaintenance(vacuum: DateTime.UtcNow.DayOfWeek == DayOfWeek.Sunday);
                    progress.Report(100);
                },
                cancellationToken);
        }

        public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
        {
            yield return new TaskTriggerInfo { Type = TaskTriggerInfo.TriggerDaily, TimeOfDayTicks = TimeSpan.FromHours(3.5).Ticks };
        }
    }
}
