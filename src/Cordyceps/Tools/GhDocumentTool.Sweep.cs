using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Cordyceps.Core;
using Cordyceps.Core.Canvas;
using Cordyceps.Core.DataTrees;
using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Components;
using Grasshopper.Kernel.Special;
using Newtonsoft.Json.Linq;
using Rhino;

namespace Cordyceps.Tools
{
    /// <summary>
    /// gh_document(action='sweep'): try several values of one control and read the results of each.
    /// Glue only: the arguments, the side-effect rule, the order of a step, the budget, the restore
    /// and the reply are in <c>Core/SweepPlan.cs</c>, and what would make a row untrue is in
    /// <c>Core/SweepWatch.cs</c>. Both are unit-tested.
    ///
    /// <para>The control is set outside <c>_context.Edit</c>, as the solver switch and <c>revert</c>
    /// are. An edit runs inside one UI call, and one UI call for a whole sweep would hold Rhino and
    /// the document lock through every solve. An edit per value would leave up to 51 undo steps that
    /// together change nothing, and each would clear the human's redo list. What an edit gives is
    /// supplied here instead: the run puts the control back after a throw as after anything else.
    /// What is lost: a control that could not be put back has no undo step (the reply has the value),
    /// and the sweep does not mark the document modified, so closing Rhino during one leaves the
    /// saved file as it was, while saving during one stores the value being tried.</para>
    /// </summary>
    public partial class GhDocumentTool
    {
        private string ActionSweep(string control, string values, string read, string allowSideEffects, int timeoutSeconds)
        {
            if (!SweepPlan.TryParseValues(values, out var texts, out var error) || !SweepPlan.TryParseReads(read, out var targets, out error))
                return ResponseHelpers.ErrorResponse(error);
            bool allowed = false;
            if (allowSideEffects != null && !ParseHelpers.TryParseBool(allowSideEffects, out allowed))
                return ResponseHelpers.ErrorResponse(BoolArguments.Unreadable("allowSideEffects", allowSideEffects));

            // As recompute: behind a running solve or a dialog, no step could say what it measured.
            var liveness = SolverState.Shared.Derive();
            if (liveness.Solving || liveness.ModalInferred)
                return StatusEnvelope.BusyResult(liveness);

            SweepHost host = null;
            ControlChange original = null;
            IReadOnlyList<SweepStep> steps = null;
            JArray sideEffects = null;
            string note = null;
            Guid lastEdit = Guid.Empty;

            var refused = _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var noDocument))
                    return ResponseHelpers.ErrorResponse(noDocument);

                var lookup = new ObjectLookup(doc);
                if (!ToolHelpers.TryGetUnprotectedComponent(lookup, control, out var obj, out var controlError, worksOn: "sweep sets a control"))
                    return ResponseHelpers.ErrorResponse(controlError.In("control", "control"));
                if (!GhControl.TryFor(obj, out var swept, out var problem))
                    return ResponseHelpers.ErrorResponse($"control: {problem}");

                // Every control is an active object: a parameter, or the Expression component.
                var active = (IGH_ActiveObject)obj;
                problem = SweepPlan.ControlRefusal(obj.NickName, doc.Owner != null, active.Locked, obj is IGH_Param param && param.SourceCount > 0);
                if (problem != null)
                    return ResponseHelpers.ErrorResponse(problem);

                if (!TryResolveReads(lookup, targets, out var reads, out var readError))
                    return ResponseHelpers.ErrorResponse(readError);
                if (!SweepPlan.TryPlan(swept, texts, out steps, out problem))
                    return ResponseHelpers.ErrorResponse(problem);

                // Grasshopper's own walk, not the one behind trace: that one stops at a depth limit and
                // leaves out the Cordyceps component, and here either would be a silent miss.
                var solved = doc.FindAllDownstreamObjects(active).Prepend(active).Distinct().ToList();
                var feeds = SweepHeld.Upstream(reads.Select(r => r.Object), SourcesOf);
                var refusal = SweepHeld.Refusal(solved.Where(feeds.Contains).Select(Facts));
                if (refusal != null)
                    return refusal;

                var facts = solved.Select(Facts).ToList();
                refusal = SweepEffects.Refusal(facts, allowed, steps.Count);
                if (refusal != null)
                    return refusal;
                sideEffects = SweepEffects.Find(facts);
                note = SweepPlan.UnfedNote(reads.Where(r => !solved.Contains(r.Object)).Select(r => r.Object.NickName).Distinct().ToList());

                // The only place the sweep may start the watcher. A bridge component is here to answer
                // this call; later, the last one can have gone.
                refusal = SweepPlan.SolverRefusal(
                    SolvePolicy.Refusal(doc.Enabled, GH_Document.EnableSolutions, () => SolutionWatcher.EnsureWatched(doc)), doc.Enabled);
                if (refusal != null)
                    return refusal;

                // Last, so that a refusal above never has to give it back; and before the original is
                // read, because an earlier sweep may still be about to put its own back.
                if (!SweepGate.Shared.TryEnter(obj.NickName, out problem))
                    return ResponseHelpers.ErrorResponse(problem);
                bool ready = false;
                try
                {
                    original = ControlChange.ToCurrent(swept);
                    lastEdit = LastEdit(doc).Id;
                    host = new SweepHost(this, doc, active, swept, reads);
                    // Not past a dam that holds data back: what changes behind it reaches nothing that is
                    // read, until the dam lets it through and says so itself.
                    var watched = SweepHeld.Upstream(reads.Select(r => r.Object), SourcesOf, DamHolds);
                    host.StartWatching(watched.Append(active).Distinct(), solved.Contains);
                    ready = true;
                }
                finally
                {
                    if (!ready)
                    {
                        SweepGate.Shared.Leave();
                        host?.StopWatching();
                    }
                }
                return null;
            });
            if (refused != null)
                return refused;

            void Settled()
            {
                SweepGate.Shared.Leave();
                host.StopWatching();
            }
            return new SweepRun(host, original, lastEdit, steps, TimeSpan.FromSeconds(timeoutSeconds), Settled, restoring: SweepGate.Shared.Restoring)
                .Run()
                .Reply(host.ControlId.ToString(), host.ControlType, sideEffects, note);
        }

        /// <summary>One object to read after each solve.</summary>
        private sealed class SweepRead
        {
            public Guid Id;
            public IGH_ActiveObject Object;
            public string Param;
        }

        private static bool TryResolveReads(ObjectLookup lookup, IReadOnlyList<TreeTarget> targets, out List<SweepRead> reads, out LookupError error)
        {
            reads = new List<SweepRead>();
            var errors = new List<string>();
            var unresolved = new List<UnresolvedId>();
            for (int i = 0; i < targets.Count; i++)
            {
                var target = targets[i];
                if (!ToolHelpers.TryGetUnprotectedComponent(lookup, target.Id, out var obj, out var refusal, worksOn: "sweep reads components and parameters"))
                {
                    errors.Add($"{target.Label}: {refusal.Message}");
                    unresolved.Add(new UnresolvedId(i, target.Id, refusal));
                }
                else if (!TryPorts(obj, target.Param, out _, out var problem))
                    errors.Add($"{target.Label}: {problem}");
                else
                    reads.Add(new SweepRead { Id = obj.InstanceGuid, Object = (IGH_ActiveObject)obj, Param = target.Param });
            }
            var message = $"Nothing was changed. {string.Join("; ", errors)}";
            error = errors.Count == 0 ? null
                : unresolved.Count == 0 ? LookupError.Plain(message)
                : LookupError.Several(message, unresolved, "read");
            return errors.Count == 0;
        }

        // The ports are looked up again at every read, because a component can change its own outputs
        // when it solves.
        private static bool TryPorts(IGH_DocumentObject obj, string param, out IReadOnlyList<IGH_Param> ports, out string error)
        {
            ports = null;
            error = null;
            if (param != null)
            {
                var port = ToolHelpers.ResolveParamOnObject(obj, param, isInput: false, "read", "param", out error);
                if (port == null) return false;
                ports = new[] { port };
                return true;
            }
            if (obj is IGH_Param standalone)
                ports = new[] { standalone };
            else if (obj is IGH_Component component && component.Params.Output.Count > 0)
                ports = component.Params.Output.ToList();
            else
                error = $"{obj.NickName} has no outputs to read";
            return error == null;
        }

        /// <summary>The objects wired into <paramref name="obj"/>.</summary>
        private static IEnumerable<IGH_ActiveObject> SourcesOf(IGH_ActiveObject obj)
        {
            var inputs = obj is IGH_Component component ? component.Params.Input
                : obj is IGH_Param param ? new List<IGH_Param> { param }
                : new List<IGH_Param>();
            return inputs.SelectMany(input => input.Sources)
                .Select(source => (source.Attributes?.GetTopLevel?.DocObject ?? source) as IGH_ActiveObject)
                .Where(source => source != null);
        }

        private static (Guid Id, string Name) LastEdit(GH_Document doc) =>
            doc.UndoServer.UndoCount == 0 ? (Guid.Empty, null) : (doc.UndoServer.UndoGuids[0], doc.UndoServer.FirstUndoName);

        private static SweepObject Facts(IGH_ActiveObject obj) => new SweepObject
        {
            Id = obj.InstanceGuid,
            Name = obj.NickName,
            TypeId = obj.ComponentGuid,
            Disabled = obj.Locked,
            IsBridge = ToolHelpers.IsCordycepsComponent(obj),
            IsScript = ScriptComponents.IsScriptComponent(obj),
            IsCluster = obj is IGH_DocumentOwner,
            IsOwnLibrary = Instances.ComponentServer.FindAssemblyByObject(obj)?.IsCoreLibrary == true,
            StreamsToFile = obj is GH_Panel panel && panel.Properties.StreamContents,
            IsRecorder = obj is GH_DataRecorder,
            Records = obj is GH_DataRecorder recorder && recorder.RecordData,
            DamHolds = DamHolds(obj)
        };

        private static bool DamHolds(IGH_ActiveObject obj) =>
            obj is GH_DataDamComponent dam && dam.Mode != GH_DataDamComponent.BufferMode.Always;

        /// <summary>The live document and control for <see cref="SweepRun"/>. Decides nothing.</summary>
        private sealed class SweepHost : ISweepHost
        {
            private readonly GhDocumentTool _tool;
            private readonly GH_Document _doc;
            private readonly IGH_ActiveObject _object;
            private readonly IReadOnlyList<SweepRead> _reads;
            private readonly List<(IGH_ActiveObject Object, IGH_DocumentObject.SolutionExpiredEventHandler Handler)> _watched =
                new List<(IGH_ActiveObject, IGH_DocumentObject.SolutionExpiredEventHandler)>();

            // RhinoApp.InvokeOnUiThread does not return on macOS until the main thread has run the
            // work, so calling it from the request thread or a retry timer would wait out the solve
            // that Post is promised not to wait for. These make the wait on one background thread
            // each, and fold repeats asked for meanwhile into one post: the restore attempt and the
            // unwatch are both safe to run again and both look at the canvas when they run.
            private readonly CoalescingPoster _posts = new CoalescingPoster(
                work => RhinoApp.InvokeOnUiThread(work),
                ex => DebugLog.Error($"sweep: work queued for the UI thread failed: {ex}"));
            private readonly CoalescingPoster _unwatch = new CoalescingPoster(
                work => RhinoApp.InvokeOnUiThread(work),
                ex => DebugLog.Warn($"sweep: could not stop watching the canvas: {ex.Message}"));

            public SweepHost(GhDocumentTool tool, GH_Document doc, IGH_ActiveObject obj, IControl control, IReadOnlyList<SweepRead> reads)
            {
                _tool = tool;
                _doc = doc;
                _object = obj;
                _reads = reads;
                Control = control;
                ControlId = obj.InstanceGuid;
                ControlType = obj.GetType().Name;
            }

            public IControl Control { get; private set; }
            public Guid ControlId { get; }
            public string ControlType { get; }

            public SweepWatch Watch { get; } = new SweepWatch();

            /// <summary>
            /// Report the expiries of <paramref name="objects"/> to <see cref="Watch"/>. UI thread only.
            /// Grasshopper's own handler was added first and may solve before ours runs, but in the same
            /// UI message, so ours has run by the time the sweep looks again.
            /// </summary>
            public void StartWatching(IEnumerable<IGH_ActiveObject> objects, Func<IGH_ActiveObject, bool> swept)
            {
                foreach (var obj in objects)
                {
                    var id = obj.InstanceGuid;
                    var name = NodeRead.Try(() => obj.NickName, _ => null) ?? id.ToString();
                    var isSwept = swept(obj);
                    IGH_DocumentObject.SolutionExpiredEventHandler handler = (sender, e) => Watch.Expired(name, isSwept);
                    obj.SolutionExpired += handler;
                    _watched.Add((obj, handler));
                }
            }

            /// <summary>
            /// From any thread, without waiting: a sweep that set nothing ends on the request's own,
            /// and its reply must not wait for a solve. On the UI thread the handlers come off at once;
            /// elsewhere that is queued. A handler left on because Rhino dropped the work only writes
            /// to a <see cref="Watch"/> nobody reads any more.
            /// </summary>
            public void StopWatching()
            {
                if (RhinoApp.InvokeRequired)
                {
                    _unwatch.Request(Unwatch);
                    return;
                }
                try
                {
                    Unwatch();
                }
                catch (Exception ex) // prawduct:allow prawduct/broad-except -- runs as the sweep settles, on some paths because Rhino has just refused other work; a throw here would lose the reply with the rows and the original value
                {
                    DebugLog.Warn($"sweep: could not stop watching the canvas: {ex.Message}");
                }
            }

            // UI thread only.
            private void Unwatch()
            {
                foreach (var (obj, handler) in _watched)
                    obj.SolutionExpired -= handler;
                _watched.Clear();
            }

            public void OnUiThread(Action work) => _tool._context.ExecuteOnUiThread(work);

            public void Post(Action work, Action<Exception> refused) => _posts.Request(work, refused);

            public void After(TimeSpan delay, Action work) => Task.Delay(delay).ContinueWith(_ => work(), TaskScheduler.Default);

            // The Idle event, not Post: posted work runs whenever Grasshopper next pumps messages,
            // which it does in the middle of a solve, so it could come straight back here.
            public void WhenIdle(Action work)
            {
                void Idle(object sender, EventArgs e)
                {
                    RhinoApp.Idle -= Idle;
                    try
                    {
                        work();
                    }
                    catch (Exception ex) // prawduct:allow prawduct/broad-except -- runs inside Rhino's Idle event: the pinned RhinoCommon raises every handler inside one try, so a throw would stop the other plugins' handlers after this one (Rhino 8.38 guards each handler, and only reports to its own debug output); the restore it carries answers its own failures, so this is the last guard
                    {
                        DebugLog.Error($"sweep: work run when Rhino was idle failed: {ex}");
                    }
                }
                RhinoApp.Idle += Idle;
            }

            public bool UiHeld => SweepPlan.UiHeld(SolverState.Shared.Derive());

            public SweepView Look()
            {
                var open = _tool._context.IsOpen(_doc);
                string focusError = null;
                if (open)
                {
                    if (!ToolHelpers.TryGetActiveDocument(_tool._context, out var focused, out var noDocument))
                        focusError = noDocument.ToString();
                    else if (!ReferenceEquals(focused, _doc))
                        focusError = $"'{focused.DisplayName}' is focused now; the sweep was working on '{_doc.DisplayName}'.";
                }
                var edit = open ? LastEdit(_doc) : default;
                var hasControl = open && Holds(_object);
                if (hasControl && GhControl.TryFor(_object, out var control, out _))
                    Control = control;
                return new SweepView
                {
                    Open = open,
                    FocusError = focusError,
                    HasControl = hasControl,
                    SolverOn = open && _doc.Enabled,
                    SolutionsOn = GH_Document.EnableSolutions,
                    // Both: after a solve nested in another ends, the document's own state no longer
                    // says that the outer one is running, and the record is lost if the watcher stops.
                    Solving = open && (_doc.SolutionState == GH_ProcessStep.Process || SolverState.Shared.IsSolving(_doc.DocumentID)),
                    LastEdit = edit.Id,
                    LastEditName = edit.Name
                };
            }

            public void Expire() => _object.ExpireSolution(false);

            public SweepSolve Solve()
            {
                var scheduling = SolveCoordinator.Schedule(_doc, expireAll: false, startWatcher: false);
                return scheduling.Refusal != null
                    ? SweepSolve.RefusedWith(new SolveOutcome(scheduling.Refusal.Value, elapsedMs: 0, documentEnabled: scheduling.DocumentEnabled))
                    : SweepSolve.Scheduled(budget => _tool.AwaitSolve(scheduling, budget));
            }

            public void SolveUnwatched() => SolveCoordinator.ScheduleUnwatched(_doc);

            // An object that throws is that entry's error: the caller asked for the others too.
            public JArray Read() => new JArray(_reads.Select(read => NodeRead.Try(() => ReadOne(read), ex =>
            {
                DebugLog.Error($"sweep: object {read.Id} could not be read: {ex}");
                return new JObject { ["id"] = read.Id.ToString(), ["error"] = $"the object threw while being read: {NodeRead.MessageOf(ex)}" };
            })));

            public void Log(string message) => DebugLog.WriteLine(message);

            public void LogError(string message) => DebugLog.Error(message);

            private JObject ReadOne(SweepRead read)
            {
                var entry = new JObject { ["id"] = read.Id.ToString(), ["name"] = read.Object.NickName };
                IReadOnlyList<IGH_Param> ports = null;
                var error = Holds(read.Object) ? null : "it was removed from the canvas during the sweep";
                if (error == null) TryPorts(read.Object, read.Param, out ports, out error);
                if (error != null)
                {
                    entry["error"] = error;
                    return entry;
                }

                entry["outputs"] = new JArray(ports.Select(p => JObject.FromObject(ValuePreview.OutputEntry(p.Name, p.TypeName, DataTreeReader.ReadValues(p)))));

                var message = DataTreeReader.MessageOf(read.Object);
                if (message != null) entry["message"] = message;
                var state = DataTreeReader.StateOf(read.Object);
                if (state != OwnerState.Computed)
                {
                    entry["solved"] = false;
                    var note = TreeStatusText.OwnerNote(state, null, false);
                    if (note != null) entry["note"] = note;
                }
                return entry;
            }

            private bool Holds(IGH_DocumentObject obj) => ReferenceEquals(_doc.FindObject(obj.InstanceGuid, true), obj);
        }
    }
}
