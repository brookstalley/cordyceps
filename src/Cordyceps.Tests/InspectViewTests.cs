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
    /// <see cref="StatusView"/>, the whole <c>gh_inspect(action='status')</c> reply built from a
    /// snapshot. Its JSON is pinned literally.
    /// </summary>
    public class StatusViewTests
    {
        private static CanvasNode Node(int n, NodeKind kind, string nick, string type, string category,
            MessageLevel level = MessageLevel.None, bool solves = true, params string[] unwiredInputs) =>
            new CanvasNode
            {
                Id = TestCanvas.Id(n), Kind = kind, NickName = nick, TypeName = type, Category = category,
                HasSolveState = solves, MessageLevel = level,
                Errors = level == MessageLevel.Error ? new[] { "e1", "e2" } : Array.Empty<string>(),
                Warnings = level == MessageLevel.Warning ? new[] { "w" } : Array.Empty<string>(),
                Inputs = unwiredInputs.Select(i => TestCanvas.Port(i)).ToArray()
            };

        private static CanvasSnapshot Canvas() => TestCanvas.Snap(new[]
        {
            Node(1, NodeKind.Component, "CIRCLE", "Circle", "Curve", MessageLevel.None, true, "Plane", "Radius"),
            Node(2, NodeKind.Slider, "", "Number Slider", "Params"),
            Node(3, NodeKind.Component, "Add", "Addition", "Maths", MessageLevel.Error),
            Node(4, NodeKind.Other, "", "Scribble", "Params", solves: false),
            Node(5, NodeKind.Panel, "NOTE", "Panel", "Params", MessageLevel.Warning)
        }, new[] { TestCanvas.Group(TestCanvas.Id(0x101), "GROUP") });

        [Fact]
        public void Reply_HasTheExactShape_InDocumentOrder_WithCountsOverTheSameList()
        {
            Assert.Equal(
                "{\"success\":true," +
                "\"summary\":{\"total\":4,\"ok\":1,\"error\":1,\"warning\":1,\"disconnected\":1}," +
                "\"components\":[" +
                "{\"id\":\"00000001-0000-4000-8000-000000000001\",\"name\":\"CIRCLE\",\"type\":\"Circle\",\"status\":\"DISCONNECTED\",\"message\":\"Missing: Plane, Radius\"}," +
                "{\"id\":\"00000002-0000-4000-8000-000000000002\",\"name\":\"Number Slider\",\"type\":\"Number Slider\",\"status\":\"OK\",\"message\":\"\"}," +
                "{\"id\":\"00000003-0000-4000-8000-000000000003\",\"name\":\"Add\",\"type\":\"Addition\",\"status\":\"ERROR\",\"message\":\"e1; e2\"}," +
                "{\"id\":\"00000005-0000-4000-8000-000000000005\",\"name\":\"NOTE\",\"type\":\"Panel\",\"status\":\"WARNING\",\"message\":\"w\"}]}",
                StatusView.Reply(Canvas()).ToString(Formatting.None));
        }

        [Fact]
        public void EmptyCanvas_IsASuccessWithNothingInIt()
        {
            Assert.Equal(
                "{\"success\":true,\"summary\":{\"total\":0,\"ok\":0,\"error\":0,\"warning\":0,\"disconnected\":0},\"components\":[]}",
                StatusView.Reply(TestCanvas.Snap(Array.Empty<CanvasNode>())).ToString(Formatting.None));
        }

        [Theory]
        [InlineData(null, new[] { "CIRCLE", "Number Slider", "Add", "NOTE" })]
        [InlineData("", new[] { "CIRCLE", "Number Slider", "Add", "NOTE" })]
        [InlineData("params", new[] { "Number Slider", "NOTE" })]  // case ignored; the scribble is still left out
        [InlineData("Curve", new[] { "CIRCLE" })]
        [InlineData("Cur", new string[0])]                          // never a partial match
        public void Category_FiltersByRibbonTab_AndTheCountsFollow(string category, string[] names)
        {
            var reply = StatusView.Reply(Canvas(), category);
            Assert.Equal(names, reply["components"].Select(c => (string)c["name"]));

            var counts = (JObject)reply["summary"];
            Assert.Equal(names.Length, (int)counts["total"]);
            Assert.Equal(names.Length, counts.Properties().Where(p => p.Name != "total").Sum(p => (int)p.Value));
        }

        [Fact]
        public void NamesSnapshot_IsRefused_BecauseItCarriesNoHealth()
        {
            var names = TestCanvas.Snap(new[] { new CanvasNode { Id = TestCanvas.Id(1), Detail = CanvasDetail.Names } },
                detail: CanvasDetail.Names);
            Assert.Throws<InvalidOperationException>(() => StatusView.Reply(names));
        }
    }

    /// <summary>
    /// <see cref="TraceView"/>, the whole <c>gh_inspect(action='trace')</c> reply: one row per object
    /// however many paths reach it, in the walk's order.
    /// </summary>
    public class TraceViewTests
    {
        private static readonly Guid A = TestCanvas.Id(1), B = TestCanvas.Id(2), C = TestCanvas.Id(3), D = TestCanvas.Id(4);

        private static CanvasNode Node(Guid id, string type, params CanvasPort[] inputs) =>
            TestCanvas.Node(id, "nick " + type, type, inputs: inputs);

        private static CanvasPort In(string name, params Guid[] sources) =>
            TestCanvas.Port(name, sources.Select(s => TestCanvas.From(s)).ToArray());

        private static List<string> Rows(CanvasSnapshot snap, Guid start, string direction)
        {
            var reply = TraceView.Reply(snap, start, direction);
            Assert.True((bool)reply["success"]);
            var rows = reply["trace"].Select(r => $"{r["name"]} {r["depth"]} {r["via"]}").ToList();
            Assert.Equal(rows.Count, (int)reply["count"]);
            Assert.Equal(rows.Count, reply["trace"].Select(r => (string)r["id"]).Distinct().Count());
            return rows;
        }

        /// <summary>A feeds B and C, and both feed D.</summary>
        private static CanvasSnapshot Diamond() => TestCanvas.Snap(new[]
        {
            Node(A, "A"), Node(B, "B", In("X", A)), Node(C, "C", In("X", A)), Node(D, "D", In("P", B), In("Q", C))
        });

        [Fact]
        public void Reply_HasTheExactShape_WithTypeNamesAndPortNames()
        {
            var snap = TestCanvas.Snap(new[] { Node(A, "Pt"), Node(B, "Circle", In("Plane", A)) });
            Assert.Equal(
                "{\"success\":true,\"start\":{\"id\":\"00000002-0000-4000-8000-000000000002\",\"name\":\"Circle\"}," +
                "\"direction\":\"upstream\",\"count\":1," +
                "\"trace\":[{\"id\":\"00000001-0000-4000-8000-000000000001\",\"name\":\"Pt\",\"depth\":1,\"via\":\"R->Plane\"}]}",
                TraceView.Reply(snap, B, "upstream").ToString(Formatting.None));
        }

        [Fact]
        public void Diamond_ListsTheSharedObjectOnce_InBothDirections()
        {
            Assert.Equal(new[] { "B 1 R->P", "A 2 R->X", "C 1 R->Q" }, Rows(Diamond(), D, "upstream"));
            Assert.Equal(new[] { "B 1 R->X", "D 2 R->P", "C 1 R->X" }, Rows(Diamond(), A, "downstream"));
        }

        [Fact]
        public void SeveralWiresBetweenTwoObjects_AreOneRow_ForTheFirstPort()
        {
            var snap = TestCanvas.Snap(new[] { Node(A, "A"), Node(B, "B", In("P", A), In("Q", A)) });
            Assert.Equal(new[] { "A 1 R->P" }, Rows(snap, B, "upstream"));
            Assert.Equal(new[] { "B 1 R->P" }, Rows(snap, A, "downstream"));
        }

        [Fact]
        public void AnObjectReachedByALongPathFirst_KeepsThatPathsDepth()
        {
            // C is fed by B then directly by A; the walk reaches A through B first.
            var snap = TestCanvas.Snap(new[] { Node(A, "A"), Node(B, "B", In("X", A)), Node(C, "C", In("P", B, A)) });
            Assert.Equal(new[] { "B 1 R->P", "A 2 R->X" }, Rows(snap, C, "upstream"));
        }

        [Fact]
        public void ALoop_Ends_AndListsTheStartOnce()
        {
            var snap = TestCanvas.Snap(new[] { Node(A, "A", In("X", B)), Node(B, "B", In("X", A)) });
            Assert.Equal(new[] { "B 1 R->X", "A 2 R->X" }, Rows(snap, A, "upstream"));
            Assert.Equal(new[] { "B 1 R->X", "A 2 R->X" }, Rows(snap, A, "downstream"));

            var self = TestCanvas.Snap(new[] { Node(A, "A", In("X", A)) });
            Assert.Equal(new[] { "A 1 R->X" }, Rows(self, A, "upstream"));
        }

        [Theory]
        [InlineData(null, "upstream", "A")]
        [InlineData("upstream", "upstream", "A")]
        [InlineData("DownStream", "downstream", "C")]
        [InlineData(" downstream ", "downstream", "C")]
        public void Direction_IsCaseInsensitive_AndEchoedLowerCase(string direction, string echoed, string neighbour)
        {
            var snap = TestCanvas.Snap(new[] { Node(A, "A"), Node(B, "B", In("X", A)), Node(C, "C", In("X", B)) });
            var reply = TraceView.Reply(snap, B, direction);
            Assert.Equal(echoed, (string)reply["direction"]);
            Assert.Equal(neighbour, (string)Assert.Single(reply["trace"])["name"]);
        }

        [Theory]
        [InlineData("sideways")]
        [InlineData("down")]
        [InlineData("")]
        [InlineData(" ")]
        public void AnUnknownDirection_IsRefused_NotReadAsUpstream(string direction)
        {
            var expected = $"direction must be 'upstream' or 'downstream' (got '{direction}')";
            foreach (var reply in new[]
            {
                TraceView.Reply(Diamond(), D, direction),
                TraceView.Reply(Diamond(), D.ToString(), direction, "not groups")
            })
            {
                Assert.False((bool)reply["success"]);
                Assert.Equal(expected, (string)reply["error"]);
                Assert.Null(reply["trace"]);
            }
        }

        [Fact]
        public void Downstream_GoesByOutputThenDocumentOrder()
        {
            // B hangs off output 1 and comes first in the document; C and D hang off output 0.
            var snap = TestCanvas.Snap(new[]
            {
                TestCanvas.Node(A, "a", "A", outputs: new[] { TestCanvas.Port("First"), TestCanvas.Port("Second") }),
                Node(B, "B", TestCanvas.Port("X", TestCanvas.From(A, 1))),
                Node(C, "C", TestCanvas.Port("X", TestCanvas.From(A, 0))),
                Node(D, "D", TestCanvas.Port("X", TestCanvas.From(A, 0)))
            });
            Assert.Equal(new[] { "C 1 First->X", "D 1 First->X", "B 1 Second->X" }, Rows(snap, A, "downstream"));
        }

        [Fact]
        public void ParameterObjects_AreTracedThroughTheirOwnPort()
        {
            var number = TestCanvas.Node(B, "n", "Number", kind: NodeKind.Parameter,
                inputs: new[] { TestCanvas.Port("Number", TestCanvas.From(A)) }, outputs: new[] { TestCanvas.Port("Number") });
            var snap = TestCanvas.Snap(new[] { Node(A, "A"), number, Node(C, "C", TestCanvas.Port("X", TestCanvas.From(B, -1))) });

            Assert.Equal(new[] { "Number 1 Number->X", "A 2 R->Number" }, Rows(snap, C, "upstream"));
            Assert.Equal(new[] { "Number 1 R->Number", "C 2 Number->X" }, Rows(snap, A, "downstream"));
        }

        [Fact]
        public void AWireIntoASlider_IsShownByTraceAndOutlineAlike()
        {
            var slider = TestCanvas.Node(B, "WIDTH", "Number Slider", kind: NodeKind.Slider,
                inputs: new[] { TestCanvas.Port("Number Slider", TestCanvas.From(A)) });
            var snap = TestCanvas.Snap(new[] { Node(A, "A"), slider });

            Assert.Equal(new[] { "A 1 R->Number Slider" }, Rows(snap, B, "upstream"));
            var line = OutlineView.Around(snap, B, 1).ToString(Formatting.None);
            Assert.Contains("WIDTH · Number Slider · ← nick A", line);
        }

        /// <summary>Node 1 is the start; each node feeds the next, <paramref name="length"/> nodes in all.</summary>
        private static List<CanvasNode> Chain(int length) => Enumerable.Range(1, length)
            .Select(i => i == 1 ? Node(TestCanvas.Id(1), "N1") : Node(TestCanvas.Id(i), $"N{i}", In("X", TestCanvas.Id(i - 1))))
            .ToList();

        [Fact]
        public void TheDepthLimit_ListsOneStepBeyondWhatItFollows()
        {
            var rows = Rows(TestCanvas.Snap(Chain(60)), TestCanvas.Id(1), "downstream");
            Assert.Equal(TraceView.MaxDepth + 1, rows.Count);
            Assert.StartsWith($"N{TraceView.MaxDepth + 2} {TraceView.MaxDepth + 1} ", rows.Last());
        }

        [Fact]
        public void AnObjectFirstMetAtTheDepthLimit_IsStillFollowedFromAShorterPath()
        {
            // The last node of a chain that just reaches the limit is also fed straight from the start,
            // and feeds one more object. The chain lists it without following it; the short wire must.
            int last = TraceView.MaxDepth + 2;
            var nodes = Chain(last);
            nodes[last - 1] = Node(TestCanvas.Id(last), $"N{last}", In("X", TestCanvas.Id(last - 1)), In("Y", TestCanvas.Id(1)));
            nodes.Add(Node(TestCanvas.Id(0x900), "AFTER", In("X", TestCanvas.Id(last))));

            var rows = Rows(TestCanvas.Snap(nodes), TestCanvas.Id(1), "downstream");
            Assert.Equal($"N{last} {last - 1} R->X", rows[last - 2]); // listed for the first path
            Assert.Equal("AFTER 2 R->X", rows.Last());                 // followed from the short one
        }

        [Fact]
        public void DepthLimit_IsSaidOnlyWhenItKeptSomethingOut()
        {
            string Limit(IEnumerable<CanvasNode> nodes, int start, string direction) =>
                (string)TraceView.Reply(TestCanvas.Snap(nodes), TestCanvas.Id(start), direction)["depthLimit"];

            // The last object a trace can list is MaxDepth + 1 wires away: node MaxDepth + 2.
            int last = TraceView.MaxDepth + 2;
            Assert.Null(Limit(Chain(last), 1, "downstream"));
            Assert.Null(Limit(Chain(last), last, "upstream"));

            var stopped = Limit(Chain(last + 1), 1, "downstream");
            Assert.Contains("the list is not complete", stopped);
            Assert.EndsWith($"trace from there to go on: {TestCanvas.Id(last)}", stopped);
            Assert.EndsWith(TestCanvas.Id(2).ToString(), Limit(Chain(last + 1), last + 1, "upstream"));

            // Everything beyond the limit is also wired to the start, so nothing is missing.
            var both = Chain(last + 1);
            both[last] = Node(TestCanvas.Id(last + 1), "END", In("X", TestCanvas.Id(last)), In("Y", TestCanvas.Id(1)));
            Assert.Null(Limit(both, 1, "downstream"));
        }

        [Fact]
        public void DepthLimit_NamesTenObjects_AndCountsTheRest()
        {
            // Twelve objects hang off the end of a chain, at the limit, and each feeds one more.
            int last = TraceView.MaxDepth + 1;
            var nodes = Chain(last);
            for (int i = 0; i < TraceView.StoppedCap + 2; i++)
            {
                nodes.Add(Node(TestCanvas.Id(0x200 + i), $"L{i}", In("X", TestCanvas.Id(last))));
                nodes.Add(Node(TestCanvas.Id(0x300 + i), $"B{i}", In("X", TestCanvas.Id(0x200 + i))));
            }
            var text = (string)TraceView.Reply(TestCanvas.Snap(nodes), TestCanvas.Id(1), "downstream")["depthLimit"];
            Assert.Contains("12 object(s) at that limit", text);
            Assert.Contains(TestCanvas.Id(0x209).ToString(), text);
            Assert.DoesNotContain(TestCanvas.Id(0x20a).ToString(), text);
            Assert.EndsWith(", and 2 more", text);
        }

        [Fact]
        public void AStart_IsNamedTheWayEveryActionTakesAnId_AndAGroupIsRefused()
        {
            var snap = TestCanvas.Snap(new[] { Node(A, "A"), Node(B, "B", In("X", A)) },
                new[] { TestCanvas.Group(TestCanvas.Id(0x101), "GROUP"), TestCanvas.Group(TestCanvas.Id(0x102), "") });
            JObject Go(string id) => TraceView.Reply(snap, id, "upstream", "not groups");

            foreach (var id in new[] { "nick B", B.ToString(), B.ToString().Substring(0, 8) })
                Assert.Equal(TraceView.Reply(snap, B, "upstream").ToString(), Go(id).ToString());

            var group = TestCanvas.Id(0x101);
            Assert.Equal($"'GROUP' ({group}) is a group; not groups", (string)Go(group.ToString())["error"]);
            Assert.Equal($"{TestCanvas.Id(0x102)} is a group; not groups", (string)Go(TestCanvas.Id(0x102).ToString())["error"]);
            Assert.StartsWith("No object named 'zzz'.", (string)Go("zzz")["error"]);
        }

        [Fact]
        public void Infrastructure_IsNeitherListedNorFollowed()
        {
            var snap = TestCanvas.Snap(
                new[] { Node(A, "A"), Node(B, "MCP", In("X", A)), Node(C, "C", In("X", B)) }, infra: new[] { B });
            Assert.Empty(Rows(snap, C, "upstream"));
            Assert.Empty(Rows(snap, A, "downstream"));
        }

        [Fact]
        public void Unread_AppearsOnlyWhenTheReaderMissedAWire()
        {
            Assert.Null(TraceView.Reply(Diamond(), D, "upstream")["unread"]);

            var snap = new CanvasSnapshot("t.gh", null, CanvasDetail.Full, new[] { Node(A, "A") }, null, null, unreadWires: 2);
            var reply = TraceView.Reply(snap, A, "upstream");
            Assert.True((bool)reply["success"]);
            Assert.Equal(OutlineView.UnreadText(2), (string)reply["unread"]);
        }

        [Fact]
        public void AStartThatIsNotOnTheCanvas_IsAnError_NotAnEmptyTrace()
        {
            var reply = TraceView.Reply(Diamond(), TestCanvas.Id(0x999), "upstream");
            Assert.False((bool)reply["success"]);
            Assert.Contains(TestCanvas.Id(0x999).ToString(), (string)reply["error"]);
            Assert.Null(reply["trace"]);
        }
    }
}
