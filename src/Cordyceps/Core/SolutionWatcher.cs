using System;
using System.Collections.Generic;
using System.Linq;
using Grasshopper;
using Grasshopper.Kernel;

namespace Cordyceps.Core
{
    /// <summary>
    /// Feeds <see cref="SolverState"/> from Grasshopper's per-document solution events.
    ///
    /// <para>It watches <em>every</em> open document, not just the one holding the Cordyceps
    /// component. Documents share the single Rhino UI thread, so a heavy solve in a definition
    /// with no bridge component in it blocks MCP calls exactly as much as one in the bridge's own
    /// document — and if that solve went unrecorded, the status model would see a blocked UI with
    /// nothing solving and wrongly report a modal dialog needing a human. Watching the whole
    /// document server keeps "busy" and "blocked" honest whichever definition is being solved.</para>
    ///
    /// <para>Every subscription is paired: <c>DocumentRemoved</c> detaches and forgets that
    /// document's state, and <see cref="Stop"/> detaches everything, so nothing survives an
    /// open/close cycle. Host-coupled (it touches Grasshopper types), so it lives here and not in
    /// the test project's linked set; the decisions it feeds are tested through
    /// <see cref="SolverState"/>.</para>
    ///
    /// <para>All methods must be called on the Rhino UI thread — Grasshopper's document server is
    /// not thread-safe. The internal lock guards against re-entrancy, not against off-thread use.</para>
    /// </summary>
    internal static class SolutionWatcher
    {
        private static readonly object _gate = new object();

        // Reference identity: two distinct documents are never "equal" for watching purposes, and
        // GH_Document makes no guarantees about value equality.
        private static readonly HashSet<GH_Document> _watched =
            new HashSet<GH_Document>(ReferenceEqualityComparer.Instance);

        // Documents watched only because the solve coordinator asked, which the document server
        // does not know, so no DocumentRemoved will release them. Bounded by WatchAdoption.
        private static readonly HashSet<GH_Document> _adopted =
            new HashSet<GH_Document>(ReferenceEqualityComparer.Instance);

        private static bool _started;

        /// <summary>
        /// Begin watching the document server and every document already open. Idempotent, and a
        /// no-op while Grasshopper's document server is not yet available — the bridge component
        /// calls it from every one of its own solves, and the solve coordinator before scheduling,
        /// so a later attempt succeeds.
        /// </summary>
        public static void Start()
        {
            lock (_gate)
            {
                if (_started) return;

                var server = Instances.DocumentServer;
                if (server == null) return;

                server.DocumentAdded += OnDocumentAdded;
                server.DocumentRemoved += OnDocumentRemoved;
                _started = true;

                // Cast explicitly: GH_DocumentServer's own GetEnumerator is the non-generic one,
                // so foreach would otherwise iterate as object.
                foreach (var document in (IEnumerable<GH_Document>)server)
                    Watch(document);
            }
        }

        /// <summary>
        /// Detach from the document server and from every watched document, dropping their cached
        /// solve state. Called when the last bridge component goes away; without it the handlers
        /// would outlive the server that reads them.
        /// </summary>
        public static void Stop()
        {
            lock (_gate)
            {
                var server = Instances.DocumentServer;
                if (server != null)
                {
                    server.DocumentAdded -= OnDocumentAdded;
                    server.DocumentRemoved -= OnDocumentRemoved;
                }

                foreach (var document in new List<GH_Document>(_watched))
                    Unwatch(document);

                _watched.Clear();
                _adopted.Clear();
                _started = false;
            }
        }

        /// <summary>
        /// Make sure <paramref name="document"/>'s solves are recorded, starting the watcher if it
        /// is not running. A document can reach the canvas without passing through the document
        /// server (any code that assigns <c>GH_Canvas.Document</c> directly), and a solve
        /// scheduled on an unwatched document never reports its end, so a waiter on it would
        /// always run out its budget. Returns false when the watcher is not running (no document
        /// server yet, or <paramref name="start"/> is false), in which case the solve's end will not be seen.
        ///
        /// <para>A document the server does not know is "adopted". Each call releases every other
        /// adopted document that is no longer the active canvas document (<see cref="WatchAdoption"/>),
        /// so at most two are held: the one being scheduled and the one on the canvas.</para>
        /// </summary>
        /// <param name="document">The document about to solve.</param>
        /// <param name="start">
        /// False for work that can outlive the last bridge component: starting the watcher then would
        /// leave handlers that nothing removes.
        /// </param>
        public static bool EnsureWatched(GH_Document document, bool start = true)
        {
            if (document == null) return false;
            if (start) Start();
            lock (_gate)
            {
                if (!_started) return false;

                var server = Instances.DocumentServer;
                var known = server != null
                    && ((IEnumerable<GH_Document>)server).Any(d => ReferenceEquals(d, document));

                var keep = new[] { document, Instances.ActiveCanvas?.Document };
                foreach (var stale in WatchAdoption.ToRelease<GH_Document>(_adopted, keep, ReferenceEqualityComparer.Instance))
                {
                    _adopted.Remove(stale);
                    Unwatch(stale);
                }

                if (!known && !_watched.Contains(document))
                    _adopted.Add(document);
                Watch(document);
                return true;
            }
        }

        private static void OnDocumentAdded(GH_DocumentServer sender, GH_Document doc)
        {
            lock (_gate)
            {
                // The server knows it now, so its DocumentRemoved will release it.
                _adopted.Remove(doc);
                Watch(doc);
            }
        }

        private static void OnDocumentRemoved(GH_DocumentServer sender, GH_Document doc)
        {
            lock (_gate) Unwatch(doc);
        }

        // Callers hold _gate.
        private static void Watch(GH_Document document)
        {
            if (document == null || !_watched.Add(document)) return;

            document.SolutionStart += OnSolutionStart;
            document.SolutionEnd += OnSolutionEnd;
        }

        // Callers hold _gate.
        private static void Unwatch(GH_Document document)
        {
            if (document == null || !_watched.Remove(document)) return;
            _adopted.Remove(document);

            document.SolutionStart -= OnSolutionStart;
            document.SolutionEnd -= OnSolutionEnd;

            // A document closed mid-solution never raises SolutionEnd, and a stuck "solving" flag
            // would report a healthy bridge as permanently busy. Solve state is keyed by id, so it
            // stays while another watched document still carries the same one.
            if (WatchAdoption.ShouldForget(document.DocumentID, _watched.Select(d => d.DocumentID)))
                SolverState.Shared.ForgetDocument(document.DocumentID);
        }

        private static void OnSolutionStart(object sender, GH_SolutionEventArgs e)
        {
            var document = e?.Document ?? sender as GH_Document;
            if (document == null) return;

            try
            {
                SolverState.Shared.BeginSolution(document.DocumentID, document.DisplayName);
            }
            catch (Exception ex) // prawduct:allow prawduct/broad-except -- runs inside Grasshopper's solution dispatch: a throw here would abort the user's solve, so failing liveness bookkeeping is logged and swallowed rather than taking the solve down with it
            {
                DebugLog.Warn($"Recording solution start failed: {ex.Message}");
            }
        }

        private static void OnSolutionEnd(object sender, GH_SolutionEventArgs e)
        {
            var document = e?.Document ?? sender as GH_Document;
            if (document == null) return;

            try
            {
                // AbortRequested is the only trace an Escape leaves by now: Grasshopper has already
                // overwritten SolutionState = Aborted with PostProcess before raising this event,
                // and the flag survives until the next solution starts. The span comes from the
                // event, which carries the profiler's measure of the last solve; a disabled
                // document skips the profiler, so its span would describe an older solve.
                SolverState.Shared.EndSolution(
                    document.DocumentID,
                    document.Enabled ? e?.Duration : null,
                    document.AbortRequested);
            }
            catch (Exception ex) // prawduct:allow prawduct/broad-except -- runs inside Grasshopper's solution dispatch: a throw here would abort the user's solve, so failing liveness bookkeeping is logged and swallowed rather than taking the solve down with it
            {
                DebugLog.Warn($"Recording solution end failed: {ex.Message}");
            }
        }
    }
}
