using System;
using System.Collections.Concurrent;
using System.Threading;
using MediaStats.Core.Util;

namespace MediaStats.Core.Collection
{
    /// <summary>
    /// Single-consumer background queue. All collection work (and therefore all collection writes)
    /// runs on one dedicated thread so server event threads never wait on the database.
    /// In <c>inline</c> mode work runs synchronously, which makes behaviour deterministic in tests.
    /// </summary>
    public sealed class WorkQueue : IDisposable
    {
        private const int MaxQueued = 20000;
        private readonly BlockingCollection<Action> _queue;
        private readonly Thread _thread;
        private readonly IStatsLogger _log;
        private readonly bool _inline;
        private readonly object _inlineLock = new object();
        private int _dropped;

        public WorkQueue(IStatsLogger log, bool inline = false)
        {
            _log = log ?? NullLogger.Instance;
            _inline = inline;
            if (inline) return;
            _queue = new BlockingCollection<Action>(new ConcurrentQueue<Action>(), MaxQueued);
            _thread = new Thread(Run) { IsBackground = true, Name = "MediaStats collector", Priority = ThreadPriority.BelowNormal };
            _thread.Start();
        }

        public int Pending => _queue?.Count ?? 0;

        public void Enqueue(Action work)
        {
            if (_inline)
            {
                lock (_inlineLock) Execute(work);
                return;
            }

            if (_queue.IsAddingCompleted) return;
            if (!_queue.TryAdd(work))
            {
                // Never block a server thread: shed load and report it.
                if (Interlocked.Increment(ref _dropped) % 100 == 1) _log.Warn("MediaStats: collection queue full, dropping events (" + _dropped + " dropped so far)");
            }
        }

        /// <summary>Blocks until everything queued before this call has run (or the timeout elapses).</summary>
        public bool Flush(TimeSpan timeout)
        {
            if (_inline) return true;
            using (var done = new ManualResetEventSlim(false))
            {
                Enqueue(() => done.Set());
                return done.Wait(timeout);
            }
        }

        private void Run()
        {
            foreach (var work in _queue.GetConsumingEnumerable()) Execute(work);
        }

        private void Execute(Action work)
        {
            try
            {
                work();
            }
            catch (Exception ex)
            {
                _log.Error("MediaStats: collection work item failed", ex);
            }
        }

        public void Dispose()
        {
            if (_inline) return;
            _queue.CompleteAdding();
            if (!_thread.Join(TimeSpan.FromSeconds(15))) _log.Warn("MediaStats: collector thread did not stop in time");
            _queue.Dispose();
        }
    }
}
