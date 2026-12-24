using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace Cordyceps.Core
{
    /// <summary>
    /// Runs a call's work on the UI thread, under the document lock, waiting a bounded time for the
    /// work to <em>start</em> and without limit for started work to finish. So a call either did its
    /// work and says so, or did nothing and says so (<see cref="DocumentBusyException"/>).
    ///
    /// <para><b>Start or cancel, once.</b> Each call's work is wrapped in an item whose state moves
    /// from pending to started (by the UI thread, as it begins the work) or to cancelled (by the
    /// caller, when the bound passes, or by the poster, when Rhino refuses the post), by one
    /// compare-and-exchange. Whichever lands first decides: a callback that arrives after the
    /// caller gave up finds the item cancelled and returns without touching anything, and a caller
    /// whose cancel loses waits for the work it just lost the race to.</para>
    ///
    /// <para><b>The request thread never calls the host.</b> Rhino's <c>InvokeOnUiThread</c> does
    /// not return on macOS until the main thread has run the callback
    /// (<c>performSelectorOnMainThread:…waitUntilDone:YES</c>). The items are posted one at a time,
    /// in order, by one background loop, and the caller waits on the item's own signal. When the UI
    /// thread is held, the loop is the one thread that waits; items queued behind it that are
    /// cancelled meanwhile are skipped when their turn comes, never posted.</para>
    ///
    /// <para><b>The in-flight count.</b> <see cref="SolverState.BeginUiWork"/> and
    /// <see cref="SolverState.EndUiWork"/> bracket the work itself, on the UI thread, inside the
    /// started branch. A call waiting in the queue is not occupying the UI thread, so it does not
    /// count, and a cancelled call never touched the count.</para>
    ///
    /// <para>Host-free (the transport and the status are injected), so the race is tested with
    /// real threads in <c>Cordyceps.Tests</c>. <see cref="GrasshopperContext"/> wires it to Rhino.</para>
    /// </summary>
    public sealed class BoundedUiInvoker
    {
        /// <summary>
        /// How long a call waits for Rhino to start its work, the wait for the document lock
        /// included. Well over the 5 s after which the heartbeat counts as stale
        /// (<see cref="SolverState.DefaultHeartbeatStaleAfter"/>), so by the time a call gives up the
        /// status it reads names the cause (a solve, a dialog, or neither); under the 60 s many MCP
        /// clients allow a tool call, so the agent hears the refusal rather than its own client's
        /// timeout. One budget for both waits, because two would add up past that limit.
        /// </summary>
        public static readonly TimeSpan DefaultStartBound = TimeSpan.FromSeconds(30);

        private const int Idle = 0;
        private const int Posting = 1;

        private readonly DocumentLock _lock;
        private readonly Action<Action> _transport;
        private readonly SolverState _uiWork;
        private readonly Func<HostStatus> _status;
        private readonly TimeSpan _bound;
        private readonly Action<Exception> _onFault;
        private readonly Action<Action> _startBackground;
        private readonly ConcurrentQueue<Item> _queue = new ConcurrentQueue<Item>();
        private int _posting = Idle;
        private int _postsInFlight;

        /// <param name="documentLock">Serializes the calls. Only <see cref="DocumentLock.TryEnter"/> is used.</param>
        /// <param name="transport">Delivers a callback to the UI thread. May block until the callback has
        /// run, may return without it having run (Rhino dropped it), and may throw to refuse it. Called
        /// only from the background loop.</param>
        /// <param name="uiWork">Counts the work while it runs. Null counts nothing.</param>
        /// <param name="status">The cached host status, read when a call gives up, on the caller's
        /// thread. Must not block.</param>
        /// <param name="bound">How long a call waits for its work to start.</param>
        /// <param name="onFault">Told of anything unexpected inside the callback. Must not throw.</param>
        /// <param name="startBackground">Runs the post loop off the caller's thread. Defaults to the
        /// thread pool, without the caller's execution context.</param>
        public BoundedUiInvoker(DocumentLock documentLock, Action<Action> transport, SolverState uiWork,
            Func<HostStatus> status, TimeSpan bound, Action<Exception> onFault = null, Action<Action> startBackground = null)
        {
            _lock = documentLock ?? throw new ArgumentNullException(nameof(documentLock));
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _uiWork = uiWork;
            _status = status ?? (() => null);
            _bound = bound;
            _onFault = onFault ?? (_ => { });
            _startBackground = startBackground ?? (loop => ThreadPool.UnsafeQueueUserWorkItem(_ => loop(), null));
        }

        /// <summary>The bound this instance waits for a start.</summary>
        public TimeSpan Bound => _bound;

        /// <summary>
        /// How many posts are inside the transport now. At most one: the loop posts one item at a
        /// time. For tests and diagnostics.
        /// </summary>
        internal int PostsInFlight => Volatile.Read(ref _postsInFlight);

        /// <summary>Whether the post loop is running or owed. Any thread.</summary>
        internal bool Busy => Volatile.Read(ref _posting) != Idle;

        /// <summary>
        /// Run <paramref name="work"/> on the UI thread and return its result, rethrowing what it
        /// threw. Not for the UI thread itself, which would wait for itself.
        /// </summary>
        /// <exception cref="DocumentBusyException">The work did not start within the bound, or Rhino
        /// refused it. It has not run and will not run.</exception>
        public T Run<T>(Func<T> work)
        {
            if (work == null) throw new ArgumentNullException(nameof(work));

            var waited = Stopwatch.StartNew();
            if (!_lock.TryEnter(_bound))
                throw UiWaitRefusal.NotStarted(Status(), DateTime.UtcNow, _bound, handedBack: false);
            try
            {
                T result = default;
                var item = new Item(() => result = work(), _uiWork, _onFault);
                Enqueue(item);

                item.WaitForStart(_bound - waited.Elapsed);
                if (item.TryCancel())
                    throw UiWaitRefusal.NotStarted(Status(), DateTime.UtcNow, _bound, item.HandedBack);
                if (item.WasRefused)
                    throw UiWaitRefusal.Refused(item.RefusedBy);

                // Started, perhaps just as the bound passed: begun work is always waited for.
                item.WaitForEnd();
                item.RethrowIfThrew();
                return result;
            }
            finally
            {
                _lock.Exit();
            }
        }

        /// <summary>Run <paramref name="work"/> on the UI thread; see <see cref="Run{T}(Func{T})"/>.</summary>
        public void Run(Action work)
        {
            if (work == null) throw new ArgumentNullException(nameof(work));
            Run<object>(() => { work(); return null; });
        }

        private HostStatus Status()
        {
            try
            {
                return _status();
            }
            catch (Exception) // prawduct:allow prawduct/broad-except -- the status only words the refusal; a refusal without it is still the right answer, and a throw here would replace it with a stranger one
            {
                return null;
            }
        }

        private void Enqueue(Item item)
        {
            _queue.Enqueue(item);
            Kick();
        }

        // Idle -> Posting starts the loop; a loop already running takes the item in turn.
        private void Kick()
        {
            while (Interlocked.CompareExchange(ref _posting, Posting, Idle) == Idle)
            {
                try
                {
                    _startBackground(Loop);
                    return;
                }
                catch (Exception ex) // prawduct:allow prawduct/broad-except -- the background runner refused the loop (host shutdown); every waiting item is refused with it rather than left to wait out its bound
                {
                    while (_queue.TryDequeue(out var refused))
                        refused.Refuse(ex);
                    Interlocked.Exchange(ref _posting, Idle);
                    if (_queue.IsEmpty) return;
                }
            }
        }

        private void Loop()
        {
            while (true)
            {
                while (_queue.TryDequeue(out var item))
                    Post(item);

                // A full fence: an item enqueued as this loop ends either sees Posting and is taken
                // by the check below, or sees Idle and starts a loop of its own.
                Interlocked.Exchange(ref _posting, Idle);
                if (_queue.IsEmpty) return;
                if (Interlocked.CompareExchange(ref _posting, Posting, Idle) != Idle) return;
            }
        }

        private void Post(Item item)
        {
            // Cancelled while it waited its turn: there is nothing left to deliver.
            if (!item.IsPending) return;

            Interlocked.Increment(ref _postsInFlight);
            try
            {
                _transport(item.RunOnUiThread);
                item.MarkHandedBack();
            }
            catch (Exception ex) // prawduct:allow prawduct/broad-except -- a transport that throws is the host refusing the work; the caller is told at once, and the loop goes on to the next item
            {
                item.Refuse(ex);
            }
            finally
            {
                Interlocked.Decrement(ref _postsInFlight);
            }
        }

        /// <summary>One call's work and the decision whether it runs.</summary>
        private sealed class Item
        {
            private const int Pending = 0;
            private const int Started = 1;
            private const int Cancelled = 2;

            private readonly Action _work;
            private readonly SolverState _uiWork;
            private readonly Action<Exception> _onFault;

            // Set when the item leaves Pending by starting or by being refused. A caller's own
            // cancel does not set it: nobody is waiting on it then.
            private readonly ManualResetEventSlim _decided = new ManualResetEventSlim(false);
            private readonly ManualResetEventSlim _ended = new ManualResetEventSlim(false);
            private int _state = Pending;
            private int _handedBack;
            private Exception _refusedBy;
            private ExceptionDispatchInfo _thrown;

            public Item(Action work, SolverState uiWork, Action<Exception> onFault)
            {
                _work = work;
                _uiWork = uiWork;
                _onFault = onFault;
            }

            public bool IsPending => Volatile.Read(ref _state) == Pending;

            public bool HandedBack => Volatile.Read(ref _handedBack) != 0;

            public bool WasRefused => Volatile.Read(ref _state) == Cancelled && Volatile.Read(ref _refusedBy) != null;

            public Exception RefusedBy => Volatile.Read(ref _refusedBy);

            public void WaitForStart(TimeSpan timeout) =>
                _decided.Wait(timeout < TimeSpan.Zero ? TimeSpan.Zero : timeout);

            public void WaitForEnd() => _ended.Wait();

            /// <summary>The caller's half of the decision. True: the work will never run.</summary>
            public bool TryCancel() => Interlocked.CompareExchange(ref _state, Cancelled, Pending) == Pending;

            /// <summary>The poster's: Rhino would not take the work, so it is cancelled and the caller woken.</summary>
            public void Refuse(Exception ex)
            {
                // Written before the exchange, which publishes it to the caller that reads the state.
                Volatile.Write(ref _refusedBy, ex ?? new InvalidOperationException("Rhino refused the work."));
                if (TryCancel())
                    _decided.Set();
            }

            public void MarkHandedBack() => Volatile.Write(ref _handedBack, 1);

            public void RethrowIfThrew() => _thrown?.Throw();

            /// <summary>
            /// The callback Rhino runs on its UI thread. Never throws: Rhino runs the callbacks queued
            /// together in one <c>try</c>, so a throw here would drop whoever is queued behind it.
            /// </summary>
            public void RunOnUiThread()
            {
                if (Interlocked.CompareExchange(ref _state, Started, Pending) != Pending)
                    return;

                try
                {
                    _uiWork?.BeginUiWork();
                    _decided.Set();
                    _work();
                }
                catch (Exception ex) // prawduct:allow prawduct/broad-except -- the work's own failure belongs to the caller, rethrown on its thread; escaping here would reach Rhino's queue and drop the callbacks behind this one
                {
                    _thrown = ExceptionDispatchInfo.Capture(ex);
                }
                finally
                {
                    try
                    {
                        _uiWork?.EndUiWork();
                    }
                    catch (Exception ex) // prawduct:allow prawduct/broad-except -- as above: nothing may escape into Rhino's queue, and the caller must still be released
                    {
                        Report(ex);
                    }
                    // A caller woken by nothing else (BeginUiWork threw first) is woken here, and finds the work ended.
                    _decided.Set();
                    _ended.Set();
                }
            }

            private void Report(Exception ex)
            {
                try
                {
                    _onFault(ex);
                }
                catch (Exception) // prawduct:allow prawduct/broad-except -- a fault handler that throws must not reach Rhino's queue either
                {
                }
            }
        }
    }
}
