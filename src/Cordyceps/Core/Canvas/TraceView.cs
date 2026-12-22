using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace Cordyceps.Core.Canvas
{
    /// <summary>
    /// <c>gh_inspect(action='trace')</c>: everything that feeds an object, or everything it feeds, as
    /// a walk over the snapshot's wires. Host-free.
    /// </summary>
    public static class TraceView
    {
        /// <summary>Objects further from the start than this are listed but not followed.</summary>
        public const int MaxDepth = 50;

        /// <summary>
        /// The whole reply. <paramref name="direction"/> <c>downstream</c> (case ignored) follows
        /// outputs; anything else follows inputs. Rows are in depth-first order, by port and then by
        /// wire. An object several paths reach has one row, for the first path that got there, so its
        /// <c>depth</c> and <c>via</c> describe that path. The start has a row only when a wiring loop
        /// leads back to it. An object that could not be read carries <c>error</c>; the wires into it
        /// are unknown, so the walk cannot go through it upstream. Needs a Full snapshot.
        /// </summary>
        public static JObject Reply(CanvasSnapshot snapshot, Guid startId, string direction)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));

            var start = snapshot.Node(startId);
            if (start == null)
                return new JObject
                {
                    ["success"] = false,
                    ["error"] = $"{startId} is in the document but is not a readable canvas object, so it cannot be traced."
                };

            var effectiveDirection = direction?.ToLowerInvariant() ?? "upstream";
            var rows = Walk(snapshot, start, downstream: effectiveDirection == "downstream");

            var startEntry = new JObject { ["id"] = start.Id.ToString(), ["name"] = start.TypeName };
            if (start.ReadError != null) startEntry["error"] = start.ReadError;
            var reply = new JObject
            {
                ["success"] = true,
                ["start"] = startEntry,
                ["direction"] = effectiveDirection,
                ["count"] = rows.Count,
                ["trace"] = rows
            };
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

        private static JArray Walk(CanvasSnapshot snapshot, CanvasNode start, bool downstream)
        {
            var rows = new JArray();
            // Two sets, because being listed and being followed differ at the depth limit: an object
            // first met there has its row but was not followed, and a shorter path must still follow it.
            var listed = new HashSet<Guid>();
            var followed = new HashSet<Guid>();

            void Follow(CanvasNode node, int depth)
            {
                if (depth > MaxDepth || !followed.Add(node.Id)) return;
                foreach (var wire in downstream ? snapshot.WiresFrom(node.Id) : snapshot.WiresInto(node.Id))
                {
                    var next = snapshot.Node(downstream ? wire.TargetId : wire.SourceId);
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
