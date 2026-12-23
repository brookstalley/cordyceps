using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Cordyceps.Core.Canvas
{
    /// <summary>
    /// <c>gh_inspect(action='trace')</c>: everything that feeds an object, or everything it feeds, as
    /// a walk over the snapshot's wires. Host-free.
    /// </summary>
    public static class TraceView
    {
        private const string Upstream = "upstream";
        private const string Downstream = "downstream";

        /// <summary>Objects further from the start than this are listed but not followed.</summary>
        public const int MaxDepth = 50;

        /// <summary>The most objects <c>depthLimit</c> names.</summary>
        public const int StoppedCap = 10;

        /// <summary>
        /// Read the <c>direction</c> argument: <c>upstream</c> (also when it is null) or
        /// <c>downstream</c>, case and surrounding space ignored. Anything else is refused, because a
        /// trace the wrong way round looks like a good answer.
        /// </summary>
        public static bool TryParseDirection(string direction, out bool downstream, out string error)
        {
            downstream = false;
            error = null;
            if (direction == null) return true;
            var d = direction.Trim();
            if (string.Equals(d, Upstream, StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(d, Downstream, StringComparison.OrdinalIgnoreCase)) { downstream = true; return true; }
            error = $"direction must be '{Upstream}' or '{Downstream}' (got '{direction}')";
            return false;
        }

        /// <summary>
        /// The reply for an object named the way every action takes one (GUID, 8+ hex prefix or unique
        /// nickname), resolved in this same snapshot, so an object that cannot be read does not stop
        /// another from being found. <paramref name="worksOn"/> is what the refusal of a group says.
        /// </summary>
        public static JObject Reply(CanvasSnapshot snapshot, string id, string direction, string worksOn)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));

            var r = ObjectResolver.Resolve(snapshot, id, ResolveScope.Objects);
            if (!r.IsResolved) return Failure(r.Error + UnnamedText(snapshot, id));
            if (r.Entry.IsGroup)
            {
                var who = r.Entry.NickName.Length == 0 ? $"{r.Entry.Id}" : $"'{r.Entry.NickName}' ({r.Entry.Id})";
                return Failure($"{who} is a group; {worksOn}");
            }
            return Reply(snapshot, r.Entry.Id, direction);
        }

        // An unreadable object may have no nickname here only because asking for it threw, so a name
        // that matched nothing may still be its name.
        private static string UnnamedText(CanvasSnapshot snapshot, string id)
        {
            if (string.IsNullOrWhiteSpace(id) || Guid.TryParse(id, out _)) return string.Empty;
            var unnamed = snapshot.Nodes.Where(n => n.ReadError != null && n.NickName.Length == 0).ToList();
            return unnamed.Count == 0 ? string.Empty
                : $" {unnamed.Count} object(s) could not be read and may carry that name; pass the id if you mean one: {Listed(unnamed.Select(n => n.Id).ToList())}.";
        }

        private static string Listed(IReadOnlyList<Guid> ids) =>
            string.Join(", ", ids.Take(StoppedCap)) + (ids.Count > StoppedCap ? $", and {ids.Count - StoppedCap} more" : "");

        private static JObject Failure(string error) => new JObject { ["success"] = false, ["error"] = error };

        /// <summary>
        /// The whole reply. <paramref name="direction"/> is read by <see cref="TryParseDirection"/>:
        /// downstream follows outputs, upstream follows inputs. Rows are in depth-first order, by port and then by
        /// wire. An object several paths reach has one row, for the first path that got there, so its
        /// <c>depth</c> and <c>via</c> describe that path. The start has a row only when a wiring loop
        /// leads back to it. An object that could not be read carries <c>error</c>; the wires into it
        /// are unknown, so the walk cannot go through it upstream. <c>depthLimit</c> is there only when
        /// <see cref="MaxDepth"/> kept something out of the list. Needs a Full snapshot.
        /// </summary>
        public static JObject Reply(CanvasSnapshot snapshot, Guid startId, string direction)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));

            if (!TryParseDirection(direction, out var downstream, out var directionError)) return Failure(directionError);

            var start = snapshot.Node(startId);
            if (start == null)
                return Failure($"{startId} is in the document but is not a readable canvas object, so it cannot be traced.");

            var rows = Walk(snapshot, start, downstream, out var stopped);

            var startEntry = new JObject { ["id"] = start.Id.ToString(), ["name"] = start.TypeName };
            if (start.ReadError != null) startEntry["error"] = start.ReadError;
            var reply = new JObject
            {
                ["success"] = true,
                ["start"] = startEntry,
                ["direction"] = downstream ? Downstream : Upstream,
                ["count"] = rows.Count,
                ["trace"] = rows
            };
            if (stopped.Count > 0)
                reply["depthLimit"] = $"the list is not complete: a trace goes no further than {MaxDepth + 1} wires from its start, and {stopped.Count} object(s) at that limit have more beyond them; trace from there to go on: {Listed(stopped)}";
            var unread = UnreadText(snapshot);
            if (unread != null) reply["unread"] = unread;
            return reply;
        }

        /// <summary>
        /// What the reader could not see anywhere on the canvas, or null. Any of it may have been part
        /// of this path, so the list may be short.
        /// </summary>
        private static string UnreadText(CanvasSnapshot snapshot)
        {
            var wires = OutlineView.UnreadText(snapshot.UnreadWires);
            var objects = NodeRead.UnreadableText(snapshot);
            if (objects != null) objects = "wires into these objects are missing because they threw while being read: " + objects;
            return wires != null && objects != null ? $"{wires}. Also, {objects}" : wires ?? objects;
        }

        /// <param name="stopped">The objects at the depth limit that lead to something the rows do not list.</param>
        private static JArray Walk(CanvasSnapshot snapshot, CanvasNode start, bool downstream, out List<Guid> stopped)
        {
            var rows = new JArray();
            // Two sets, because being listed and being followed differ at the depth limit: an object
            // first met there has its row but was not followed, and a shorter path must still follow it.
            var listed = new HashSet<Guid>();
            var followed = new HashSet<Guid>();
            var atLimit = new List<Guid>();

            IReadOnlyList<CanvasWire> WiresOf(Guid id) => downstream ? snapshot.WiresFrom(id) : snapshot.WiresInto(id);
            Guid FarEnd(CanvasWire wire) => downstream ? wire.TargetId : wire.SourceId;

            void Follow(CanvasNode node, int depth)
            {
                if (depth > MaxDepth) { atLimit.Add(node.Id); return; }
                if (!followed.Add(node.Id)) return;
                foreach (var wire in WiresOf(node.Id))
                {
                    var next = snapshot.Node(FarEnd(wire));
                    if (listed.Add(next.Id))
                    {
                        var row = new JObject
                        {
                            ["id"] = next.Id.ToString(),
                            ["name"] = next.TypeName,
                            ["depth"] = depth + 1,
                            ["via"] = Via(snapshot, wire)
                        };
                        if (next.ReadError != null) row["error"] = next.ReadError;
                        rows.Add(row);
                    }
                    Follow(next, depth + 1);
                }
            }

            Follow(start, 0);
            // Asked at the end, because a shorter path may have listed what lies beyond by then.
            stopped = atLimit.Distinct().Where(id => WiresOf(id).Any(w => !listed.Contains(FarEnd(w)))).ToList();
            return rows;
        }

        /// <summary>
        /// <c>OUTPUT->INPUT</c>, by port name, in the direction the data flows. An unreadable source's
        /// output is <c>?</c>: its ports are unknown.
        /// </summary>
        private static string Via(CanvasSnapshot snapshot, CanvasWire wire)
        {
            var output = snapshot.Node(wire.SourceId).OutputFor(wire.SourceOutput);
            var input = snapshot.Node(wire.TargetId).Inputs[wire.TargetInput];
            return $"{output?.Name ?? "?"}->{input.Name}";
        }
    }
}
