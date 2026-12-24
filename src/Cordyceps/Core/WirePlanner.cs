using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core.Canvas;
using Cordyceps.Core.Edits;
using Grasshopper.Kernel;

namespace Cordyceps.Core
{
    /// <summary>What a call names a wire's two ends by, so a refusal says which of its own arguments to correct.</summary>
    internal sealed class WireArguments
    {
        /// <summary><c>gh_wire</c>: an object and a port for each end.</summary>
        public static readonly WireArguments Wire = new WireArguments("sourceId", "sourceParam", "targetId", "targetParam");

        /// <summary>A batch's connect step: one address for each end.</summary>
        public static readonly WireArguments Batch = new WireArguments("from", "from", "to", "to");

        private WireArguments(string source, string sourcePort, string target, string targetPort)
        {
            Source = source;
            SourcePort = sourcePort;
            Target = target;
            TargetPort = targetPort;
        }

        public string Source { get; }
        public string SourcePort { get; }
        public string Target { get; }
        public string TargetPort { get; }
    }

    /// <summary>One reason a wire cannot be made: the argument at fault (null for the wire as a whole) and the entry's reply.</summary>
    internal sealed class WireFault
    {
        public WireFault(string argument, object reply)
        {
            Argument = argument;
            Reply = reply;
        }

        public string Argument { get; }
        public object Reply { get; }
    }

    /// <summary>One wire a call may make: both ends resolved, and nothing against it.</summary>
    internal sealed class WirePlan
    {
        public WirePlan(IGH_DocumentObject sourceObject, IGH_Param output, IGH_DocumentObject targetObject, IGH_Param input, string closedLoop = null)
        {
            SourceObject = sourceObject;
            Output = output;
            TargetObject = targetObject;
            Input = input;
            ClosedLoop = closedLoop;
        }

        public IGH_DocumentObject SourceObject { get; }
        public IGH_Param Output { get; }
        public IGH_DocumentObject TargetObject { get; }
        public IGH_Param Input { get; }

        /// <summary>The loop this wire closes, worded for the reply; null when it closes none.</summary>
        public string ClosedLoop { get; }

        /// <summary>
        /// Whether both ports are still on their objects. An object can change its ports as it joins the
        /// document, and a wire to a port it dropped would go nowhere.
        /// </summary>
        public bool PortsArePresent =>
            UndoEvents.Outputs(SourceObject).Contains(Output) && UndoEvents.Inputs(TargetObject).Contains(Input);

        /// <summary>
        /// Make the wire inside <paramref name="tx"/>. Recording the target input's sources also has its
        /// component recomputed once at commit. <c>AddSource</c> ignores a wire that already exists; such
        /// a connection changes nothing, so it records nothing, and a call that makes no new wire pushes
        /// no undo step.
        /// </summary>
        public void Apply(EditTransaction tx)
        {
            if (Input.Sources.Contains(Output)) return;
            tx.RecordWires(Input);
            Input.AddSource(Output);
        }

        /// <summary>What <c>connect</c> replies for the wire.</summary>
        public object Reply()
        {
            var source = new { id = SourceObject.InstanceGuid.ToString(), name = SourceObject.NickName ?? SourceObject.Name, param = Output.Name };
            var target = new { id = TargetObject.InstanceGuid.ToString(), name = TargetObject.NickName ?? TargetObject.Name, param = Input.Name };
            // The field is there only when the wire closes a loop the caller asked for.
            return ClosedLoop == null
                ? (object)new { success = true, source, target }
                : new { success = true, source, target, loop = ClosedLoop };
        }
    }

    /// <summary>
    /// The one judgement of a wire before it is made: both objects and ports exist, neither object
    /// stands in for a missing plugin's, the source gives output, the target takes input, and the wire
    /// closes no loop unless the caller allows one. <c>gh_wire</c> <c>connect</c> and <c>validate</c> and a batch's <c>connect</c>
    /// step all answer from here, so they cannot disagree. <c>disconnect</c> does not: a wire that
    /// should never have been made must still be removable. UI thread only.
    /// </summary>
    internal static class WirePlanner
    {
        /// <summary>
        /// Judge one wire without making it. Null with <paramref name="refusal"/>, the entry's reply,
        /// when it cannot be made: the first reason found.
        /// </summary>
        /// <param name="allowLoop">True when the caller wants a wire that closes a loop made; the plan then names the loop.</param>
        public static WirePlan Plan(ObjectLookup lookup, CanvasLoops loops, string srcId, string srcParam,
            string tgtId, string tgtParam, bool allowLoop, out object refusal)
        {
            var plan = Judge(lookup, loops, srcId, srcParam, tgtId, tgtParam, WireArguments.Wire, everyEnd: false, allowLoop, out var faults);
            refusal = plan == null ? faults[0].Reply : null;
            return plan;
        }

        /// <summary>
        /// The same judgement for a caller that wants both ends' faults at once: null with one fault for
        /// each end that has one, or the loop the wire would close.
        /// </summary>
        public static WirePlan PlanBothEnds(ObjectLookup lookup, CanvasLoops loops, string srcId, string srcParam,
            string tgtId, string tgtParam, WireArguments arguments, out IReadOnlyList<WireFault> faults)
            => Judge(lookup, loops, srcId, srcParam, tgtId, tgtParam, arguments, everyEnd: true, allowLoop: false, out faults);

        private static WirePlan Judge(ObjectLookup lookup, CanvasLoops loops, string srcId, string srcParam,
            string tgtId, string tgtParam, WireArguments arguments, bool everyEnd, bool allowLoop, out IReadOnlyList<WireFault> faults)
        {
            var source = new End("Source", srcId, srcParam, arguments.Source, arguments.SourcePort, isInput: false);
            var target = new End("Target", tgtId, tgtParam, arguments.Target, arguments.TargetPort, isInput: true);
            faults = WireEnds.Ask(new[] { source, target }, new Func<End, WireFault>[] { end => FindObject(lookup, end), RefusePlaceholder, FindPort }, everyEnd);
            if (faults.Count > 0) return null;

            var loop = loops.Check.Find(source.Object.InstanceGuid, target.Object.InstanceGuid);
            if (loop == null)
                return new WirePlan(source.Object, source.Port, target.Object, target.Port);

            // AddSource ignores a parameter as its own source, so no request makes that wire.
            var verdict = WireLoopPolicy.Judge(loop, loops.Names(loop), allowLoop, ReferenceEquals(source.Port, target.Port));
            if (verdict.Refusal == null)
                return new WirePlan(source.Object, source.Port, target.Object, target.Port, verdict.ClosedLoop);

            faults = new[] { new WireFault(null, new { success = false, error = verdict.Refusal }) };
            return null;
        }

        /// <summary>One end of the wire as the caller wrote it, and what has been found out about it.</summary>
        private sealed class End
        {
            public End(string label, string id, string spec, string argument, string portArgument, bool isInput)
            {
                Label = label;
                Id = id;
                Spec = spec;
                Argument = argument;
                PortArgument = portArgument;
                IsInput = isInput;
            }

            public string Label { get; }
            public string Id { get; }
            public string Spec { get; }
            public string Argument { get; }
            public string PortArgument { get; }
            public bool IsInput { get; }

            public IGH_DocumentObject Object { get; set; }
            public IGH_Param Port { get; set; }
        }

        // Each question below answers with what is wrong with the end, or null.

        private static WireFault FindObject(ObjectLookup lookup, End end)
        {
            if (!ToolHelpers.TryGetUnprotectedComponent(lookup, end.Id, out var obj, out var error))
                return new WireFault(end.Argument, error.In(end.Argument, end.Label).ToReply());
            end.Object = obj;
            return null;
        }

        // Judged before the grips and the ports: a placeholder has both, and none of them works.
        // It has no port names either, so its own refusal is the only useful one.
        private static WireFault RefusePlaceholder(End end) => MissingPlugin.IsPlaceholder(end.Object)
            ? new WireFault(end.Argument, new { success = false, error = $"{end.Label}: {WireRefusal.IsPlaceholder(end.Id, end.Object.Name)}" })
            : null;

        // Only a free-floating object can lack a grip; a component's port always has the one for
        // its side. The grip is judged before the port spec: correcting the port name of an
        // object that has no such side would only lead to the second refusal.
        private static WireFault FindPort(End end)
        {
            string error;
            if (end.IsInput)
            {
                if (end.Object is IGH_Param into && !ToolHelpers.TakesInput(into))
                    error = WireRefusal.TakesNoInput(end.Id, end.Object.Name);
                else
                    end.Port = ToolHelpers.ResolveParamOnObject(end.Object, end.Spec, isInput: true, "wire", end.PortArgument, out error);
                if (end.Port != null) return null;

                var available = UndoEvents.Inputs(end.Object).Where(ToolHelpers.TakesInput).Select(p => p.Name).ToList();
                return new WireFault(end.PortArgument, new { success = false, error = $"{end.Label}: {error}", availableInputs = available });
            }
            else
            {
                if (end.Object is IGH_Param from && !ToolHelpers.GivesOutput(from))
                    error = WireRefusal.GivesNoOutput(end.Id, end.Object.Name);
                else
                    end.Port = ToolHelpers.ResolveParamOnObject(end.Object, end.Spec, isInput: false, "wire", end.PortArgument, out error);
                if (end.Port != null) return null;

                var available = UndoEvents.Outputs(end.Object).Where(ToolHelpers.GivesOutput).Select(p => p.Name).ToList();
                return new WireFault(end.PortArgument, new { success = false, error = $"{end.Label}: {error}", availableOutputs = available });
            }
        }
    }

    /// <summary>
    /// Reads the live canvas for <see cref="WireLoopCheck"/> and names the objects of a loop it
    /// finds. One per call, on the UI thread, used only before the call changes a wire. An object the
    /// call has yet to create has no wires of its own; those the call gives it are reported to
    /// <see cref="Check"/> as they are accepted.
    /// </summary>
    internal sealed class CanvasLoops
    {
        private readonly ObjectLookup _lookup;

        public CanvasLoops(ObjectLookup lookup)
        {
            _lookup = lookup;
            Check = new WireLoopCheck(FeedersOf);
        }

        public WireLoopCheck Check { get; }

        private IEnumerable<Guid> FeedersOf(Guid id)
        {
            var obj = _lookup.FindObject(id);
            if (obj == null) return Enumerable.Empty<Guid>();
            // A source with no attributes or owner is a leftover of undo or teardown, not a canvas object.
            return UndoEvents.Inputs(obj)
                .SelectMany(input => input.Sources)
                .Select(source => source.Attributes?.GetTopLevel?.DocObject)
                .Where(owner => owner != null)
                .Select(owner => owner.InstanceGuid)
                .Distinct();
        }

        /// <summary>Each object of the loop by a name that resolves back to it, with its type.</summary>
        public List<string> Names(WireLoop loop)
        {
            var names = new DisplayNames(_lookup.Index);
            return loop.Path.Select(id => _lookup.Infrastructure.Contains(id)
                ? "a protected object"
                : $"{names.DisplayName(id)} ({_lookup.FindObject(id)?.Name})").ToList();
        }
    }
}
