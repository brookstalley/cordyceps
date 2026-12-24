using System;
using System.Linq;
using Cordyceps.Core;
using Cordyceps.Core.Canvas;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// A by-id action that was given one object and failed says so the same way whichever action it
    /// is: <c>error</c> (and <c>code</c>, <c>candidates</c> for a refused name) at the top of the
    /// reply, beside the entry in <c>results</c>. The replies are written out whole because agents
    /// read the field names.
    /// </summary>
    public class SingleFailureReplyTests
    {
        private static readonly Guid A = TestCanvas.Id(1), B = TestCanvas.Id(2), C = TestCanvas.Id(3);

        private static CanvasSnapshot Canvas() => TestCanvas.Snap(new[]
        {
            TestCanvas.Node(A, "COUNT", "Series"),
            TestCanvas.Node(B, "Pt", "Point", isDefault: true),
            TestCanvas.Node(C, "Pt", "Point", isDefault: true)
        });

        private static System.Collections.Generic.IReadOnlyList<IdOutcome> Collect(params string[] texts) =>
            IdBatch.Collect(texts, text =>
            {
                var r = ObjectResolver.Resolve(Canvas(), text, ResolveScope.Objects);
                return r.IsResolved ? (r.Entry.Id, (LookupError)null) : ((Guid?)null, r.Failure);
            });

        private const string PtError = "'Pt' is the nickname of 2 objects: 00000002 Point, 00000003 Point; name one by its id";

        private static string Candidates() =>
            $"\"candidates\":[{{\"id\":\"{B}\",\"nickname\":\"Pt\",\"type\":\"Point\"}},{{\"id\":\"{C}\",\"nickname\":\"Pt\",\"type\":\"Point\"}}]";

        private static string Move(params string[] texts) =>
            IdBatch.MoveReply(IdBatch.ReportMoves(Collect(texts), o => (1, 2, null)));

        // ---- move ---------------------------------------------------------------------------------

        [Fact]
        public void Move_OfOneObject_ThatWorked_AnswersWithItsOneResult()
        {
            Assert.Equal($"{{\"success\":true,\"id\":\"{A}\",\"x\":1.0,\"y\":2.0}}", Move("COUNT"));
        }

        [Fact]
        public void Move_OfOneRefusedName_HasErrorCodeAndCandidatesAtTheTop_AndKeepsResults()
        {
            var reply = Move("Pt");

            Assert.Equal(
                $"{{\"success\":false,\"total\":1,\"succeeded\":0,\"failed\":1,\"error\":\"{PtError}\",\"code\":\"ambiguous_name\",{Candidates()},"
                + $"\"results\":[{{\"success\":false,\"id\":\"Pt\",\"error\":\"{PtError}\",\"code\":\"ambiguous_name\",{Candidates()}}}]}}",
                reply);
        }

        [Fact]
        public void Move_OfOneUnknownName_HasTheCodeAtTheTop()
        {
            var reply = JObject.Parse(Move("nope"));

            Assert.Equal("No object named 'nope'.", (string)reply["error"]);
            Assert.Equal("unknown_object", (string)reply["code"]);
            Assert.Equal("unknown_object", (string)reply["results"][0]["code"]);
        }

        [Fact]
        public void Move_OfOneObjectTheActionRefuses_HasTheErrorAtTheTop_AndNoCode()
        {
            var report = IdBatch.ReportMoves(Collect("COUNT"), o => (0, 0, "has no canvas attributes"));
            var reply = JObject.Parse(IdBatch.MoveReply(report));

            Assert.False((bool)reply["success"]);
            Assert.Equal("has no canvas attributes", (string)reply["error"]);
            Assert.Null(reply["code"]);
            Assert.Equal("has no canvas attributes", (string)reply["results"][0]["error"]);
        }

        [Fact]
        public void Move_OfSeveralObjects_HasNoErrorAtTheTop_EvenWhenEveryOneFailed()
        {
            var reply = JObject.Parse(Move("nope", "Pt"));

            Assert.False((bool)reply["success"]);
            Assert.Null(reply["error"]);
            Assert.Null(reply["code"]);
            Assert.Equal(2, reply["results"].Count());
            Assert.Equal(new[] { "success", "total", "succeeded", "failed", "results" }, reply.Properties().Select(p => p.Name));
        }

        [Fact]
        public void Move_OfSeveralObjects_WithOneThatWorked_CountsThem()
        {
            var reply = JObject.Parse(Move("COUNT", "nope"));

            Assert.Equal(1, (int)reply["succeeded"]);
            Assert.Equal(1, (int)reply["failed"]);
            Assert.Null(reply["error"]);
        }

        [Fact]
        public void Move_OfTwoEntriesForOneObject_IsNotASingleObjectCall_SoHasNoErrorAtTheTop()
        {
            // Two entries: the failure belongs to one of them, so this is not a single-object call.
            var reply = JObject.Parse(Move("COUNT", "COUNT"));

            Assert.Null(reply["error"]);
            Assert.Equal(2, (int)reply["total"]);
        }

        // ---- preview and enable -------------------------------------------------------------------

        [Fact]
        public void Toggle_OfOneRefusedName_SaysWhyAtTheTop_NotOnlyThatOneFailed()
        {
            var report = IdBatch.ReportChanges(Collect("Pt"), IdBatch.RepeatOfFailure, _ => null);
            var reply = JObject.Parse(IdBatch.ToggleReply(report, "previewEnabled", false));

            Assert.False((bool)reply["success"]);
            Assert.Equal(PtError, (string)reply["error"]);
            Assert.Equal("ambiguous_name", (string)reply["code"]);
            Assert.Equal(2, reply["candidates"].Count());
            Assert.Equal(PtError, (string)reply["results"][0]["error"]);
            Assert.Equal(new[] { "success", "previewEnabled", "changedCount", "failedCount", "results", "error", "code", "candidates" },
                reply.Properties().Select(p => p.Name));
        }

        [Fact]
        public void Toggle_OfOneObjectTheActionRefuses_HasThatErrorAtTheTop()
        {
            var report = IdBatch.ReportChanges(Collect("COUNT"), IdBatch.RepeatOfFailure, _ => "does not support enable/disable");
            var reply = JObject.Parse(IdBatch.ToggleReply(report, "enabled", true));

            Assert.Equal("does not support enable/disable", (string)reply["error"]);
            Assert.Null(reply["code"]);
            Assert.Equal(1, (int)reply["failedCount"]);
        }

        [Fact]
        public void Toggle_OfSeveralIds_KeepsTheCountingError_AndNoCode()
        {
            var report = IdBatch.ReportChanges(Collect("COUNT", "nope", "Pt"), IdBatch.RepeatOfFailure, _ => null);
            var reply = JObject.Parse(IdBatch.ToggleReply(report, "enabled", true));

            Assert.Equal("2 of 3 id(s) failed — see results", (string)reply["error"]);
            Assert.Null(reply["code"]);
            Assert.Equal(1, (int)reply["changedCount"]);
        }

        [Fact]
        public void Toggle_ThatWorked_HasAnErrorFieldOfNull()
        {
            var report = IdBatch.ReportChanges(Collect("COUNT"), IdBatch.RepeatOfFailure, _ => null);

            Assert.Equal($"{{\"success\":true,\"enabled\":true,\"changedCount\":1,\"failedCount\":0,"
                + $"\"results\":[{{\"id\":\"{A}\",\"success\":true}}],\"error\":null}}",
                IdBatch.ToggleReply(report, "enabled", true));
        }

        // ---- delete: the shape the others now match -----------------------------------------------

        [Fact]
        public void Delete_OfOneRefusedName_HasTheSameTopLevelFieldsAsMove()
        {
            var report = IdBatch.ReportChanges(Collect("Pt"), IdBatch.RepeatOfUndeleted, _ => null);
            var delete = JObject.Parse(IdBatch.DeleteReply(report));
            var move = JObject.Parse(Move("Pt"));

            foreach (var field in new[] { "success", "error", "code", "candidates" })
                Assert.Equal(delete[field].ToString(), move[field].ToString());
        }

        [Fact]
        public void AddSingleFailure_AddsNothing_ToACallThatSucceeded()
        {
            var report = IdBatch.ReportChanges(Collect("COUNT"), IdBatch.RepeatOfFailure, _ => null);
            var reply = new JObject { ["success"] = true };

            Assert.Equal("{\"success\":true}", IdBatch.AddSingleFailure(reply, report).ToString(Newtonsoft.Json.Formatting.None));
        }
    }
}
