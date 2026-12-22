using System;
using System.Collections.Generic;
using System.Drawing;
using Newtonsoft.Json;

namespace Cordyceps.Core
{
    /// <summary>A group member <c>gh_canvas(action='group_move')</c> could not move, and why.</summary>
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
        public GroupMoveSplit(IReadOnlyList<T> movable, IReadOnlyList<UnmovedMember> notMoved)
        {
            Movable = movable;
            NotMoved = notMoved;
        }

        /// <summary>The members to move, in the group's order.</summary>
        public IReadOnlyList<T> Movable { get; }

        public IReadOnlyList<UnmovedMember> NotMoved { get; }
    }

    /// <summary>
    /// The host-free half of <c>group_move</c>. A group can list an id that no longer resolves; that
    /// is not the caller's mistake, so the members that can move do, and each of the others is named
    /// in a reply that does not claim success.
    /// </summary>
    public static class GroupMove
    {
        public static GroupMoveSplit<T> Split<T>(IEnumerable<Guid> memberIds, Func<Guid, T> find,
            Func<T, bool> hasPosition, Func<T, string> nickname) where T : class
        {
            var movable = new List<T>();
            var notMoved = new List<UnmovedMember>();
            foreach (var id in memberIds)
            {
                var member = find(id);
                if (member == null)
                    notMoved.Add(new UnmovedMember(id.ToString(), "No object with this id is on the canvas, though the group still lists it"));
                else if (!hasPosition(member))
                    notMoved.Add(new UnmovedMember(id.ToString(), IdBatch.NoPositionError(nickname(member), id)));
                else
                    movable.Add(member);
            }
            return new GroupMoveSplit<T>(movable, notMoved);
        }

        /// <param name="movedCount">The members that have a position, which the offset applies to.</param>
        public static string Reply(Guid groupId, int movedCount, IReadOnlyList<UnmovedMember> notMoved,
            double dx, double dy, RectangleF bounds)
        {
            var offset = new { dx, dy };
            var box = new { x = bounds.X, y = bounds.Y, width = bounds.Width, height = bounds.Height };
            if (notMoved.Count == 0)
                return JsonConvert.SerializeObject(new
                {
                    success = true,
                    groupId = groupId.ToString(),
                    movedCount,
                    offset,
                    bounds = box
                });

            var error = $"{notMoved.Count} of {movedCount + notMoved.Count} member(s) could not be moved — see notMoved";
            // success=false invites a retry, which would shift the members that did move a second time.
            if (movedCount > 0 && (dx != 0 || dy != 0))
                error += $". The other {movedCount} moved, so repeating the call would move them again";

            return JsonConvert.SerializeObject(new
            {
                success = false,
                groupId = groupId.ToString(),
                movedCount,
                failedCount = notMoved.Count,
                notMoved,
                offset,
                bounds = box,
                error
            });
        }
    }
}
