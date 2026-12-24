using System;
using System.Threading;

namespace Cordyceps.Core
{
    /// <summary>
    /// Serializes Rhino/Grasshopper document operations: one holder at a time. It has no timeout of
    /// its own: <see cref="BoundedUiInvoker"/> takes it with <see cref="TryEnter"/>, giving the wait
    /// for the lock and the wait for Rhino to start the work one budget, and a call that does not get
    /// it in time is refused by <see cref="UiWaitRefusal.NotStarted"/> with a cause read from the
    /// status, like any other call whose work did not start.
    ///
    /// Host-independent (no Grasshopper/Rhino references), so it is unit-tested in
    /// <c>Cordyceps.Tests</c>, which links this file directly.
    /// </summary>
    public sealed class DocumentLock
    {
        private readonly SemaphoreSlim _mutex = new SemaphoreSlim(1, 1);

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
    /// Thrown when a call ends without its work having run: Rhino did not start the work on its UI
    /// thread within the bound (the wait for the document lock included), or refused it. The work will not run
    /// later, so the call is safe to repeat. Surfaces to the MCP client as a structured
    /// <c>{ success: false, error }</c> result via the tool-call boundary.
    /// </summary>
    public sealed class DocumentBusyException : Exception
    {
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
