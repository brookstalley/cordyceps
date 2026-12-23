using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Cordyceps.Core;
using Cordyceps.Core.Canvas;
using Cordyceps.Core.Naming;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// What a refused name says as data: the <c>code</c>, the <c>candidates</c> and how a reply writes
    /// them. The sentences are pinned in <see cref="ObjectResolverTests"/>; here each refusal is
    /// checked for the fields an agent acts on, and that each candidate's id does work when sent back.
    /// </summary>
    public class LookupErrorTests
    {
        private static readonly Guid A = TestCanvas.Id(1), B = TestCanvas.Id(2), C = TestCanvas.Id(3), D = TestCanvas.Id(4);
        private static readonly Guid Posts = TestCanvas.Id(0x10), Beams = TestCanvas.Id(0x11), New1 = TestCanvas.Id(0x12), New2 = TestCanvas.Id(0x13);
        private static readonly Guid Bridge = TestCanvas.Id(0xb0b), BridgeGroup = TestCanvas.Id(0xb0c);

        private static CanvasSnapshot Canvas() => TestCanvas.Snap(
            new[]
            {
                TestCanvas.Node(A, "COUNT", "Series"),
                TestCanvas.Node(B, "Pt", "Point", isDefault: true),
                TestCanvas.Node(C, "Pt", "Point", isDefault: true),
                TestCanvas.Node(D, "Circle", "Circle", isDefault: true),
                TestCanvas.Node(Bridge, "MCP", "Cordyceps")
            },
            new[]
            {
                TestCanvas.Group(Posts, "POSTS", new[] { A }), TestCanvas.Group(Beams, "BEAMS"),
                TestCanvas.Group(New1, "Group"), TestCanvas.Group(New2, "Group"),
                TestCanvas.Group(BridgeGroup, "MCP GROUP", new[] { Bridge })
            },
            infra: new[] { Bridge, BridgeGroup });

        private static LookupError Fail(IObjectIndex index, string text, ResolveScope scope = ResolveScope.Objects,
            ResolveIntent intent = ResolveIntent.Ordinary)
        {
            var r = ObjectResolver.Resolve(index, text, scope, intent);
            Assert.False(r.IsResolved);
            Assert.Equal(r.Failure.Message, r.Error);
            // Whatever is offered works, whoever passes it back.
            foreach (var c in r.Failure.Candidates)
                Assert.Equal(c.Id, ObjectResolver.Resolve(index, c.Id.ToString(), scope, intent).Entry.Id);
            return r.Failure;
        }

        private static void Is(LookupError error, string code, params Guid[] candidates)
        {
            Assert.Equal(code, error.Code);
            Assert.Equal(candidates, error.Candidates.Select(c => c.Id));
        }

        // ---- the code and candidates of each refusal ----------------------------------------------

        [Fact]
        public void ASharedNickname_IsAmbiguous_AndOffersEveryOwner()
        {
            Is(Fail(Canvas(), "Pt"), "ambiguous_name", B, C);
        }

        [Fact]
        public void ASharedGroupName_IsAmbiguous_AndOffersEveryGroup()
        {
            Is(Fail(Canvas(), "Group", ResolveScope.Groups), "ambiguous_name", New1, New2);
        }

        [Fact]
        public void ASharedPrefix_IsAmbiguous_AndAGroupActionIsOfferedOnlyGroups()
        {
            var node = Guid.Parse("abcdef01-0000-4000-8000-000000000001");
            var group = Guid.Parse("abcdef01-0000-4000-8000-000000000002");
            var snap = TestCanvas.Snap(new[] { TestCanvas.Node(node, "n") }, new[] { TestCanvas.Group(group, "g") });

            Is(Fail(snap, "abcdef01"), "ambiguous_name", node, group);
            Is(Fail(snap, "abcdef01", ResolveScope.Groups), "ambiguous_name", group);
        }

        [Fact]
        public void ANicknameThatIsAlsoAnothersPrefix_IsAmbiguous_AndOffersBoth()
        {
            var snap = TestCanvas.Snap(new[] { TestCanvas.Node(A, "00000002"), TestCanvas.Node(B, "b") });

            Is(Fail(snap, "00000002"), "ambiguous_name", A, B);
        }

        [Fact]
        public void ANameNothingHas_IsUnknown_AndOffersTheNearestNamesOwners()
        {
            Is(Fail(Canvas(), "COUNTS"), "unknown_object", A);
            Is(Fail(Canvas(), "pt"), "unknown_object", B, C);
            Is(Fail(Canvas(), "POST", ResolveScope.Groups), "unknown_object", Posts);
            Is(Fail(Canvas(), "nothing like it"), "unknown_object");
        }

        [Fact]
        public void AGroupsName_InAnObjectAction_OffersTheGroup_AndIsTheWrongKindWhenTheActionTakesNone()
        {
            var error = Fail(Canvas(), "POSTS");

            Is(error, "unknown_object", Posts);
            Is(error.WithoutGroups(), "wrong_kind");
            Assert.Equal(error.Message, error.WithoutGroups().Message);
        }

        [Fact]
        public void AGroupsNameNearAnObjects_WhenTheActionTakesNoGroups_IsTheWrongKind_AndOffersTheObject()
        {
            var snap = TestCanvas.Snap(new[] { TestCanvas.Node(A, "POST", "Series") }, new[] { TestCanvas.Group(Posts, "POSTS") });

            Is(Fail(snap, "POSTS").WithoutGroups(), "wrong_kind", A);
        }

        [Fact]
        public void LeavingOutGroups_ChangesNoOtherCode()
        {
            var node = Guid.Parse("abcdef01-0000-4000-8000-000000000001");
            var group = Guid.Parse("abcdef01-0000-4000-8000-000000000002");
            var snap = TestCanvas.Snap(new[] { TestCanvas.Node(node, "n") }, new[] { TestCanvas.Group(group, "g") });

            Is(Fail(snap, "abcdef01").WithoutGroups(), "ambiguous_name", node);
            Is(Fail(Canvas(), "COUNTS").WithoutGroups(), "unknown_object", A);
        }

        [Fact]
        public void AnObjectsNickname_InAGroupAction_IsTheWrongKind_AndTheObjectIsNotOffered()
        {
            var error = Fail(Canvas(), "COUNT", ResolveScope.Groups);

            Is(error, "wrong_kind");
            Assert.Contains("is an object's nickname, not a group", error.Message);
        }

        [Fact]
        public void AFullGuidNothingHas_IsUnknown_WithNothingToOffer()
        {
            Is(Fail(Canvas(), TestCanvas.Id(0x999).ToString()), "unknown_object");
            Is(Fail(Canvas(), TestCanvas.Id(0x999).ToString(), ResolveScope.Groups), "unknown_object");
        }

        [Fact]
        public void CordycepsOwnObjects_LookLikeAnyUnknownObject_AndAreNeverOffered()
        {
            Is(Fail(Canvas(), Bridge.ToString()), "unknown_object");
            Is(Fail(Canvas(), "MCP"), "unknown_object");
            Is(Fail(Canvas(), "MCP GROUP"), "unknown_object");
            Is(Fail(Canvas(), "MCP GROUP", ResolveScope.Groups), "unknown_object");
        }

        [Fact]
        public void ADefaultNickname_InARemoval_HasItsOwnCode_WhetherOneOrSeveralCarryIt()
        {
            Is(Fail(Canvas(), "Circle", intent: ResolveIntent.Destructive), "default_nickname", D);
            Is(Fail(Canvas(), "Pt", intent: ResolveIntent.Destructive), "default_nickname", B, C);
            Is(Fail(Canvas(), "Group", ResolveScope.Groups, ResolveIntent.Destructive), "default_nickname", New1, New2);
        }

        [Fact]
        public void AChosenNicknameSharedWithADefaultOne_InARemoval_IsAmbiguous()
        {
            var snap = TestCanvas.Snap(new[] { TestCanvas.Node(A, "Circle", "Series"), TestCanvas.Node(B, "Circle", "Circle", isDefault: true) });

            Is(Fail(snap, "Circle", intent: ResolveIntent.Destructive), "ambiguous_name", A, B);
        }

        [Fact]
        public void ANearMissInARemoval_NeverOffersADefaultNicknamesOwner()
        {
            Is(Fail(Canvas(), "Circl"), "unknown_object", D);
            Is(Fail(Canvas(), "Circl", intent: ResolveIntent.Destructive), "unknown_object");
        }

        [Fact]
        public void AnObjectGivenToAGroupAction_IsTheWrongKind()
        {
            Is(Fail(Canvas(), A.ToString(), ResolveScope.Groups), "wrong_kind");
            Is(Fail(Canvas(), "00000001", ResolveScope.Groups), "wrong_kind");
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("  ")]
        public void NoText_IsIdRequired(string text)
        {
            Is(Fail(Canvas(), text), "id_required");
        }

        // ---- a canvas that is partly unreadable ---------------------------------------------------

        private static CanvasSnapshot PartlyUnread() => TestCanvas.Snap(new[]
        {
            new CanvasNode { Id = B, TypeName = "Gadget", NickNameUnread = true, ReadError = "boom" },
            new CanvasNode { Id = C, NickNameUnread = true, ReadError = "boom" },
            TestCanvas.Node(A, "COUNT", "Series")
        });

        [Fact]
        public void ARemovalByNickname_WhileSomeAreUnread_OffersTheKnownOwnerFirst_ThenThoseThatMayCarryIt()
        {
            var error = Fail(PartlyUnread(), "COUNT", intent: ResolveIntent.Destructive);

            Is(error, "uncertain_nickname", A, B, C);
            Assert.Equal(
                $"[{{\"id\":\"{A}\",\"nickname\":\"COUNT\",\"type\":\"Series\"}},"
                + $"{{\"id\":\"{B}\",\"nickname\":null,\"type\":\"Gadget\"}},"
                + $"{{\"id\":\"{C}\",\"nickname\":null,\"type\":null}}]",
                error.ToReply()["candidates"].ToString(Formatting.None));
        }

        [Fact]
        public void ANameNothingHas_WhileSomeAreUnread_OffersThem_AfterTheNearMiss()
        {
            Is(Fail(PartlyUnread(), "COUNTS"), "unknown_object", A, B, C);
        }

        [Fact]
        public void AnUnreadObject_IsNotOfferedToAGroupAction()
        {
            Is(Fail(PartlyUnread(), "COUNTS", ResolveScope.Groups), "unknown_object");
        }

        // ---- the reply ----------------------------------------------------------------------------

        [Fact]
        public void TheReply_KeepsTheSentence_AndPutsTheFieldsBesideIt()
        {
            Assert.Equal(
                "{\"success\":false,\"error\":\"'Pt' is the nickname of 2 objects: 00000002 Point, 00000003 Point; name one by its id\","
                + "\"code\":\"ambiguous_name\",\"candidates\":["
                + $"{{\"id\":\"{B}\",\"nickname\":\"Pt\",\"type\":\"Point\"}},{{\"id\":\"{C}\",\"nickname\":\"Pt\",\"type\":\"Point\"}}]}}",
                ResponseHelpers.ErrorResponse(Fail(Canvas(), "Pt")));
        }

        [Fact]
        public void NothingToOffer_IsAnEmptyList_NotAMissingField()
        {
            Assert.Equal(
                "{\"success\":false,\"error\":\"No object named 'nothing like it'.\",\"code\":\"unknown_object\",\"candidates\":[]}",
                ResponseHelpers.ErrorResponse(Fail(Canvas(), "nothing like it")));
        }

        [Theory]
        [InlineData(10, null)]
        [InlineData(12, 2)]
        public void ALongList_IsCapped_AndTheReplySaysHowManyWereLeftOut(int owners, int? omitted)
        {
            var snap = TestCanvas.Snap(Enumerable.Range(1, owners).Select(i => TestCanvas.Node(TestCanvas.Id(i), "Pt")));

            var reply = Fail(snap, "Pt").ToReply();

            Assert.Equal(ObjectResolver.MaxCandidatesListed, reply["candidates"].Count());
            Assert.Equal(omitted, (int?)reply["candidatesOmitted"]);
        }

        [Fact]
        public void AnArgument_IsNamed_AndTheSentenceStartsWithItsLabel()
        {
            var reply = Fail(Canvas(), "nope").In("targetId", "Target").ToReply();

            Assert.Equal("Target: No object named 'nope'.", (string)reply["error"]);
            Assert.Equal(new[] { "success", "error", "code", "argument", "candidates" }, reply.Properties().Select(p => p.Name));
            Assert.Equal("targetId", (string)reply["argument"]);
        }

        [Fact]
        public void ACallersOwnSentence_KeepsTheCodeAndCandidates()
        {
            var error = Fail(Canvas(), "Circle", intent: ResolveIntent.Destructive);
            var removal = PortRemoval.ForRemove(new[] { "D0", "D1" }, true, 1, _ => true);

            var reworded = error.Reworded(removal.Refusal(error.Message));

            Is(reworded, "default_nickname", D);
            Assert.StartsWith("This call removes input 'D1'", reworded.Message);
            Assert.EndsWith(error.Message, reworded.Message);
        }

        [Fact]
        public void AFailureThatIsNotAboutAName_IsTheSentenceAlone()
        {
            Assert.Equal(ResponseHelpers.ErrorResponse("No \"active\" document"), ResponseHelpers.ErrorResponse(LookupError.Plain("No \"active\" document")));
            Assert.Equal(ResponseHelpers.ErrorResponse("Source: x"), ResponseHelpers.ErrorResponse(LookupError.Plain("x").In("sourceId", "Source")));
        }

        // ---- the views that resolve in their own snapshot -----------------------------------------

        [Fact]
        public void Trace_RefusesANameWithTheSameFields_AndOffersNoGroup()
        {
            JObject Trace(string id) => TraceView.Reply(Canvas(), id, "upstream", "not groups");

            Assert.Equal(ResponseHelpers.ErrorResponse(Fail(Canvas(), "Pt")), Trace("Pt").ToString(Formatting.None));

            var groupName = Trace("POSTS");
            Assert.Equal("wrong_kind", (string)groupName["code"]);
            Assert.Empty(groupName["candidates"]);

            var groupId = Trace(Posts.ToString());
            Assert.Equal($"'POSTS' ({Posts}) is a group; not groups", (string)groupId["error"]);
            Assert.Equal("wrong_kind", (string)groupId["code"]);
            Assert.Empty(groupId["candidates"]);
        }

        [Fact]
        public void Outline_RefusesANameWithTheSameFields_AndOffersAGroupBecauseItTakesOne()
        {
            Assert.True(OutlineRequest.TryParse("POSTS", null, 0, out var byId, out _));
            Assert.False(byId.TryResolve(Canvas(), out _, out var idError));
            Is(idError, "unknown_object", Posts);

            Assert.True(OutlineRequest.TryParse(null, "Group", 0, out var byGroup, out _));
            Assert.False(byGroup.TryResolve(Canvas(), out _, out var groupError));
            Is(groupError, "ambiguous_name", New1, New2);
        }

        [Fact]
        public void Outline_WithSeveralGroups_SaysWhichDidNotResolve_AndWithOneOfThem_AnswersForThatOne()
        {
            LookupError Refuse(string group)
            {
                Assert.True(OutlineRequest.TryParse(null, group, 0, out var req, out var parse), parse);
                Assert.False(req.TryResolve(Canvas(), out _, out var error));
                return error;
            }

            var one = Refuse("[\"POST\"]");
            Is(one, "unknown_object", Posts);

            var several = Refuse("[\"POSTS\", \"Group\", \"POST\"]").ToReply();
            Assert.Equal("unresolved_ids", (string)several["code"]);
            Assert.Null(several["candidates"]);
            Assert.Equal(new[] { 1, 2 }, several["unresolved"].Select(u => (int)u["index"]));
            Assert.Equal(new[] { "Group", "POST" }, several["unresolved"].Select(u => (string)u["id"]));
            Assert.Equal(new[] { "ambiguous_name", "unknown_object" }, several["unresolved"].Select(u => (string)u["code"]));
            Assert.Equal(new[] { 2, 1 }, several["unresolved"].Select(u => u["candidates"].Count()));
        }

        [Fact]
        public void AListInOneOfTwoArguments_SaysWhichArgument()
        {
            var reply = LookupError.Several("m", new[] { new UnresolvedId(1, "Pt", Fail(Canvas(), "Pt")) }, "read").ToReply();

            Assert.Equal(new[] { "success", "error", "code", "argument", "unresolved" }, reply.Properties().Select(p => p.Name));
            Assert.Equal("read", (string)reply["argument"]);
        }

        // ---- one vocabulary -----------------------------------------------------------------------

        [Fact]
        public void AnAmbiguousObject_AndAnAmbiguousType_ShareOneCode()
        {
            var type = TypeNameRule.ErrorPayload(new TypeResolution { Kind = TypeResolutionKind.Ambiguous, Text = "Circle" });

            Assert.Equal(type["code"], LookupCode.AmbiguousName);
        }

        // Every code a reply can carry: the constants, and what each kind of type refusal writes.
        private static IEnumerable<string> EveryCode() =>
            typeof(LookupCode).GetFields().Select(f => (string)f.GetRawConstantValue())
                .Concat(Enum.GetValues<TypeResolutionKind>().Select(k =>
                    (string)TypeNameRule.ErrorPayload(new TypeResolution { Kind = k, Text = "X" }, message: "m")["code"]))
                .Distinct();

        [Theory]
        [InlineData(".prawduct/artifacts/api-contract.md")]
        [InlineData("src/Cordyceps/Knowledge/CommonErrorsGuide.md")]
        public void EveryCode_IsWrittenDown(string document)
        {
            var text = File.ReadAllText(Path.Combine(RepoRoot(), document));

            var missing = EveryCode().Where(c => !text.Contains($"`{c}`") && !text.Contains($"`code: \"{c}\"`")).ToList();
            Assert.True(missing.Count == 0, $"{document} does not list: {string.Join(", ", missing)}");
        }

        [Theory]
        [InlineData(".prawduct/artifacts/api-contract.md")]
        [InlineData("src/Cordyceps/Knowledge/CommonErrorsGuide.md")]
        public void EveryDocumentAndArgumentCode_IsWrittenDown(string document)
        {
            var text = File.ReadAllText(Path.Combine(RepoRoot(), document));

            Assert.All(typeof(DocumentCode).GetFields().Concat(typeof(ArgumentCode).GetFields()), f => Assert.Contains($"| `{f.GetRawConstantValue()}` |", text));
        }

        [Fact]
        public void EveryDocumentAndArgumentCode_IsInTheServerInstructions()
        {
            var instructions = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Cordyceps", "McpServer.cs"));

            Assert.All(typeof(DocumentCode).GetFields().Concat(typeof(ArgumentCode).GetFields()), f => Assert.Contains($"code {f.GetRawConstantValue()}:", instructions));
        }

        [Fact]
        public void TheServerInstructions_PointAtTheWorkingMethod_AndOnlyAtGuidesThatExist()
        {
            var instructions = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Cordyceps", "McpServer.cs"));
            var registry = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Cordyceps", "Resources", "ResourceRegistry.cs"));

            Assert.Contains("HOW TO WORK: gh://docs/best-practices", instructions);
            Assert.All(Regex.Matches(instructions, @"gh://docs/[a-z-]+").Select(m => m.Value).Distinct(),
                uri => Assert.Contains($"RegisterEmbeddedResource(\"{uri}\"", registry));
        }

        [Fact]
        public void TheWorkingMethod_SaysWhatToDoForEveryCode()
        {
            // The method's recovery table is where an agent branches on a refusal; a code missing from it has no next step.
            var guide = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Cordyceps", "Knowledge", "BestPracticesGuide.md"));
            var table = string.Join("\n", guide.Split('\n').SkipWhile(l => !l.StartsWith("| `code` |", StringComparison.Ordinal))
                .TakeWhile(l => l.StartsWith("|", StringComparison.Ordinal)));
            var codes = new[] { typeof(LookupCode), typeof(DocumentCode), typeof(ArgumentCode) }
                .SelectMany(t => t.GetFields()).Select(f => (string)f.GetRawConstantValue()).ToList();

            Assert.NotEmpty(table);
            Assert.All(codes, code => Assert.Matches($@"(?m)^\| [^|]*`{code}`", table));
        }

        [Fact]
        public void EveryCodeOfARefusedName_IsInTheToolHelp_AndTheServerInstructions()
        {
            var instructions = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Cordyceps", "McpServer.cs"));

            // unresolved_ids is of a list, not a name; the tools that take such lists say it themselves.
            foreach (var code in typeof(LookupCode).GetFields().Select(f => (string)f.GetRawConstantValue()).Where(c => c != LookupCode.UnresolvedIds))
            {
                Assert.Contains(code, LookupError.HelpNote);
                Assert.Contains(code, instructions);
            }
        }

        [Fact]
        public void OnlyTheTwoVocabulariesWriteACode()
        {
            // A code written anywhere else would be in neither document, and nothing would say so.
            var root = Path.Combine(RepoRoot(), "src", "Cordyceps");
            var writers = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
                .Select(path => (Name: Path.GetRelativePath(root, path).Replace('\\', '/'), path))
                .Where(f => !f.Name.StartsWith("obj/", StringComparison.Ordinal) && !f.Name.StartsWith("bin/", StringComparison.Ordinal))
                .Where(f => Regex.IsMatch(File.ReadAllText(f.path), @"\[""code""\]\s*=|new\s*\{[^}]*\bcode\s*="))
                .Select(f => f.Name)
                .OrderBy(n => n, StringComparer.Ordinal);

            Assert.Equal(new[]
            {
                "Core/Canvas/LookupError.cs",
                "Core/JsonRpcEnvelope.cs", // JSON-RPC's own error.code, a number
                "Core/Naming/TypeNameRule.cs"
            }, writers);
        }

        private static string RepoRoot()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "src", "Cordyceps", "Cordyceps.csproj")))
                    return dir.FullName;
            throw new InvalidOperationException($"No src/Cordyceps/Cordyceps.csproj above {AppContext.BaseDirectory}: this test reads the repository's documents.");
        }
    }
}
