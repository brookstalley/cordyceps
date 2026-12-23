using System;
using System.Threading;

namespace Cordyceps.Core
{
    /// <summary>
    /// Hands work to a transport that may block (Rhino's <c>InvokeOnUiThread</c>, which on macOS
    /// waits until the main thread has run the work) without ever making the caller wait for it.
    /// <see cref="Request"/> returns at once. One post is in flight at a time, on a background
    /// thread; requests made while it is in flight coalesce into at most one further post, which
    /// runs the most recently requested work. So a busy UI thread costs one blocked background
    /// thread and one queued item, however many requests arrive meanwhile.
    ///
    /// <para>For work where a later run supersedes an earlier one (a repaint, an idempotent retry):
    /// a request can be merged with another, never lost after the last request, and never waited
    /// for. A post that throws, in the transport or in the work, is reported to the fault handler
    /// and does not stop later posts. Host-free so its concurrency is unit-tested.</para>
    /// </summary>
    public sealed class CoalescingPoster
    {
        private const int Idle = 0;
        private const int Posting = 1;
        private const int PostingWithPending = 2;

        private readonly Action<Action> _transport;
        private readonly Action<Exception> _onFault;
        private readonly Action<Action> _startBackground;
        private int _state = Idle;
        private Action _latest;

        /// <param name="transport">Delivers the work, for example to the UI thread. May block until
        /// the work has run, and may throw; it is only ever called from the background thread.</param>
        /// <param name="onFault">Told of anything the transport or the work threw. Must not throw.</param>
        /// <param name="startBackground">Runs the post loop off the caller's thread. Defaults to the
        /// thread pool.</param>
        public CoalescingPoster(Action<Action> transport, Action<Exception> onFault = null, Action<Action> startBackground = null)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _onFault = onFault ?? (_ => { });
            _startBackground = startBackground ?? (loop => ThreadPool.QueueUserWorkItem(_ => loop()));
        }

        /// <summary>Whether a post is in flight or owed. Any thread.</summary>
        public bool Busy => Volatile.Read(ref _state) != Idle;

        /// <summary>
        /// Ask for <paramref name="work"/> to be posted. Returns without waiting for the transport.
        /// If a post is in flight, the work runs in the one post that follows it, unless a later
        /// request replaces it first. Any thread.
        /// </summary>
        public void Request(Action work)
        {
            if (work == null) throw new ArgumentNullException(nameof(work));
            // A full fence, here and where the loop takes the pending round: with weaker writes this
            // store and the loop's could each sit unseen by the other's read that follows, and the
            // round that is owed would run the work before this one.
            Interlocked.Exchange(ref _latest, work);

            while (true)
            {
                var state = Volatile.Read(ref _state);
                if (state == PostingWithPending) return;
                var next = state == Idle ? Posting : PostingWithPending;
                if (Interlocked.CompareExchange(ref _state, next, state) != state) continue;
                if (state == Idle) StartLoop();
                return;
            }
        }

        private void StartLoop()
        {
            try
            {
                _startBackground(Loop);
            }
            catch (Exception ex) // prawduct:allow prawduct/broad-except -- the background runner refused the loop (host shutdown); the poster must return to idle so a later request can try again, and the caller must not see it
            {
                Volatile.Write(ref _state, Idle);
                Report(ex);
            }
        }

        private void Loop()
        {
            while (true)
            {
                var work = Volatile.Read(ref _latest);
                try
                {
                    _transport(() =>
                    {
                        try
                        {
                            work();
                        }
                        catch (Exception ex) // prawduct:allow prawduct/broad-except -- the work runs inside the transport (Rhino's UI queue), where an escaping exception reaches the host and drops the queued work behind it
                        {
                            Report(ex);
                        }
                    });
                }
                catch (Exception ex) // prawduct:allow prawduct/broad-except -- a transport that throws (the host refusing work) must not end the loop or escape onto a pool thread; a later request posts again
                {
                    Report(ex);
                }

                // Posting -> Idle ends the loop; a request that arrived meanwhile left
                // PostingWithPending, which becomes Posting for one more round.
                if (Interlocked.CompareExchange(ref _state, Idle, Posting) == Posting) return;
                Interlocked.Exchange(ref _state, Posting);
            }
        }

        private void Report(Exception ex)
        {
            try
            {
                _onFault(ex);
            }
            catch (Exception) // prawduct:allow prawduct/broad-except -- a fault handler that throws must not take the post loop down with it
            {
            }
        }
    }
}
