using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>A coordinate that would become infinite on the canvas is refused.</summary>
    public class CanvasPositionTests
    {
        [Theory]
        [InlineData(0)]
        [InlineData(-1234.5)]
        [InlineData(1e30)]
        [InlineData(float.MaxValue)]
        [InlineData(-float.MaxValue)]
        [InlineData(double.NaN)] // not given
        public void ACoordinateTheCanvasHolds_Passes(double value) =>
            Assert.Null(CanvasPosition.Refusal(("x", value)));

        [Theory]
        [InlineData(1e39, "1E+39")]
        [InlineData(-1e300, "-1E+300")]
        [InlineData(double.PositiveInfinity, "Infinity")]
        public void ACoordinateBeyondIt_IsRefused_ByName(double value, string written)
        {
            var refusal = CanvasPosition.Refusal(out var argument, ("x", 0), ("y", value));

            Assert.Equal("y", argument);
            Assert.StartsWith($"'y' is {written}, which is beyond what the canvas can hold", refusal);
        }
    }
}
