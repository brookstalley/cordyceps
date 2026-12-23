using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core.Batch;
using Cordyceps.Core.Canvas;
using Newtonsoft.Json;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// Naming objects a batch has yet to create: refs, the resolver's rules over them, what messages
    /// and candidates call them, the wire address rule, and which steps cannot be judged.
    /// </summary>
    public class BatchIndexTests
    {
        private static readonly Guid Count = TestCanvas.Id(1), Dotted = TestCanvas.Id(2), New0 = TestCanvas.Id(0x100), New1 = TestCanvas.Id(0x101);
        private static readonly Guid Bridge = TestCanvas.Id(0xb0b);

        /// <summary>COUNT and "a.b" on the canvas, and whatever the batch has added.</summary>
        private static BatchIndex Index(params ObjectEntry[] added)
        {
            var index = new BatchIndex(TestCanvas.Snap(
                new[] { TestCanvas.Node(Count, "COUNT", "Series"), TestCanvas.Node(Dotted, "a.b", "Panel"), TestCanvas.Node(Bridge, "MCP", "Cordyceps") },
                infra: new[] { Bridge }));
            foreach (var entry in added) index.Add(entry);
            return index;
        }

        private static ObjectEntry Pending(Guid id, int step, string reference, string nickname = "Slider", bool chosen = false, bool group = false) =>
            new ObjectEntry(id, nickname, !chosen, group ? "Group" : "Number Slider", group, pending: new PendingObject(step, reference));

        private static Resolution Resolve(IObjectIndex index, string text, ResolveScope scope = ResolveScope.Objects) =>
            ObjectResolver.Resolve(index, text, scope);

        private static IReadOnlyList<BatchStep> Steps(string json)
        {
            Assert.True(BatchRequest.TryParse(json.Replace('\'', '"'), out var steps, out var error), error);
            return steps;
        }

        // ---- naming ----

        [Fact]
        public void ARef_NamesTheObjectAnEarlierStepCreates()
        {
            var r = Resolve(Index(Pending(New0, 0, "w")), "w");

            Assert.Equal(New0, r.Entry.Id);
            Assert.Equal(MatchedBy.BatchRef, r.MatchedBy);
        }

        [Fact]
        public void ARef_IsExact()
        {
            var r = Resolve(Index(Pending(New0, 0, "width")), "Width");

            Assert.Equal("No object named 'Width'. Did you mean 'width'?", r.Error);
            Assert.Equal(New0, Assert.Single(r.Failure.Candidates).Id);
        }

        [Fact]
        public void TheNicknameTheBatchGives_NamesTheObjectToo_AsBetweenTwoCalls()
        {
            Assert.Equal(New0, Resolve(Index(Pending(New0, 0, null, "Width", chosen: true)), "Width").Entry.Id);
            Assert.Equal(New0, Resolve(Index(Pending(New0, 0, null)), "Slider").Entry.Id);
        }

        [Fact]
        public void ARefThatIsAlsoItsOwnObjectsNickname_IsOneObject()
        {
            Assert.Equal(New0, Resolve(Index(Pending(New0, 0, "w", "w", chosen: true)), "w").Entry.Id);
        }

        [Fact]
        public void ARefThatIsAlsoAnotherObjectsNickname_NamesNeither()
        {
            var r = Resolve(Index(Pending(New0, 3, "COUNT")), "COUNT");

            Assert.Equal(LookupCode.AmbiguousName, r.Failure.Code);
            Assert.Equal("'COUNT' is the ref of the Number Slider that step 3 creates, and also names 00000001 Series. "
                + "Choose another ref, or name the other object by its id", r.Error);
            Assert.Equal(new[] { New0, Count }, r.Failure.Candidates.Select(c => c.Id));
        }

        [Fact]
        public void ANewNicknameThatTheCanvasHasAlready_IsAmbiguous_AndTheNewObjectIsNamedByItsStep()
        {
            var r = Resolve(Index(Pending(New0, 2, null, "COUNT", chosen: true)), "COUNT");

            Assert.Equal("'COUNT' is the nickname of 2 objects: 00000001 Series, step 2 Number Slider; name one by its id, or by a ref if this batch creates it", r.Error);
        }

        [Fact]
        public void ANewObjectAsACandidate_HasNoId_ButItsStepAndRef()
        {
            var r = Resolve(Index(Pending(New0, 2, "w", "COUNT", chosen: true)), "COUNT");

            Assert.Equal(
                $"[{{\"id\":\"{Count}\",\"nickname\":\"COUNT\",\"type\":\"Series\"}},"
                + "{\"id\":null,\"nickname\":\"COUNT\",\"type\":\"Number Slider\",\"step\":2,\"ref\":\"w\"}]",
                r.Failure.ToReply()["candidates"].ToString(Formatting.None));
        }

        [Fact]
        public void TheIdANewObjectWouldGet_IsNeverMatchedByPrefix_NorPrinted()
        {
            var index = Index(Pending(New0, 0, "w"), Pending(New1, 1, null), Pending(TestCanvas.Id(0x102), 4, "COUNT"));
            var names = new DisplayNames(index);

            Assert.False(Resolve(index, "00000100").IsResolved);
            Assert.Equal("w", names.DisplayName(New0));
            Assert.Equal("w", names.DisplayId(New0));
            Assert.Equal("step 1", names.DisplayName(New1));
            // A ref that names something else as well would not lead back to it.
            Assert.Equal("step 4", names.DisplayName(TestCanvas.Id(0x102)));
            Assert.Equal("COUNT", new DisplayNames(Index()).DisplayName(Count));
        }

        [Fact]
        public void AGroupsRef_NamesItInBothScopes_AndAnObjectsRefIsNoGroup()
        {
            var index = Index(Pending(New0, 0, "g", "Posts", chosen: true, group: true), Pending(New1, 1, "w"));

            Assert.Equal(New0, Resolve(index, "g").Entry.Id);
            Assert.Equal(New0, Resolve(index, "g", ResolveScope.Groups).Entry.Id);
            Assert.Equal(New0, Resolve(index, "Posts", ResolveScope.Groups).Entry.Id);
            Assert.False(Resolve(index, "Posts").IsResolved);
            Assert.Equal(LookupCode.WrongKind, Resolve(index, "w", ResolveScope.Groups).Failure.Code);
        }

        [Fact]
        public void CordycepsOwnObjects_StayHidden() => Assert.False(Resolve(Index(Pending(New0, 0, "w")), "MCP").IsResolved);

        [Fact]
        public void AnObjectWithoutAStep_CannotBeAdded() =>
            Assert.Throws<ArgumentException>(() => Index().Add(new ObjectEntry(New0, "x", false, "Panel", false)));

        // ---- addresses ----

        [Theory]
        [InlineData("COUNT", "COUNT", "0")]
        [InlineData("COUNT.N", "COUNT", "N")]
        [InlineData("COUNT.1", "COUNT", "1")]
        [InlineData("w.0", "w", "0")]
        [InlineData("a.b", "a.b", "0")]
        [InlineData("a.b.T", "a.b", "T")]
        [InlineData("nothing.X", "nothing", "X")]
        [InlineData("no.such.X", "no.such", "X")]
        [InlineData(null, null, "0")]
        public void AnAddress_SplitsAtTheLastDot_UnlessTheWholeTextIsAnObject(string text, string obj, string port)
        {
            Assert.True(BatchAddress.TryRead(Index(Pending(New0, 0, "w")), text, out var address, out var error), error?.Message);
            Assert.Equal((obj, port), (address.Object, address.Port));
        }

        [Fact]
        public void AnAddressThatReadsBothWays_IsRefused_WithBothObjects()
        {
            Assert.False(BatchAddress.TryRead(Index(Pending(New0, 0, "a")), "a.b", out _, out var error));

            Assert.Equal(LookupCode.AmbiguousName, error.Code);
            Assert.Equal(new[] { Dotted, New0 }, error.Candidates.Select(c => c.Id));
        }

        [Fact]
        public void AWholeTextThatSeveralObjectsCarry_IsReportedAsThat_NotAsAnUnknownObject()
        {
            var index = Index(Pending(New0, 0, null, "p.q", chosen: true), Pending(New1, 1, null, "p.q", chosen: true));

            Assert.True(BatchAddress.TryRead(index, "p.q", out var address, out _));
            Assert.Equal("p.q", address.Object);
        }

        [Theory]
        [InlineData("COUNT.")]
        [InlineData(".N")]
        [InlineData(".")]
        [InlineData("COUNT. ")]
        public void AnAddressWithHalfMissing_IsRefused(string text)
        {
            Assert.False(BatchAddress.TryRead(Index(), text, out _, out var error));
            Assert.Null(error.Code);
            Assert.Contains("write OBJECT.PORT", error.Message);
        }

        [Fact]
        public void ANicknameThatEndsInADot_IsStillAName()
        {
            var index = Index(Pending(New0, 0, null, "No.", chosen: true));

            Assert.True(BatchAddress.TryRead(index, "No.", out var address, out _));
            Assert.Equal("No.", address.Object);
        }

        // ---- steps that depend on others ----

        private const string Chain = @"[
            {'action':'add','type':'?','x':0,'y':0,'ref':'w','nickname':'Width'},
            {'action':'connect','from':'w.0','to':'COUNT.N'},
            {'action':'group_create','name':'G','ids':['COUNT','Width'],'ref':'g'},
            {'action':'group_create','name':'H','ids':['g']},
            {'action':'set','id':'COUNT','value':1}]";

        [Fact]
        public void AStepThatUsesARefusedStepsObject_ByRefOrNickname_CannotBeJudged()
        {
            var steps = Steps(Chain);
            var dependencies = new BatchDependencies(steps);
            Assert.Empty(dependencies.DependsOn(steps[1]));

            dependencies.Missing(steps[0]);
            Assert.Equal(new[] { 0 }, dependencies.DependsOn(steps[1]));
            Assert.Equal(new[] { 0 }, dependencies.DependsOn(steps[2]));

            // Set aside, so what it would have created is missing in turn.
            dependencies.Missing(steps[2]);
            Assert.Equal(new[] { 2 }, dependencies.DependsOn(steps[3]));
            Assert.Empty(dependencies.DependsOn(steps[4]));
        }

        [Fact]
        public void ARefThatWasItselfRefused_StillSaysWhatDependsOnIt()
        {
            var steps = Steps("[{'action':'add','type':'Panel','x':0,'y':0,'ref':'my ref'},{'action':'set','id':'my ref','value':1}]");
            var dependencies = new BatchDependencies(steps);

            dependencies.Missing(steps[0]);
            Assert.Equal(new[] { 0 }, dependencies.DependsOn(steps[1]));
        }

        [Fact]
        public void ARefUsedBeforeItsStep_OrByItsOwn_IsSaidToBeEarly()
        {
            var steps = Steps(@"[
                {'action':'connect','from':'w.0','to':'COUNT.N'},
                {'action':'group_create','name':'G','ids':['g'],'ref':'g'},
                {'action':'add','type':'Panel','x':0,'y':0,'ref':'w'},
                {'action':'set','id':'w','value':1}]");
            var dependencies = new BatchDependencies(steps);

            var early = Assert.Single(dependencies.UsedTooEarly(steps[0], Index()));
            Assert.Equal("from", early.Argument);
            Assert.Contains("the ref of step 2, which comes later", early.Error);
            Assert.Contains("this step's own ref", Assert.Single(dependencies.UsedTooEarly(steps[1], Index())).Error);
            Assert.Empty(dependencies.UsedTooEarly(steps[3], Index(Pending(New0, 2, "w"))));
        }

        [Fact]
        public void ALaterRef_ThatIsOnlyTheStartOfAnObjectsDottedNickname_IsNotUsedByThatNickname()
        {
            var steps = Steps(@"[
                {'action':'connect','from':'a.b','to':'COUNT.N'},
                {'action':'connect','from':'a.c','to':'COUNT.N'},
                {'action':'add','type':'Panel','x':0,'y':0,'ref':'a'}]");
            var dependencies = new BatchDependencies(steps);

            // "a.b" is an object; "a.c" is nothing, so its "a" can only be the ref.
            Assert.Empty(dependencies.UsedTooEarly(steps[0], Index()));
            Assert.Contains("comes later", Assert.Single(dependencies.UsedTooEarly(steps[1], Index())).Error);
        }

        [Fact]
        public void ALaterRef_ThatTwoObjectsHaveForANickname_IsLeftToTheStepsOwnCheck()
        {
            var steps = Steps("[{'action':'set','id':'Twin','value':1},{'action':'add','type':'Panel','x':0,'y':0,'ref':'Twin'}]");
            var index = Index(Pending(New0, 0, null, "Twin", chosen: true), Pending(New1, 0, null, "Twin", chosen: true));

            Assert.Equal(LookupCode.AmbiguousName, Resolve(index, "Twin").Failure.Code);
            Assert.Empty(new BatchDependencies(steps).UsedTooEarly(steps[0], index));
        }

        [Fact]
        public void ADottedNickname_WhoseStartARefusedStepWouldHaveNamed_CannotBeJudged()
        {
            // With the refused object there, "a.b" would fit two ways.
            var steps = Steps("[{'action':'add','type':'?','x':0,'y':0,'ref':'a'},{'action':'connect','from':'a.b','to':'COUNT.N'}]");
            var dependencies = new BatchDependencies(steps);

            dependencies.Missing(steps[0]);
            Assert.Equal(new[] { 0 }, dependencies.DependsOn(steps[1]));
            Assert.False(BatchAddress.TryRead(Index(Pending(New0, 0, "a")), "a.b", out _, out var error));
            Assert.Equal(LookupCode.AmbiguousName, error.Code);
        }

        [Fact]
        public void ALaterRef_ThatIsAnObjectsNicknameNow_NamesThatObject()
        {
            var steps = Steps("[{'action':'set','id':'COUNT','value':1},{'action':'add','type':'Panel','x':0,'y':0,'ref':'COUNT'}]");

            Assert.Empty(new BatchDependencies(steps).UsedTooEarly(steps[0], Index()));
        }
    }
}
