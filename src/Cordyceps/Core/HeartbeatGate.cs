using System;
using System.Threading;

namespace Cordyceps.Core
{
    /// <summary>
    /// Keeps the UI-thread heartbeat to one outstanding stamp. A wedged UI thread must not
    /// accumulate a stamp per second, so a new stamp is queued only once the last one has been
    /// accounted for: it ran (<see cref="Release"/>, from the stamp), Rhino refused it
    /// (<see cref="Release"/>, from the poster's refusal), Rhino dropped it, or the claim expired.
    ///
    /// <para><b>A dropped stamp.</b> Rhino runs the callbacks queued on its UI thread together in one
    /// <c>try</c>, so a callback queued ahead of the stamp that throws drops the stamp too
    /// (<c>.prawduct/artifacts/api-notes-rhinocommon.md</c>). Nothing would then release the gate
    /// until the claim expired, about as long as a call's start bound, and the stale heartbeat
    /// would make a call refused meanwhile say a dialog is open. On macOS Rhino's post returns only
    /// once the main thread has processed the request, so a post that returns with the stamp not
    /// run means it was dropped (or taken by an earlier batch still running, which runs it later
    /// and is harmless), and the gate is released at once. Where that is not known (Windows, whose
    /// native side was not read), a post may return before its callback runs, and releasing then
    /// would queue a stamp per tick behind a wedged UI thread, so the gate is kept until the stamp
    /// runs or the claim expires.</para>
    ///
    /// <para>Host-free, with the platform fact and the clock injected, so each branch is unit-tested.</para>
    /// </summary>
    public sealed class HeartbeatGate
    {
        private readonly long _expiryTicks;
        private readonly bool _returnedPostWasProcessed;
        private readonly Func<long> _utcTicks;

        // Ticks when the outstanding stamp was claimed, or 0 when none is outstanding.
        private long _claimedAt;

        /// <param name="expiry">How long an unaccounted-for stamp blocks the next one.</param>
        /// <param name="returnedPostWasProcessed">True where the transport returns only once the UI
        /// thread has processed the request (Rhino on macOS), so a post that returns without having run
        /// its callback dropped it.</param>
        /// <param name="utcTicks">The clock; defaults to <see cref="DateTime.UtcNow"/>.</param>
        public HeartbeatGate(TimeSpan expiry, bool returnedPostWasProcessed, Func<long> utcTicks = null)
        {
            _expiryTicks = expiry.Ticks;
            _returnedPostWasProcessed = returnedPostWasProcessed;
            _utcTicks = utcTicks ?? (() => DateTime.UtcNow.Ticks);
        }

        /// <summary>
        /// Claim the one outstanding stamp. True: queue a stamp now. False: one is outstanding and its
        /// claim has not expired. Any thread.
        /// </summary>
        public bool TryClaim()
        {
            var now = _utcTicks();
            var claimedAt = Interlocked.Read(ref _claimedAt);
            if (claimedAt != 0 && now - claimedAt < _expiryTicks) return false;
            return Interlocked.CompareExchange(ref _claimedAt, now, claimedAt) == claimedAt;
        }

        /// <summary>The outstanding stamp is accounted for: it ran, or Rhino refused it. Any thread.</summary>
        public void Release() => Interlocked.Exchange(ref _claimedAt, 0);

        /// <summary>
        /// Wraps the transport that carries the stamps, to release the gate when a post returns with
        /// its stamp not run where that means the stamp was dropped. A post that throws is passed on:
        /// that is a refusal, which the poster's refusal handler answers with <see cref="Release"/>.
        /// </summary>
        public Action<Action> Carry(Action<Action> post)
        {
            if (post == null) throw new ArgumentNullException(nameof(post));
            return work =>
            {
                var ran = 0;
                post(() =>
                {
                    Volatile.Write(ref ran, 1);
                    work();
                });
                if (Volatile.Read(ref ran) == 0 && _returnedPostWasProcessed)
                    Release();
            };
        }
    }
}
