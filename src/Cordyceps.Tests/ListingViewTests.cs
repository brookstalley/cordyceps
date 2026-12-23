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

        [Theory]
        [InlineData(CanvasDetail.Names)]
        [InlineData(CanvasDetail.Full)]
        public void EachView_RefusesASnapshotOfAnotherDetail_RatherThanPrintDefaults(CanvasDetail detail)
        {
            var snap = TestCanvas.Snap(new[] { TestCanvas.Node(A, "a") }, detail: detail);

            foreach (Action view in new Action[]
                     {
                         () => WireListView.Reply(snap), () => GroupListView.Reply(snap),
                         () => ListView.Reply(snap), () => ListView.FindReply(snap, "a", exact: true)
                     })
                Assert.Contains("needs a snapshot read at Listing detail", Assert.Throws<InvalidOperationException>(view).Message);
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
            "1 wire(s) could not be placed between two objects on the canvas, so they are not listed: into {0}: 'A' source x has no attributes or owner";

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
        public void Groups_ManyWhoseBoundsThrew_AreCountedPastTheCap_WithoutSendingTheCallerToStatus()
        {
            var bad = Enumerable.Range(1, NodeRead.NamedCap + 2)
                .Select(i => new CanvasGroup { Id = TestCanvas.Id(0x200 + i), NickName = "BAD", Unread = Threw(NodePart.Bounds) });

            Assert.EndsWith("Bounds boom; +2 more", (string)GroupListView.Reply(Listing(Array.Empty<CanvasNode>(), bad))["unread"]);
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

        [Fact]
        public void Groups_TheDocumentHoldsButDoesNotShow_AreNamedAsLeftOut_BesideAnyThatThrew()
        {
            CanvasSnapshot With(int hidden, params CanvasGroup[] groups) => new CanvasSnapshot("t.gh", null, CanvasDetail.Listing,
                new[] { TestCanvas.Node(A, "a") }, groups, new[] { Bridge },
                hiddenGroupIds: Enumerable.Range(1, hidden).Select(i => TestCanvas.Id(0x100 + i)).ToList());

            var one = GroupListView.Reply(With(1, ListedGroup(D, "GOOD", A)));
            Assert.Equal(1, (int)one["count"]);
            Assert.Equal(
                $"1 group(s) are held by the document but not shown on the canvas, so they are not listed: {TestCanvas.Id(0x101)}",
                (string)one["unread"]);

            Assert.EndsWith("; +2 more", (string)GroupListView.Reply(With(NodeRead.NamedCap + 2))["unread"]);

            var threw = new CanvasGroup { Id = C, NickName = "BAD", Unread = Threw(NodePart.Bounds) };
            var both = (string)GroupListView.Reply(With(1, threw))["unread"];
            Assert.StartsWith("1 group(s) are held by the document", both);
            Assert.Contains(". Also, 1 object(s) threw while being read", both);
        }

        // ---- gh_canvas list and find --------------------------------------------------------------

        private static readonly Guid Scribble = TestCanvas.Id(5), Group = TestCanvas.Id(6);

        private static ListedType Tab(string category, string subCategory, bool isParameter = false) =>
            ListedType.Of(isParameter, (category, subCategory), () => null, () => (null, null));

        /// <summary>A component, a group, a slider, a scribble: that order in the document.</summary>
        private static CanvasSnapshot Mixed(IReadOnlyDictionary<NodePart, string> onComponent = null, IReadOnlyDictionary<NodePart, string> onSlider = null) =>
            Listing(
                new[]
                {
                    new CanvasNode
                    {
                        Id = A, DocumentIndex = 0, Kind = NodeKind.Component, TypeName = "Circle CNR", NickName = "Circle", ClassName = "Component_CircleCNR",
                        X = 100, Y = 50.1f, Listed = onComponent?.ContainsKey(NodePart.Category) == true ? null : Tab("Curve", "Primitive"), MessageLevel = MessageLevel.Warning,
                        Inputs = new[] { TestCanvas.Port("Center"), TestCanvas.Port("Radius") }, Unread = onComponent ?? new Dictionary<NodePart, string>()
                    },
                    new CanvasNode
                    {
                        Id = B, DocumentIndex = 2, Kind = NodeKind.Slider, TypeName = "Number Slider", NickName = "", ClassName = "GH_NumberSlider",
                        X = -1, Y = 0, Listed = Tab("Params", "Input", isParameter: true), RecipientCount = 3,
                        Inputs = new[] { new CanvasPort { Name = "Number Slider", SourceCount = 1 } }, Unread = onSlider ?? new Dictionary<NodePart, string>()
                    },
                    new CanvasNode { Id = Scribble, DocumentIndex = 3, Kind = NodeKind.Other, TypeName = "Scribble", NickName = "Circle note", ClassName = "GH_Scribble" }
                },
                new[] { new CanvasGroup { Id = Group, DocumentIndex = 1, TypeName = "Group", NickName = "POSTS", ClassName = "GH_Group", Pivot = new PointF(5, 6), Bounds = new RectangleF(1, 2, 3, 4) } });

        private static readonly string CircleJson =
            $"\"id\":\"{A}\",\"name\":\"Circle CNR\",\"nickname\":\"Circle\",\"type\":\"Component_CircleCNR\",\"x\":100.0,\"y\":50.1,"
            + "\"category\":\"Curve\",\"subcategory\":\"Primitive\",\"role\":\"component\",\"inputCount\":2,\"outputCount\":0,\"runtimeMessageLevel\":\"Warning\"";
        private static readonly string ScribbleJson =
            $"\"id\":\"{Scribble}\",\"name\":\"Scribble\",\"nickname\":\"Circle note\",\"type\":\"GH_Scribble\",\"x\":0.0,\"y\":0.0";

        [Fact]
        public void List_GivesEachKindOfObjectItsOwnFields_InDocumentOrder()
        {
            Assert.Equal(
                "{\"success\":true,\"count\":4,\"components\":["
                + "{" + CircleJson + "},"
                + $"{{\"id\":\"{Group}\",\"name\":\"Group\",\"nickname\":\"POSTS\",\"type\":\"GH_Group\",\"x\":5.0,\"y\":6.0}},"
                + $"{{\"id\":\"{B}\",\"name\":\"Number Slider\",\"nickname\":\"\",\"type\":\"GH_NumberSlider\",\"x\":-1.0,\"y\":0.0,"
                + "\"category\":\"Params\",\"subcategory\":\"Input\",\"role\":\"input\",\"sourceCount\":1,\"recipientCount\":3},"
                + "{" + ScribbleJson + "}]}",
                Json(ListView.Reply(Mixed())));
        }

        private static Guid[] Listed(JObject reply) => reply["components"].Select(c => Guid.Parse((string)c["id"])).ToArray();

        [Fact]
        public void List_Filters_Combine_AndATabOrATypeIsNeverMetByAGroupOrAScribble()
        {
            Assert.Equal(new[] { A }, Listed(ListView.Reply(Mixed(), category: "curve")));
            Assert.Equal(new[] { B }, Listed(ListView.Reply(Mixed(), type: "SLIDER")));
            Assert.Empty(Listed(ListView.Reply(Mixed(), type: "scribble")));
            Assert.Empty(Listed(ListView.Reply(Mixed(), category: "Curve", type: "slider")));
            Assert.Equal(new[] { Group, B }, Listed(ListView.Reply(Mixed(), members: new HashSet<Guid> { B, Group, D })));
            Assert.Equal(new[] { B }, Listed(ListView.Reply(Mixed(), category: "Params", members: new HashSet<Guid> { A, B, Group })));
        }

        [Theory]
        [InlineData(MessageLevel.None, "Blank")]
        [InlineData(MessageLevel.Remark, "Remark")]
        [InlineData(MessageLevel.Error, "Error")]
        public void List_SaysTheMessageLevelInGrasshoppersWords(MessageLevel level, string expected)
        {
            var node = new CanvasNode { Id = A, Kind = NodeKind.Component, MessageLevel = level };

            Assert.Equal(expected, (string)ListView.Reply(Listing(new[] { node }))["components"][0]["runtimeMessageLevel"]);
        }

        [Fact]
        public void List_AnObjectThatThrew_IsListedWithNullForThatPart_AndNamed_AndTheOthersAreWhole()
        {
            var reply = ListView.Reply(Mixed(onComponent: Threw(NodePart.Position, NodePart.Category, NodePart.MessageLevel, NodePart.Ports)));

            Assert.True((bool)reply["success"]);
            Assert.Equal(4, (int)reply["count"]);
            Assert.Equal(
                $"{{\"id\":\"{A}\",\"name\":\"Circle CNR\",\"nickname\":\"Circle\",\"type\":\"Component_CircleCNR\",\"x\":null,\"y\":null,"
                + "\"category\":null,\"subcategory\":null,\"role\":null,\"inputCount\":null,\"outputCount\":null,\"runtimeMessageLevel\":null}",
                reply["components"][0].ToString(Formatting.None));
            Assert.Equal($"1 object(s) threw while being read, so what they did not give is null here: {A}: Position boom", (string)reply["unread"]);
            Assert.Equal("{" + ScribbleJson + "}", reply["components"][3].ToString(Formatting.None));
        }

        [Fact]
        public void List_ManyThatThrew_AreCountedPastTheCap_WithoutSendingTheCallerToStatus()
        {
            var bad = Enumerable.Range(1, NodeRead.NamedCap + 2)
                .Select(i => new CanvasNode { Id = TestCanvas.Id(0x300 + i), NickName = "x", Unread = Threw(NodePart.Position) }).ToList();

            Assert.EndsWith("Position boom; +2 more", (string)ListView.Reply(Listing(bad))["unread"]);
            Assert.EndsWith("Position boom; +2 more", (string)ListView.FindReply(Listing(bad), "x", exact: true)["unread"]);
        }

        [Fact]
        public void List_AFilterKeepsAnObjectItCannotJudge_AndDoesNotNameOneItDropped()
        {
            var noName = Mixed(onSlider: Threw(NodePart.Name));
            Assert.Equal(new[] { A, B }, Listed(ListView.Reply(noName, type: "circle")));
            Assert.NotNull(ListView.Reply(noName, type: "circle")["unread"]);

            var noTab = Mixed(onComponent: Threw(NodePart.Category));
            Assert.Equal(new[] { A, B }, Listed(ListView.Reply(noTab, category: "Params")));

            Assert.Null(ListView.Reply(noName, category: "Curve")["unread"]);
        }

        [Fact]
        public void List_APartItDoesNotPrint_IsNotMentioned()
        {
            Assert.Null(ListView.Reply(Mixed(onComponent: Threw(NodePart.PortNames, NodePart.Wires)))["unread"]);
        }

        [Fact]
        public void Find_AnswersWithTheOneMatch_AListOfSeveral_OrThatThereIsNone()
        {
            Assert.Equal("{" + CircleJson + ",\"success\":true,\"found\":true}", Json(ListView.FindReply(Mixed(), "Circle", exact: true)));
            Assert.Equal(
                "{\"success\":true,\"found\":true,\"count\":2,\"components\":[{" + CircleJson + "},{" + ScribbleJson + "}]}",
                Json(ListView.FindReply(Mixed(), "circle", exact: false)));
            Assert.Equal(
                "{\"success\":true,\"found\":false,\"message\":\"No component found with nickname 'circle'\"}",
                Json(ListView.FindReply(Mixed(), "circle", exact: true)));
        }

        [Fact]
        public void Find_AnObjectWhoseNicknameThrew_IsNoMatch_ButIsNamed()
        {
            var snap = Mixed(onSlider: Threw(NodePart.NickName));

            Assert.Equal(
                "{\"success\":true,\"found\":false,\"message\":\"No component found with nickname 'nope'\","
                + $"\"unread\":\"1 object(s) threw while being read, so they may carry this nickname, or have null fields here: {B}: NickName boom\"}}",
                Json(ListView.FindReply(snap, "nope", exact: false)));
            Assert.Equal((string)ListView.FindReply(snap, "nope", false)["unread"], (string)ListView.FindReply(snap, "Circle", true)["unread"]);
        }

        // ---- what list and find leave out ----------------------------------------------------------

        [Fact]
        public void ListAndFind_NameWhatTheDocumentHoldsButDoesNotShow_BesideWhatThrew()
        {
            Guid ghost = TestCanvas.Id(0x101), ghostGroup = TestCanvas.Id(0x102);
            var snap = new CanvasSnapshot("t.gh", null, CanvasDetail.Listing,
                new[] { new CanvasNode { Id = A, NickName = "a", Unread = Threw(NodePart.Name) } }, null, new[] { Bridge },
                hiddenGroupIds: new[] { ghostGroup }, hiddenObjectIds: new[] { ghost });
            string left = "2 object(s) are held by the document but not shown on the canvas, so they are not {0}: " + $"{ghost}; {ghostGroup}";

            Assert.Equal(string.Format(left, "listed") + $". Also, 1 object(s) threw while being read, so what they did not give is null here: {A}: Name boom",
                (string)ListView.Reply(snap)["unread"]);
            Assert.Equal(1, (int)ListView.Reply(snap)["count"]);

            var none = ListView.FindReply(snap, "nope", exact: false);
            Assert.False((bool)none["found"]);
            Assert.Equal(string.Format(left, "searched"), (string)none["unread"]);
        }

        [Fact]
        public void List_OfAGroup_NamesOnlyTheHiddenObjectsInIt()
        {
            Guid inside = TestCanvas.Id(0x101), outside = TestCanvas.Id(0x102);
            var snap = new CanvasSnapshot("t.gh", null, CanvasDetail.Listing,
                new[] { TestCanvas.Node(A, "a") }, null, new[] { Bridge }, hiddenObjectIds: new[] { inside, outside });

            var unread = (string)ListView.Reply(snap, members: new HashSet<Guid> { A, inside })["unread"];

            Assert.StartsWith("1 object(s) are held", unread);
            Assert.EndsWith($": {inside}", unread);
            Assert.Null(ListView.Reply(snap, members: new HashSet<Guid> { A })["unread"]);
        }

        [Fact]
        public void List_ComparesTheTabItPrints_ForATypeThatIsNotInstalled()
        {
            // Its own type is gone; one of the same name is installed under another tab.
            var orphan = new CanvasNode
            {
                Id = A, Kind = NodeKind.Component, TypeName = "Gadget", NickName = "g",
                Listed = ListedType.Of(false, null, () => ("Curve", "Primitive"), () => ("Gone", "Panel"))
            };

            var printed = (string)ListView.Reply(Listing(new[] { orphan }))["components"][0]["category"];

            Assert.Equal("Curve", printed);
            Assert.Equal(1, (int)ListView.Reply(Listing(new[] { orphan }), category: printed)["count"]);
            Assert.Equal(0, (int)ListView.Reply(Listing(new[] { orphan }), category: "Gone")["count"]);
        }

        [Theory]
        // Whichever source the printed tab comes from, asking for it finds the object, and asking for a
        // tab that lost to it does not.
        [InlineData(false, "Curve", "Old", "Curve", "Own")]
        [InlineData(false, null, "Old", "Old", "Own")]
        [InlineData(false, null, null, "Own", "Old")]
        [InlineData(true, null, "Tab", "Tab", "Params")]
        [InlineData(true, null, null, "Params", "Own")]
        public void List_ComparesTheTabItPrints_WhereverThatComesFrom(bool isParameter, string byId, string byName, string printed, string other)
        {
            var node = new CanvasNode
            {
                Id = A, Kind = isParameter ? NodeKind.Parameter : NodeKind.Component, TypeName = "Gadget", NickName = "g",
                Listed = ListedType.Of(isParameter, byId == null ? ((string, string)?)null : (byId, "P"),
                    () => byName == null ? ((string, string)?)null : (byName, "P"), () => ("Own", "P"))
            };

            var reply = ListView.Reply(Listing(new[] { node }), category: printed.ToLowerInvariant());

            Assert.Equal(printed, (string)Assert.Single(reply["components"])["category"]);
            Assert.Equal(0, (int)ListView.Reply(Listing(new[] { node }), category: other)["count"]);
        }

        // ---- the tab a type is listed under --------------------------------------------------------

        private static string TypeText(bool isParameter, (string, string)? byId, (string, string)? byName, (string, string) own)
        {
            var t = ListedType.Of(isParameter, byId, () => byName, () => own);
            return $"{t.Category}/{t.SubCategory}";
        }

        [Fact]
        public void ListedType_TakesTheInstalledType_ThenOneOfTheSameName_ThenTheObjectsOwnWord()
        {
            Assert.Equal("Curve/Primitive", TypeText(false, ("Curve", "Primitive"), ("Old", "Old"), ("Own", "Own")));
            Assert.Equal("Old/Panel", TypeText(false, null, ("Old", "Panel"), ("Own", "Own")));
            Assert.Equal("Own/Sub", TypeText(false, null, null, ("Own", "Sub")));
            Assert.Equal("Own/Primitive", TypeText(false, (null, "Primitive"), ("Old", "Old"), ("Own", "Sub")));
        }

        [Fact]
        public void ListedType_OfAParameterObject_FallsBackToParams_WhateverItSaysOfItself()
        {
            Assert.Equal("Params/Unknown", TypeText(true, null, null, ("Own", "Sub")));
            Assert.Equal("Tab/Panel", TypeText(true, null, ("Tab", "Panel"), ("Own", "Sub")));
        }

        [Fact]
        public void ListedType_DoesNotAskTheObject_WhenItsTypeIsInstalled()
        {
            var t = ListedType.Of(false, ("Curve", "Primitive"), () => throw new InvalidOperationException(), () => throw new InvalidOperationException());

            Assert.Equal("Curve", t.Category);
        }
    }
}
