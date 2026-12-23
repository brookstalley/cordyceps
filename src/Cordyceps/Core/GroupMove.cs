using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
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
        public GroupMoveSplit(IReadOnlyList<T> movable, IReadOnlyList<(Guid Id, T Group)> nestedGroups,
            IReadOnlyList<T> hiddenGroups, IReadOnlyList<UnmovedMember> notMoved, int failedCount)
        {
            Movable = movable;
            NestedGroups = nestedGroups;
            HiddenGroups = hiddenGroups;
            NotMoved = notMoved;
            FailedCount = failedCount;
        }

        /// <summary>The objects to move, each once: the group's own and those its nested groups hold.</summary>
        public IReadOnlyList<T> Movable { get; }

        /// <summary>The groups inside the group, at any depth, each once. They follow what they hold.</summary>
        public IReadOnlyList<(Guid Id, T Group)> NestedGroups { get; }

        /// <summary>
        /// Nested groups that are hidden because they also hold one of Cordyceps's own objects. What
        /// else they hold moves with the rest; the groups themselves are not named in the reply.
        /// </summary>
        public IReadOnlyList<T> HiddenGroups { get; }

        /// <summary>Every other id a walked group lists, with the reason.</summary>
        public IReadOnlyList<UnmovedMember> NotMoved { get; }

        /// <summary>How many of <see cref="NotMoved"/> are on the canvas and so should have moved.</summary>
        public int FailedCount { get; }
    }

    /// <summary>
    /// The host-free half of <c>group_move</c>: every id the group lists either moves or is named in
    /// the reply with a reason.
    ///
    /// <para>A group is drawn around its members and has no position of its own, so a nested group
    /// moves by moving what it holds. An object two of the groups hold moves once. Cordyceps's own
    /// objects are left alone and not mentioned: every other action treats them as absent. A group is
    /// hidden with them as soon as it holds one, but the person's own objects in it are not, so those
    /// move.</para>
    ///
    /// <para>An id with no object is reported but does not fail the call. Grasshopper leaves a deleted
    /// object's id in its groups, so that undoing the delete restores the membership; a failure for it
    /// would fail every later move of that group, with nothing the caller could do. A member that is
    /// on the canvas and cannot be moved does fail the call.</para>
    /// </summary>
    public static class GroupMove
    {
        /// <param name="groupId">The group being moved.</param>
        /// <param name="membersOf">What a member lists when it is itself a group; null for any other object.</param>
        /// <param name="isInfrastructure">Whether an id is one of Cordyceps's own objects or groups.</param>
        public static GroupMoveSplit<T> Split<T>(Guid groupId, IEnumerable<Guid> memberIds, Func<Guid, T> find,
            Func<T, bool> hasPosition, Func<T, string> nickname, Func<T, IEnumerable<Guid>> membersOf,
            Func<Guid, bool> isInfrastructure) where T : class
        {
            var movable = new List<T>();
            var nested = new List<(Guid, T)>();
            var hidden = new List<T>();
            var notMoved = new List<UnmovedMember>();
            int failed = 0;
            // Groups can share members, and a file can hold groups that contain each other.
            var seen = new HashSet<Guid> { groupId };

            // listedBy names the group in notMoved; null for a hidden one.
            void Walk(IEnumerable<Guid> ids, string listedBy)
            {
                foreach (var id in ids)
                {
                    var member = find(id);
                    if (isInfrastructure(id))
                    {
                        var held = member == null ? null : membersOf(member);
                        if (held == null || !seen.Add(id)) continue;
                        hidden.Add(member);
                        Walk(held, null);
                        continue;
                    }
                    if (member == null)
                    {
                        // No action reaches a hidden group, so an id only it lists cannot be cleaned.
                        if (listedBy == null) continue;
                        // Named for every group that lists it, since each one has to be cleaned on its own.
                        notMoved.Add(new UnmovedMember(id.ToString(), $"No longer on the canvas, though {listedBy} still lists it"));
                        continue;
                    }
                    if (!seen.Add(id)) continue;

                    var inner = membersOf(member);
                    if (inner != null)
                    {
                        nested.Add((id, member));
                        Walk(inner, $"the nested group '{nickname(member)}' ({id})");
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
            }

            Walk(memberIds, "the group");
            return new GroupMoveSplit<T>(movable, nested, hidden, notMoved, failed);
        }

        /// <summary>
        /// Why the offset cannot be applied, or null. <paramref name="dx"/> and <paramref name="dy"/>
        /// can each be a coordinate the canvas holds while their sum with a member's position is not,
        /// and Grasshopper would put that member at infinity; so every member is checked before the
        /// first one moves.
        /// </summary>
        public static string OffsetRefusal<T>(IEnumerable<T> movable, Func<T, PointF> pivot, Func<T, string> nickname, double dx, double dy)
        {
            foreach (var member in movable)
            {
                var from = pivot(member);
                var beyond = CanvasPosition.Refusal(("x", from.X + (double)(float)dx), ("y", from.Y + (double)(float)dy));
                if (beyond != null)
                    return $"The offset would take '{nickname(member)}' off the canvas: its {beyond}. Nothing was moved.";
            }
            return null;
        }

        /// <summary>
        /// The reply. <c>movedCount</c> counts objects; <c>nestedGroups</c> names the groups whose
        /// contents it includes, and appears only when there are any. <c>notMoved</c> appears only when a member was left behind, and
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
            if (split.NestedGroups.Count > 0)
                reply["nestedGroups"] = new JArray(split.NestedGroups.Select(g => g.Id.ToString()));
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
