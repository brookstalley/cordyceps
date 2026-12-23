using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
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
    /// Uses a <see cref="DocumentLock"/> (a bounded mutex) to serialize document
    /// modifications from concurrent HTTP requests without letting a single slow or
    /// wedged operation block every subsequent request forever.
    /// </summary>
    public class GrasshopperContext
    {
        /// <summary>
        /// Maximum time to wait to acquire the document lock before failing fast with
        /// <see cref="DocumentBusyException"/>. Generous, so a legitimate long single
        /// operation doesn't trip it, but finite, so a wedged UI thread no longer makes
        /// every request hang indefinitely. RhinoCommon's <c>InvokeAndWait</c> cannot
        /// itself be cancelled (see <c>.prawduct/artifacts/api-notes-rhinocommon.md</c>),
        /// so this bounds the <em>waiters</em>, not the holder of a wedged operation.
        /// </summary>
        private const int DOCUMENT_LOCK_TIMEOUT_SECONDS = 120;

        /// <summary>
        /// Lock serializing document access. Static so a single shared Rhino document is
        /// serialized across all contexts (and any additional server instances).
        /// </summary>
        private static readonly DocumentLock _documentLock =
            new DocumentLock(TimeSpan.FromSeconds(DOCUMENT_LOCK_TIMEOUT_SECONDS));

        /// <summary>
        /// Execute an action on the Rhino UI thread and return the result.
        /// Serializes document access via the bounded <see cref="DocumentLock"/>.
        /// </summary>
        public T ExecuteOnUiThread<T>(Func<T> action)
        {
            // Re-entrancy guard: if we're already on the UI thread, run inline. Re-marshaling
            // via InvokeAndWait from the UI thread would deadlock, and acquiring the document
            // lock here could deadlock against a worker thread already blocked in InvokeAndWait.
            if (!RhinoApp.InvokeRequired)
                return action();

            return _documentLock.Run(() =>
            {
                T result = default;
                ExceptionDispatchInfo captured = null;

                // Occupying the UI thread here starves the liveness heartbeat exactly as a modal
                // dialog would. Recording it lets the status layer tell "we asked Rhino to do
                // something slow" apart from "the host is stuck waiting on a human" — states that
                // are indistinguishable from a stale heartbeat alone.
                SolverState.Shared.BeginUiWork();
                try
                {
                    RhinoApp.InvokeAndWait(new Action(() =>
                    {
                        try
                        {
                            result = action();
                        }
                        catch (Exception ex)
                        {
                            captured = ExceptionDispatchInfo.Capture(ex);
                        }
                    }));
                }
                finally
                {
                    SolverState.Shared.EndUiWork();
                }

                captured?.Throw();
                return result;
            });
        }

        /// <summary>
        /// Execute an action on the Rhino UI thread (no return value).
        /// Serializes document access via the bounded <see cref="DocumentLock"/>.
        /// </summary>
        public void ExecuteOnUiThread(Action action)
        {
            // Re-entrancy guard — see the generic overload.
            if (!RhinoApp.InvokeRequired)
            {
                action();
                return;
            }

            _documentLock.Run(() =>
            {
                ExceptionDispatchInfo captured = null;

                // See the generic overload: recorded so a slow operation of ours is not mistaken
                // for a host wedged behind a dialog.
                SolverState.Shared.BeginUiWork();
                try
                {
                    RhinoApp.InvokeAndWait(new Action(() =>
                    {
                        try
                        {
                            action();
                        }
                        catch (Exception ex)
                        {
                            captured = ExceptionDispatchInfo.Capture(ex);
                        }
                    }));
                }
                finally
                {
                    SolverState.Shared.EndUiWork();
                }

                captured?.Throw();
            });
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
