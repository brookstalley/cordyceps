using System;
using System.Collections.Generic;
using System.Drawing;
using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// <c>group_move</c> moves the members it can and names every one it cannot, so a member left
    /// behind never reads as moved. A move that leaves none behind replies as it always has.
    /// </summary>
    public class GroupMoveTests
    {
        private static readonly Guid GroupId = TestCanvas.Id(0x9);
        private static readonly Guid A = TestCanvas.Id(1), Stale = TestCanvas.Id(2), Bare = TestCanvas.Id(3), B = TestCanvas.Id(4);

        private sealed class Member
        {
            public string Name;
            public bool HasPosition = true;
        }

        private static readonly Dictionary<Guid, Member> Document = new Dictionary<Guid, Member>
        {
            [A] = new Member { Name = "A" },
            [Bare] = new Member { Name = "Odd", HasPosition = false },
            [B] = new Member { Name = "B" }
        };

        private static GroupMoveSplit<Member> Split(params Guid[] memberIds) => GroupMove.Split(
            memberIds,
            id => Document.TryGetValue(id, out var m) ? m : null,
            m => m.HasPosition,
            m => m.Name);

        [Fact]
        public void EveryMemberMovable_KeepsTheirOrder_AndLeavesNoneBehind()
        {
            var split = Split(B, A);

            Assert.Equal(new[] { Document[B], Document[A] }, split.Movable);
            Assert.Empty(split.NotMoved);
        }

        [Fact]
        public void UnresolvedAndPositionlessMembers_AreListedWithAReason_TheOthersStillMove()
        {
            var split = Split(A, Stale, Bare, B);

            Assert.Equal(new[] { Document[A], Document[B] }, split.Movable);
            Assert.Collection(split.NotMoved,
                m =>
                {
                    Assert.Equal(Stale.ToString(), m.Id);
                    Assert.Equal("No object with this id is on the canvas, though the group still lists it", m.Error);
                },
                m =>
                {
                    Assert.Equal(Bare.ToString(), m.Id);
                    Assert.Equal($"'Odd' ({Bare}) has no canvas attributes, so it has no position to set", m.Error);
                });
        }

        [Fact]
        public void Reply_WithNothingLeftBehind_IsTheSameShapeAsBefore()
        {
            var reply = GroupMove.Reply(GroupId, 2, new UnmovedMember[0], 100, -5.5, new RectangleF(1, 2, 30.5f, 40));

            Assert.Equal(
                $"{{\"success\":true,\"groupId\":\"{GroupId}\",\"movedCount\":2,\"offset\":{{\"dx\":100.0,\"dy\":-5.5}},"
                + "\"bounds\":{\"x\":1.0,\"y\":2.0,\"width\":30.5,\"height\":40.0}}",
                reply);
        }

        [Fact]
        public void Reply_WithAMemberLeftBehind_FailsAndSaysWhatMoved()
        {
            var split = Split(A, Stale, B);

            var reply = GroupMove.Reply(GroupId, split.Movable.Count, split.NotMoved, 10, 0, new RectangleF(0, 0, 1, 1));

            Assert.Equal(
                $"{{\"success\":false,\"groupId\":\"{GroupId}\",\"movedCount\":2,\"failedCount\":1,"
                + $"\"notMoved\":[{{\"id\":\"{Stale}\",\"error\":\"No object with this id is on the canvas, though the group still lists it\"}}],"
                + "\"offset\":{\"dx\":10.0,\"dy\":0.0},\"bounds\":{\"x\":0.0,\"y\":0.0,\"width\":1.0,\"height\":1.0},"
                + "\"error\":\"1 of 3 member(s) could not be moved — see notMoved. The other 2 moved, so repeating the call would move them again\"}",
                reply);
            Assert.True(McpResultFormatter.IsErrorResult(reply));
        }

        [Theory]
        [InlineData(0, 10, 10)]  // nothing could move
        [InlineData(1, 0, 0)]    // a zero offset moves nothing
        public void Reply_WhenNothingMoved_DoesNotWarnAgainstRepeating(int movedCount, double dx, double dy)
        {
            var split = Split(Stale);

            var reply = GroupMove.Reply(GroupId, movedCount, split.NotMoved, dx, dy, RectangleF.Empty);

            Assert.Contains("\"success\":false", reply);
            Assert.Contains("could not be moved — see notMoved\"}", reply);
        }
    }
}
