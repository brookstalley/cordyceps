using System.Globalization;
using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>A zoomable <c>index</c> that names no position is refused, not read as "the last".</summary>
    public class PortIndexTests
    {
        [Theory]
        [InlineData(PortIndex.NotGiven)]
        [InlineData(0)]
        [InlineData(7)]
        public void AnIndexLeftOutOrAPosition_Passes(int index) => Assert.Null(PortIndex.Refusal(index));

        [Theory]
        [InlineData(-2)]
        [InlineData(int.MinValue)]
        public void AnyOtherNegativeIndex_IsRefused(int index) =>
            Assert.Equal($"'index' must be 0 or more; got {index.ToString(CultureInfo.InvariantCulture)}. Leave it out for the last position.", PortIndex.Refusal(index));
    }
}
