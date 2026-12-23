using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// <c>group_move</c> moves the members it can and names every one it does not, so a member left
    /// behind never reads as moved. Only a member that is on the canvas and cannot move fails the call.
    /// </summary>
    public class GroupMoveTests
    {
        private static readonly Guid GroupId = TestCanvas.Id(0x9);
        private static readonly Guid A = TestCanvas.Id(1), Stale = TestCanvas.Id(2), Bare = TestCanvas.Id(3), B = TestCanvas.Id(4);

        private static readonly Guid Inner = TestCanvas.Id(0x10), Deep = TestCanvas.Id(0x11), C = TestCanvas.Id(5),
            Bridge = TestCanvas.Id(6), BridgeGroup = TestCanvas.Id(0x12), Empty = TestCanvas.Id(0x13);

        private sealed class Member
        {
            public string Name;
            public bool HasPosition = true;
            public Guid[] Lists; // set for a group
        }

        private static readonly Dictionary<Guid, Member> Document = new Dictionary<Guid, Member>
        {
            [A] = new Member { Name = "A" },
            [Bare] = new Member { Name = "Odd", HasPosition = false },
            [B] = new Member { Name = "B" },
            [Inner] = new Member { Name = "INNER", Lists = new[] { B, Deep, Stale } },
            [Deep] = new Member { Name = "DEEP", Lists = new[] { C, B, Inner, GroupId } },
            [C] = new Member { Name = "C" },
            [GroupId] = new Member { Name = "OUTER", Lists = new[] { Inner } },
            [Bridge] = new Member { Name = "Cordyceps" },
            [BridgeGroup] = new Member { Name = "Bridge parts", Lists = new[] { Bridge, Stale, C } },
            [Empty] = new Member { Name = "EMPTY", Lists = Array.Empty<Guid>() }
        };

        private static GroupMoveSplit<Member> Split(params Guid[] memberIds) => GroupMove.Split(
            GroupId,
            memberIds,
            id => Document.TryGetValue(id, out var m) ? m : null,
            m => m.HasPosition,
            m => m.Name,
            m => m.Lists,
            id => id == Bridge || id == BridgeGroup);

        [Fact]
        public void EveryMemberMovable_KeepsTheirOrder_AndLeavesNoneBehind()
        {
            var split = Split(B, A);

            Assert.Equal(new[] { Document[B], Document[A] }, split.Movable);
            Assert.Empty(split.NotMoved);
            Assert.Equal(0, split.FailedCount);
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
                    Assert.Equal("No longer on the canvas, though the group still lists it", m.Error);
                },
                m =>
                {
                    Assert.Equal(Bare.ToString(), m.Id);
                    Assert.Equal($"'Odd' ({Bare}) has no canvas attributes, so it has no position to set", m.Error);
                });
            Assert.Equal(1, split.FailedCount); // the absent one is not a failure
        }

        [Fact]
        public void NestedGroups_MoveWhatTheyHold_EachObjectOnce()
        {
            // B is in the group, in INNER and in DEEP; DEEP also holds INNER and the group itself.
            var split = Split(A, Inner, B);

            Assert.Equal(new[] { Document[A], Document[B], Document[C] }, split.Movable);
            Assert.Equal(new[] { Inner, Deep }, split.NestedGroups.Select(g => g.Id));
            Assert.Equal(0, split.FailedCount);
        }

        [Fact]
        public void AnAbsentId_IsNamedForEachGroupThatListsIt()
        {
            Assert.Equal(new[]
            {
                (Stale.ToString(), $"No longer on the canvas, though the nested group 'INNER' ({Inner}) still lists it"),
                (Stale.ToString(), "No longer on the canvas, though the group still lists it")
            }, Split(Inner, Stale).NotMoved.Select(m => (m.Id, m.Error)));
        }

        [Fact]
        public void CordycepsOwnObjects_AreNeitherMovedNorCountedNorNamed()
        {
            var split = Split(A, Bridge);

            Assert.Equal(new[] { Document[A] }, split.Movable);
            Assert.Empty(split.NestedGroups);
            Assert.Empty(split.NotMoved);
        }

        [Fact]
        public void AGroupHoldingACordycepsObject_StillMovesThePersonsOwnObjectsInIt()
        {
            var split = Split(A, BridgeGroup);

            Assert.Equal(new[] { Document[A], Document[C] }, split.Movable); // C is the person's; Bridge stays
            Assert.Equal(new[] { Document[BridgeGroup] }, split.HiddenGroups);
            // No action can reach that group, so neither it nor a stale id only it lists is named.
            Assert.Empty(split.NestedGroups);
            Assert.Empty(split.NotMoved);
        }

        [Fact]
        public void Reply_WithNestedGroups_NamesThem_AndCountsOnlyObjects()
        {
            var reply = GroupMove.Reply(GroupId, Split(A, Empty), 10, 0, new RectangleF(0, 0, 1, 1));

            Assert.Equal(
                $"{{\"success\":true,\"groupId\":\"{GroupId}\",\"movedCount\":1,\"nestedGroups\":[\"{Empty}\"],"
                + "\"offset\":{\"dx\":10.0,\"dy\":0.0},\"bounds\":{\"x\":0.0,\"y\":0.0,\"width\":1.0,\"height\":1.0}}",
                reply);
        }

        [Fact]
        public void Reply_WithNothingLeftBehind_IsTheSameShapeAsBefore()
        {
            var reply = GroupMove.Reply(GroupId, Split(A, B), 100, -5.5, new RectangleF(1, 2, 30.5f, 40));

            Assert.Equal(
                $"{{\"success\":true,\"groupId\":\"{GroupId}\",\"movedCount\":2,\"offset\":{{\"dx\":100.0,\"dy\":-5.5}},"
                + "\"bounds\":{\"x\":1.0,\"y\":2.0,\"width\":30.5,\"height\":40.0}}",
                reply);
        }

        [Fact]
        public void Reply_WithAMemberNoLongerOnTheCanvas_SucceedsAndNamesIt()
        {
            var reply = GroupMove.Reply(GroupId, Split(A, Stale, B), 10, 0, new RectangleF(0, 0, 1, 1));

            Assert.Equal(
                $"{{\"success\":true,\"groupId\":\"{GroupId}\",\"movedCount\":2,"
                + $"\"notMoved\":[{{\"id\":\"{Stale}\",\"error\":\"No longer on the canvas, though the group still lists it\"}}],"
                + "\"offset\":{\"dx\":10.0,\"dy\":0.0},\"bounds\":{\"x\":0.0,\"y\":0.0,\"width\":1.0,\"height\":1.0}}",
                reply);
            Assert.False(McpResultFormatter.IsErrorResult(reply));
        }

        [Fact]
        public void Reply_WithAMemberOnTheCanvasThatCannotMove_FailsAndSaysWhatMoved()
        {
            var reply = GroupMove.Reply(GroupId, Split(A, Bare, Stale, B), 10, 0, new RectangleF(0, 0, 1, 1));

            Assert.Equal(
                $"{{\"success\":false,\"groupId\":\"{GroupId}\",\"movedCount\":2,\"failedCount\":1,"
                + $"\"notMoved\":[{{\"id\":\"{Bare}\",\"error\":\"'Odd' ({Bare}) has no canvas attributes, so it has no position to set\"}},"
                + $"{{\"id\":\"{Stale}\",\"error\":\"No longer on the canvas, though the group still lists it\"}}],"
                + "\"offset\":{\"dx\":10.0,\"dy\":0.0},\"bounds\":{\"x\":0.0,\"y\":0.0,\"width\":1.0,\"height\":1.0},"
                + "\"error\":\"1 of 3 member(s) on the canvas could not be moved — see notMoved. The other 2 moved, so repeating the call would move them again\"}",
                reply);
            Assert.True(McpResultFormatter.IsErrorResult(reply));
        }

        [Fact]
        public void Reply_WhenNoListedMemberIsOnTheCanvas_SucceedsWithNothingMoved()
        {
            var reply = GroupMove.Reply(GroupId, Split(Stale), 10, 10, RectangleF.Empty);

            Assert.Contains("\"success\":true", reply);
            Assert.Contains("\"movedCount\":0", reply);
            Assert.Contains($"\"id\":\"{Stale}\"", reply);
        }

        [Fact]
        public void Reply_WhenNothingMoved_DoesNotWarnAgainstRepeating()
        {
            var noneMovable = GroupMove.Reply(GroupId, Split(Bare), 10, 10, RectangleF.Empty);
            var zeroOffset = GroupMove.Reply(GroupId, Split(A, Bare), 0, 0, RectangleF.Empty);

            Assert.EndsWith("could not be moved — see notMoved\"}", noneMovable);
            Assert.EndsWith("could not be moved — see notMoved\"}", zeroOffset);
        }

        [Fact]
        public void AnOffsetThatWouldTakeAMemberOffTheCanvas_IsRefused_NamingIt()
        {
            var members = new[] { (Name: "NEAR", At: new PointF(0, -1e38f)), (Name: "FAR", At: new PointF(3e38f, 0)) };
            string Refusal(double dx, double dy) => GroupMove.OffsetRefusal(members, m => m.At, m => m.Name, dx, dy);

            // Every offset here is a coordinate the canvas holds; only some sums with a position are not.
            Assert.Null(Refusal(1e37, -1e37));
            Assert.Equal("The offset would take 'FAR' off the canvas: its 'x' is 4.3E+38, which is beyond what the canvas can hold (3.4E+38 either way). Nothing was moved.",
                Refusal(1.3e38, 0));
            Assert.StartsWith("The offset would take 'NEAR' off the canvas: its 'y' is -4E+38,", Refusal(0, -3e38));
        }
    }
}
