using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Cordyceps.Core.Canvas
{
    /// <summary>The <c>gh_wire(action='list')</c> reply as a projection of the snapshot. Host-free.</summary>
    public static class WireListView
    {
        /// <summary>
        /// Every wire, by receiving object, then port, then the port's own order;
        /// <paramref name="onlyFor"/> keeps those that start or end at one object. A wire whose end
        /// did not give its name is listed with a null name. Needs a Listing snapshot.
        /// </summary>
        public static JObject Reply(CanvasSnapshot snapshot, Guid? onlyFor = null)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));

            var wires = snapshot.Wires
                .Where(w => !onlyFor.HasValue || w.SourceId == onlyFor.Value || w.TargetId == onlyFor.Value)
                .ToList();
            var ends = new HashSet<Guid>(wires.SelectMany(w => new[] { w.SourceId, w.TargetId }));

            var reply = new JObject
            {
                ["success"] = true,
                ["count"] = wires.Count,
                ["connections"] = new JArray(wires.Select(w =>
                {
                    var source = snapshot.Node(w.SourceId);
                    var target = snapshot.Node(w.TargetId);
                    return new JObject
                    {
                        ["source"] = End(source, source.OutputFor(w.SourceOutput)),
                        ["target"] = End(target, target.Inputs[w.TargetInput])
                    };
                }))
            };
            if (onlyFor.HasValue) reply["filteredBy"] = onlyFor.Value.ToString();

            var unread = new UnreadObjects();
            foreach (var node in snapshot.Nodes)
            {
                unread.AddParts(node.Id, node.Unread, NodePart.Ports, NodePart.Wires);
                // A name nobody asked to see is not missing from this reply.
                if (ends.Contains(node.Id)) unread.AddParts(node.Id, node.Unread, NodePart.Name, NodePart.PortNames);
            }
            var text = unread.Text("a wire to or from them may be missing here, or have a null name");
            if (text != null) reply["unread"] = text;
            return reply;
        }

        private static JObject End(CanvasNode node, CanvasPort port) => new JObject
        {
            ["componentId"] = node.Id.ToString(),
            ["name"] = node.Unread.ContainsKey(NodePart.Name) ? null : node.TypeName,
            ["param"] = port?.Name
        };
    }
}
