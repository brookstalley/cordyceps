using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Cordyceps.Core.Canvas
{
    /// <summary>The <c>gh_canvas(action='group_list')</c> reply as a projection of the snapshot. Host-free.</summary>
    public static class GroupListView
    {
        /// <summary>
        /// Every group, in document order. One whose bounds could not be read (a member threw when
        /// asked for its own) has null for them and is named in <c>unread</c>. One that lists the id of
        /// an object no longer there has it in <c>memberIds</c>, as the group does, and again in
        /// <c>notOnCanvas</c>. A group the document holds but does not show is not listed, and
        /// <c>unread</c> names it. Needs a Listing snapshot.
        /// </summary>
        public static JObject Reply(CanvasSnapshot snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            snapshot.RequireListing(nameof(GroupListView));

            var unread = new UnreadObjects();
            var groups = new JArray();
            foreach (var g in snapshot.Groups)
            {
                unread.AddParts(g.Id, g.Unread, NodePart.Bounds);
                var group = new JObject
                {
                    ["id"] = g.Id.ToString(),
                    ["name"] = g.NickName,
                    ["color"] = g.Color,
                    ["memberCount"] = g.ListedIds.Count,
                    ["memberIds"] = new JArray(g.ListedIds.Select(id => id.ToString())),
                    ["bounds"] = g.Unread.ContainsKey(NodePart.Bounds)
                        ? null
                        : new JObject { ["x"] = g.Bounds.X, ["y"] = g.Bounds.Y, ["width"] = g.Bounds.Width, ["height"] = g.Bounds.Height }
                };
                if (g.StaleIds.Count > 0) group["notOnCanvas"] = new JArray(g.StaleIds.Select(id => id.ToString()));
                groups.Add(group);
            }

            var reply = new JObject { ["success"] = true, ["count"] = groups.Count, ["groups"] = groups };
            var threw = unread.Text("the bounds of these groups are null here (a member of each threw)", inStatus: false);
            var hidden = HiddenText(snapshot.HiddenGroupIds);
            if (threw != null || hidden != null)
                reply["unread"] = threw != null && hidden != null ? $"{hidden}. Also, {threw}" : hidden ?? threw;
            return reply;
        }

        private static string HiddenText(IReadOnlyList<Guid> ids)
        {
            if (ids.Count == 0) return null;
            var named = ids.Take(NodeRead.NamedCap).Select(id => id.ToString()).ToList();
            if (ids.Count > NodeRead.NamedCap) named.Add($"+{ids.Count - NodeRead.NamedCap} more");
            return $"{ids.Count} group(s) are held by the document but not shown on the canvas, so they are not listed: {string.Join("; ", named)}";
        }
    }
}
