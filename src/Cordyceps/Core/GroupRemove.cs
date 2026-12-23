using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core.Canvas;

namespace Cordyceps.Core
{
    /// <summary>What <c>group_remove</c> takes out of a group, decided before it changes anything.</summary>
    public sealed class GroupRemovePlan
    {
        internal GroupRemovePlan(IReadOnlyList<Guid> removed, IReadOnlyList<Guid> notOnCanvas, IReadOnlyList<Guid> notMembers)
        {
            Removed = removed;
            NotOnCanvas = notOnCanvas;
            NotMembers = notMembers;
        }

        /// <summary>The ids that leave the group, in the caller's order.</summary>
        public IReadOnlyList<Guid> Removed { get; }

        /// <summary>Those of <see cref="Removed"/> that name no object on the canvas.</summary>
        public IReadOnlyList<Guid> NotOnCanvas { get; }

        /// <summary>Entries that name an object the group does not hold.</summary>
        public IReadOnlyList<Guid> NotMembers { get; }
    }

    /// <summary>
    /// The host-free half of <c>group_remove</c>: what each entry names, and what leaves the group.
    ///
    /// <para>Grasshopper leaves a deleted object's id in its groups, so that undoing the delete
    /// restores the membership. Such an id names no object, so the ordinary lookup cannot find it,
    /// but it is still a member and this is the action that removes members.</para>
    /// </summary>
    public static class GroupRemove
    {
        /// <summary>
        /// One outcome per entry. An entry that is the full GUID of a listed member with no object on
        /// the canvas is that member; every other entry is whatever <paramref name="resolveObject"/>
        /// says. Only the full GUID, the form every reply prints, selects such a member: it gives up
        /// a membership that undo would restore, so it is never picked by a prefix or a name.
        /// </summary>
        /// <param name="isStale">Whether a listed id names nothing on the canvas. False for a
        /// protected object, which must stay "not found" here as everywhere.</param>
        public static IReadOnlyList<IdOutcome> Resolve(IReadOnlyList<string> texts, IReadOnlyCollection<Guid> memberIds,
            Func<Guid, bool> isStale, Func<string, (Guid? Id, LookupError Error)> resolveObject)
        {
            if (isStale == null) throw new ArgumentNullException(nameof(isStale));
            if (resolveObject == null) throw new ArgumentNullException(nameof(resolveObject));
            return IdBatch.Collect(texts, text =>
                Guid.TryParse(text, out var id) && memberIds.Contains(id) && isStale(id)
                    ? (id, null)
                    : resolveObject(text));
        }

        /// <summary>Sort resolved entries into what leaves the group and what was never in it, each once.</summary>
        public static GroupRemovePlan Plan(IReadOnlyList<IdOutcome> outcomes, IReadOnlyCollection<Guid> memberIds,
            Func<Guid, bool> isStale)
        {
            var named = IdBatch.DistinctIds(outcomes);
            var removed = named.Where(memberIds.Contains).ToList();
            return new GroupRemovePlan(removed, removed.Where(isStale).ToList(), named.Where(id => !memberIds.Contains(id)).ToList());
        }
    }
}
