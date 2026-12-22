using System;
using System.Collections.Generic;
using System.Drawing;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Cordyceps.Core
{
    /// <summary>An id a group lists that <c>gh_canvas(action='group_move')</c> did not move, and why.</summary>
    public sealed class UnmovedMember
    {
        public UnmovedMember(string id, string error)
        {
            Id = id;
            Error = error;
        }

        [JsonProperty("id")]
        public string Id { get; }

        [JsonProperty("error")]
        public string Error { get; }
    }

    /// <summary>A group's members, split by whether a move can shift them.</summary>
    public sealed class GroupMoveSplit<T>
    {
        public GroupMoveSplit(IReadOnlyList<T> movable, IReadOnlyList<UnmovedMember> notMoved, int failedCount)
        {
            Movable = movable;
            NotMoved = notMoved;
            FailedCount = failedCount;
        }

        /// <summary>The members to move, in the group's order.</summary>
        public IReadOnlyList<T> Movable { get; }

        /// <summary>Every other id the group lists, with the reason.</summary>
        public IReadOnlyList<UnmovedMember> NotMoved { get; }

        /// <summary>How many of <see cref="NotMoved"/> are on the canvas and so should have moved.</summary>
        public int FailedCount { get; }
    }

    /// <summary>
    /// The host-free half of <c>group_move</c>: every id the group lists either moves or is named in
    /// the reply with a reason.
    ///
    /// <para>An id with no object is reported but does not fail the call. Grasshopper leaves a deleted
    /// object's id in its groups, so that undoing the delete restores the membership; a failure for it
    /// would fail every later move of that group, with nothing the caller could do. A member that is
    /// on the canvas and cannot be moved does fail the call.</para>
    /// </summary>
    public static class GroupMove
    {
        public static GroupMoveSplit<T> Split<T>(IEnumerable<Guid> memberIds, Func<Guid, T> find,
            Func<T, bool> hasPosition, Func<T, string> nickname) where T : class
        {
            var movable = new List<T>();
            var notMoved = new List<UnmovedMember>();
            int failed = 0;
            foreach (var id in memberIds)
            {
                var member = find(id);
                if (member == null)
                {
                    notMoved.Add(new UnmovedMember(id.ToString(), "No longer on the canvas, though the group still lists it"));
                }
                else if (!hasPosition(member))
                {
                    notMoved.Add(new UnmovedMember(id.ToString(), IdBatch.NoPositionError(nickname(member), id)));
                    failed++;
                }
                else
                {
                    movable.Add(member);
                }
            }
            return new GroupMoveSplit<T>(movable, notMoved, failed);
        }

        /// <summary>
        /// The reply. <c>notMoved</c> appears only when a member was left behind, and
        /// <c>failedCount</c> and <c>error</c> only when one of those is on the canvas.
        /// </summary>
        public static string Reply<T>(Guid groupId, GroupMoveSplit<T> split, double dx, double dy, RectangleF bounds)
        {
            int movedCount = split.Movable.Count;
            var reply = new JObject
            {
                ["success"] = split.FailedCount == 0,
                ["groupId"] = groupId.ToString(),
                ["movedCount"] = movedCount
            };
            if (split.FailedCount > 0)
                reply["failedCount"] = split.FailedCount;
            if (split.NotMoved.Count > 0)
                reply["notMoved"] = JArray.FromObject(split.NotMoved);
            reply["offset"] = JObject.FromObject(new { dx, dy });
            reply["bounds"] = JObject.FromObject(new { x = bounds.X, y = bounds.Y, width = bounds.Width, height = bounds.Height });

            if (split.FailedCount > 0)
            {
                var error = $"{split.FailedCount} of {movedCount + split.FailedCount} member(s) on the canvas could not be moved — see notMoved";
                // success=false invites a retry, which would shift the members that did move a second time.
                if (movedCount > 0 && (dx != 0 || dy != 0))
                    error += $". The other {movedCount} moved, so repeating the call would move them again";
                reply["error"] = error;
            }
            return reply.ToString(Formatting.None);
        }
    }
}
