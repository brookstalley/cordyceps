using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Cordyceps.Core.Canvas;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// The replies of the listing actions as projections of a Listing snapshot, pinned as the JSON
    /// clients read: field names, their order, null where a part of an object could not be read, and
    /// an <c>unread</c> that appears only then.
    /// </summary>
    public class ListingViewTests
    {
        private static readonly Guid A = TestCanvas.Id(1), B = TestCanvas.Id(2), C = TestCanvas.Id(3), D = TestCanvas.Id(4);
        private static readonly Guid Bridge = TestCanvas.Id(0xb0b);

        private static IReadOnlyDictionary<NodePart, string> Threw(params NodePart[] parts) =>
            parts.ToDictionary(p => p, p => $"{p} boom");

        private static CanvasSnapshot Listing(IEnumerable<CanvasNode> nodes, IEnumerable<CanvasGroup> groups = null,
            IReadOnlyList<UnplacedWire> unplaced = null) =>
            new CanvasSnapshot("t.gh", null, CanvasDetail.Listing, nodes, groups, new[] { Bridge }, unplacedWires: unplaced);

        private static string Json(JObject reply) => reply.ToString(Formatting.None);

        // ---- parts of one object -------------------------------------------------------------------

        [Fact]
        public void PartReads_AThrowCostsItsOwnPart_KeepsTheFirstError_AndHandsOnEveryException()
        {
            var seen = new List<string>();
            var parts = new PartReads(ex => seen.Add(ex.Message));

            Assert.Equal("ok", parts.Read(NodePart.Name, () => "ok", null));
            Assert.Equal("none", parts.Read<string>(NodePart.Ports, () => throw new InvalidOperationException("first"), "none"));
            Assert.Equal("none", parts.Read<string>(NodePart.Ports, () => throw new InvalidOperationException("second"), "none"));

            Assert.Equal(new Dictionary<NodePart, string> { [NodePart.Ports] = "first" }, parts.Unread);
            Assert.Equal(new[] { "first", "second" }, seen);
        }

        [Fact]
        public void AListingSnapshot_GivesItsWires_ButNothingThatWasNotRead()
        {
            var snap = Listing(new[] { TestCanvas.Node(A, "a") });

            Assert.Empty(snap.Wires);
            Assert.Throws<InvalidOperationException>(() => snap.Solver);
            Assert.Contains("read at Names detail", Assert.Throws<InvalidOperationException>(
                () => TestCanvas.Snap(new[] { TestCanvas.Node(A, "a") }, detail: CanvasDetail.Names).Wires).Message);
        }

        // ---- gh_wire list --------------------------------------------------------------------------

        /// <summary>A slider A into both inputs of B; B's second output into the panel C, beside A.</summary>
        private static CanvasNode[] Wired(IReadOnlyDictionary<NodePart, string> onB = null, string portOfB = "First")
        {
            CanvasNode Param(Guid id, string type, NodeKind kind, params PortSource[] sources)
            {
                var port = TestCanvas.Port(type, sources);
                return TestCanvas.Node(id, "n", type, kind: kind, inputs: new[] { port }, outputs: new[] { port });
            }
            return new[]
            {
                Param(A, "Number Slider", NodeKind.Slider),
                new CanvasNode
                {
                    Id = B, TypeName = "Addition", NickName = "SUM", Unread = onB ?? new Dictionary<NodePart, string>(),
                    Inputs = new[] { new CanvasPort { Name = portOfB, Sources = new[] { TestCanvas.From(A, -1) } }, TestCanvas.Port("Second", TestCanvas.From(A, -1)) },
                    Outputs = new[] { TestCanvas.Port("Log"), TestCanvas.Port("Result") }
                },
                Param(C, "Panel", NodeKind.Panel, TestCanvas.From(B, 1), TestCanvas.From(A, -1))
            };
        }

        private static string Wire(Guid from, string name, string port, Guid to, string toName, string toPort) =>
            $"{{\"source\":{{\"componentId\":\"{from}\",\"name\":\"{name}\",\"param\":\"{port}\"}},"
            + $"\"target\":{{\"componentId\":\"{to}\",\"name\":\"{toName}\",\"param\":\"{toPort}\"}}}}";

        [Fact]
        public void Wires_AreListedByReceivingObjectThenPort_NamingEachEndByItsType()
        {
            Assert.Equal(
                "{\"success\":true,\"count\":4,\"connections\":["
                + Wire(A, "Number Slider", "Number Slider", B, "Addition", "First") + ","
                + Wire(A, "Number Slider", "Number Slider", B, "Addition", "Second") + ","
                + Wire(B, "Addition", "Result", C, "Panel", "Panel") + ","
                + Wire(A, "Number Slider", "Number Slider", C, "Panel", "Panel") + "]}",
                Json(WireListView.Reply(Listing(Wired()))));
        }

        [Fact]
        public void Wires_FilteredByAnObject_AreThoseAtEitherEndOfIt_AndTheReplySaysSo()
        {
            var reply = WireListView.Reply(Listing(Wired()), C);

            Assert.Equal(2, (int)reply["count"]);
            Assert.All(reply["connections"], w => Assert.Equal(C.ToString(), (string)w["target"]["componentId"]));
            Assert.Equal(new[] { "success", "count", "connections", "filteredBy" }, reply.Properties().Select(p => p.Name));
            Assert.Equal(C.ToString(), (string)reply["filteredBy"]);
        }

        [Fact]
        public void Wires_OfAnEmptyCanvas_AreAnEmptyList()
        {
            Assert.Equal("{\"success\":true,\"count\":0,\"connections\":[]}", Json(WireListView.Reply(Listing(Array.Empty<CanvasNode>()))));
        }

        [Fact]
        public void Wires_WhoseEndGaveNoName_AreListedWithNull_AndTheObjectIsNamed()
        {
            var reply = WireListView.Reply(Listing(Wired(Threw(NodePart.Name, NodePart.PortNames), portOfB: null)));

            Assert.Equal(4, (int)reply["count"]);
            var target = reply["connections"][0]["target"];
            Assert.Equal($"{{\"componentId\":\"{B}\",\"name\":null,\"param\":null}}", target.ToString(Formatting.None));
            Assert.Equal(
                $"1 object(s) threw while being read, so a wire to or from them may be missing here, or have a null name: {B}: Name boom",
                (string)reply["unread"]);
        }

        [Fact]
        public void Wires_AnUnreadName_IsNotMentionedWhenNoWireListedShowsIt_ButUnreadPortsAlwaysAre()
        {
            CanvasNode Lone(params NodePart[] parts) => new CanvasNode { Id = D, Unread = Threw(parts) };

            Assert.Null(WireListView.Reply(Listing(Wired().Append(Lone(NodePart.Name, NodePart.MessageLevel))))["unread"]);
            Assert.Contains($"{D}: Ports boom", (string)WireListView.Reply(Listing(Wired().Append(Lone(NodePart.Ports))), C)["unread"]);
        }

        // ---- gh_wire list: a wire it cannot place -------------------------------------------------

        private const string Unplaced =
            "1 wire(s) could not be traced to an output on the canvas, so they are not listed: into {0}: 'A' source x has no attributes or owner";

        [Fact]
        public void Wires_OneWithNoOwner_IsCountedAndExplained_WhateverTheFilter()
        {
            var snap = Listing(Wired(), unplaced: new[] { new UnplacedWire(B, "'A' source x has no attributes or owner") });
            var expected = string.Format(Unplaced, B);

            var all = WireListView.Reply(snap);
            Assert.Equal(expected, (string)all["unread"]);
            Assert.Equal(4, (int)all["count"]);
            Assert.True((bool)all["success"]);

            // Its source is what is unknown, so it may be a wire of the object asked about.
            Assert.Equal(expected, (string)WireListView.Reply(snap, C)["unread"]);
        }

        [Fact]
        public void Wires_OneWithNoOwner_IsToldApartFromAnObjectThatThrew()
        {
            var snap = Listing(Wired(Threw(NodePart.Name)), unplaced: new[] { new UnplacedWire(B, "'A' source x has no attributes or owner") });

            Assert.StartsWith(string.Format(Unplaced, B) + ". Also, 1 object(s) threw while being read", (string)WireListView.Reply(snap)["unread"]);
        }

        [Fact]
        public void Wires_ManyWithNoOwner_AreCountedPastTheCap()
        {
            var many = Enumerable.Range(0, NodeRead.NamedCap + 2).Select(i => new UnplacedWire(B, $"w{i}")).ToList();
            var text = (string)WireListView.Reply(Listing(Wired(), unplaced: many))["unread"];

            Assert.StartsWith("12 wire(s)", text);
            Assert.EndsWith("w9; +2 more", text);
        }

        [Fact]
        public void TheSnapshot_CountsTheUnplacedWiresItIsGiven()
        {
            Assert.Equal(1, Listing(Wired(), unplaced: new[] { new UnplacedWire(B, "r") }).UnreadWires);
            Assert.Empty(Listing(Wired()).UnplacedWires);
        }

        // ---- gh_canvas group_list -----------------------------------------------------------------

        private static CanvasGroup ListedGroup(Guid id, string name, params Guid[] ids) => new CanvasGroup
        {
            Id = id, NickName = name, Color = "#96C8FF", ListedIds = ids, Bounds = new RectangleF(10.5f, -20, 300.1f, 40)
        };

        private static string GroupJson(Guid id, string name, int count, string members) =>
            $"{{\"id\":\"{id}\",\"name\":\"{name}\",\"color\":\"#96C8FF\",\"memberCount\":{count},\"memberIds\":[{members}],"
            + "\"bounds\":{\"x\":10.5,\"y\":-20.0,\"width\":300.1,\"height\":40.0}}";

        [Fact]
        public void Groups_AreListedWithColourMembersAndBounds()
        {
            var snap = Listing(new[] { TestCanvas.Node(A, "a"), TestCanvas.Node(B, "b") },
                new[] { ListedGroup(C, "POSTS", A, B, D), ListedGroup(D, "") });

            Assert.Equal(
                "{\"success\":true,\"count\":2,\"groups\":["
                + GroupJson(C, "POSTS", 3, $"\"{A}\",\"{B}\",\"{D}\"") + "," + GroupJson(D, "", 0, "") + "]}",
                Json(GroupListView.Reply(snap)));
        }

        [Fact]
        public void Groups_OfAnEmptyCanvas_AreAnEmptyList()
        {
            Assert.Equal("{\"success\":true,\"count\":0,\"groups\":[]}", Json(GroupListView.Reply(Listing(Array.Empty<CanvasNode>()))));
        }

        [Fact]
        public void Groups_OneWhoseBoundsThrew_IsListedWithoutThem_AndTheOthersInFull()
        {
            var bad = new CanvasGroup { Id = C, NickName = "BAD", Color = "#96C8FF", ListedIds = new[] { A }, Unread = Threw(NodePart.Bounds) };

            var reply = GroupListView.Reply(Listing(new[] { TestCanvas.Node(A, "a") }, new[] { bad, ListedGroup(D, "GOOD", A) }));

            Assert.True((bool)reply["success"]);
            Assert.Equal(JTokenType.Null, reply["groups"][0]["bounds"].Type);
            Assert.Equal(new[] { A.ToString() }, reply["groups"][0]["memberIds"].Values<string>());
            Assert.Equal(GroupJson(D, "GOOD", 1, $"\"{A}\""), reply["groups"][1].ToString(Formatting.None));
            Assert.Equal(
                $"1 object(s) threw while being read, so the bounds of these groups are null here (a member of each threw): {C}: Bounds boom",
                (string)reply["unread"]);
        }

        [Fact]
        public void Groups_AMemberThatIsGone_StaysInMemberIds_AndIsAlsoNamedInNotOnCanvas()
        {
            var group = new CanvasGroup { Id = C, NickName = "POSTS", Color = "#96C8FF", ListedIds = new[] { A, D }, StaleIds = new[] { D } };

            var reply = GroupListView.Reply(Listing(new[] { TestCanvas.Node(A, "a") }, new[] { group, ListedGroup(B, "WHOLE", A) }));

            var stale = (JObject)reply["groups"][0];
            Assert.Equal(new[] { "id", "name", "color", "memberCount", "memberIds", "bounds", "notOnCanvas" }, stale.Properties().Select(p => p.Name));
            Assert.Equal(2, (int)stale["memberCount"]);
            Assert.Equal(new[] { A.ToString(), D.ToString() }, stale["memberIds"].Values<string>());
            Assert.Equal(new[] { D.ToString() }, stale["notOnCanvas"].Values<string>());
            Assert.Null(reply["groups"][1]["notOnCanvas"]);
            Assert.Null(reply["unread"]); // nothing went unread: the object is gone, not silent
        }
    }
}
