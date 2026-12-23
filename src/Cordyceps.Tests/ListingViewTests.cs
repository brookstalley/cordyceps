using System;
using System.Collections.Generic;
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
    }
}
