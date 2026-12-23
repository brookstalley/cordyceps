using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// A whole number below its bound is refused, never read as "not given"; only the value that
    /// stands for an argument left out passes.
    /// </summary>
    public class WholeArgumentsTests
    {
        [Theory]
        [InlineData(50)]  // left out
        [InlineData(1)]
        [InlineData(int.MaxValue)]
        public void AValueAtTheBound_OrLeftOut_Passes(int limit) =>
            Assert.Null(WholeArguments.AtLeast("limit", limit, 1, 50, "Leave it out for 50."));

        [Theory]
        [InlineData(0, "'limit' must be 1 or more; got 0. Leave it out for 50.")]
        [InlineData(-3, "'limit' must be 1 or more; got -3. Leave it out for 50.")]
        [InlineData(int.MinValue, "'limit' must be 1 or more; got -2147483648. Leave it out for 50.")]
        public void AValueBelowTheBound_IsRefused_ByName(int limit, string expected) =>
            Assert.Equal(expected, WholeArguments.AtLeast("limit", limit, 1, 50, "Leave it out for 50."));

        [Fact]
        public void TheValueForLeftOut_PassesEvenBelowTheBound()
        {
            // capture_viewport's width: 0 is "the viewport's own", so only a negative is refused.
            Assert.Null(WholeArguments.AtLeast("width", 0, 1, 0, "x"));
            Assert.StartsWith("'width' must be 1 or more; got -1.", WholeArguments.AtLeast("width", -1, 1, 0, "x"));
        }

        [Theory]
        [InlineData(-1)] // left out: the last position
        [InlineData(0)]
        [InlineData(7)]
        public void APortIndex_LeftOutOrAPosition_Passes(int index) => Assert.Null(WholeArguments.PortIndex(index));

        [Theory]
        [InlineData(-2, "'index' must be 0 or more; got -2. Leave it out for the last position.")]
        [InlineData(int.MinValue, "'index' must be 0 or more; got -2147483648. Leave it out for the last position.")]
        public void AnyOtherNegativePortIndex_IsRefused(int index, string expected) =>
            Assert.Equal(expected, WholeArguments.PortIndex(index));
    }
}
