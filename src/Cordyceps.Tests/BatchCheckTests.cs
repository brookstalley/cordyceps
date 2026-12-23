using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core.Batch;
using Cordyceps.Core.Canvas;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>Whether a batch may be applied: which steps are judged, and that one refused step stops them all.</summary>
    public class BatchCheckTests
    {
        private static readonly Guid Count = TestCanvas.Id(1);

        /// <summary>One check of a batch over a canvas that holds COUNT. A judged 'add' is added to the canvas, as the action does.</summary>
        private sealed class Run
        {
            private readonly BatchIndex _index = new BatchIndex(TestCanvas.Snap(new[] { TestCanvas.Node(Count, "COUNT", "Series") }));

            public readonly List<int> Judged = new List<int>();
            public readonly List<(int Step, Exception Threw)> Threw = new List<(int, Exception)>();
            public bool Passed;
            public IReadOnlyList<(BatchStep Step, string Apply)> Ready;
            public JObject Refusal;

            /// <param name="json">The steps, with single quotes.</param>
            /// <param name="refuse">What the canvas says against a step; null for nothing. It may throw.</param>
            public Run(string json, Func<BatchStep, string> refuse = null)
            {
                Assert.True(BatchRequest.TryParse(json.Replace('\'', '"'), out var steps, out var error), error);

                Passed = BatchCheck.TryRun(steps, () => _index, step =>
                {
                    Judged.Add(step.Index);
                    var fault = refuse?.Invoke(step);
                    if (fault != null) return BatchVerdict<string>.Refused(new[] { BatchFault.Of("id", fault) });
                    if (step.Kind == BatchStepKind.Add)
                        _index.Add(new ObjectEntry(TestCanvas.Id(0x100 + step.Index), step.Nickname ?? step.Type, step.Nickname == null, step.Type, false,
                            pending: new PendingObject(step.Index, step.Ref)));
                    return BatchVerdict<string>.Ready($"apply {step.Index}");
                }, (step, ex) => Threw.Add((step.Index, ex)), out Ready, out var refusal);
                Refusal = refusal == null ? null : JObject.Parse(refusal);
            }

            public int[] Failed => Refusal["failed"].Select(f => (int)f["step"]).ToArray();

            /// <summary>Each step set aside with what it depends on, as <c>2&lt;-0</c>.</summary>
            public string[] NotChecked => (Refusal["notChecked"] ?? new JArray())
                .Select(n => $"{(int)n["step"]}<-{string.Join(",", n["dependsOn"].Select(d => (int)d))}").ToArray();
        }

        private static Func<BatchStep, string> Refusing(params int[] steps) => step => steps.Contains(step.Index) ? $"bad {step.Index}" : null;

        [Fact]
        public void WhenEveryStepPasses_AllAreReady_InOrder()
        {
            var run = new Run(@"[{'action':'add','type':'Panel','x':0,'y':0,'ref':'w'}, {'action':'connect','from':'w','to':'COUNT'}, {'action':'move','id':'w','x':1,'y':1}]");

            Assert.True(run.Passed);
            Assert.Null(run.Refusal);
            Assert.Equal(new[] { "apply 0", "apply 1", "apply 2" }, run.Ready.Select(r => r.Apply));
            Assert.Equal(new[] { 0, 1, 2 }, run.Ready.Select(r => r.Step.Index));
        }

        [Fact]
        public void OneRefusedStepOfTen_LeavesNothingReady_AndTheOthersAreStillJudged()
        {
            var move = "{'action':'move','id':'COUNT','x':1,'y':1}";
            var run = new Run($"[{string.Join(",", Enumerable.Repeat(move, 10))}]", Refusing(7));

            Assert.False(run.Passed);
            Assert.Null(run.Ready);
            Assert.Equal(Enumerable.Range(0, 10), run.Judged);
            Assert.Equal(new[] { 7 }, run.Failed);
            Assert.Empty(run.NotChecked);
        }

        [Fact]
        public void EveryRefusedStep_IsReported_WhetherItsTextOrTheCanvasRefusesIt()
        {
            var run = new Run(@"[{'action':'move','id':'COUNT','x':1,'y':1}, {'action':'delete','id':'COUNT'}, {'action':'set','id':'COUNT','value':1}, {'action':'set','id':'COUNT'}]", Refusing(0, 2));

            Assert.Equal(new[] { 0, 1, 2, 3 }, run.Failed);
            // A step that cannot be read is never judged.
            Assert.Equal(new[] { 0, 2 }, run.Judged);
        }

        [Fact]
        public void AStepThatUsesARefusedStepsObject_IsSetAside_AndSoIsOneThatUsesItsOwn()
        {
            var run = new Run(@"[
                {'action':'add','type':'Panel','x':0,'y':0,'ref':'w'},
                {'action':'group_create','name':'G','ids':['w'],'ref':'g'},
                {'action':'move','id':'g','x':1,'y':1},
                {'action':'set','id':'COUNT','value':1}]", Refusing(0));

            Assert.False(run.Passed);
            Assert.Null(run.Ready);
            Assert.Equal(new[] { 0 }, run.Failed);
            Assert.Equal(new[] { "1<-0", "2<-1" }, run.NotChecked);
            // The step that depends on nothing refused is judged, not swept up with the rest.
            Assert.Equal(new[] { 0, 3 }, run.Judged);
        }

        [Theory]
        [InlineData("ref")]
        [InlineData("nickname")]
        public void AStepWhoseActionIsMisspelled_IsTheOnlyOneBlamed_WhicheverNameALaterStepUses(string name)
        {
            var run = new Run($"[{{'action':'ad','type':'Panel','x':0,'y':0,'{name}':'K'}}, {{'action':'set','id':'K','value':'hi'}}]",
                step => step.Id == "K" ? "no object named K" : null);

            Assert.Equal(new[] { 0 }, run.Failed);
            Assert.Equal(new[] { "1<-0" }, run.NotChecked);
        }

        [Fact]
        public void AMisspelledStepsNumericNickname_IsReadAsAnAddReadsIt()
        {
            var run = new Run(@"[{'action':'ad','type':'Panel','x':0,'y':0,'nickname':5},{'action':'set','id':'5','value':'hi'}]",
                step => step.Id == "5" ? "No object named '5'" : null);

            Assert.Equal(new[] { 0 }, run.Failed);
            Assert.Equal(new[] { "1<-0" }, run.NotChecked);
        }

        [Theory]
        [InlineData("find")]
        [InlineData("rename")]
        [InlineData("delete")]
        [InlineData("get")]
        [InlineData("group_add")]
        public void TheNicknameOfAnActionThatCreatesNothing_SetsNoStepAside(string action)
        {
            var run = new Run($"[{{'action':'{action}','nickname':'W'}},{{'action':'set','id':'W','value':99}}]",
                step => step.Id == "W" ? "Value 99 out of range [0, 10]" : null);

            Assert.Equal(new[] { 0, 1 }, run.Failed);
            Assert.Empty(run.NotChecked);
        }

        [Theory]
        [InlineData("'action':'create','type':'Panel'")]
        [InlineData("'action':'constant','value':'1'")]
        [InlineData("'action':'ad'")]
        [InlineData("'type':'Panel'")]
        public void TheNicknameOfAStepThatWasToCreateAnObject_SetsTheStepsThatUseItAside(string step)
        {
            var run = new Run($"[{{{step},'nickname':'K'}},{{'action':'set','id':'K','value':1}}]",
                s => s.Id == "K" ? "no object named K" : null);

            Assert.Equal(new[] { 0 }, run.Failed);
            Assert.Equal(new[] { "1<-0" }, run.NotChecked);
        }

        [Fact]
        public void ARefusedStepThatCreatesNothing_SetsNoStepAside()
        {
            var run = new Run(@"[{'action':'set','id':'COUNT','value':1}, {'action':'move','id':'COUNT','x':1,'y':1}]", Refusing(0));

            Assert.Equal(new[] { 0 }, run.Failed);
            Assert.Empty(run.NotChecked);
            Assert.Equal(new[] { 0, 1 }, run.Judged);
        }

        [Fact]
        public void AStepWithAFaultOfItsOwn_ReportsIt_EvenWhenItAlsoDependsOnARefusedStep()
        {
            var run = new Run(@"[{'action':'add','type':'Panel','x':0,'y':0,'ref':'w'}, {'action':'move','id':'w','x':1}]", Refusing(0));

            Assert.Equal(new[] { 0, 1 }, run.Failed);
            Assert.Equal("y", (string)run.Refusal["failed"][1]["argument"]);
            Assert.Empty(run.NotChecked);
        }

        [Fact]
        public void ARefUsedBeforeItsStep_IsRefused_WithoutBeingJudged()
        {
            var run = new Run(@"[{'action':'connect','from':'w','to':'COUNT'}, {'action':'add','type':'Panel','x':0,'y':0,'ref':'w'}]");

            Assert.False(run.Passed);
            Assert.Equal(new[] { 0 }, run.Failed);
            Assert.Equal("from", (string)run.Refusal["failed"][0]["argument"]);
            Assert.Contains("comes later", (string)run.Refusal["failed"][0]["error"]);
            Assert.Equal(new[] { 1 }, run.Judged);
        }

        [Fact]
        public void AStepThatThrowsWhileItIsJudged_IsThatStepsFault_AndTheRestAreStillJudged()
        {
            var boom = new InvalidOperationException("the plugin broke");
            var run = new Run(@"[{'action':'add','type':'Panel','x':0,'y':0,'ref':'w'}, {'action':'move','id':'w','x':1,'y':1}, {'action':'move','id':'COUNT','x':1,'y':1}]",
                step => step.Index == 0 ? throw boom : null);

            Assert.False(run.Passed);
            Assert.Equal(new[] { 0 }, run.Failed);
            Assert.Contains("the plugin broke", (string)run.Refusal["failed"][0]["error"]);
            Assert.Equal(new[] { "1<-0" }, run.NotChecked);
            Assert.Equal(new[] { 0, 2 }, run.Judged);
            Assert.Equal((0, (Exception)boom), Assert.Single(run.Threw));
        }

        [Fact]
        public void ARefusedVerdict_MustSayWhatIsWrong() =>
            Assert.Throws<ArgumentException>(() => BatchVerdict<string>.Refused(Array.Empty<BatchFault>()));
    }
}
