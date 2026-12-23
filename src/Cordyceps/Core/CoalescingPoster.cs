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
    /// for. A request replaced by a later one before it was posted gets that one's outcome. Work can
    /// be posted, or refused, more than once for one request, so both must be safe to repeat.</para>
    ///
    /// <para>A transport that throws, or a background runner that will not start, is a refusal: it
    /// goes to the request's own <c>refused</c> handler, on whichever thread saw it (the caller's,
    /// when the runner refused). What the work itself throws, and a refusal nobody asked to hear of,
    /// go to the constructor's fault handler. Neither stops later posts. Host-free so its
    /// concurrency is unit-tested.</para>
    /// </summary>
    public sealed class CoalescingPoster
    {
        private const int Idle = 0;
        private const int Posting = 1;
        private const int PostingWithPending = 2;

        private sealed class Pending
        {
            public Pending(Action work, Action<Exception> refused)
            {
                Work = work;
                Refused = refused;
            }

            public Action Work { get; }
            public Action<Exception> Refused { get; }
        }

        private readonly Action<Action> _transport;
        private readonly Action<Exception> _onFault;
        private readonly Action<Action> _startBackground;
        private int _state = Idle;
        private Pending _latest;

        /// <param name="transport">Delivers the work, for example to the UI thread. May block until
        /// the work has run, and may throw to refuse it; it is only ever called from the background
        /// thread.</param>
        /// <param name="onFault">Told of what the work threw, and of a refusal whose request gave no
        /// handler. Must not throw.</param>
        /// <param name="startBackground">Runs the post loop off the caller's thread. Defaults to the
        /// thread pool.</param>
        public CoalescingPoster(Action<Action> transport, Action<Exception> onFault = null, Action<Action> startBackground = null)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _onFault = onFault ?? (_ => { });
            _startBackground = startBackground ?? (loop => ThreadPool.QueueUserWorkItem(_ => loop()));
        }

        /// <summary>Whether a post is in flight or owed. Any thread.</summary>
        internal bool Busy => Volatile.Read(ref _state) != Idle;

        /// <summary>
        /// Ask for <paramref name="work"/> to be posted. Returns without waiting for the transport.
        /// If a post is in flight, the work runs in the one post that follows it, unless a later
        /// request replaces it first. <paramref name="refused"/> is told if the host refuses the
        /// work, and the work then does not run in that post. Any thread.
        /// </summary>
        public void Request(Action work, Action<Exception> refused = null)
        {
            if (work == null) throw new ArgumentNullException(nameof(work));
            // A full fence, here and where the loop takes the pending round: with weaker writes this
            // store and the loop's could each sit unseen by the other's read that follows, and the
            // round that is owed would run the work before this one.
            Interlocked.Exchange(ref _latest, new Pending(work, refused));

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
            while (true)
            {
                // The request this start is for. One that arrives while it fails is owed a round of
                // its own, as in the loop, rather than being left waiting on a loop that never ran.
                var pending = Volatile.Read(ref _latest);
                try
                {
                    _startBackground(Loop);
                    return;
                }
                catch (Exception ex) // prawduct:allow prawduct/broad-except -- the background runner refused the loop (host shutdown); that is a refusal of the work, and the caller must not see it
                {
                    Refuse(pending, ex);
                    if (!AnotherRound()) return;
                }
            }
        }

        private void Loop()
        {
            do
            {
                var pending = Volatile.Read(ref _latest);
                try
                {
                    _transport(() =>
                    {
                        try
                        {
                            pending.Work();
                        }
                        catch (Exception ex) // prawduct:allow prawduct/broad-except -- the work runs inside the transport (Rhino's UI queue), where an escaping exception reaches the host and drops the queued work behind it
                        {
                            Report(_onFault, ex);
                        }
                    });
                }
                catch (Exception ex) // prawduct:allow prawduct/broad-except -- a transport that throws is the host refusing the work; it must not end the loop or escape onto a pool thread
                {
                    Refuse(pending, ex);
                }
            }
            while (AnotherRound());
        }

        // Posting -> Idle ends the posting; a request that arrived meanwhile left
        // PostingWithPending, which becomes Posting for one more round.
        private bool AnotherRound()
        {
            if (Interlocked.CompareExchange(ref _state, Idle, Posting) == Posting) return false;
            Interlocked.Exchange(ref _state, Posting);
            return true;
        }

        private void Refuse(Pending pending, Exception ex) => Report(pending?.Refused ?? _onFault, ex);

        private static void Report(Action<Exception> handler, Exception ex)
        {
            try
            {
                handler(ex);
            }
            catch (Exception) // prawduct:allow prawduct/broad-except -- a handler that throws must not take the post loop down with it
            {
            }
        }
    }
}
