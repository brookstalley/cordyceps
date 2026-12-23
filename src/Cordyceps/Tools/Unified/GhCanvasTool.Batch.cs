using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Cordyceps.Core;
using Cordyceps.Core.Batch;
using Cordyceps.Core.Canvas;
using Cordyceps.Core.Edits;
using Cordyceps.Core.Naming;
using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Cordyceps.Tools.Unified
{
    /// <summary>
    /// <c>batch</c>: several edits as one call and one undo step. Every step is checked before the
    /// canvas changes, against the canvas as the steps before it will leave it, and by the code the
    /// single action uses. New objects are built first, as <c>add</c> builds them, and stay out of the
    /// document until every step has passed; later steps are checked against those very objects, so
    /// nothing has to predict what ports or range one will have.
    /// </summary>
    public partial class GhCanvasTool
    {
        private string ActionBatch(string steps, string timeout)
        {
            // Without a timeout the call returns once the solve is scheduled, like any other edit.
            TimeSpan? wait = null;
            if (!string.IsNullOrEmpty(timeout))
            {
                if (!SolvePolicy.TryParseTimeout(timeout, out var seconds, out var timeoutError))
                    return ToolHelpers.ErrorResponse(timeoutError);
                wait = TimeSpan.FromSeconds(seconds);
            }
            if (!BatchRequest.TryParse(steps, out var list, out var stepsError))
                return ToolHelpers.ErrorResponse(stepsError);

            Core.DebugLog.Info($"gh_canvas batch: {list.Count} steps");

            EditTransaction edit = null;
            BatchStep threw = null;
            string reason = null;

            var reply = _context.ExecuteOnUiThread(() =>
            {
                if (!ToolHelpers.TryGetActiveDocument(_context, out var doc, out var error))
                    return ToolHelpers.ErrorResponse(error);

                var planned = new BatchPlan(doc).Check(list, out var refusal);
                if (planned == null)
                    return refusal;

                return _context.Edit(doc, EditReplies.RecordName("gh_canvas", "batch"), tx =>
                {
                    edit = tx;
                    var results = new List<(BatchStep, JObject)>(planned.Count);
                    foreach (var (step, apply) in planned)
                    {
                        // The filter only takes note of the step and lets the exception go on to the
                        // edit, which undoes the steps before it.
                        try { results.Add((step, JObject.FromObject(apply(tx)))); }
                        catch (Exception ex) when (Note(step, ex)) { throw; }
                    }
                    Instances.ActiveCanvas?.Invalidate();
                    return BatchReply.Applied(results);
                }, reportScheduledSolve: true);
            });

            return BatchReply.Finish(reply, threw, reason, () =>
                wait.HasValue && edit?.Scheduling != null ? SolveCoordinator.Await(_context, edit.Scheduling, wait.Value) : null);

            bool Note(BatchStep step, Exception ex)
            {
                threw = step;
                reason = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// The check of one batch: it reads the document and builds the objects the batch adds, and
        /// changes nothing on the canvas. One per call, on the UI thread.
        /// </summary>
        private sealed class BatchPlan
        {
            private readonly ObjectLookup _lookup;
            private readonly CanvasLoops _loops;
            private TypeCatalog _catalog;

            public BatchPlan(GH_Document doc)
            {
                _lookup = new ObjectLookup(doc);
                _loops = new CanvasLoops(_lookup);
            }

            /// <summary>
            /// Check every step, in order. Each step's action, ready to run inside an edit, or null with
            /// <paramref name="refusal"/>, the call's reply, naming every step that cannot be done.
            /// </summary>
            public IReadOnlyList<(BatchStep Step, Func<EditTransaction, object> Apply)> Check(IReadOnlyList<BatchStep> steps, out string refusal)
            {
                var ready = new List<(BatchStep, Func<EditTransaction, object>)>();
                var failed = new List<(BatchStep, IReadOnlyList<BatchFault>)>();
                var notChecked = new List<(BatchStep, IReadOnlyList<int>)>();
                var dependencies = new BatchDependencies(steps);

                foreach (var step in steps)
                {
                    // What is wrong with the step's own text is reported even when it also depends on a
                    // refused step: it needs correcting either way.
                    var faults = step.Faults;
                    if (faults.Count == 0)
                    {
                        var dependsOn = dependencies.DependsOn(step);
                        if (dependsOn.Count > 0)
                        {
                            notChecked.Add((step, dependsOn));
                            dependencies.Missing(step);
                            continue;
                        }
                        faults = dependencies.UsedTooEarly(step, _lookup.Index);
                    }

                    Func<EditTransaction, object> apply = null;
                    if (faults.Count == 0)
                        apply = PlanSafely(step, out faults);

                    if (apply != null)
                    {
                        ready.Add((step, apply));
                        continue;
                    }
                    failed.Add((step, faults));
                    dependencies.Missing(step);
                }

                refusal = failed.Count == 0 ? null : BatchReply.Refused(steps.Count, failed, notChecked);
                return failed.Count == 0 ? ready : null;
            }

            private Func<EditTransaction, object> PlanSafely(BatchStep step, out IReadOnlyList<BatchFault> faults)
            {
                try
                {
                    return Plan(step, out faults);
                }
                catch (Exception ex) // prawduct:allow prawduct/broad-except -- a plugin's object can throw anything while it is built or read; nothing has changed yet, so it is that step's refusal and the other steps are still checked
                {
                    Core.DebugLog.Error($"gh_canvas batch: step {step.Index} ({step.Action}) threw while it was checked: {ex}");
                    faults = new[] { BatchFault.Of(null, $"The object threw while the step was checked: {ex.Message}") };
                    return null;
                }
            }

            private Func<EditTransaction, object> Plan(BatchStep step, out IReadOnlyList<BatchFault> faults)
            {
                switch (step.Kind)
                {
                    case BatchStepKind.Add: return PlanAdd(step, out faults);
                    case BatchStepKind.Set: return PlanSet(step, out faults);
                    case BatchStepKind.Connect: return PlanConnect(step, out faults);
                    case BatchStepKind.Move: return PlanMove(step, out faults);
                    case BatchStepKind.GroupCreate: return PlanGroup(step, out faults);
                    default: throw new ArgumentOutOfRangeException(nameof(step), step.Kind, "No rule for this kind of step.");
                }
            }

            private Func<EditTransaction, object> PlanAdd(BatchStep step, out IReadOnlyList<BatchFault> faults)
            {
                faults = null;
                _catalog ??= ComponentRegistry.BuildCatalog();
                var add = GhCanvasTool.PlanAdd(step.Type, step.X, step.Y, step.Nickname, step.Min, step.Max, step.Value, step.Decimals,
                    _catalog, out var argument, out var refusal);
                if (add == null)
                {
                    faults = new[] { BatchFault.From(argument, EditReplies.ParseBody(refusal)) };
                    return null;
                }

                // Set now as well as when it is added, so a later 'set' is checked against the range
                // this slider will have. Doing it twice leaves the slider the same.
                if (add.Object is GH_NumberSlider slider)
                    ApplySliderPlan(slider, add.Slider);

                _lookup.AddPending(add.Object, new PendingObject(step.Index, step.Ref), isDefaultNickName: string.IsNullOrEmpty(step.Nickname));
                return tx => ApplyAdd(tx, add);
            }

            private Func<EditTransaction, object> PlanSet(BatchStep step, out IReadOnlyList<BatchFault> faults)
            {
                faults = null;
                if (!ToolHelpers.TryGetUnprotectedComponent(_lookup, step.Id, out var obj, out var lookupError))
                    return Refuse(out faults, BatchFault.Of("id", lookupError));
                if (!GhControl.TryFor(obj, out var control, out var error))
                    return Refuse(out faults, BatchFault.Of("id", error));
                if (!ControlChange.TryPlan(control, step.Value, out var change, out error))
                    return Refuse(out faults, BatchFault.Of("value", error));

                return tx =>
                {
                    var held = change.Apply(() => tx.RecordGeneric(obj));
                    return change.Reply(obj.InstanceGuid.ToString(), obj.Name, step.Value, held);
                };
            }

            private Func<EditTransaction, object> PlanConnect(BatchStep step, out IReadOnlyList<BatchFault> faults)
            {
                var addressFaults = new List<BatchFault>();
                if (!BatchAddress.TryRead(_lookup.Index, step.From, out var from, out var fromError))
                    addressFaults.Add(BatchFault.Of("from", fromError));
                if (!BatchAddress.TryRead(_lookup.Index, step.To, out var to, out var toError))
                    addressFaults.Add(BatchFault.Of("to", toError));
                if (addressFaults.Count > 0)
                {
                    faults = addressFaults;
                    return null;
                }

                var wire = WirePlanner.PlanBothEnds(_lookup, _loops, from.Object, from.Port, to.Object, to.Port, WireArguments.Batch, out var wireFaults);
                faults = wireFaults.Select(f => BatchFault.From(f.Argument, JObject.FromObject(f.Reply))).ToList();
                if (wire == null) return null;

                // The steps after this one are judged as if its wire were already there.
                _loops.Check.Accept(wire.SourceObject.InstanceGuid, wire.TargetObject.InstanceGuid);
                return tx =>
                {
                    if (!wire.PortsArePresent)
                        throw new EditRollbackException($"The ports of '{wire.SourceObject.NickName}' or '{wire.TargetObject.NickName}' changed when the object was added, so this wire has no port to end at. Add the object with its own call, then wire it.");
                    wire.Apply(tx);
                    return wire.Reply();
                };
            }

            private Func<EditTransaction, object> PlanMove(BatchStep step, out IReadOnlyList<BatchFault> faults)
            {
                faults = null;
                if (!ToolHelpers.TryGetUnprotectedObject(_lookup, step.Id, out var obj, out var error))
                    return Refuse(out faults, BatchFault.Of("id", error));
                if (obj.Attributes == null)
                    return Refuse(out faults, BatchFault.Of("id", IdBatch.NoPositionError(obj.NickName, obj.InstanceGuid)));

                return tx =>
                {
                    ApplyMove(tx, obj, new PointF((float)step.X, (float)step.Y));
                    return new { success = true, id = obj.InstanceGuid.ToString(), x = step.X, y = step.Y };
                };
            }

            private Func<EditTransaction, object> PlanGroup(BatchStep step, out IReadOnlyList<BatchFault> faults)
            {
                var found = new List<BatchFault>();
                if (!ParseHelpers.TryParseOptionalColor(step.Color, out var color, out var colorError))
                    found.Add(BatchFault.Of("color", colorError));

                var members = new List<IGH_DocumentObject>();
                IReadOnlyList<IdOutcome> outcomes = null;
                if (step.Ids != null
                    && !ToolHelpers.TryResolveIdArray(_lookup, JsonConvert.SerializeObject(step.Ids), "ids", out members, out outcomes, out var idsError))
                    found.Add(BatchFault.Of("ids", idsError));

                faults = found;
                if (found.Count > 0) return null;

                var group = NewGroup(step.Name, color);
                _lookup.AddPending(group, new PendingObject(step.Index, step.Ref), isDefaultNickName: ObjectEntry.IsDefaultGroupName(step.Name));
                return tx => ApplyGroup(tx, group, members, outcomes);
            }

            private static Func<EditTransaction, object> Refuse(out IReadOnlyList<BatchFault> faults, BatchFault fault)
            {
                faults = new[] { fault };
                return null;
            }
        }
    }
}
