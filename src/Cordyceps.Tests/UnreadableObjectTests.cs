using System;
using System.Linq;
using Cordyceps.Core;
using Cordyceps.Core.Canvas;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// One object that throws while being read costs its own answer, never the others': the rule in
    /// <see cref="NodeRead"/>, and what <c>status</c> and <c>trace</c> say about such an object.
    /// </summary>
    public class UnreadableObjectTests
    {
        private static readonly Guid A = TestCanvas.Id(1), B = TestCanvas.Id(2), C = TestCanvas.Id(3), D = TestCanvas.Id(4);

        private static CanvasNode ReadThrowing(Exception thrown, bool keep, Guid? id = null, bool solves = true,
            Func<string> nick = null, Func<string> type = null, Func<string> category = null) =>
            NodeRead.Read(id ?? B, NodeKind.Component, solves, () => throw thrown,
                nick ?? (() => "BAD"), type ?? (() => "Widget"), category ?? (() => "Plugin"), keep);

        private static CanvasNode Bad(Guid id, string nick = "BAD", string category = "Plugin", bool solves = true) =>
            ReadThrowing(new InvalidOperationException("boom"), keep: true, id, solves, () => nick, category: () => category);

        private static CanvasNode Good(Guid id, string nick, params CanvasPort[] inputs) =>
            TestCanvas.Node(id, nick, "Addition", inputs: inputs);

        private static CanvasPort In(string name, params Guid[] sources) =>
            TestCanvas.Port(name, sources.Select(s => TestCanvas.From(s)).ToArray());

        [Fact]
        public void Read_ReturnsTheNode_WhenNothingThrows()
        {
            var node = Good(A, "a");
            Assert.Same(node, NodeRead.Read(A, NodeKind.Component, true, () => node,
                () => throw new Exception(), () => throw new Exception(), () => throw new Exception(), keepUnreadable: true));
            Assert.Null(node.ReadError);
        }

        [Fact]
        public void Read_KeepsTheObjectsIdentityAndTheError()
        {
            var node = ReadThrowing(new InvalidOperationException("boom"), keep: true);
            Assert.Equal((B, NodeKind.Component, "BAD", "Widget", "Plugin", true, "boom"),
                (node.Id, node.Kind, node.NickName, node.TypeName, node.Category, node.HasSolveState, node.ReadError));
            Assert.Empty(node.Inputs);
            Assert.Empty(node.Outputs);
        }

        [Fact]
        public void Read_NeverThrows_WhenTheIdentityThrowsToo_AndAlwaysHasAnError()
        {
            Func<string> fail = () => throw new Exception("again");
            var node = ReadThrowing(new Exception(" "), keep: true, nick: fail, type: fail, category: fail);
            Assert.Equal((B, "", "", "", "Exception"), (node.Id, node.NickName, node.TypeName, node.Category, node.ReadError));
        }

        [Fact]
        public void Read_WithoutKeeping_ThrowsNamingTheObject()
        {
            var thrown = new InvalidOperationException("boom");
            var ex = Assert.Throws<InvalidOperationException>(() => ReadThrowing(thrown, keep: false));
            Assert.Equal($"Could not read canvas object 'BAD' ({B}): boom", ex.Message);
            Assert.Same(thrown, ex.InnerException);
        }

        [Fact]
        public void Read_HandsAKeptFailureOverWhole_AndOnlyAKeptOne()
        {
            Exception seen = null;
            var thrown = new InvalidOperationException("boom");
            CanvasNode Go(bool keep) => NodeRead.Read(B, NodeKind.Component, true, () => throw thrown,
                () => "BAD", () => "Widget", () => "Plugin", keep, ex => seen = ex);

            // Not kept: the exception travels to the caller, which logs it, so it is not reported twice.
            Assert.Throws<InvalidOperationException>(() => Go(keep: false));
            Assert.Null(seen);

            Go(keep: true);
            Assert.Same(thrown, seen);
        }

        [Fact]
        public void Try_ReturnsTheValue_OrTheCallersAnswerToTheException()
        {
            Assert.Equal(1, NodeRead.Try(() => 1, _ => 2));
            Exception seen = null;
            Assert.Equal(2, NodeRead.Try<int>(() => throw new NotSupportedException("x"), ex => { seen = ex; return 2; }));
            Assert.IsType<NotSupportedException>(seen);
        }

        [Fact]
        public void ReadFailures_LogTheTypeAndStack_CappedPerRead()
        {
            var failures = new ReadFailures();
            Assert.Null(failures.LogText());

            NodeRead.Read(B, NodeKind.Component, true, ThrowFromAPlugin, () => "BAD", () => "", () => "", true,
                ex => failures.Add("object B", ex));
            var text = failures.LogText();
            Assert.Contains("object B: System.NullReferenceException: gone", text);
            Assert.Contains(nameof(ThrowFromAPlugin), text); // the stack
            Assert.DoesNotContain("more", text);

            for (int i = 1; i <= ReadFailures.Cap + 1; i++) failures.Add($"n{i}", new Exception("e"));
            Assert.StartsWith($"{ReadFailures.Cap + 2} canvas read(s) failed", failures.LogText());
            Assert.EndsWith("+2 more", failures.LogText());
        }

        // ---- the log holds each failure once -------------------------------------------------------

        private static string ReadBad(Guid id, string message, Func<string, string> member)
        {
            var unread = new UnreadObjects();
            unread.Read(id, () => member(message), null);
            return unread.Failures.LogText(_logged);
        }

        private static LoggedFailures _logged;

        private static string NickNameOf(string message) => throw new InvalidOperationException(message);
        private static string BoundsOf(string message) => throw new InvalidOperationException(message);

        /// <summary>Reads as the tools do: the text, when there is one, goes to the log at once.</summary>
        private static bool Logs(LogBuffer log, Guid id, Func<string, string> member, string message = "m")
        {
            var text = ReadBad(id, message, member);
            if (text != null) log.Add(text, "ERROR", 0);
            return text != null;
        }

        [Fact]
        public void AFailure_IsLoggedInFullOnce_WhateverItsMessageSays()
        {
            var log = new LogBuffer(10);
            _logged = new LoggedFailures(log);

            Assert.True(Logs(log, A, NickNameOf, "first"));
            Assert.Contains(nameof(NickNameOf), Assert.Single(log.GetEntries()).Message); // the stack

            Assert.False(Logs(log, A, NickNameOf, "second"));
            Assert.Single(log.GetEntries());
        }

        [Fact]
        public void AnotherObject_OrAnotherFailureOfTheSameOne_IsLogged()
        {
            var log = new LogBuffer(10);
            _logged = new LoggedFailures(log);
            Assert.True(Logs(log, A, NickNameOf));

            Assert.True(Logs(log, B, NickNameOf));
            Assert.True(Logs(log, A, BoundsOf));
            Assert.False(Logs(log, B, NickNameOf));
        }

        [Fact]
        public void AFailureWhoseEntryLeftTheLog_IsLoggedAgain()
        {
            var log = new LogBuffer(2);
            _logged = new LoggedFailures(log);
            Assert.True(Logs(log, A, NickNameOf));

            log.Add("other", "INFO", 1);
            Assert.False(Logs(log, A, NickNameOf));
            log.Add("other", "INFO", 1); // pushes it out
            Assert.True(Logs(log, A, NickNameOf));

            Assert.False(Logs(log, A, NickNameOf));
            log.GetEntries(clear: true);
            Assert.True(Logs(log, A, NickNameOf));
        }

        [Fact]
        public void TwoReadersThatWordItDifferently_MeetOneFailure()
        {
            var log = new LogBuffer(10);
            var logged = new LoggedFailures(log);
            var error = new InvalidOperationException("m");
            var first = new ReadFailures();
            first.Add("object A (Plugin.Gadget)", error, A);
            log.Add(first.LogText(logged), "ERROR", 0);

            var second = new ReadFailures();
            second.Add("object A", error, A);
            second.Add("something else", error);
            Assert.Equal("1 canvas read(s) failed: something else: System.InvalidOperationException: m", second.LogText(logged));
        }

        [Fact]
        public void FailuresPastTheCap_AreLoggedByTheNextRead()
        {
            var log = new LogBuffer(10);
            var logged = new LoggedFailures(log);
            var failures = new ReadFailures();
            for (int i = 1; i <= ReadFailures.Cap + 2; i++) failures.Add($"n{i}", new Exception("e"));

            Assert.EndsWith("+2 more", failures.LogText(logged));
            log.Add("the entry", "ERROR", 0);
            Assert.StartsWith("2 canvas read(s) failed: n11", failures.LogText(logged));
            log.Add("the entry", "ERROR", 0);
            Assert.Null(failures.LogText(logged));
        }

        private static CanvasNode ThrowFromAPlugin() => throw new NullReferenceException("gone");

        private const string WorksOn = "this works on objects";

        [Fact]
        public void Trace_FindsItsStartByName_ThoughAnotherObjectsNameThrows()
        {
            Func<string> fail = () => throw new Exception("no name");
            var nameless = ReadThrowing(new Exception("no name"), keep: true, nick: fail, type: fail);
            var snap = TestCanvas.Snap(new[] { Good(A, "a"), nameless, Good(C, "c", In("X", A)) });

            var reply = TraceView.Reply(snap, "c", "upstream", WorksOn);
            Assert.True((bool)reply["success"]);
            Assert.Equal(A.ToString(), (string)Assert.Single(reply["trace"])["id"]);
            Assert.Contains(B.ToString(), (string)reply["unread"]);

            // A name nothing carries may be the one that could not be read; a GUID cannot be.
            var missed = TraceView.Reply(snap, "zzz", "upstream", WorksOn);
            Assert.False((bool)missed["success"]);
            Assert.EndsWith($"1 object(s) could not be read and may carry that name; pass the id if you mean one: {B}.", (string)missed["error"]);
            Assert.Equal($"Component not found: {D}", (string)TraceView.Reply(snap, D.ToString(), "upstream", WorksOn)["error"]);
            Assert.Equal("Component ID is required", (string)TraceView.Reply(snap, " ", "upstream", WorksOn)["error"]);
        }

        [Fact]
        public void Health_OfAnUnreadableObject_IsNeverOk()
        {
            var health = ObjectHealth.Classify(Bad(B));
            Assert.Equal((HealthStatus.Unreadable, "UNREADABLE", "boom"), (health.Status, health.StatusText, health.Message));
        }

        [Fact]
        public void HealthCounts_CountTheUnreadableObjectApart_AndEveryOtherAsStatusDoes()
        {
            var snap = TestCanvas.Snap(new[]
            {
                Good(A, "a"), Bad(B),
                new CanvasNode { Id = C, Kind = NodeKind.Component, NickName = "c", TypeName = "Loft", HasSolveState = true, MessageLevel = MessageLevel.Error },
                Bad(D, solves: false) // a scribble has no health, so it is not counted
            });

            var counts = HealthCounts.Of(snap);
            Assert.Equal((1, 0, 0, 1), (counts.Errors, counts.Warnings, counts.Disconnected, counts.Unreadable));

            var summary = StatusView.Reply(snap)["summary"];
            Assert.Equal(((int)summary["error"], (int)summary["unreadable"]), (counts.Errors, counts.Unreadable));
        }

        [Fact]
        public void Status_ListsTheUnreadableObject_AndStillReportsEveryOther()
        {
            var snap = TestCanvas.Snap(new[] { Good(A, "a"), Bad(B), Good(C, "c", In("X")) });
            Assert.Equal(
                "{\"success\":true," +
                "\"summary\":{\"total\":3,\"ok\":1,\"error\":0,\"warning\":0,\"disconnected\":1,\"unreadable\":1}," +
                "\"components\":[" +
                "{\"id\":\"00000001-0000-4000-8000-000000000001\",\"name\":\"a\",\"type\":\"Addition\",\"status\":\"OK\",\"message\":\"\"}," +
                "{\"id\":\"00000002-0000-4000-8000-000000000002\",\"name\":\"BAD\",\"type\":\"Widget\",\"status\":\"UNREADABLE\",\"message\":\"boom\"}," +
                "{\"id\":\"00000003-0000-4000-8000-000000000003\",\"name\":\"c\",\"type\":\"Addition\",\"status\":\"DISCONNECTED\",\"message\":\"Missing: X\"}]," +
                "\"unread\":\"1 object(s) threw while being read, so their health is unknown; each is listed with status UNREADABLE and its error\"}",
                StatusView.Reply(snap).ToString(Formatting.None));
        }

        [Theory]
        [InlineData("Plugin", "plugin", true)]
        [InlineData("Plugin", "Curve", false)]
        [InlineData("", "Curve", true)] // its tab is unknown, so it may be one of these
        public void Status_CategoryKeepsAnUnreadableObject_WhenItMayBelong(string itsCategory, string asked, bool listed)
        {
            var reply = StatusView.Reply(TestCanvas.Snap(new[] { Bad(B, category: itsCategory) }), asked);
            Assert.Equal(listed ? 1 : 0, reply["components"].Count());
            Assert.Equal(listed, reply["unread"] != null);
            Assert.Equal(listed, reply["summary"]["unreadable"] != null);
        }

        [Fact]
        public void AnUnreadableScribble_HasNoHealthAndNoWires_SoNeitherViewMentionsIt()
        {
            var snap = TestCanvas.Snap(new[] { Good(A, "a"), Bad(B, solves: false) });
            Assert.Null(StatusView.Reply(snap)["unread"]);
            Assert.Null(TraceView.Reply(snap, A, "upstream")["unread"]);
        }

        [Fact]
        public void Trace_ListsTheUnreadableObject_AndSaysWhatIsMissing()
        {
            // a -> BAD -> c. The wire out of BAD is recorded on c; the wire into it is lost.
            var snap = TestCanvas.Snap(new[] { Good(A, "a"), Bad(B), Good(C, "c", In("X", B)) });

            var up = TraceView.Reply(snap, C, "upstream");
            Assert.True((bool)up["success"]);
            Assert.Equal(
                "[{\"id\":\"00000002-0000-4000-8000-000000000002\",\"name\":\"Widget\",\"depth\":1,\"via\":\"?->X\",\"error\":\"boom\"}]",
                up["trace"].ToString(Formatting.None));
            Assert.Equal($"wires into these objects are missing because they threw while being read: 'BAD' ({B}): boom", (string)up["unread"]);

            var down = TraceView.Reply(snap, A, "downstream");
            Assert.Equal(0, (int)down["count"]);
            Assert.Contains("'BAD'", (string)down["unread"]);
        }

        [Fact]
        public void Trace_FromAnUnreadableStart_SaysSoOnTheStart_AndStillGoesDownstream()
        {
            var snap = TestCanvas.Snap(new[] { Bad(B), Good(C, "c", In("X", B)) });
            var down = TraceView.Reply(snap, B, "downstream");
            Assert.Equal("boom", (string)down["start"]["error"]);
            Assert.Equal(C.ToString(), (string)Assert.Single(down["trace"])["id"]);
            Assert.Null(TraceView.Reply(snap, C, "upstream")["start"]["error"]);
        }

        [Fact]
        public void Trace_Unread_NamesWiresAndObjectsTogether()
        {
            var snap = new CanvasSnapshot("t.gh", null, CanvasDetail.Full, new[] { Good(A, "a"), Bad(B) }, null, null, unreadWires: 2);
            var unread = (string)TraceView.Reply(snap, A, "upstream")["unread"];
            Assert.StartsWith(OutlineView.UnreadText(2) + ". Also, wires into these objects", unread);
            Assert.Contains("'BAD'", unread);
        }

        // a -> BAD -> c, and d on its own. The wire into BAD is lost with it.
        private static CanvasSnapshot BrokenMiddle(params CanvasGroup[] groups) =>
            TestCanvas.Snap(new[] { Good(A, "a"), Bad(B), Good(C, "c", In("X", B)), Good(D, "d") }, groups);

        [Fact]
        public void Outline_Overview_ReportsEverythingElse_AndNamesTheUnreadableObject()
        {
            var o = OutlineView.Overview(BrokenMiddle());

            Assert.True((bool)o["success"]);
            // The three healthy ones have not solved in this fixture; BAD is not said to be one of them.
            Assert.EndsWith(" · 0 disconnected · 0 disabled · 3 not solved · 0 preview off · 1 unreadable", (string)o["summary"]);
            Assert.Equal(new[] { "BAD · Widget · unreadable: boom" }, o["problems"].Values<string>());
            Assert.Equal(new[] { "network · 2 objects · named: BAD · ends: c (0 stale)" }, o["networks"].Values<string>());
            // 'a' feeds BAD, which cannot be known; BAD itself is never called unconnected.
            Assert.Equal("2 objects: a, d", (string)o["unconnected"]);
            Assert.Equal($"wires into these objects are missing because they threw while being read: 'BAD' ({B}): boom", (string)o["unread"]);
        }

        [Fact]
        public void Outline_NeverCallsAnUnreadableObjectAloneOrUnsolved()
        {
            var o = OutlineView.Overview(TestCanvas.Snap(new[] { Bad(B) }));
            Assert.Null(o["unconnected"]);
            Assert.Null(o["networks"]);
            Assert.Contains("0 not solved", (string)o["summary"]);
        }

        [Fact]
        public void Outline_Group_CountsTheUnreadableMember_AndPrintsWhatItFeeds()
        {
            var snap = BrokenMiddle(
                TestCanvas.Group(TestCanvas.Id(0x101), "LEFT", new[] { A, B }),
                TestCanvas.Group(TestCanvas.Id(0x102), "RIGHT", new[] { C }));

            var detail = (JObject)OutlineView.Groups(snap, new[] { TestCanvas.Id(0x101) });
            var left = detail["groups"][0];
            Assert.Equal("2 objects · 1 unreadable", (string)left["summary"]);
            Assert.Equal(new[] { "a · Addition", "BAD · Widget · unreadable: boom" }, left["objects"].Values<string>());
            Assert.Equal(new[] { "BAD (?) → RIGHT" }, left["out"].Values<string>());
            Assert.Contains("'BAD'", (string)detail["unread"]);
            Assert.Contains("LEFT · 2 objects · 1 unreadable · out: BAD (?) → RIGHT", OutlineView.Overview(snap)["groups"].Values<string>());
        }

        [Fact]
        public void Outline_Around_PrintsTheUnreadableSource_WithoutClaimingItsOutput()
        {
            var o = OutlineView.Around(BrokenMiddle(), C, 1);
            Assert.Equal(new[] { "BAD · Widget · unreadable: boom", "c · Addition · X ← BAD (?)" }, o["objects"].Values<string>());
            Assert.Contains("'BAD'", (string)o["unread"]);
        }

        [Fact]
        public void Outline_PrintsAQuestionMark_ForATypeThatCouldNotBeRead()
        {
            Func<string> fail = () => throw new Exception("no name");
            var nameless = ReadThrowing(new Exception("no name"), keep: true, nick: fail, type: fail);
            var o = OutlineView.Overview(TestCanvas.Snap(new[] { nameless }));
            Assert.Equal(new[] { "00000002 · ? · unreadable: no name" }, o["problems"].Values<string>());
            Assert.Null(o["labels"]);
        }

        [Fact]
        public void Read_TellsWhetherAKeptNicknameWasRead_AndWhetherItIsTheDefault()
        {
            CanvasNode Go(Func<string> nick, Func<bool> isDefault) => NodeRead.Read(B, NodeKind.Component, true,
                () => throw new Exception("x"), nick, () => "Widget", () => "", true, null, isDefault);

            var chosen = Go(() => "BAD", () => false);
            Assert.Equal((false, false), (chosen.NickNameUnread, chosen.IsDefaultNickName));
            // An empty nickname that was read is known to be empty, so it may not carry a name.
            Assert.False(Go(() => "", () => false).NickNameUnread);
            Assert.True(Go(() => throw new Exception(), () => false).NickNameUnread);
            // Unknown counts as the default: nobody can say that somebody chose it.
            var unknown = Go(() => "BAD", () => throw new Exception());
            Assert.Equal((true, true), (unknown.IsDefaultNickName, unknown.DefaultNickNameUnread));
            Assert.False(Go(() => "BAD", () => true).DefaultNickNameUnread);
        }

        [Fact]
        public void ANicknameWhoseDefaultCheckThrew_IsRefusedForRemoval_WithoutClaimingEveryNewOneGetsIt()
        {
            var snap = TestCanvas.Snap(new[]
            {
                new CanvasNode
                {
                    Id = B, NickName = "W", TypeName = "Widget", IsDefaultNickName = true, DefaultNickNameUnread = true,
                    Kind = NodeKind.Component, Inputs = Array.Empty<CanvasPort>(), Outputs = new[] { TestCanvas.Port("R") }
                },
                TestCanvas.Node(A, "Addition", isDefault: true)
            });

            var removed = ObjectResolver.Resolve(snap, "W", ResolveScope.Objects, ResolveIntent.Destructive);
            Assert.Equal(LookupCode.DefaultNickname, removed.Failure.Code);
            Assert.Equal("'W' is the nickname of 00000002 Widget, which threw when asked whether every new one gets it, so it never selects "
                + "what this action removes. Pass id '00000002', or name it first with gh_canvas(action='rename', id='00000002', nickname='NEW') "
                + "and pass that name", removed.Failure.Message);
            // A default that was read keeps the wording that says so.
            Assert.Contains("which every new Addition gets",
                ObjectResolver.Resolve(snap, "Addition", ResolveScope.Objects, ResolveIntent.Destructive).Failure.Message);
            // Reading and editing are not affected.
            Assert.Equal(B, ObjectResolver.Resolve(snap, "W", ResolveScope.Objects).Entry?.Id);
        }

        // 'a' can be read; B threw when asked its nickname, so it may be called 'a' too.
        private static CanvasSnapshot WithANamelessObject() => TestCanvas.Snap(new[]
        {
            Good(A, "a"), ReadThrowing(new Exception("no name"), keep: true, nick: () => throw new Exception("no name"))
        }, new[] { TestCanvas.Group(TestCanvas.Id(0x101), "LEFT", new[] { A }) });

        [Fact]
        public void ANickname_StillResolvesForAReadOrAnEdit_ThoughAnotherObjectsNicknameThrows()
        {
            Assert.Equal(A, ObjectResolver.Resolve(WithANamelessObject(), "a", ResolveScope.Objects).Entry?.Id);
        }

        [Fact]
        public void ANickname_DoesNotSelectWhatIsRemoved_WhileAnotherObjectsNicknameThrows()
        {
            var snap = WithANamelessObject();
            Resolution Remove(string text, ResolveScope scope = ResolveScope.Objects) =>
                ObjectResolver.Resolve(snap, text, scope, ResolveIntent.Destructive);

            Assert.Equal(
                $"'a' is the nickname of 00000001 Addition, but 1 object(s) could not be read and may carry it too ({B}), "
                + "so it does not select what this action removes. Pass id '00000001'",
                Remove("a").Error);
            // The id it prints works, the unreadable object can be removed by its own, and a group's
            // name is never in doubt.
            Assert.Equal(A, Remove("00000001").Entry?.Id);
            Assert.Equal(B, Remove(B.ToString()).Entry?.Id);
            Assert.True(Remove("LEFT", ResolveScope.Groups).IsResolved);
        }

        [Fact]
        public void ANickname_SelectsWhatIsRemoved_WhenTheUnreadableObjectGaveItsOwn()
        {
            var snap = TestCanvas.Snap(new[] { Good(A, "a"), Bad(B) });
            Assert.Equal(A, ObjectResolver.Resolve(snap, "a", ResolveScope.Objects, ResolveIntent.Destructive).Entry?.Id);
        }

        [Fact]
        public void UnreadObjects_NameEachObjectOnce_AndKeepTheOthersAnswers()
        {
            var unread = new UnreadObjects();
            Assert.Equal("fine", unread.Read(A, () => "fine", null));
            Assert.Null(unread.Text("x"));

            Assert.Null(unread.Read<string>(B, () => throw new Exception("first"), null));
            Assert.Null(unread.Read<string>(B, () => throw new Exception("second"), null));
            Assert.Equal($"1 object(s) threw while being read, so they are not listed: {B}: first", unread.Text("they are not listed"));
            Assert.Contains("second", unread.Failures.LogText()); // the log keeps both
        }

        [Fact]
        public void UnreadObjects_NameTen_AndCountTheRest()
        {
            var unread = new UnreadObjects();
            for (int i = 1; i <= NodeRead.NamedCap + 2; i++)
                unread.Read<string>(TestCanvas.Id(i), () => throw new Exception($"e{i}"), null);

            var text = unread.Text("x");
            Assert.StartsWith("12 object(s) threw", text);
            Assert.Contains(": e10;", text);
            Assert.DoesNotContain("e11", text);
            Assert.EndsWith("; +2 more, which gh_inspect(action='status') lists", text);
        }

        [Fact]
        public void UnreadableText_NamesTen_CountsTheRest_AndIsNullForNone()
        {
            Assert.Null(NodeRead.UnreadableText(TestCanvas.Snap(new[] { Good(A, "a") })));

            CanvasSnapshot Broken(int n) => TestCanvas.Snap(Enumerable.Range(1, n).Select(i => Bad(TestCanvas.Id(i), $"N{i}")));
            var ten = NodeRead.UnreadableText(Broken(NodeRead.NamedCap));
            Assert.Contains("'N10'", ten);
            Assert.DoesNotContain("more", ten);

            var twelve = NodeRead.UnreadableText(Broken(NodeRead.NamedCap + 2));
            Assert.DoesNotContain("'N11'", twelve);
            Assert.EndsWith("; +2 more, which gh_inspect(action='status') lists", twelve);
        }
    }
}
