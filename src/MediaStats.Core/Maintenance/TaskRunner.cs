using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediaStats.Core.Util;

namespace MediaStats.Core.Maintenance
{
    /// <summary>
    /// Runs the Settings → Maintenance actions in the background and reports their progress, so the
    /// dashboard can show a progress bar and the HTTP request returns immediately.
    /// </summary>
    public sealed class TaskRunner
    {
        public static readonly string[] Names = { "scan", "maintenance", "vacuum", "rebuild", "tmdb" };

        private readonly MediaStatsEngine _e;
        private readonly object _gate = new object();
        private readonly Dictionary<string, TaskState> _state = Names.ToDictionary(n => n, n => new TaskState(), StringComparer.Ordinal);

        public TaskRunner(MediaStatsEngine engine)
        {
            _e = engine;
        }

        private sealed class TaskState
        {
            public bool Running;
            public double? Progress;
            public string Step;
            public long? StartedAt;
            public long? FinishedAt;
            public string Message;
            public string Error;
            public Task Task;
        }

        /// <summary>Starts a task. Returns false when that task (or the server's own scheduled scan) is already running.</summary>
        public bool Start(string name)
        {
            if (!_state.ContainsKey(name)) throw new Analytics.BadRequestException("Unknown task.");
            if (name == "tmdb") return _e.Missing.RefreshAll();
            lock (_gate)
            {
                var s = _state[name];
                if (s.Running || (name == "scan" && _e.Library.IsScanning)) return false;
                if (name != "scan" && _state.Where(kv => kv.Key != "scan" && kv.Key != name).Any(kv => kv.Value.Running)) return false; // database tasks one at a time
                s.Running = true;
                s.Progress = name == "rebuild" ? (double?)null : 0;
                s.Step = "Starting";
                s.StartedAt = Time.ToUnixSeconds(_e.Clock.UtcNow);
                s.FinishedAt = null;
                s.Message = null;
                s.Error = null;
                s.Task = Task.Run(() => Run(name, s));
                return true;
            }
        }

        private void Set(TaskState s, double? progress, string step)
        {
            lock (_gate)
            {
                s.Progress = progress;
                s.Step = step;
            }
        }

        private void Run(string name, TaskState s)
        {
            string message = null, error = null;
            try
            {
                switch (name)
                {
                    case "scan":
                    {
                        Set(s, 0, "Reading the library");
                        var r = _e.Library.FullScan(CancellationToken.None);
                        message = string.Format(CultureInfo.InvariantCulture, "Indexed {0:N0} items, removed {1:N0}", r.Items, r.Removed);
                        break;
                    }

                    case "maintenance":
                    case "vacuum":
                    {
                        var before = _e.Database.FileSizeBytes;
                        var r = _e.RunMaintenance(name == "vacuum", (p, step) => Set(s, p, step));
                        message = string.Format(CultureInfo.InvariantCulture, "Removed {0:N0} sessions, {1:N0} activity entries and {2:N0} snapshots past retention", r.Sessions, r.Activity, r.Snapshots);
                        if (name == "vacuum") message = "Database compacted from " + Size(before) + " to " + Size(_e.Database.FileSizeBytes) + ". " + message;
                        break;
                    }

                    case "rebuild":
                    {
                        Set(s, null, "Recalculating totals from playback history");
                        var rows = _e.Database.Write(c => Data.Repositories.RebuildAggregates(c));
                        _e.Stats.InvalidateCache();
                        message = string.Format(CultureInfo.InvariantCulture, "Rebuilt {0:N0} aggregate rows", rows);
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                error = ex is InvalidOperationException ? ex.Message : "The task failed. See the server log for details.";
                _e.Log.Error("MediaStats: maintenance task '" + name + "' failed", ex);
            }

            lock (_gate)
            {
                s.Running = false;
                s.Progress = error == null ? 1 : s.Progress;
                s.Step = null;
                s.Message = message;
                s.Error = error;
                s.FinishedAt = Time.ToUnixSeconds(_e.Clock.UtcNow);
            }
        }

        private static string Size(long bytes) => bytes >= 1L << 30 ? (bytes / (double)(1L << 30)).ToString("0.0", CultureInfo.InvariantCulture) + " GB"
            : bytes >= 1L << 20 ? (bytes / (double)(1L << 20)).ToString("0.0", CultureInfo.InvariantCulture) + " MB"
            : (bytes / 1024.0).ToString("0", CultureInfo.InvariantCulture) + " KB";

        /// <summary>Current state of every task, including scans started by the server's scheduler.</summary>
        public Dictionary<string, object> Snapshot()
        {
            var result = new Dictionary<string, object>();
            lock (_gate)
            {
                foreach (var kv in _state)
                {
                    if (kv.Key == "tmdb") continue;
                    var s = kv.Value;
                    var d = new Dictionary<string, object>
                    {
                        ["running"] = s.Running, ["progress"] = s.Progress, ["step"] = s.Step,
                        ["startedAt"] = s.StartedAt, ["finishedAt"] = s.FinishedAt, ["message"] = s.Message, ["error"] = s.Error,
                    };
                    if (kv.Key == "scan" && _e.Library.IsScanning)
                    {
                        var processed = _e.Library.ScanProcessed;
                        var expected = _e.Library.ScanExpected;
                        d["running"] = true;
                        d["progress"] = _e.Library.ScanPercent / 100.0;
                        d["step"] = _e.Library.ScanPercent >= 92 ? "Recording today's snapshot"
                            : expected > 0 ? string.Format(CultureInfo.InvariantCulture, "Indexed {0:N0} of about {1:N0} items", processed, expected)
                            : string.Format(CultureInfo.InvariantCulture, "Indexed {0:N0} items", processed);
                    }

                    result[kv.Key] = d;
                }
            }

            var m = _e.Missing.Status();
            result["tmdb"] = m;
            result["lastScanAt"] = _e.Database.GetMetaLong("last_library_scan_at");
            result["lastMaintenanceAt"] = _e.Database.GetMetaLong("last_maintenance_at");
            return result;
        }

        /// <summary>Waits for every running task (tests).</summary>
        internal void WaitAll(TimeSpan timeout)
        {
            Task[] tasks;
            lock (_gate) tasks = _state.Values.Select(s => s.Task).Where(t => t != null).ToArray();
            Task.WaitAll(tasks, timeout);
        }
    }
}
