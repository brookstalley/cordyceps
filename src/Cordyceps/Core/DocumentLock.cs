using System;
using System.Threading;

namespace Cordyceps.Core
{
    /// <summary>
    /// Serializes Rhino/Grasshopper document operations with a <em>bounded</em> acquire.
    /// When one operation holds the lock longer than the configured timeout, other callers
    /// fail fast with <see cref="DocumentBusyException"/> instead of blocking indefinitely —
    /// so a single long-running or wedged operation can no longer make every subsequent
    /// request hang forever.
    ///
    /// Host-independent (no Grasshopper/Rhino references) so the timeout/release semantics
    /// can be unit-tested — see <c>Cordyceps.Tests</c>, which links this file directly. The
    /// UI-thread hand-off that runs under it is <see cref="BoundedUiInvoker"/>, which takes the
    /// lock with <see cref="TryEnter"/> so that waiting for the lock and waiting for Rhino to start
    /// the work share one budget.
    /// </summary>
    public sealed class DocumentLock
    {
        private readonly SemaphoreSlim _mutex = new SemaphoreSlim(1, 1);
        private readonly TimeSpan _timeout;

        public DocumentLock(TimeSpan timeout)
        {
            _timeout = timeout;
        }

        /// <summary>
        /// Run <paramref name="body"/> while holding the lock and return its result. The lock
        /// is always released, even if <paramref name="body"/> throws.
        /// </summary>
        /// <exception cref="DocumentBusyException">
        /// The lock could not be acquired within the configured timeout.
        /// </exception>
        public T Run<T>(Func<T> body)
        {
            if (!_mutex.Wait(_timeout))
                throw new DocumentBusyException(_timeout);
            try
            {
                return body();
            }
            finally
            {
                _mutex.Release();
            }
        }

        /// <summary>
        /// Run <paramref name="body"/> while holding the lock. The lock is always released,
        /// even if <paramref name="body"/> throws.
        /// </summary>
        /// <exception cref="DocumentBusyException">
        /// The lock could not be acquired within the configured timeout.
        /// </exception>
        public void Run(Action body) => Run<object>(() => { body(); return null; });

        /// <summary>
        /// Take the lock if it comes free within <paramref name="timeout"/>, for a caller whose
        /// whole wait has one budget. True means the caller holds it and must call <see cref="Exit"/>
        /// in a finally; false means it was not taken and nothing is owed.
        /// </summary>
        public bool TryEnter(TimeSpan timeout) => _mutex.Wait(timeout < TimeSpan.Zero ? TimeSpan.Zero : timeout);

        /// <summary>Release a lock taken with <see cref="TryEnter"/>.</summary>
        public void Exit() => _mutex.Release();
    }

    /// <summary>
    /// The <see cref="DocumentBusyException.Reason"/> values: why a call ended without its work
    /// having run. In every one of them the work did not start and never will.
    /// </summary>
    public static class UiWaitReason
    {
        /// <summary>Another operation held the document lock past the acquire timeout.</summary>
        public const string LockHeld = "lock_held";

        /// <summary>A Grasshopper solve held the UI thread until the bound passed.</summary>
        public const string Solving = "solving";

        /// <summary>Another Cordyceps operation was running on the UI thread until the bound passed.</summary>
        public const string OwnWork = "own_work";

        /// <summary>
        /// The UI thread was held, no solve was running and Cordyceps was not using it: a dialog is
        /// the likely cause.
        /// </summary>
        public const string Dialog = "dialog";

        /// <summary>The UI thread was not seen to be held, and still did not start the work.</summary>
        public const string NotRun = "not_run";

        /// <summary>Rhino refused to queue the work (it threw when asked).</summary>
        public const string Refused = "refused";
    }

    /// <summary>
    /// Thrown when a call ends without its work having run: the document lock could not be taken in
    /// time, or Rhino did not start the work on its UI thread within the bound. The work will not run
    /// later, so the call is safe to repeat. Surfaces to the MCP client as a structured
    /// <c>{ success: false, error }</c> result via the tool-call boundary.
    /// </summary>
    public sealed class DocumentBusyException : Exception
    {
        public DocumentBusyException(TimeSpan timeout)
            : base($"Document is busy: another operation held the Rhino/Grasshopper document " +
                   $"lock for more than {timeout.TotalSeconds:0} seconds. Rhino may be running a " +
                   $"long operation or be wedged (e.g. an infinite-loop script component). If this " +
                   $"persists, restart Rhino.")
        {
            Reason = UiWaitReason.LockHeld;
        }

        /// <param name="reason">One of <see cref="UiWaitReason"/>.</param>
        /// <param name="message">What happened and what to do next, for the agent.</param>
        public DocumentBusyException(string reason, string message)
            : base(message)
        {
            Reason = reason;
        }

        /// <summary>One of <see cref="UiWaitReason"/>.</summary>
        public string Reason { get; }
    }
}
