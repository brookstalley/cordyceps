using System;
using System.Globalization;

namespace Cordyceps.Core
{
    /// <summary>
    /// What a call says when Rhino did not start its work within the bound
    /// (<see cref="BoundedUiInvoker"/>): which of the causes the cached status points to, and what the
    /// agent should do about it. Every reply says the work was not done, because that is what makes
    /// a retry safe: the start-or-cancel decision guarantees it.
    ///
    /// <para>Host-free and pure, so each cause and its wording is unit-tested.</para>
    /// </summary>
    public static class UiWaitRefusal
    {
        private const string NothingDone = "Nothing was done, so the call is safe to repeat.";

        /// <summary>
        /// The refusal for a call whose work had not started when <paramref name="bound"/> passed.
        /// </summary>
        /// <param name="status">The status when the call gave up; null when it could not be derived.</param>
        /// <param name="nowUtc">When the call gave up, to say how long a solve has been running.</param>
        /// <param name="bound">How long the call waited.</param>
        /// <param name="handedBack">
        /// Rhino's queue returned the request without running it. On macOS the post does not return
        /// until the main thread has processed it, so this means the work was taken from the queue
        /// and dropped, unless a dialog opened inside an earlier callback is still holding it.
        /// </param>
        public static DocumentBusyException NotStarted(HostStatus status, DateTime nowUtc, TimeSpan bound, bool handedBack)
        {
            var waited = $"Rhino did not start this call within {Seconds(bound)}";

            if (status != null && status.Solving)
            {
                var doc = string.IsNullOrEmpty(status.SolvingDocumentName) ? "a document" : $"'{status.SolvingDocumentName}'";
                var since = status.SolvingSince == null ? "" : $" for {Age(nowUtc - status.SolvingSince.Value)}";
                return new DocumentBusyException(UiWaitReason.Solving,
                    $"{waited}: Grasshopper has been solving {doc}{since}, and the call waited behind the solve. {NothingDone} "
                    + "This is a busy bridge, not a dead one: poll gh_inspect(action='connection') until solving is false, then call again.");
            }

            if (status != null && status.UiWorkInProgress)
                return new DocumentBusyException(UiWaitReason.OwnWork,
                    $"{waited}: another Cordyceps operation is running on the Rhino UI thread. {NothingDone} "
                    + "Wait for it and call again; gh_inspect(action='connection') shows when the UI thread is free. "
                    + "If it never finishes (a script stuck in a loop), only restarting Rhino clears it.");

            if (status != null && status.ModalInferred)
                return new DocumentBusyException(UiWaitReason.Dialog,
                    $"{waited}: Rhino's UI thread has not responded for {Age(status.HeartbeatAgeMs)}, no solve is running and "
                    + $"Cordyceps is not using it, so a dialog is almost certainly open in Rhino and waiting for a human. {NothingDone} "
                    + "Ask a human to look at Rhino and close the dialog; calling again will not help until then.");

            // Blocked with neither a solve nor our own work is ModalInferred, above: what is left is a
            // UI thread that was not seen to be held.
            var queue = handedBack
                ? "Rhino took the request off its queue without running it"
                : "its UI thread is responding, but it did not run the request";
            var responsiveness = status == null || status.Ui == UiLiveness.Unknown
                ? " (whether the UI thread is responding is not known: no heartbeat has been recorded)"
                : "";
            return new DocumentBusyException(UiWaitReason.NotRun,
                $"{waited}: {queue}{responsiveness}. Rhino drops queued work when a callback queued ahead of it fails. "
                + $"{NothingDone} Call again; if it keeps happening, read gh_inspect(action='log') and ask a human to look at Rhino.");
        }

        /// <summary>The refusal for a call whose work Rhino would not queue.</summary>
        public static DocumentBusyException Refused(Exception cause) =>
            new DocumentBusyException(UiWaitReason.Refused,
                $"Rhino refused to queue this call's work: {cause?.Message ?? "no reason given"}. {NothingDone} "
                + "Rhino may be closing; check that it is running before calling again.");

        /// <summary>
        /// Why a trip to the UI thread was refused, as a phrase to put inside a reply about work that
        /// was done before it: "Rhino did not take the read in time (CAUSE)". Never the refusal's own
        /// message, which says nothing was done; for a follow-up trip that is false, because the
        /// call's work ran before it.
        /// </summary>
        public static string Cause(DocumentBusyException refusal)
        {
            switch (refusal?.Reason)
            {
                case UiWaitReason.Solving: return "a Grasshopper solve was holding Rhino's UI thread";
                case UiWaitReason.OwnWork: return "another Cordyceps operation was running on Rhino's UI thread";
                case UiWaitReason.Dialog: return "Rhino's UI thread was held with no solve running, probably by a dialog that needs a human";
                case UiWaitReason.NotRun: return "Rhino did not run the request";
                case UiWaitReason.Refused: return "Rhino refused the work; it may be closing";
                case UiWaitReason.LockHeld: return "another operation held the document";
                default: return "Rhino's UI thread did not take it";
            }
        }

        /// <summary>
        /// Whether a read that needs the UI thread answers with the busy reply rather than the
        /// refusal's own message: when the status shows the UI thread held, which is what the readers
        /// ask before they wait, so a read refused at the bound says what one refused at once says.
        /// </summary>
        public static bool ReaderAnswersBusy(HostStatus status) => status != null && status.Ui == UiLiveness.Blocked;

        private static string Seconds(TimeSpan span) =>
            span.TotalSeconds.ToString(span.TotalSeconds < 10 ? "0.#" : "0", CultureInfo.InvariantCulture) + " s";

        private static string Age(TimeSpan span) => Age((int)Math.Max(0, span.TotalMilliseconds));

        private static string Age(int? ageMs) => SolverState.FormatAge(ageMs);
    }
}
