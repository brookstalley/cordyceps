using System;
using System.Collections.Generic;
using System.Linq;

namespace Cordyceps.Core.Canvas
{
    /// <summary>The loop a wire would close: the objects on it, and whether this call wired part of it.</summary>
    public sealed class WireLoop
    {
        internal WireLoop(IReadOnlyList<Guid> path, bool usesAcceptedWires)
        {
            Path = path;
            UsesAcceptedWires = usesAcceptedWires;
        }

        /// <summary>
        /// The objects in the direction data flows, from the wire's target round to its source; the
        /// wire itself is the step from the last back to the first. One object when it feeds itself.
        /// </summary>
        public IReadOnlyList<Guid> Path { get; }

        /// <summary>True when the loop needs a wire accepted earlier in the same call, not yet on the canvas.</summary>
        public bool UsesAcceptedWires { get; }
    }

    /// <summary>
    /// Pure, host-free check for the wires one call would add: whether each closes a loop. The nodes
    /// are whole objects, not ports, because a component collects every input before it computes any
    /// output, so each of its inputs feeds each of its outputs.
    ///
    /// <para>The canvas is read through a delegate and is not expected to change while an instance
    /// is in use. Wires the call means to add are reported through <see cref="Accept"/>, so two
    /// entries of one bulk call that only close a loop together are caught before either exists.</para>
    /// </summary>
    public sealed class WireLoopCheck
    {
        private readonly Func<Guid, IEnumerable<Guid>> _feedersOf;
        private readonly Dictionary<Guid, List<Guid>> _onCanvas = new Dictionary<Guid, List<Guid>>();
        private readonly Dictionary<Guid, List<Guid>> _accepted = new Dictionary<Guid, List<Guid>>();

        /// <param name="feedersOf">The objects wired into the given object on the canvas; read at most once per object.</param>
        public WireLoopCheck(Func<Guid, IEnumerable<Guid>> feedersOf)
        {
            _feedersOf = feedersOf ?? throw new ArgumentNullException(nameof(feedersOf));
        }

        /// <summary>Count a wire this call will add when judging the wires after it.</summary>
        public void Accept(Guid source, Guid target)
        {
            if (!_accepted.TryGetValue(target, out var feeders))
                _accepted[target] = feeders = new List<Guid>();
            if (!feeders.Contains(source)) feeders.Add(source);
        }

        /// <summary>
        /// The shortest loop a wire from <paramref name="source"/> into <paramref name="target"/>
        /// would close, or null when it closes none. Walks upstream from the source: if the target
        /// already feeds it, the wire completes the circle. Iterative and with a seen-set, so a long
        /// chain, or a loop already on the canvas, cannot run it away.
        /// </summary>
        public WireLoop Find(Guid source, Guid target)
        {
            if (source == target) return new WireLoop(new[] { source }, usesAcceptedWires: false);

            // For each object reached, the object it feeds on the way down to the source.
            var feeds = new Dictionary<Guid, Guid> { [source] = source };
            var queue = new Queue<Guid>();
            queue.Enqueue(source);

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                foreach (var feeder in OnCanvas(current).Concat(Accepted(current)))
                {
                    if (feeds.ContainsKey(feeder)) continue;
                    feeds[feeder] = current;
                    if (feeder == target) return Trace(target, source, feeds);
                    queue.Enqueue(feeder);
                }
            }
            return null;
        }

        private WireLoop Trace(Guid target, Guid source, Dictionary<Guid, Guid> feeds)
        {
            var path = new List<Guid> { target };
            bool usesAccepted = false;
            for (var at = target; at != source; at = feeds[at])
            {
                var next = feeds[at];
                usesAccepted |= !OnCanvas(next).Contains(at);
                path.Add(next);
            }
            return new WireLoop(path, usesAccepted);
        }

        private List<Guid> OnCanvas(Guid id)
        {
            if (!_onCanvas.TryGetValue(id, out var feeders))
                _onCanvas[id] = feeders = (_feedersOf(id) ?? Enumerable.Empty<Guid>()).ToList();
            return feeders;
        }

        private IEnumerable<Guid> Accepted(Guid id) =>
            _accepted.TryGetValue(id, out var feeders) ? feeders : Enumerable.Empty<Guid>();
    }

    /// <summary>
    /// Recognises what Grasshopper puts on the canvas in place of an object whose plugin is missing.
    /// The interface that marks one is internal to Grasshopper, so it is found by its name.
    /// </summary>
    public static class MissingPlugin
    {
        private const string PlaceholderInterface = "IGH_PlaceholderObject";

        public static bool IsPlaceholder(object canvasObject) =>
            canvasObject != null && canvasObject.GetType().GetInterfaces().Any(i => i.Name == PlaceholderInterface);
    }

    /// <summary>
    /// Why a wire that names two real ports is still refused, in the caller's terms. Host-free so
    /// the wording, which is what an agent acts on, is tested.
    /// </summary>
    public static class WireRefusal
    {
        /// <param name="id">The object as the caller named it.</param>
        /// <param name="typeName">The object's type, e.g. <c>Number Slider</c>.</param>
        public static string TakesNoInput(string id, string typeName) =>
            $"'{id}' is a {typeName}, which takes no input wire (it has no input grip on the canvas). " +
            "Wire from it instead, or if it is a slider, toggle or value list set it with gh_canvas(action='set')";

        /// <param name="id">The object as the caller named it.</param>
        /// <param name="typeName">The object's type, e.g. <c>Quick Graph</c>.</param>
        public static string GivesNoOutput(string id, string typeName) =>
            $"'{id}' is a {typeName}, which gives no output wire (it has no output grip on the canvas). " +
            "Wire from the object that feeds it instead";

        /// <param name="id">The object as the caller named it.</param>
        /// <param name="typeName">The type the placeholder stands in for, as the file names it.</param>
        public static string IsPlaceholder(string id, string typeName) =>
            $"'{id}' is a placeholder for {(string.IsNullOrWhiteSpace(typeName) ? "" : $"'{typeName}', ")}an object whose plugin is not loaded. " +
            "It never computes, so a wire to or from it carries no data. " +
            "Install the plugin and reopen the file, or wire to an installed component instead";

        /// <param name="names">The loop's objects in flow order, as <see cref="WireLoop.Path"/> lists them.</param>
        /// <param name="usesAcceptedWires">Whether part of the loop is wired by this same call.</param>
        /// <param name="offerAllowLoop">
        /// Whether the refusal names <c>allowLoop</c>, which makes the wire in a call to
        /// <c>gh_wire connect</c>; false for a wire no argument can make.
        /// </param>
        public static string ClosesLoop(IReadOnlyList<string> names, bool usesAcceptedWires, bool offerAllowLoop = false)
        {
            if (names == null || names.Count == 0) throw new ArgumentException("A loop has at least one object.", nameof(names));

            var what = names.Count == 1
                ? $"This wire would feed {names[0]} its own output"
                : $"This wire closes a loop: {Circle(names)}";
            return what +
                   (usesAcceptedWires ? " (part of it is wired by earlier entries of this call)" : "") +
                   ". Grasshopper fails an object that depends on itself when it solves, with a recursive or cyclical data stream error. " +
                   (names.Count == 1 ? "Wire from a different object" : "Wire from an object that is not downstream of the target, or disconnect a wire of the loop first") +
                   (offerAllowLoop ? ". If you want the loop, gh_wire(action='connect') makes it with allowLoop=true" : "");
        }

        /// <summary>
        /// Why no argument makes a wire that closes a loop when it runs from a parameter to itself:
        /// Grasshopper's <c>AddSource</c> ignores a parameter as its own source.
        /// </summary>
        public const string ParameterIsNotItsOwnSource = "Grasshopper ignores a wire from a parameter to itself, so none can be made";

        /// <summary>
        /// The loop a wire made on request closed, for the reply that reports the wire. Names the
        /// objects as <see cref="ClosesLoop"/> does and adds nothing else.
        /// </summary>
        public static string ClosedLoop(IReadOnlyList<string> names, bool usesAcceptedWires)
        {
            if (names == null || names.Count == 0) throw new ArgumentException("A loop has at least one object.", nameof(names));

            return (names.Count == 1 ? $"{names[0]} feeds itself" : Circle(names)) +
                   (usesAcceptedWires ? " (part of it is wired by earlier entries of this call)" : "");
        }

        private static string Circle(IReadOnlyList<string> names) => $"{string.Join(" → ", names)} → {names[0]}";
    }

    /// <summary>What to do with a wire that closes a loop: <see cref="Refusal"/> when it is not made, else <see cref="ClosedLoop"/>.</summary>
    public sealed class WireLoopVerdict
    {
        internal WireLoopVerdict(string refusal, string closedLoop)
        {
            Refusal = refusal;
            ClosedLoop = closedLoop;
        }

        /// <summary>The refusal's sentence; null when the wire is made.</summary>
        public string Refusal { get; }

        /// <summary>The loop the wire closes, worded for its reply; null when the wire is refused.</summary>
        public string ClosedLoop { get; }
    }

    /// <summary>
    /// Whether a wire that closes a loop is made. It is not unless the caller asks, and a refusal
    /// names the argument that asks so one retry fixes it. Host-free so the decision, and the words
    /// an agent acts on, are tested.
    /// </summary>
    public static class WireLoopPolicy
    {
        /// <param name="loop">The loop the wire closes.</param>
        /// <param name="names">The loop's objects as <see cref="WireRefusal.ClosesLoop"/> takes them.</param>
        /// <param name="allowLoop">Whether the caller asked for a wire that closes a loop.</param>
        /// <param name="sameParameter">Whether the wire runs from a parameter to itself, which Grasshopper ignores.</param>
        public static WireLoopVerdict Judge(WireLoop loop, IReadOnlyList<string> names, bool allowLoop, bool sameParameter)
        {
            if (allowLoop && !sameParameter)
                return new WireLoopVerdict(null, WireRefusal.ClosedLoop(names, loop.UsesAcceptedWires));

            // A refusal that offered an argument no request can honour would send the caller round again.
            var refusal = WireRefusal.ClosesLoop(names, loop.UsesAcceptedWires, offerAllowLoop: !sameParameter);
            if (sameParameter && allowLoop) refusal += ". " + WireRefusal.ParameterIsNotItsOwnSource;
            return new WireLoopVerdict(refusal, null);
        }
    }

    /// <summary>In what order the two ends of a wire are judged, and how much of what is wrong with them is said.</summary>
    public static class WireEnds
    {
        /// <summary>
        /// Ask each question of every end before the next question, so the first fault is the most basic
        /// thing wrong with the wire. An end that has failed one is asked no more: the later questions
        /// rest on the earlier answers.
        /// </summary>
        /// <param name="ends">The source, then the target.</param>
        /// <param name="questions">Each answers with what is wrong with an end, or null.</param>
        /// <param name="everyEnd">False to stop at the first fault; true for one from each end that has one.</param>
        /// <returns>The faults, in the order of <paramref name="ends"/>; empty when there are none.</returns>
        public static IReadOnlyList<TFault> Ask<TEnd, TFault>(IReadOnlyList<TEnd> ends, IReadOnlyList<Func<TEnd, TFault>> questions, bool everyEnd)
            where TFault : class
        {
            var faults = new TFault[ends.Count];
            foreach (var question in questions)
            {
                for (int i = 0; i < ends.Count; i++)
                {
                    if (faults[i] != null) continue;
                    faults[i] = question(ends[i]);
                    if (faults[i] != null && !everyEnd) return new[] { faults[i] };
                }
            }
            return faults.Where(f => f != null).ToList();
        }
    }
}
