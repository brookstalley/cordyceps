using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// Tests for the document pin: whether a call may act on the focused document, and what a
    /// refusal tells the agent to do. Which tool paths ask is held by <see cref="DocumentGateGuardTests"/>.
    /// </summary>
    public class DocumentPinTests
    {
        private static readonly DocumentRef Wall = new DocumentRef(new Guid("aaaaaaaa-0000-0000-0000-000000000001"), "wall-study", "/work/wall-study.gh");
        private static readonly DocumentRef Roof = new DocumentRef(new Guid("bbbbbbbb-0000-0000-0000-000000000002"), "roof", "/work/roof.gh");

        private static string Refusal(DocumentRef pinned, DocumentRef focused, params DocumentRef[] open) =>
            DocumentPinRule.Refusal(pinned, focused, () => open);

        // --- the rule ---

        [Fact]
        public void NoPin_AllowsAnyDocument_WithoutListingTheOpenOnes()
        {
            Func<IReadOnlyList<DocumentRef>> mustNotBeAsked = () => throw new InvalidOperationException("listed the open documents");

            Assert.Null(DocumentPinRule.Refusal(null, Roof, mustNotBeAsked));
            Assert.Null(DocumentPinRule.Refusal(null, null, mustNotBeAsked));
        }

        [Fact]
        public void PinnedDocumentFocused_IsAllowed()
        {
            Assert.Null(Refusal(Wall, Wall, Wall, Roof));
        }

        private static readonly DocumentRef WallElsewhere = new DocumentRef(Wall.Id, "wall-study-v2", "/work/wall-study-v2.gh");

        [Fact]
        public void ARevertedDocument_HasThePinnedIdAndFile_AndIsAllowed()
        {
            // revert installs a new document, then gives it the file of the one it replaced.
            var reverted = new DocumentRef(Wall.Id, "wall-study*", Wall.FilePath);
            Assert.Null(Refusal(Wall, reverted, reverted, Roof));
        }

        [Fact]
        public void TheSameFileWrittenWithOtherCase_IsAllowed()
        {
            var sameFile = new DocumentRef(Wall.Id, "wall-study", Wall.FilePath.ToUpperInvariant());
            Assert.Null(Refusal(Wall, sameFile, sameFile));
        }

        // The rule cannot tell a "Save As" from a copy opened in place of the original, nor from a
        // copy the agent itself wrote with action='save', so the one refusal has to serve them all.
        [Fact]
        public void ThePinnedIdInAnotherFile_IsRefused_NamingBothFilesAndTheRepinCall()
        {
            var error = Refusal(Wall, WallElsewhere, WallElsewhere, Roof);

            Assert.Contains("/work/wall-study.gh", error);
            Assert.Contains("/work/wall-study-v2.gh", error);
            Assert.Contains("the same document saved under a new name, or a separate copy", error);
            Assert.Contains($"pin it again with gh_document(action='target', id='{Wall.Id}')", error);
            Assert.DoesNotContain("focus its tab", error);
        }

        [Fact]
        public void ThePinnedIdInAnotherFile_BehindAThirdTab_IsNotCalledThePinnedDocument()
        {
            var error = Refusal(Wall, Roof, WallElsewhere, Roof);

            Assert.Contains(Roof.ToString(), error);
            Assert.Contains("/work/wall-study-v2.gh", error);
            Assert.Contains("focus its tab", error);
            Assert.DoesNotContain("focus the 'wall-study-v2' tab", error);
        }

        [Fact]
        public void PinningTheSameIdAgain_TakesTheNewFile_AndCallsRun()
        {
            var pin = PinnedTo(Wall);
            var open = new[] { WallElsewhere, Roof };

            Assert.Null(DocumentTarget.Apply(pin, Wall.Id.ToString(), open));

            Assert.Equal(WallElsewhere.FilePath, pin.Current.FilePath);
            Assert.Null(Refusal(pin.Current, WallElsewhere, open));
        }

        [Fact]
        public void APinWithAFile_RefusesANeverSavedDocumentWithItsId()
        {
            // Two documents made from one template file share an id.
            var fromTheSameTemplate = new DocumentRef(Wall.Id, "unnamed");

            var error = Refusal(Wall, fromTheSameTemplate, fromTheSameTemplate);

            Assert.Contains("'unnamed' has the pinned id but was never saved", error);
            Assert.Contains($"pin it again with gh_document(action='target', id='{Wall.Id}')", error);
            var target = ProbeTarget(Wall, Focus(fromTheSameTemplate));
            Assert.False((bool)target["focused_matches"]);
            Assert.Contains("was never saved", (string)target["hint"]);
        }

        [Fact]
        public void ANeverSavedDocument_IsNotCalledOneSavedUnderANewName()
        {
            var fromTheSameTemplate = new DocumentRef(Wall.Id, "unnamed");

            var error = Refusal(Wall, fromTheSameTemplate, fromTheSameTemplate);
            var hint = (string)ProbeTarget(Wall, Focus(fromTheSameTemplate))["hint"];

            foreach (var text in new[] { error, hint })
            {
                Assert.Contains("was never saved, so it is not the pinned file: most likely it is a new document made from the same template. If it is the one", text);
                Assert.DoesNotContain("new name", text);
                Assert.DoesNotContain("separate copy", text);
            }
        }

        [Fact]
        public void ARefusalByThePin_CarriesItsCode_AndNoCandidates()
        {
            var error = DocumentRefusal.ByPin(Wall, Roof, () => new[] { Wall, Roof });

            var reply = error.ToReply();
            Assert.Equal(new[] { "success", "error", "code" }, reply.Properties().Select(p => p.Name));
            Assert.False((bool)reply["success"]);
            Assert.Equal(Refusal(Wall, Roof, Wall, Roof), (string)reply["error"]);
            Assert.Equal("pin_mismatch", (string)reply["code"]);
            Assert.Null(DocumentRefusal.ByPin(Wall, Wall, () => new[] { Wall, Roof }));
            Assert.Null(DocumentRefusal.ByPin(null, Roof, () => new[] { Roof }));
        }

        [Fact]
        public void NoDocument_AndNoCanvas_ShareACode()
        {
            Assert.Equal("{\"success\":false,\"error\":\"No active Grasshopper document\",\"code\":\"no_document\"}",
                ResponseHelpers.ErrorResponse(DocumentRefusal.NoDocument));
            Assert.Equal("{\"success\":false,\"error\":\"No active Grasshopper canvas\",\"code\":\"no_document\"}",
                ResponseHelpers.ErrorResponse(DocumentRefusal.NoCanvas));
        }

        [Fact]
        public void APinSetOnANeverSavedDocument_IsMatchedByIdAlone()
        {
            // The known limit: there is nothing else to compare.
            var unsaved = new DocumentRef(Wall.Id, "unnamed");
            Assert.Null(Refusal(unsaved, Wall, Wall));
            Assert.Null(Refusal(unsaved, new DocumentRef(Wall.Id, "unnamed"), unsaved));
        }

        [Fact]
        public void AnotherDocumentFocused_IsRefused_NamingBothAndEveryWayOut()
        {
            var error = Refusal(Wall, Roof, Wall, Roof);

            Assert.Contains(Wall.ToString(), error);
            Assert.Contains(Roof.ToString(), error);
            Assert.Contains("focus the 'wall-study' tab", error);
            Assert.Contains($"gh_document(action='target', id='{Roof.Id}')", error);
            Assert.Contains("gh_document(action='target', id='none')", error);
            Assert.DoesNotContain("not open", error);
        }

        [Fact]
        public void EveryOfferToMoveOrClearThePin_SaysItMayBeAnotherClients()
        {
            var copy = new DocumentRef(Wall.Id, "wall-study-copy");
            var offers = new[]
            {
                Refusal(Wall, Roof, Wall, Roof),
                Refusal(Wall, Roof, Roof),
                Refusal(Wall, null, Wall),
                Refusal(Wall, Wall, Wall, copy),
                Refusal(Wall, WallElsewhere, WallElsewhere),
                (string)ProbeTarget(Wall, Focus(WallElsewhere))["hint"],
                (string)ProbeTarget(Wall, Focus(Roof))["hint"],
            };

            Assert.All(offers, text => Assert.Contains("If you did not set this pin", text));
        }

        [Fact]
        public void TwoUnsavedDocumentsWithOneName_AreToldApartById()
        {
            var first = new DocumentRef(Guid.NewGuid(), "unnamed");
            var second = new DocumentRef(Guid.NewGuid(), "unnamed");

            var error = Refusal(first, second, first, second);

            Assert.Contains(first.Id.ToString(), error);
            Assert.Contains(second.Id.ToString(), error);
        }

        [Fact]
        public void ARenamedPinnedDocument_IsCalledByTheNameItsTabShowsNow()
        {
            var renamed = new DocumentRef(Wall.Id, "wall-study-v2*", Wall.FilePath);
            Assert.Contains("focus the 'wall-study-v2' tab", Refusal(Wall, Roof, renamed, Roof));
        }

        [Fact]
        public void NothingFocused_IsRefused_AndPointsAtTheListInsteadOfAnId()
        {
            var error = Refusal(Wall, null, Wall);

            Assert.Contains("no Grasshopper document is focused", error);
            Assert.Contains("gh_document(action='target') lists them", error);
            Assert.Contains("id='none'", error);
        }

        [Fact]
        public void PinnedDocumentClosed_IsRefused_AndSaysSoWithEveryWayOut()
        {
            var error = Refusal(Wall, Roof, Roof);

            Assert.Contains($"{Wall}, which is not open", error);
            Assert.Contains("open it again", error);
            Assert.DoesNotContain("focus the 'wall-study' tab", error);
            Assert.Contains($"id='{Roof.Id}'", error);
            Assert.Contains("id='none'", error);
        }

        [Fact]
        public void AnOpenCopyWithThePinnedId_RefusesEvenTheFocusedMatch()
        {
            var copy = new DocumentRef(Wall.Id, "wall-study-copy", "/work/wall-study-copy.gh");

            var error = Refusal(Wall, copy, Wall, copy, Roof);

            Assert.Contains("2 open documents have that id", error);
            Assert.Contains("'wall-study' (/work/wall-study.gh), 'wall-study-copy' (/work/wall-study-copy.gh)", error);
            Assert.Contains("close the others", error);
            Assert.Contains("id='none'", error);
        }

        [Fact]
        public void AnOpenCopyWithThePinnedId_IsNamedAsTheProblem_WhenAThirdDocumentIsFocused()
        {
            var error = Refusal(Wall, Roof, Wall, new DocumentRef(Wall.Id, "wall-study-copy"), Roof);

            Assert.Contains("2 open documents have that id", error);
            Assert.Contains($"the focused Grasshopper document is {Roof}", error);
            Assert.Contains("close the others", error);
            Assert.DoesNotContain("focus the 'wall-study' tab", error);
        }

        [Fact]
        public void CopiesOfADocumentThatIsNotPinned_DoNotMatter()
        {
            Assert.Null(Refusal(Wall, Wall, Wall, Roof, new DocumentRef(Roof.Id, "roof-copy")));
        }

        // --- the store ---

        [Fact]
        public void Pin_IsSetMovedAndCleared()
        {
            var pin = new DocumentPin();
            Assert.Null(pin.Current);

            pin.Set(Wall);
            Assert.Same(Wall, pin.Current);
            pin.Set(Roof);
            Assert.Same(Roof, pin.Current);
            pin.Clear();
            Assert.Null(pin.Current);
        }

        [Fact]
        public void Pin_CannotBeSetToNothing()
        {
            Assert.Throws<ArgumentNullException>(() => new DocumentPin().Set(null));
        }

        // --- gh_document(action='target') ---

        private static readonly DocumentRef[] BothOpen = { Wall, Roof };

        private static DocumentPin PinnedTo(DocumentRef document)
        {
            var pin = new DocumentPin();
            pin.Set(document);
            return pin;
        }

        [Fact]
        public void Target_WithoutAnId_ReadsAndChangesNothing()
        {
            var pin = PinnedTo(Wall);
            Assert.Null(DocumentTarget.Apply(pin, null, BothOpen));
            Assert.Same(Wall, pin.Current);
        }

        [Fact]
        public void Target_WithAnOpenDocumentsId_SetsThenMovesThePin()
        {
            var pin = new DocumentPin();
            Assert.Null(DocumentTarget.Apply(pin, Wall.Id.ToString(), BothOpen));
            Assert.Same(Wall, pin.Current);
            Assert.Null(DocumentTarget.Apply(pin, $" {Roof.Id.ToString().ToUpperInvariant()} ", BothOpen));
            Assert.Same(Roof, pin.Current);
        }

        [Theory]
        [InlineData("none")]
        [InlineData("None")]
        public void Target_None_Clears_EvenWithNothingOpen(string word)
        {
            var pin = PinnedTo(Wall);
            Assert.Null(DocumentTarget.Apply(pin, word, Array.Empty<DocumentRef>()));
            Assert.Null(pin.Current);
        }

        [Theory]
        [InlineData("")]
        [InlineData("wall-study")]
        [InlineData("aaaaaaaa")]
        [InlineData("cccccccc-0000-0000-0000-000000000003")]
        public void Target_AnIdThatNamesNoOpenDocument_IsAnError_AndLeavesThePin(string id)
        {
            var pin = PinnedTo(Wall);

            var error = DocumentTarget.Apply(pin, id, BothOpen);

            Assert.Contains("The pin was not changed", error);
            Assert.Contains(Roof.ToString(), error);
            Assert.Same(Wall, pin.Current);
        }

        [Fact]
        public void Target_AnIdTwoOpenDocumentsShare_IsAnError_AndLeavesThePin()
        {
            var pin = PinnedTo(Roof);
            var copy = new DocumentRef(Wall.Id, "wall-study-copy");

            var error = DocumentTarget.Apply(pin, Wall.Id.ToString(), new[] { Wall, copy, Roof });

            Assert.Contains("'wall-study', 'wall-study-copy'", error);
            Assert.Contains("The pin was not changed", error);
            Assert.Same(Roof, pin.Current);
        }

        [Fact]
        public void TargetReply_WithoutAPin_ListsTheOpenDocuments()
        {
            var reply = JObject.Parse(DocumentTarget.Reply(null, Roof, new[] { Wall, Roof, new DocumentRef(Guid.NewGuid(), "unnamed*") }));

            Assert.True((bool)reply["success"]);
            Assert.Equal(JTokenType.Null, reply["pinned"].Type);
            Assert.Equal(Roof.Id.ToString(), (string)reply["focused"]["id"]);
            Assert.Null(reply["callsAllowed"]);
            Assert.Null(reply["note"]);
            Assert.Equal(new[] { "wall-study", "roof", "unnamed" }, reply["documents"].Select(d => (string)d["name"]));
            Assert.Equal(new[] { false, true, false }, reply["documents"].Select(d => (bool)d["focused"]));
            Assert.Equal("/work/roof.gh", (string)reply["documents"][1]["filePath"]);
            Assert.Null(reply["documents"][2]["filePath"]);
        }

        [Fact]
        public void TargetReply_SaysWhetherCallsAreAllowedNow()
        {
            var matching = JObject.Parse(DocumentTarget.Reply(Wall, Wall, BothOpen));
            Assert.True((bool)matching["callsAllowed"]);
            Assert.Null(matching["note"]);
            Assert.Equal(new[] { true, false }, matching["documents"].Select(d => (bool)d["pinned"]));

            var elsewhere = JObject.Parse(DocumentTarget.Reply(Wall, Roof, BothOpen));
            Assert.True((bool)elsewhere["success"]);
            Assert.False((bool)elsewhere["callsAllowed"]);
            Assert.Contains("focus the 'wall-study' tab", (string)elsewhere["note"]);
        }

        [Fact]
        public void TargetReply_MarksOneOfTwoCopiesAsFocused()
        {
            var copy = new DocumentRef(Wall.Id, Wall.Name, Wall.FilePath);
            var reply = JObject.Parse(DocumentTarget.Reply(null, copy, new[] { Wall, copy }));
            Assert.Equal(new[] { false, true }, reply["documents"].Select(d => (bool)d["focused"]));
        }

        [Theory]
        [InlineData("revert")]
        [InlineData("SAVE")]
        [InlineData("info")]
        public void AnIdOnAnotherAction_IsRefused_NotIgnored(string action)
        {
            var reply = JObject.Parse(Validate(action, Wall.Id.ToString()));
            Assert.Equal(new[] { "id" }, reply["unused"].Select(u => (string)u));
            Assert.Contains("only for action='target'", (string)reply["error"]);
            Assert.Contains("Nothing was run", (string)reply["error"]);
        }

        [Fact]
        public void AnIdOnTarget_OrNoId_IsFine()
        {
            Assert.Null(Validate("Target", Wall.Id.ToString()));
            Assert.Null(Validate("revert", null));
        }

        /// <summary>gh_document's check of an id, with what its help declares.</summary>
        private static string Validate(string action, string id)
        {
            var tool = ToolSource.All().Single(t => t.ToolName == "gh_document");
            var given = new Dictionary<string, object> { ["id"] = id };
            foreach (var required in tool.Actions[action.ToLowerInvariant()].Required) given[required] = "x";
            var info = tool.Info;
            info.ArgumentHints["id"] = DocumentTarget.MisplacedIdHint;
            return UnifiedToolHelpers.ValidateAction(info, action, given);
        }

        // --- the liveness probe ---

        private static HostStatus Focus(DocumentRef document, bool heartbeat = true) => new HostStatus
        {
            DocumentId = document?.Id,
            DocumentName = document?.Name,
            DocumentPath = document?.FilePath,
            LastHeartbeatUtc = heartbeat ? DateTime.UtcNow : (DateTime?)null,
            Ui = heartbeat ? UiLiveness.Responsive : UiLiveness.Unknown,
        };

        private static JToken ProbeTarget(DocumentRef pinned, HostStatus status) =>
            JObject.Parse(StatusEnvelope.ProbeResult(status, DocumentTarget.ProbeField(pinned, status)))["grasshopper"]["target"];

        [Fact]
        public void Probe_WithoutAPin_IsUnchanged()
        {
            var status = Focus(Wall);
            Assert.Equal(StatusEnvelope.ProbeResult(status),
                StatusEnvelope.ProbeResult(status, DocumentTarget.ProbeField(null, status)));
        }

        [Fact]
        public void Probe_ReportsThePin_AndWhetherTheFocusedDocumentMatches()
        {
            var match = ProbeTarget(Wall, Focus(Wall));
            Assert.Equal(Wall.Id.ToString(), (string)match["id"]);
            Assert.Equal("wall-study", (string)match["name"]);
            Assert.True((bool)match["focused_matches"]);
            Assert.Null(match["hint"]);

            var mismatch = ProbeTarget(Wall, Focus(Roof));
            Assert.False((bool)mismatch["focused_matches"]);
            Assert.Contains("id='none'", (string)mismatch["hint"]);

            Assert.False((bool)ProbeTarget(Wall, Focus(null))["focused_matches"]);
        }

        [Fact]
        public void Probe_ThePinnedIdInAnotherFile_IsAMismatch_WithTheRepinCall()
        {
            var target = ProbeTarget(Wall, Focus(WallElsewhere));

            Assert.False((bool)target["focused_matches"]);
            Assert.Equal(Wall.FilePath, (string)target["file_path"]);
            Assert.Contains(WallElsewhere.FilePath, (string)target["hint"]);
            Assert.Contains($"pin it again with gh_document(action='target', id='{Wall.Id}')", (string)target["hint"]);
        }

        [Fact]
        public void TargetReply_DoesNotMarkACopyInAnotherFileAsPinned()
        {
            var reply = JObject.Parse(DocumentTarget.Reply(Wall, WallElsewhere, new[] { WallElsewhere }));

            Assert.False((bool)reply["documents"][0]["pinned"]);
            Assert.False((bool)reply["callsAllowed"]);
            Assert.Equal(Wall.FilePath, (string)reply["pinned"]["filePath"]);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Probe_WhileTheUiThreadIsBlocked_DoesNotClaimToKnowTheFocus(bool lastSeenOnThePinned)
        {
            var status = Focus(lastSeenOnThePinned ? Wall : Roof);
            status.Ui = UiLiveness.Blocked;

            var target = ProbeTarget(Wall, status);

            Assert.Equal(Wall.Id.ToString(), (string)target["id"]);
            Assert.Equal(JTokenType.Null, target["focused_matches"].Type);
            Assert.Contains("not known", (string)target["hint"]);
        }

        [Fact]
        public void Probe_BeforeTheFirstHeartbeat_DoesNotCallItAMismatch()
        {
            var target = ProbeTarget(Wall, Focus(null, heartbeat: false));
            Assert.Equal(JTokenType.Null, target["focused_matches"].Type);
            Assert.Null(target["hint"]);
        }
    }
}
