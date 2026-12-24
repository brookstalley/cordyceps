using System;
using System.Linq;
using Cordyceps.Core;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// What <c>bake</c> reports: how many items became Rhino objects, which did not and why, and
    /// when the call fails. The replies are written out whole because agents read the field names.
    /// </summary>
    public class BakeOutcomeTests
    {
        private const string IdA = "11111111-1111-1111-1111-111111111111";
        private const string IdB = "22222222-2222-2222-2222-222222222222";

        private static BakeOutcome Bake(params (string Output, int Index, string Type, BakeStep Step, string Id)[] items)
        {
            var outcome = new BakeOutcome();
            foreach (var i in items) outcome.Record(i.Output, i.Index, i.Type, i.Step, i.Id);
            return outcome;
        }

        // ---- the three replies the issue asks about ----------------------------------------------

        [Fact]
        public void Reply_WhenEveryItemWasBaked_SaysSoWithNothingSkipped()
        {
            var outcome = Bake(("C", 0, "Circle", BakeStep.Baked, IdA), ("C", 1, "Circle", BakeStep.Baked, IdB));

            Assert.Equal(
                $"{{\"success\":true,\"bakedCount\":2,\"itemCount\":2,\"layer\":\"Baked\",\"objectIds\":[\"{IdA}\",\"{IdB}\"],\"skipped\":null,\"note\":null}}",
                outcome.Reply("Baked"));
        }

        [Fact]
        public void Reply_WhenSomeWereSkipped_Succeeds_AndSaysWhichAndWhy()
        {
            var outcome = Bake(
                ("C", 0, "Circle", BakeStep.Baked, IdA),
                ("C", 1, "Circle", BakeStep.Rejected, null),
                ("N", 0, "Number", BakeStep.NotGeometry, null));

            Assert.Equal(
                $"{{\"success\":true,\"bakedCount\":1,\"itemCount\":3,\"layer\":\"Baked\",\"objectIds\":[\"{IdA}\"],"
                + "\"skipped\":[{\"output\":\"C\",\"index\":1,\"type\":\"Circle\",\"reason\":\"Rhino refused to add it\"},"
                + "{\"output\":\"N\",\"index\":0,\"type\":\"Number\",\"reason\":\"not geometry, so there is nothing to bake\"}],"
                + "\"note\":\"2 of 3 items were not baked: see skipped for each one's reason\"}",
                outcome.Reply("Baked"));
        }

        [Fact]
        public void Reply_WhenNothingWasBaked_FailsWithAnError_AndStillSaysWhyForEachItem()
        {
            var outcome = Bake(("N", 0, "Number", BakeStep.NotGeometry, null), ("N", 1, "Number", BakeStep.NotGeometry, null));

            Assert.Equal(
                "{\"success\":false,\"error\":\"Nothing was baked: none of the 2 items could be baked (see skipped)\","
                + "\"bakedCount\":0,\"itemCount\":2,\"layer\":\"Default\",\"objectIds\":[],"
                + "\"skipped\":[{\"output\":\"N\",\"index\":0,\"type\":\"Number\",\"reason\":\"not geometry, so there is nothing to bake\"},"
                + "{\"output\":\"N\",\"index\":1,\"type\":\"Number\",\"reason\":\"not geometry, so there is nothing to bake\"}],"
                + "\"note\":\"2 of 2 items were not baked: see skipped for each one's reason\"}",
                outcome.Reply("Default"));
        }

        [Fact]
        public void Reply_OfAComponentWithNoItems_Succeeds_ButSaysThereWasNothing()
        {
            var reply = JObject.Parse(new BakeOutcome().Reply("Default"));

            Assert.True((bool)reply["success"]);
            Assert.Equal(0, (int)reply["itemCount"]);
            Assert.Equal(0, (int)reply["bakedCount"]);
            Assert.Contains("nothing to bake", (string)reply["note"]);
            Assert.Null(reply["error"]);
        }

        // ---- success -------------------------------------------------------------------------------

        [Fact]
        public void OneItemBaked_AmongManyRefused_IsStillASuccess()
        {
            var items = Enumerable.Range(0, 9).Select(i => ("C", i, "Circle", BakeStep.Rejected, (string)null))
                .Append(("C", 9, "Circle", BakeStep.Baked, IdA)).ToArray();

            Assert.True((bool)JObject.Parse(Bake(items).Reply("L"))["success"]);
        }

        [Fact]
        public void ValidGeometryRhinoRefused_IsNotABakedItem_AndFailsACallWithNothingElse()
        {
            var outcome = Bake(("C", 0, "Circle", BakeStep.Rejected, null));

            Assert.True(outcome.NothingBaked);
            Assert.False((bool)JObject.Parse(outcome.Reply("L"))["success"]);
        }

        // ---- the cap ------------------------------------------------------------------------------

        [Fact]
        public void Skipped_ListsAtMostTheCapOfBulkReplies_AndTheNoteHasTheFullCount()
        {
            var outcome = new BakeOutcome();
            for (int i = 0; i < BulkOutcome.MaxListedSkips + 5; i++)
                outcome.Record("N", i, "Number", BakeStep.NotGeometry);
            outcome.Record("C", 0, "Circle", BakeStep.Baked, IdA);

            var reply = JObject.Parse(outcome.Reply("L"));

            Assert.Equal(BulkOutcome.MaxListedSkips, reply["skipped"].Count());
            Assert.Equal(55, outcome.SkippedCount);
            Assert.Equal(
                $"55 of 56 items were not baked: see skipped for each one's reason (the first {BulkOutcome.MaxListedSkips} are listed in skipped)",
                (string)reply["note"]);
            Assert.Equal(49, (int)reply["skipped"][49]["index"]);
        }

        [Fact]
        public void Skipped_AtTheCapExactly_HasNoCapSentence()
        {
            var outcome = new BakeOutcome();
            for (int i = 0; i < BulkOutcome.MaxListedSkips; i++)
                outcome.Record("N", i, "Number", BakeStep.NotGeometry);
            outcome.Record("C", 0, "Circle", BakeStep.Baked, IdA);

            Assert.DoesNotContain("the first", (string)JObject.Parse(outcome.Reply("L"))["note"]);
        }

        // ---- why an item was not baked ------------------------------------------------------------

        [Theory]
        [InlineData(true, true, true, true, BakeStep.Baked)]
        [InlineData(false, false, false, true, BakeStep.Baked)]   // added is added, whatever else is said of it
        [InlineData(false, true, false, false, BakeStep.NotGeometry)]
        [InlineData(false, false, false, false, BakeStep.NotGeometry)]
        [InlineData(true, false, true, false, BakeStep.Invalid)]
        [InlineData(true, false, false, false, BakeStep.Invalid)]
        [InlineData(true, true, false, false, BakeStep.NotConvertible)]
        [InlineData(true, true, true, false, BakeStep.Rejected)]
        public void Classify_AnItem_FromWhatIsKnownOfIt(bool geometry, bool valid, bool convertible, bool added, BakeStep expected)
        {
            Assert.Equal(expected, BakeOutcome.Classify(geometry, valid, convertible, added));
        }

        [Fact]
        public void Reason_OfAnInvalidItem_CarriesWhatTheHostSaid()
        {
            Assert.Equal("the geometry is not valid: radius is zero", BakeOutcome.Reason(BakeStep.Invalid, "radius is zero"));
            Assert.Equal("the geometry is not valid", BakeOutcome.Reason(BakeStep.Invalid, " "));
            Assert.Equal("the geometry cannot be converted to a Rhino object", BakeOutcome.Reason(BakeStep.NotConvertible));
        }

        [Fact]
        public void Reason_OfABakedItem_IsAProgrammingError()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => BakeOutcome.Reason(BakeStep.Baked));
        }

        [Fact]
        public void Record_OfABakedItem_NeedsTheObjectId()
        {
            Assert.Throws<ArgumentException>(() => new BakeOutcome().Record("C", 0, "Circle", BakeStep.Baked));
        }

        [Fact]
        public void AnItemInvalidForAReasonTheHostGave_IsListedWithIt()
        {
            var outcome = new BakeOutcome();
            outcome.Record("C", 0, "Circle", BakeStep.Invalid, detail: "radius is zero");

            Assert.Equal("the geometry is not valid: radius is zero", (string)JObject.Parse(outcome.Reply("L"))["skipped"][0]["reason"]);
        }
    }
}
