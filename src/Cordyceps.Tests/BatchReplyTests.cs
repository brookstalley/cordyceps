using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core;
using Cordyceps.Core.Batch;
using Cordyceps.Core.Canvas;
using Cordyceps.Core.Edits;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// The replies of a batch, and that a step which throws while it is applied undoes the steps
    /// before it, through the real edit scope and journal over the fake document.
    /// </summary>
    public class BatchReplyTests
    {
        private static readonly IReadOnlyList<BatchStep> Steps = Read(@"[
            {'action':'add','type':'Panel','x':0,'y':0,'ref':'w'},
            {'action':'set','id':'COUNT','value':1},
            {'action':'connect','from':'w','to':'COUNT'}]");

        private static IReadOnlyList<BatchStep> Read(string json)
        {
            Assert.True(BatchRequest.TryParse(json.Replace('\'', '"'), out var steps, out var error), error);
            return steps;
        }

        private static (BatchStep, IReadOnlyList<int>)[] None => Array.Empty<(BatchStep, IReadOnlyList<int>)>();

        private static void NoFailure(Exception ex) => Assert.Fail($"Nothing waited, or the wait worked: {ex}");

        // ---- refused ----

        [Fact]
        public void ARefusal_NamesEveryFaultWithItsStepAndArgument_InTheSingleActionsFields()
        {
            var entry = new ObjectEntry(TestCanvas.Id(1), "COUNT", false, "Series", false);
            var reply = JObject.Parse(BatchReply.Refused(3,
                new (BatchStep, IReadOnlyList<BatchFault>)[]
                {
                    (Steps[0], new[]
                    {
                        BatchFault.From("type", new JObject { ["success"] = false, ["error"] = "No type.", ["code"] = "unknown_type", ["suggestions"] = new JArray("x") }),
                        BatchFault.Of("value", "Not a number.")
                    }),
                    (Steps[1], new[] { BatchFault.Of("id", LookupError.Named("unknown_object", "No object.", new[] { entry })) })
                },
                new (BatchStep, IReadOnlyList<int>)[] { (Steps[2], new[] { 0 }) }));

            Assert.True(JToken.DeepEquals(JObject.Parse(@"{
                'success': false,
                'error': 'Nothing was changed: 2 of 3 step(s) cannot be done (failed). 1 more step(s) were not checked, because they use an object that such a step would have created (notChecked); each may have a fault of its own. Correct them and send the whole batch again. A step was not checked past its first kind of fault, so a corrected one can show another.',
                'total': 3,
                'failed': [
                    {'step': 0, 'action': 'add', 'ref': 'w', 'argument': 'type', 'error': 'No type.', 'code': 'unknown_type', 'suggestions': ['x']},
                    {'step': 0, 'action': 'add', 'ref': 'w', 'argument': 'value', 'error': 'Not a number.'},
                    {'step': 1, 'action': 'set', 'argument': 'id', 'error': 'No object.', 'code': 'unknown_object',
                     'candidates': [{'id': '00000001-0000-4000-8000-000000000001', 'nickname': 'COUNT', 'type': 'Series'}]}],
                'notChecked': [{'step': 2, 'action': 'connect', 'dependsOn': [0]}]}"), reply), reply.ToString());
        }

        [Fact]
        public void ARefusalWithNothingSetAside_HasNoNotChecked()
        {
            var reply = JObject.Parse(BatchReply.Refused(3, new (BatchStep, IReadOnlyList<BatchFault>)[] { (Steps[1], new[] { BatchFault.Of("id", "bad") }) }, None));

            Assert.Null(reply["notChecked"]);
            Assert.DoesNotContain("notChecked", (string)reply["error"]);
        }

        [Fact]
        public void TheSameMistakeInEveryStep_KeepsEveryErrorAndCode_ButDropsTheDetailPastALimit()
        {
            var fault = BatchFault.Of("id", LookupError.Named("unknown_object", "No object."));
            var many = Enumerable.Range(0, BatchReply.MaxDetailed + 1).Select(_ => (Steps[1], (IReadOnlyList<BatchFault>)new[] { fault })).ToList();

            var reply = JObject.Parse(BatchReply.Refused(many.Count, many, None));

            var failed = (JArray)reply["failed"];
            Assert.Equal(BatchReply.MaxDetailed + 1, failed.Count);
            Assert.NotNull(failed[BatchReply.MaxDetailed - 1]["candidates"]);
            Assert.Null(failed[BatchReply.MaxDetailed]["candidates"]);
            Assert.Equal("unknown_object", (string)failed[BatchReply.MaxDetailed]["code"]);
            Assert.Equal("id", (string)failed[BatchReply.MaxDetailed]["argument"]);
            Assert.Contains("Only the first 50", (string)reply["error"]);
        }

        // ---- applied ----

        [Fact]
        public void AnAppliedBatch_SaysWhatEachStepDid_InTheSingleActionsWords()
        {
            var reply = JObject.Parse(BatchReply.Applied(new[]
            {
                (Steps[0], new JObject { ["success"] = true, ["id"] = "i", ["type"] = "Panel" }),
                (Steps[1], new JObject { ["success"] = true, ["id"] = "c", ["value"] = "2.3", ["requested"] = "2.26" })
            }));

            Assert.True(JToken.DeepEquals(JObject.Parse(@"{'success': true, 'total': 2, 'results': [
                {'step': 0, 'action': 'add', 'ref': 'w', 'id': 'i', 'type': 'Panel'},
                {'step': 1, 'action': 'set', 'id': 'c', 'value': '2.3', 'requested': '2.26'}]}"), reply), reply.ToString());
        }

        [Fact]
        public void AWaitedSolve_ReplacesTheScheduledOne_AndDoesNotDecideSuccess()
        {
            var edit = "{\"success\":true,\"undo\":\"u\",\"solve\":{\"state\":\"scheduled\"}}";

            var reply = JObject.Parse(BatchReply.Finish(edit, null, null, () => new SolveOutcome(SolveState.OverBudget, 1000), NoFailure));

            Assert.True((bool)reply["success"]);
            Assert.Equal("over_budget", (string)reply["solve"]["state"]);
            Assert.Equal("u", (string)reply["undo"]);
            Assert.Equal(edit, BatchReply.Finish(edit, null, null, () => null, NoFailure));
        }

        [Fact]
        public void AWaitThatFails_LeavesTheBatchASuccess_WithAWarning()
        {
            var failure = new TimeoutException("the UI thread did not answer");
            var logged = new List<Exception>();
            var reply = JObject.Parse(BatchReply.Finish("{\"success\":true,\"undo\":\"u\",\"warning\":\"Mind.\"}", null, null,
                () => throw failure, logged.Add));

            Assert.Same(failure, Assert.Single(logged));

            Assert.True((bool)reply["success"]);
            Assert.StartsWith("Mind. The edit was made", (string)reply["warning"]);
            Assert.Contains("the UI thread did not answer", (string)reply["warning"]);
        }

        [Fact]
        public void ARefusal_IsPassedOnAsItIs()
        {
            const string refusal = "{\"success\":false,\"error\":\"pinned elsewhere\",\"code\":\"x\"}";
            Assert.Equal(refusal, BatchReply.Finish(refusal, null, null, () => throw new InvalidOperationException(), NoFailure));
        }

        // ---- rolled back ----

        [Fact]
        public void AStepThatThrows_UndoesTheStepsBeforeIt_AndTheReplyNamesIt()
        {
            var sink = new FakeSink();
            FakeObj added = new FakeObj("New") { InDocument = false }, count = new FakeObj("COUNT");
            var applied = new Action<EditJournal<FakeObj, FakeAct>>[]
            {
                journal => journal.Add(added, () => added.InDocument = true),
                journal => { journal.Record(EditKind.Generic, count); count.Value = "set"; },
                _ => throw new InvalidOperationException("the plugin broke")
            };
            BatchStep threw = null;
            string reason = null;

            var edit = new EditScope<FakeSession>().Run(new object(), "Cordyceps: gh_canvas batch", () => new FakeSession(sink), session =>
            {
                for (int i = 0; i < applied.Length; i++)
                {
                    try { applied[i](session.Edits); }
                    catch (InvalidOperationException ex) { threw = Steps[i]; reason = ex.Message; throw; }
                }
                return "{\"success\":true}";
            });
            var reply = JObject.Parse(BatchReply.Finish(edit, threw, reason, () => throw new InvalidOperationException("a rolled-back edit has no solve to wait for"), NoFailure));

            Assert.False(added.InDocument);
            Assert.Equal("original", count.Value);
            Assert.Empty(sink.Pushed);
            Assert.False((bool)reply["success"]);
            Assert.True((bool)reply["rolledBack"]);
            Assert.Contains("Nothing was changed", (string)reply["error"]);
            Assert.True(JToken.DeepEquals(JArray.Parse("[{'step':2,'action':'connect','error':'the plugin broke'}]"), reply["failed"]), reply.ToString());
        }
    }
}
