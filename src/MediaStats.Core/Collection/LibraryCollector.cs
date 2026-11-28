using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using MediaStats.Core.Data;
using MediaStats.Core.Model;
using MediaStats.Core.Platform;
using MediaStats.Core.Util;

namespace MediaStats.Core.Collection
{
    /// <summary>
    /// Maintains the library catalogue (library_items) and daily snapshots.
    /// Incremental updates come from server library events; a scheduled full scan reconciles
    /// deletions and records the snapshot used for growth charts.
    /// </summary>
    public sealed class LibraryCollector
    {
        private const int BatchSize = 500;
        private static readonly HashSet<string> AnnouncedTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ItemTypes.Movie, ItemTypes.Episode, ItemTypes.Series, ItemTypes.MusicAlbum, ItemTypes.MusicVideo,
        };

        private readonly StatsDatabase _db;
        private readonly WorkQueue _queue;
        private readonly IMediaServerAdapter _adapter;
        private readonly Func<MediaStatsSettings> _settings;
        private readonly IClock _clock;
        private readonly IStatsLogger _log;
        private int _scanning;
        private int _scanProcessed;
        private int _scanExpected;
        private double _scanPercent;

        public LibraryCollector(StatsDatabase db, WorkQueue queue, IMediaServerAdapter adapter, Func<MediaStatsSettings> settings, IClock clock, IStatsLogger log)
        {
            _db = db;
            _queue = queue;
            _adapter = adapter;
            _settings = settings;
            _clock = clock ?? SystemClock.Instance;
            _log = log ?? NullLogger.Instance;
        }

        public bool IsScanning => Volatile.Read(ref _scanning) == 1;

        /// <summary>Items processed by the running scan, and the expected total (the previous scan's size; 0 when unknown).</summary>
        public int ScanProcessed => Volatile.Read(ref _scanProcessed);

        public int ScanExpected => Volatile.Read(ref _scanExpected);

        /// <summary>Progress of the running scan in percent.</summary>
        public double ScanPercent => Volatile.Read(ref _scanPercent);

        public event Action LibraryChanged;

        /// <summary>Called from a server event thread; the mapping itself runs on the worker.</summary>
        public void OnItemAdded(Func<MediaItemInfo> resolve) => _queue.Enqueue(() => Upsert(resolve, announce: true));

        public void OnItemUpdated(Func<MediaItemInfo> resolve) => _queue.Enqueue(() => Upsert(resolve, announce: false));

        public void OnItemRemoved(string itemId)
        {
            var id = Ids.Normalise(itemId);
            if (id == null) return;
            _queue.Enqueue(() => _db.Write(c => Repositories.DeleteLibraryItem(c, id)));
        }

        private void Upsert(Func<MediaItemInfo> resolve, bool announce)
        {
            var s = _settings();
            if (!s.CollectionEnabled) return;
            var item = resolve();
            if (item == null || string.IsNullOrEmpty(item.Id)) return;
            Normalise(item);
            if (s.IsLibraryExcluded(item.LibraryId)) return;
            var now = _clock.UtcNow;
            _db.Write(c =>
            {
                var scanId = long.TryParse(StatsDatabase.GetMeta(c, "library_scan_id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sid) ? sid : 0;
                var existed = c.Scalar("SELECT 1 FROM library_items WHERE item_id=@i", new SqlArgs { ["@i"] = item.Id }) != null;
                Repositories.UpsertLibraryItem(c, item, scanId);
                if (announce && !existed && AnnouncedTypes.Contains(item.Type ?? string.Empty))
                {
                    var title = item.Type == ItemTypes.Episode && item.SeriesName != null
                        ? item.SeriesName + (item.SeasonNumber.HasValue && item.EpisodeNumber.HasValue ? string.Format(CultureInfo.InvariantCulture, " S{0:00}E{1:00}", item.SeasonNumber, item.EpisodeNumber) : string.Empty) + " – " + item.Name
                        : item.Name;
                    Repositories.InsertActivity(c, now, ActivityKinds.ItemAdded, null, item.Id, item.Type, null, title,
                        Json.Serialize(new Dictionary<string, object> { ["library"] = item.LibraryName, ["year"] = item.ProductionYear, ["seriesId"] = item.SeriesId }));
                }
            });
            LibraryChanged?.Invoke();
        }

        private static void Normalise(MediaItemInfo i)
        {
            i.Id = Ids.Normalise(i.Id);
            i.SeriesId = Ids.Normalise(i.SeriesId);
            i.SeasonId = Ids.Normalise(i.SeasonId);
            i.AlbumId = Ids.Normalise(i.AlbumId);
            i.LibraryId = Ids.Normalise(i.LibraryId);
        }

        public sealed class ScanResult
        {
            public int Items { get; set; }

            public int Removed { get; set; }

            public int SnapshotRows { get; set; }

            public double Seconds { get; set; }
        }

        /// <summary>
        /// Full reconciliation scan. Runs on the calling (scheduled task) thread in batched transactions
        /// so playback collection keeps flowing in between batches.
        /// </summary>
        public ScanResult FullScan(CancellationToken ct, IProgress<double> progress = null)
        {
            if (Interlocked.Exchange(ref _scanning, 1) == 1) throw new InvalidOperationException("A library scan is already running.");
            try
            {
                var started = _clock.UtcNow;
                var settings = _settings();
                var scanId = Time.ToUnixSeconds(started);
                var batch = new List<MediaItemInfo>(BatchSize);
                var total = 0;
                var expected = (int)_db.Read(c => c.ScalarLong("SELECT COUNT(*) FROM library_items"));
                Volatile.Write(ref _scanExpected, expected);
                Volatile.Write(ref _scanProcessed, 0);
                Volatile.Write(ref _scanPercent, 0d);
                void Report(double pct)
                {
                    Volatile.Write(ref _scanPercent, pct);
                    progress?.Report(pct);
                }

                void Flush()
                {
                    if (batch.Count == 0) return;
                    var items = batch.ToArray();
                    batch.Clear();
                    _db.Write(c => { foreach (var i in items) Repositories.UpsertLibraryItem(c, i, scanId); });
                }

                foreach (var item in _adapter.EnumerateLibrary(ct))
                {
                    ct.ThrowIfCancellationRequested();
                    if (item == null || string.IsNullOrEmpty(item.Id)) continue;
                    Normalise(item);
                    if (settings.IsLibraryExcluded(item.LibraryId)) continue;
                    batch.Add(item);
                    total++;
                    if (batch.Count >= BatchSize)
                    {
                        Flush();
                        Volatile.Write(ref _scanProcessed, total);
                        Report(expected > 0 ? Math.Min(90, total * 90.0 / expected) : Math.Min(90, total / 200.0));
                    }
                }

                Flush();
                Volatile.Write(ref _scanProcessed, total);
                Report(92);

                var result = new ScanResult { Items = total };
                _db.Write(c =>
                {
                    result.Removed = Repositories.PruneLibrary(c, scanId);
                    result.SnapshotRows = Repositories.WriteSnapshot(c, _clock.UtcNow);
                    StatsDatabase.SetMeta(c, "library_scan_id", scanId.ToString(CultureInfo.InvariantCulture));
                    StatsDatabase.SetMeta(c, "last_library_scan_at", Time.ToUnixSeconds(_clock.UtcNow).ToString(CultureInfo.InvariantCulture));
                    if (StatsDatabase.GetMeta(c, "first_library_scan_at") == null)
                    {
                        StatsDatabase.SetMeta(c, "first_library_scan_at", Time.ToUnixSeconds(_clock.UtcNow).ToString(CultureInfo.InvariantCulture));
                    }
                });
                result.Seconds = (_clock.UtcNow - started).TotalSeconds;
                Report(100);
                _log.Info(string.Format(CultureInfo.InvariantCulture, "MediaStats: library scan indexed {0} items, removed {1}, in {2:0.0}s", result.Items, result.Removed, result.Seconds));
                LibraryChanged?.Invoke();
                return result;
            }
            finally
            {
                Volatile.Write(ref _scanning, 0);
            }
        }

        /// <summary>True when the last full scan is older than the configured snapshot interval.</summary>
        public bool ScanDue()
        {
            var last = _db.GetMetaLong("last_library_scan_at");
            if (!last.HasValue) return true;
            return (_clock.UtcNow - Time.FromUnixSeconds(last.Value)).TotalHours >= _settings().LibrarySnapshotIntervalHours - 0.05;
        }
    }
}
