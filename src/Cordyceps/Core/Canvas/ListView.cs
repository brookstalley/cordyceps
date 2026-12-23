using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core.Naming;
using Newtonsoft.Json.Linq;

namespace Cordyceps.Core.Canvas
{
    /// <summary>
    /// The <c>gh_canvas</c> <c>list</c> and <c>find</c> replies as projections of the snapshot: every
    /// object and group, in document order. An object with a part that could not be read is listed with
    /// null for it and named in <c>unread</c>. One the document holds but does not show is left out, and
    /// <c>unread</c> names it too. Needs a Listing snapshot. Host-free.
    /// </summary>
    public static class ListView
    {
        /// <summary>
        /// The <c>list</c> reply. The filters combine: <paramref name="category"/> is an exact ribbon tab
        /// and <paramref name="type"/> part of a type's name, both ignoring case and both met only by
        /// components and parameters; <paramref name="members"/> holds the ids of a group. An object whose
        /// tab or type name could not be read may be one the filter asks for, so it is kept. One that is not
        /// shown is named whatever its tab and type, but only when it is among <paramref name="members"/>.
        /// </summary>
        public static JObject Reply(CanvasSnapshot snapshot, string category = null, string type = null, ISet<Guid> members = null)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            snapshot.RequireListing(nameof(ListView));

            var unread = new UnreadObjects();
            var components = new JArray();
            foreach (var item in Items(snapshot))
            {
                if (members != null && !members.Contains(item.Id)) continue;
                if (!string.IsNullOrEmpty(category) && !item.Unread.ContainsKey(NodePart.Category)
                    && !string.Equals(item.Node?.Listed?.Category, category, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(type) && !(item.HasType && item.Unread.ContainsKey(NodePart.Name))
                    && !(item.HasType && item.TypeName.ToLowerInvariant().Contains(type.ToLowerInvariant()))) continue;

                components.Add(Entry(item));
                unread.AddParts(item.Id, item.Unread, Printed);
            }

            var reply = new JObject { ["success"] = true, ["count"] = components.Count, ["components"] = components };
            AddUnread(reply, NodeRead.Both(
                NodeRead.NotShownText(NotShown(snapshot).Where(id => members == null || members.Contains(id)).ToList(), "object(s)", "listed"),
                unread.Text("what they did not give is null here", inStatus: false)));
            return reply;
        }

        /// <summary>
        /// The <c>find</c> reply: objects whose nickname is <paramref name="nickname"/>, or contains it
        /// ignoring case unless <paramref name="exact"/>. One match is the reply itself. An object whose
        /// nickname could not be read is not a match, but it is named, because it may carry it.
        /// </summary>
        public static JObject FindReply(CanvasSnapshot snapshot, string nickname, bool exact)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            snapshot.RequireListing(nameof(ListView));

            var unread = new UnreadObjects();
            var matches = new List<JObject>();
            foreach (var item in Items(snapshot))
            {
                if (item.Unread.ContainsKey(NodePart.NickName))
                {
                    unread.AddParts(item.Id, item.Unread, NodePart.NickName);
                    continue;
                }
                if (!(exact ? item.NickName == nickname : item.NickName.IndexOf(nickname, StringComparison.OrdinalIgnoreCase) >= 0)) continue;

                matches.Add(Entry(item));
                unread.AddParts(item.Id, item.Unread, Printed);
            }

            JObject reply;
            if (matches.Count == 0)
            {
                reply = new JObject { ["success"] = true, ["found"] = false, ["message"] = $"No component found with nickname '{nickname}'" };
            }
            else if (matches.Count == 1)
            {
                reply = matches[0];
                reply["success"] = true;
                reply["found"] = true;
            }
            else
            {
                reply = new JObject { ["success"] = true, ["found"] = true, ["count"] = matches.Count, ["components"] = new JArray(matches) };
            }
            AddUnread(reply, NodeRead.Both(
                NodeRead.NotShownText(NotShown(snapshot).ToList(), "object(s)", "searched"),
                unread.Text("they may carry this nickname, or have null fields here", inStatus: false)));
            return reply;
        }

        // Groups too: these replies list a group as an object.
        private static IEnumerable<Guid> NotShown(CanvasSnapshot snapshot) =>
            snapshot.HiddenObjectIds.Concat(snapshot.HiddenGroupIds);

        private static readonly NodePart[] Printed =
        {
            NodePart.Name, NodePart.NickName, NodePart.Position, NodePart.Category, NodePart.MessageLevel, NodePart.Ports
        };

        private static void AddUnread(JObject reply, string text)
        {
            if (text != null) reply["unread"] = text;
        }

        /// <summary>An object or a group: the snapshot keeps them apart, the document does not.</summary>
        private sealed class Item
        {
            public int Index;
            public Guid Id;
            public string TypeName, NickName, ClassName;
            public float X, Y;
            public IReadOnlyDictionary<NodePart, string> Unread;

            /// <summary>Null for a group.</summary>
            public CanvasNode Node;

            /// <summary>A component or a parameter object, the only ones a type or a tab is asked of.</summary>
            public bool HasType => Node != null && Node.Kind != NodeKind.Other;
        }

        private static IEnumerable<Item> Items(CanvasSnapshot snapshot) =>
            snapshot.Nodes.Select(n => new Item
                {
                    Index = n.DocumentIndex, Id = n.Id, TypeName = n.TypeName, NickName = n.NickName, ClassName = n.ClassName,
                    X = n.X, Y = n.Y, Unread = n.Unread, Node = n
                })
                .Concat(snapshot.Groups.Select(g => new Item
                {
                    Index = g.DocumentIndex, Id = g.Id, TypeName = g.TypeName, NickName = g.NickName, ClassName = g.ClassName,
                    X = g.Pivot.X, Y = g.Pivot.Y, Unread = g.Unread
                }))
                .OrderBy(i => i.Index);

        private static JObject Entry(Item item)
        {
            JToken Unless(NodePart part, JToken value) => item.Unread.ContainsKey(part) ? JValue.CreateNull() : value;

            var entry = new JObject
            {
                ["id"] = item.Id.ToString(),
                ["name"] = Unless(NodePart.Name, item.TypeName),
                ["nickname"] = Unless(NodePart.NickName, item.NickName),
                ["type"] = item.ClassName,
                ["x"] = Unless(NodePart.Position, item.X),
                ["y"] = Unless(NodePart.Position, item.Y)
            };
            if (!item.HasType) return entry;

            var node = item.Node;
            entry["category"] = node.Listed?.Category;
            entry["subcategory"] = node.Listed?.SubCategory;
            entry["role"] = Unless(NodePart.Category, TypeCandidate.RoleOf(node.Listed?.Category, node.Listed?.SubCategory));
            if (node.Kind == NodeKind.Component)
            {
                entry["inputCount"] = Unless(NodePart.Ports, node.Inputs.Count);
                entry["outputCount"] = Unless(NodePart.Ports, node.Outputs.Count);
                entry["runtimeMessageLevel"] = Unless(NodePart.MessageLevel, LevelText(node.MessageLevel));
            }
            else
            {
                entry["sourceCount"] = Unless(NodePart.Ports, node.Inputs.FirstOrDefault()?.SourceCount ?? 0);
                entry["recipientCount"] = Unless(NodePart.Ports, node.RecipientCount);
            }
            return entry;
        }

        // Grasshopper's own word for no message, which these replies have always carried.
        private static string LevelText(MessageLevel level) => level == MessageLevel.None ? "Blank" : level.ToString();
    }
}
