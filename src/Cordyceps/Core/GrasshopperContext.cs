using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core.Canvas;
using Grasshopper;
using Grasshopper.GUI.Canvas;
using Grasshopper.Kernel;
using Rhino;

namespace Cordyceps.Core
{
    /// <summary>
    /// Provides thread-safe access to Grasshopper documents.
    /// All Grasshopper operations must run on the UI thread.
    /// Calls from request threads are serialized by a <see cref="DocumentLock"/> and handed to
    /// the UI thread by a <see cref="BoundedUiInvoker"/>, so no call waits without a bound for its
    /// work to start, and a call that gave up never has its work run later.
    /// </summary>
    public class GrasshopperContext
    {
        /// <summary>
        /// Every call's hand-off to the UI thread, shared by all contexts because they share one Rhino
        /// document and one UI thread. A call waits at most
        /// <see cref="BoundedUiInvoker.DefaultStartBound"/> for the document lock and for Rhino to
        /// start its work, then fails with <see cref="DocumentBusyException"/> having done nothing;
        /// once the work has started, the call waits for it to end. It posts with
        /// <c>RhinoApp.InvokeOnUiThread</c> from a background thread, never with
        /// <c>RhinoApp.InvokeAndWait</c>, which waits without a bound on a done flag every plugin in
        /// the process shares (<c>.prawduct/artifacts/api-notes-rhinocommon.md</c>).
        /// </summary>
        private static readonly BoundedUiInvoker _ui = new BoundedUiInvoker(
            new DocumentLock(BoundedUiInvoker.DefaultStartBound),
            work => RhinoApp.InvokeOnUiThread(work),
            SolverState.Shared,
            () => SolverState.Shared.Derive(),
            BoundedUiInvoker.DefaultStartBound,
            ex => DebugLog.Error($"A Cordyceps call failed on the UI thread outside its own work: {ex}"));

        /// <summary>
        /// Execute an action on the Rhino UI thread and return the result. Waits a bounded time for
        /// the work to start and then for as long as it runs; see <see cref="_ui"/>.
        /// </summary>
        /// <exception cref="DocumentBusyException">The work did not start in time, or Rhino refused
        /// it. It has not run and will not.</exception>
        public T ExecuteOnUiThread<T>(Func<T> action)
        {
            // Re-entrancy guard: if we're already on the UI thread, run inline. Posting from the UI
            // thread would wait for itself, and taking the document lock here could deadlock against
            // a request thread that holds it and waits for this thread.
            if (!RhinoApp.InvokeRequired)
                return action();

            try
            {
                return _ui.Run(action);
            }
            catch (DocumentBusyException ex)
            {
                DebugLog.Warn($"UI call not started ({ex.Reason}): {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// Execute an action on the Rhino UI thread (no return value). See the generic overload.
        /// </summary>
        public void ExecuteOnUiThread(Action action)
        {
            // Re-entrancy guard — see the generic overload.
            if (!RhinoApp.InvokeRequired)
            {
                action();
                return;
            }

            ExecuteOnUiThread<object>(() => { action(); return null; });
        }

        /// <summary>
        /// Run a read that needs the UI thread, answering with the busy reply instead when the UI
        /// thread is held: at once when the cached status already says so, and when the bound passes
        /// with the status saying so then. The readers that can be asked during a solve (outline,
        /// tree, status) answer through this, so a read refused at the bound says what one refused
        /// at once says. A refusal for any other cause keeps its own message.
        /// </summary>
        internal string ReadOrBusy(Func<string> read)
        {
            var before = SolverState.Shared.Derive();
            if (UiWaitRefusal.ReaderAnswersBusy(before))
                return StatusEnvelope.BusyResult(before);

            try
            {
                return ExecuteOnUiThread(read);
            }
            catch (DocumentBusyException)
            {
                var after = SolverState.Shared.Derive();
                if (!UiWaitRefusal.ReaderAnswersBusy(after)) throw;
                return StatusEnvelope.BusyResult(after);
            }
        }

        /// <summary>
        /// Run <paramref name="body"/> on the UI thread as one edit of <paramref name="doc"/>: every
        /// change it records becomes one Grasshopper undo step named <paramref name="name"/>, and a
        /// body that throws is rolled back so the canvas is left as it was. Returns the body's JSON
        /// reply plus <c>undo</c> (the record's name) when a record was pushed, and <c>solve</c> when
        /// a solver switch refused the solve (and, with <paramref name="reportScheduledSolve"/>, when
        /// it was scheduled); or, after a rollback, an error with <c>rolledBack</c>.
        /// Callable from inside <see cref="ExecuteOnUiThread{T}(Func{T})"/>, where it runs inline;
        /// an edit reached from inside another edit of the same document joins it.
        /// See <see cref="Edits.EditTransaction"/> for the rules a body follows.
        /// </summary>
        internal string Edit(GH_Document doc, string name, Func<Edits.EditTransaction, string> body, bool reportScheduledSolve = false)
            => ExecuteOnUiThread(() => Edits.EditTransaction.Run(doc, name, body, reportScheduledSolve));

        /// <summary>
        /// The focused Grasshopper document, for a tool to act on. This and
        /// <see cref="TryGetActiveCanvas"/> are the only ways a tool reaches a document or the
        /// canvas: both ask the pin first (<see cref="DocumentPinRule"/>), so a call made after the
        /// human switched tabs is refused instead of landing on another definition. Reading
        /// <c>Instances.ActiveCanvas</c> in a tool skips that, and a test fails on it.
        /// Must be called on the UI thread, in the same UI call as the work it guards.
        /// </summary>
        internal bool TryGetActiveDocument(out GH_Document doc, out LookupError error)
        {
            doc = null;
            if (!TryCheckPin(out error))
                return false;

            doc = FocusedDocumentIgnoringPin();
            if (doc == null)
            {
                error = DocumentRefusal.NoDocument;
                return false;
            }
            return true;
        }

        /// <summary>
        /// The canvas, for an action that moves or pictures the view or replaces its document. The
        /// canvas shows the focused document, so the pin is asked as for the document itself.
        /// Must be called on the UI thread.
        /// </summary>
        internal bool TryGetActiveCanvas(out GH_Canvas canvas, out LookupError error)
        {
            canvas = null;
            if (!TryCheckPin(out error))
                return false;

            canvas = Instances.ActiveCanvas;
            if (canvas == null)
            {
                error = DocumentRefusal.NoCanvas;
                return false;
            }
            return true;
        }

        /// <summary>
        /// The pin alone, for an action that shows the focused definition without taking it from
        /// here (the Rhino viewport draws its preview), or that let window messages run and so may
        /// have let the human change tabs. Must be called on the UI thread.
        /// </summary>
        internal bool TryCheckPin(out LookupError error)
        {
            error = DocumentRefusal.ByPin(DocumentPin.Shared.Current, Describe(FocusedDocumentIgnoringPin()), () => OpenDocuments(out _));
            return error == null;
        }

        /// <summary>
        /// The focused document whatever the pin says, only for a reply that reports which document
        /// is focused and does nothing to it. Null when none is. Must be called on the UI thread.
        /// </summary>
        internal GH_Document FocusedDocumentIgnoringPin() => Instances.ActiveCanvas?.Document;

        /// <summary>
        /// Every open document, one entry each even when two share an id. The focused one is added
        /// when the document server does not list it, and <paramref name="focusedEntry"/> is its entry
        /// (null when none is focused). Reports only, so the pin is not asked. Must be called on the
        /// UI thread.
        /// </summary>
        internal IReadOnlyList<DocumentRef> OpenDocuments(out DocumentRef focusedEntry)
        {
            var documents = OpenDocumentObjects();
            var focused = FocusedDocumentIgnoringPin();
            var entries = documents.Select(Describe).ToList();
            focusedEntry = focused == null ? null : entries[documents.FindIndex(d => ReferenceEquals(d, focused))];
            return entries;
        }

        /// <summary>
        /// Whether this very document is still open, focused or not. For work that began on a
        /// document in an earlier UI call and must clean up after itself there. A document of the same
        /// id that replaced it (<c>revert</c>, a reopened file) is not it. Must be called on the UI thread.
        /// </summary>
        internal bool IsOpen(GH_Document doc) => doc != null && OpenDocumentObjects().Any(d => ReferenceEquals(d, doc));

        // The server's documents, and the focused one when the server does not list it.
        private List<GH_Document> OpenDocumentObjects()
        {
            var documents = Instances.DocumentServer is IEnumerable<GH_Document> server
                ? server.Where(d => d != null).ToList()
                : new List<GH_Document>();
            var focused = FocusedDocumentIgnoringPin();
            if (focused != null && !documents.Any(d => ReferenceEquals(d, focused)))
                documents.Add(focused);
            return documents;
        }

        /// <summary>A document as the pin sees it; null for none.</summary>
        internal static DocumentRef Describe(GH_Document doc) =>
            doc == null ? null : new DocumentRef(doc.DocumentID, doc.DisplayName, doc.FilePath);
    }
}
