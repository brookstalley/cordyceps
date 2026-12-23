using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core;
using Cordyceps.Core.Canvas;
using Newtonsoft.Json;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// Many ids in one call: every entry resolved before anything changes, repeats acted on once
    /// with a note pointing at the first entry, and the all-or-nothing message naming every entry
    /// that failed. The resolver is the real one over a host-free canvas, so a nickname and a GUID
    /// prefix for the same object count as one object.
    /// </summary>
    public class IdBatchTests
    {
        private static readonly Guid A = TestCanvas.Id(1), B = TestCanvas.Id(2), C = TestCanvas.Id(3);
        private static readonly Guid Bridge = TestCanvas.Id(0xb0b);

        private static CanvasSnapshot Canvas() => TestCanvas.Snap(
            new[]
            {
                TestCanvas.Node(A, "COUNT", "Series"),
                TestCanvas.Node(B, "Pt", "Point", isDefault: true),
                TestCanvas.Node(C, "Pt", "Point", isDefault: true),
                TestCanvas.Node(Bridge, "MCP", "Cordyceps")
            },
            infra: new[] { Bridge });

        private static Func<string, (Guid? Id, LookupError Error)> Resolver(IObjectIndex index) => text =>
        {
            var r = ObjectResolver.Resolve(index, text, ResolveScope.Objects);
            return r.IsResolved ? (r.Entry.Id, (LookupError)null) : ((Guid?)null, r.Failure);
        };

        private static IReadOnlyList<IdOutcome> Collect(params string[] texts) =>
            IdBatch.Collect(texts, Resolver(Canvas()));

        [Fact]
        public void AllResolved_ActOnEveryEntry_InOrder_WithNoError()
        {
            var outcomes = Collect("COUNT", B.ToString());

            Assert.All(outcomes, o => Assert.True(o.ActOn));
            Assert.Equal(new[] { A, B }, IdBatch.DistinctIds(outcomes));
            Assert.Null(IdBatch.AllOrNothingError(outcomes, "ids"));
            Assert.Empty(IdBatch.DuplicateNotes(outcomes, "ids"));
        }

        [Fact]
        public void SameObjectByNicknameAndByPrefix_IsActedOnOnce_TheLaterEntryCarriesTheNote()
        {
            var outcomes = Collect("COUNT", "00000001", A.ToString("D"));

            Assert.Equal(new[] { A }, IdBatch.DistinctIds(outcomes));
            Assert.True(outcomes[0].ActOn);
            Assert.Null(outcomes[0].Note);
            Assert.Equal(0, outcomes[1].DuplicateOf);
            Assert.Equal("same object as entry 0", outcomes[1].Note);
            Assert.False(outcomes[1].ActOn);
            Assert.True(outcomes[1].IsResolved);
            Assert.Equal(A, outcomes[2].Id);
            Assert.Equal(new[] { "ids[1]: same object as entry 0", "ids[2]: same object as entry 0" },
                IdBatch.DuplicateNotes(outcomes, "ids"));
        }

        [Fact]
        public void AnyFailure_AllOrNothingNamesEveryFailedEntry_ByPositionAndText()
        {
            var outcomes = Collect("COUNT", "Pt", "nope", Bridge.ToString());

            var error = IdBatch.AllOrNothingError(outcomes, "ids");
            Assert.Equal(
                "Nothing was changed: 3 of 4 ids did not resolve. "
                + "ids[1] 'Pt': 'Pt' is the nickname of 2 objects: 00000002 Point, 00000003 Point; name one by its id; "
                + "ids[2] 'nope': No object named 'nope'.; "
                + $"ids[3] '{Bridge}': Component not found: {Bridge:D}",
                error.Message);
        }

        [Fact]
        public void FailedEntry_KeepsTheCallersText_AndHasNoId()
        {
            var outcomes = Collect("nope");

            Assert.False(outcomes[0].IsResolved);
            Assert.False(outcomes[0].ActOn);
            Assert.Equal("nope", outcomes[0].Text);
            Assert.Null(outcomes[0].Id);
            Assert.Empty(IdBatch.DistinctIds(outcomes));
        }

        [Fact]
        public void InfrastructureNickname_IsNotFound_LikeAnyMissingName()
        {
            var outcomes = Collect("MCP");

            Assert.Equal("No object named 'MCP'.", outcomes[0].Error);
        }

        [Fact]
        public void EmptyList_HasNothingToDo_AndNoError()
        {
            var outcomes = IdBatch.Collect(Array.Empty<string>(), Resolver(Canvas()));

            Assert.Empty(outcomes);
            Assert.Null(IdBatch.AllOrNothingError(outcomes, "ids"));
        }

        [Fact]
        public void NullEntry_IsAnError_NotSkipped()
        {
            var outcomes = IdBatch.Collect(new string[] { null }, Resolver(Canvas()));

            Assert.Equal("Component ID is required", outcomes[0].Error);
            Assert.NotNull(IdBatch.AllOrNothingError(outcomes, "ids"));
        }

        [Fact]
        public void ResolverReturningNeitherIdNorError_IsTreatedAsNotFound()
        {
            var outcomes = IdBatch.Collect(new[] { "x" }, _ => ((Guid?)null, (LookupError)null));

            Assert.False(outcomes[0].IsResolved);
            Assert.Equal("Component not found", outcomes[0].Error);
        }

        [Fact]
        public void ResolveRunsOncePerEntry_AllBeforeTheCallerActs()
        {
            var seen = new List<string>();
            IdBatch.Collect(new[] { "a", "b", "c" }, t => { seen.Add(t); return (Guid.NewGuid(), null); });

            Assert.Equal(new[] { "a", "b", "c" }, seen);
        }

        // ---- moves: an entry per position, so a repeat is a second request -------------------------

        [Fact]
        public void RefuseRepeats_TheLaterEntryFails_TheFirstIsStillActedOn()
        {
            // Two positions for one object (once by name, once by prefix): acting once would drop one.
            var outcomes = IdBatch.RefuseRepeats(Collect("COUNT", "00000001"), "give one position per object");

            Assert.True(outcomes[0].ActOn);
            Assert.Equal(A, outcomes[0].Id);

            Assert.False(outcomes[1].IsResolved);
            Assert.False(outcomes[1].ActOn);
            Assert.Null(outcomes[1].Id);
            Assert.Equal("same object as entry 0: give one position per object", outcomes[1].Error);
            Assert.Equal("00000001", outcomes[1].Text);
            Assert.Equal(0, outcomes[1].DuplicateOf);

            Assert.Equal(new[] { A }, IdBatch.DistinctIds(outcomes));
        }

        [Fact]
        public void RefuseRepeats_LeavesDistinctAndFailedEntriesAsTheyWere()
        {
            var collected = Collect("COUNT", "Pt", B.ToString(), "COUNT");
            var outcomes = IdBatch.RefuseRepeats(collected, "give one position per object");

            Assert.Same(collected[0], outcomes[0]);
            Assert.Same(collected[1], outcomes[1]); // the ambiguous nickname keeps its own error
            Assert.Same(collected[2], outcomes[2]);
            Assert.StartsWith("same object as entry 0:", outcomes[3].Error);
            Assert.Equal(new[] { A, B }, IdBatch.DistinctIds(outcomes));
        }

        [Fact]
        public void RefuseRepeats_ThreeEntriesForOneObject_AllPointAtTheFirst()
        {
            var outcomes = IdBatch.RefuseRepeats(Collect(A.ToString(), "COUNT", "00000001"), "give one position per object");
            Assert.True(outcomes[0].ActOn);
            Assert.Equal("same object as entry 0: give one position per object", outcomes[1].Error);
            Assert.Equal("same object as entry 0: give one position per object", outcomes[2].Error);
        }

        // ---- destructive intent (delete ids=[...]): a default nickname fails its entry only ----

        [Fact]
        public void Destructive_MixedList_TheDefaultNicknameEntryFails_TheOthersAreActedOn()
        {
            var circle = TestCanvas.Id(4);
            var snap = TestCanvas.Snap(new[]
            {
                TestCanvas.Node(A, "COUNT", "Series"),
                TestCanvas.Node(circle, "Circle", "Circle", isDefault: true)
            });
            Func<string, (Guid? Id, LookupError Error)> destructive = text =>
            {
                var r = ObjectResolver.Resolve(snap, text, ResolveScope.Objects, ResolveIntent.Destructive);
                return r.IsResolved ? (r.Entry.Id, (LookupError)null) : ((Guid?)null, r.Failure);
            };

            var outcomes = IdBatch.Collect(new[] { "COUNT", "Circle", "00000004" }, destructive);

            Assert.True(outcomes[0].ActOn);
            Assert.False(outcomes[1].IsResolved);
            Assert.Equal("Circle", outcomes[1].Text);
            Assert.Equal(
                "'Circle' is the default nickname of 00000004 Circle, which every new Circle gets, so it never selects what this action removes. "
                + "Pass id '00000004', or name it first with gh_canvas(action='rename', id='00000004', nickname='NEW') and pass that name",
                outcomes[1].Error);
            Assert.True(outcomes[2].ActOn);
            Assert.Equal(new[] { A, circle }, IdBatch.DistinctIds(outcomes));
            Assert.Empty(IdBatch.DuplicateNotes(outcomes, "ids"));
        }

        // ---- the per-entry reports, pinned as the JSON clients read ------------------------------

        private static string Json(EntryReport report) => JsonConvert.SerializeObject(report.Results);

        /// <summary>COUNT, a name nothing has, COUNT again, then B refused by the action and B again.</summary>
        private static EntryReport Changes(string repeatFailure) => IdBatch.ReportChanges(
            Collect("COUNT", "nope", "00000001", "00000002", B.ToString()),
            repeatFailure,
            o => o.Id == B ? "refused" : null);

        private static string ChangesJson(string repeatFailure) =>
            "["
            + $"{{\"id\":\"{A}\",\"success\":true}},"
            + "{\"id\":\"nope\",\"success\":false,\"error\":\"No object named 'nope'.\",\"code\":\"unknown_object\",\"candidates\":[]},"
            + $"{{\"id\":\"{A}\",\"success\":true,\"note\":\"same object as entry 0\"}},"
            + "{\"id\":\"00000002\",\"success\":false,\"error\":\"refused\"},"
            + $"{{\"id\":\"{B}\",\"success\":false,\"error\":\"same object as entry 3, {repeatFailure}\",\"note\":\"same object as entry 3\"}}"
            + "]";

        [Fact]
        public void Changes_DeleteWording_ForARepeatOfAnEntryThatFailed()
        {
            Assert.Equal(ChangesJson("which was not deleted"), Json(Changes(IdBatch.RepeatOfUndeleted)));
        }

        [Fact]
        public void Changes_PreviewAndEnableWording_ForARepeatOfAnEntryThatFailed()
        {
            Assert.Equal(ChangesJson("which failed"), Json(Changes(IdBatch.RepeatOfFailure)));
        }

        [Fact]
        public void Changes_CountEntriesAndObjectsSeparately()
        {
            var report = Changes(IdBatch.RepeatOfFailure);

            Assert.Equal(2, report.Succeeded);             // COUNT and its repeat: delete's 'succeeded'
            Assert.Equal(new[] { A }, report.Applied);     // one object: 'changedCount', 'deletedIds'
            Assert.Equal(3, report.Failed);
            Assert.Equal("No object named 'nope'.", report.FirstError);
        }

        [Fact]
        public void Changes_ActRunsOncePerResolvedObject_InOrder()
        {
            var acted = new List<int>();
            var report = IdBatch.ReportChanges(
                Collect(B.ToString(), "nope", "COUNT", "00000001", "00000002"),
                IdBatch.RepeatOfFailure,
                o => { acted.Add(o.Index); return null; });

            Assert.Equal(new[] { 0, 2 }, acted);
            Assert.Equal(new[] { B, A }, report.Applied);
            Assert.Equal(4, report.Succeeded);
        }

        [Fact]
        public void Changes_WithNothingFailed_HasNoFirstError()
        {
            var report = IdBatch.ReportChanges(Collect("COUNT"), IdBatch.RepeatOfFailure, _ => null);

            Assert.Null(report.FirstError);
            Assert.Equal(0, report.Failed);
        }

        [Fact]
        public void Moves_PutSuccessFirst_AndRefuseARepeatedObject()
        {
            var acted = new List<int>();
            var report = IdBatch.ReportMoves(
                Collect("COUNT", "nope", "00000001", "00000002", B.ToString()),
                o =>
                {
                    acted.Add(o.Index);
                    return o.Id == B ? (0, 0, "Invalid x/y: moves[3].x must be a number") : (10, -2.5, (string)null);
                });

            Assert.Equal(
                "["
                + $"{{\"success\":true,\"id\":\"{A}\",\"x\":10.0,\"y\":-2.5}},"
                + "{\"success\":false,\"id\":\"nope\",\"error\":\"No object named 'nope'.\",\"code\":\"unknown_object\",\"candidates\":[]},"
                + "{\"success\":false,\"id\":\"00000001\",\"error\":\"same object as entry 0: give one position per object\"},"
                + "{\"success\":false,\"id\":\"00000002\",\"error\":\"Invalid x/y: moves[3].x must be a number\"},"
                + $"{{\"success\":false,\"id\":\"{B}\",\"error\":\"same object as entry 3: give one position per object\"}}"
                + "]",
                Json(report));
            Assert.Equal(new[] { 0, 3 }, acted);
            Assert.Equal(1, report.Succeeded);
            Assert.Equal(4, report.Failed);
        }

        // ---- the code and candidates of a refused name -------------------------------------------

        private static readonly string PtFields =
            "\"code\":\"ambiguous_name\",\"candidates\":["
            + $"{{\"id\":\"{B}\",\"nickname\":\"Pt\",\"type\":\"Point\"}},{{\"id\":\"{C}\",\"nickname\":\"Pt\",\"type\":\"Point\"}}]";
        private const string PtError = "'Pt' is the nickname of 2 objects: 00000002 Point, 00000003 Point; name one by its id";

        [Fact]
        public void Changes_AnAmbiguousEntry_CarriesItsOwnCandidates()
        {
            var report = IdBatch.ReportChanges(Collect("COUNT", "Pt"), IdBatch.RepeatOfFailure, _ => null);

            Assert.Equal(
                $"[{{\"id\":\"{A}\",\"success\":true}},{{\"id\":\"Pt\",\"success\":false,\"error\":\"{PtError}\",{PtFields}}}]",
                Json(report));
        }

        [Fact]
        public void AllOrNothing_GivesEachUnresolvedEntryItsOwnCodeAndCandidates()
        {
            var reply = IdBatch.AllOrNothingError(Collect("COUNT", "Pt", "nope"), "ids").ToReply();

            Assert.Equal(new[] { "success", "error", "code", "unresolved" }, reply.Properties().Select(p => p.Name));
            Assert.Equal("unresolved_ids", (string)reply["code"]);
            Assert.Equal(
                $"[{{\"index\":1,\"id\":\"Pt\",\"error\":\"{PtError}\",{PtFields}}},"
                + "{\"index\":2,\"id\":\"nope\",\"error\":\"No object named 'nope'.\",\"code\":\"unknown_object\",\"candidates\":[]}]",
                reply["unresolved"].ToString(Formatting.None));
        }

        [Fact]
        public void DeleteReply_OfOneId_SaysWhatWasDeleted_OrWhyNotWithTheFields()
        {
            string Delete(string text, string refusal = null) =>
                IdBatch.DeleteReply(IdBatch.ReportChanges(Collect(text), IdBatch.RepeatOfUndeleted, _ => refusal));

            Assert.Equal($"{{\"success\":true,\"deleted\":\"{A}\",\"error\":null}}", Delete("COUNT"));
            Assert.Equal($"{{\"success\":false,\"deleted\":null,\"error\":\"{PtError}\",{PtFields}}}", Delete("Pt"));
            Assert.Equal("{\"success\":false,\"deleted\":null,\"error\":\"refused\"}", Delete("COUNT", "refused"));
        }

        [Fact]
        public void DeleteReply_OfSeveralIds_HasTheFieldsOnTheEntriesOnly()
        {
            var report = IdBatch.ReportChanges(Collect("COUNT", "nope"), IdBatch.RepeatOfUndeleted, _ => null);

            Assert.Equal(
                $"{{\"success\":false,\"total\":2,\"succeeded\":1,\"failed\":1,\"deletedIds\":[\"{A}\"],\"results\":{Json(report)}}}",
                IdBatch.DeleteReply(report));
        }

        [Fact]
        public void RefuseRepeats_NeedsAReason()
        {
            Assert.Throws<ArgumentException>(() => IdBatch.RefuseRepeats(Collect("COUNT"), ""));
        }
    }
}
