using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core;
using Cordyceps.Core.Canvas;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// <c>group_remove</c> takes out a member whose object is gone as well as one that is there, but
    /// only for the member's full GUID, and still refuses an id that names nothing at all.
    /// </summary>
    public class GroupRemoveTests
    {
        private static readonly Guid Live = TestCanvas.Id(1), Stale = TestCanvas.Id(2), Outsider = TestCanvas.Id(3),
            Unknown = TestCanvas.Id(4), Protected = TestCanvas.Id(5);

        private static readonly HashSet<Guid> Members = new HashSet<Guid> { Live, Stale, Protected };

        // As the tool asks it: a protected object is on the canvas, so it is never stale.
        private static bool IsStale(Guid id) => id == Stale || id == Unknown;

        private static (Guid?, LookupError) ResolveObject(string text)
        {
            if (text == "LIVE" || text == Live.ToString()) return (Live, null);
            if (text == Outsider.ToString()) return (Outsider, null);
            return (null, LookupError.Named(LookupCode.UnknownObject, $"Component not found: {text}"));
        }

        private static IReadOnlyList<IdOutcome> Resolve(params string[] texts) =>
            GroupRemove.Resolve(texts, Members, IsStale, ResolveObject);

        [Fact]
        public void LiveStaleAndOutsideEntries_AreEachSortedIntoTheirPlace()
        {
            var outcomes = Resolve("LIVE", Stale.ToString(), Outsider.ToString());
            Assert.Null(IdBatch.AllOrNothingError(outcomes, "ids"));

            var plan = GroupRemove.Plan(outcomes, Members, IsStale);
            Assert.Equal(new[] { Live, Stale }, plan.Removed);
            Assert.Equal(new[] { Stale }, plan.NotOnCanvas);
            Assert.Equal(new[] { Outsider }, plan.NotMembers);
        }

        [Fact]
        public void AnIdThatIsNeitherAnObjectNorAMember_StillFailsTheCall()
        {
            var error = IdBatch.AllOrNothingError(Resolve(Stale.ToString(), Unknown.ToString()), "ids");
            Assert.Equal($"Nothing was changed: 1 of 2 ids did not resolve. ids[1] '{Unknown}': Component not found: {Unknown}", error.Message);
        }

        [Fact]
        public void AProtectedMember_StaysNotFound()
        {
            Assert.Equal($"Component not found: {Protected}", Assert.Single(Resolve(Protected.ToString())).Error);
        }

        [Fact]
        public void AStaleMember_IsNotPickedByAPrefix()
        {
            Assert.False(Assert.Single(Resolve(Stale.ToString().Substring(0, 8))).IsResolved);
        }

        [Fact]
        public void AStaleMemberNamedTwice_LeavesOnce_WithANote()
        {
            var outcomes = Resolve(Stale.ToString(), Stale.ToString("B").ToUpperInvariant());
            Assert.Equal(new[] { Stale }, GroupRemove.Plan(outcomes, Members, IsStale).Removed);
            Assert.Equal("ids[1]: same object as entry 0", Assert.Single(IdBatch.DuplicateNotes(outcomes, "ids")));
        }

        [Fact]
        public void NothingToRemove_IsAnEmptyPlan()
        {
            var plan = GroupRemove.Plan(Resolve(Outsider.ToString()), Members, IsStale);
            Assert.Empty(plan.Removed);
            Assert.Empty(plan.NotOnCanvas);
            Assert.Equal(new[] { Outsider }, plan.NotMembers);
        }
    }
}
