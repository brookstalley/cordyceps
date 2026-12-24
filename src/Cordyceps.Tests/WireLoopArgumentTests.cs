using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// <c>allowLoop</c> belongs to <c>gh_wire connect</c> and no other action. The per-action argument
    /// check reads the help the tool declares, so this runs that check on the tool's own declarations
    /// (<see cref="ToolSource"/>), which a call to the tool cannot do without Grasshopper.
    /// </summary>
    public class WireLoopArgumentTests
    {
        private static readonly UnifiedToolInfo Wire = ToolSource.All().Single(t => t.ToolName == "gh_wire").Info;

        private static string Check(string action, params (string Name, object Value)[] given) =>
            UnifiedToolHelpers.ValidateAction(Wire, action, UnifiedToolHelpers.BuildParams(given));

        [Fact]
        public void Connect_TakesAllowLoop_SingleAndBulk()
        {
            Assert.Null(Check("connect", ("sourceId", "a"), ("targetId", "b"), ("allowLoop", "true")));
            Assert.Null(Check("connect", ("connections", "[]"), ("allowLoop", "true")));
        }

        [Theory]
        [InlineData("disconnect")]
        [InlineData("list")]
        [InlineData("clear")]
        [InlineData("validate")]
        public void EveryOtherAction_RefusesAllowLoop(string action)
        {
            var reply = Check(action, ("sourceId", "a"), ("targetId", "b"), ("id", "a"), ("allowLoop", "true"));

            Assert.NotNull(reply);
            Assert.Contains("allowLoop", reply);
        }

        [Fact]
        public void AllowLoopFalse_IsTheDefault_SoAnyActionTakesIt()
        {
            // Saying "no" changes nothing, so it is no reason to refuse a call.
            Assert.Null(Check("list", ("allowLoop", UnifiedToolHelpers.GivenFlag("false", false))));
        }

        [Fact]
        public void AllowLoop_IsDeclaredOptionalOnConnectOnly()
        {
            var declaring = Wire.Actions.Where(a => a.Value.Required.Concat(a.Value.Optional).Contains("allowLoop")).Select(a => a.Key);

            Assert.Equal(new[] { "connect" }, declaring);
            Assert.Contains("allowLoop", Wire.Actions["connect"].Optional);
        }

        [Fact]
        public void TheHelpDoesNotClaimThereIsNoOverride()
        {
            Assert.DoesNotContain("no override", string.Join(" ", Wire.Actions["connect"].Tips), StringComparison.OrdinalIgnoreCase);
        }
    }
}
