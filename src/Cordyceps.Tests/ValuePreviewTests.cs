using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core.DataTrees;
using Newtonsoft.Json;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// <see cref="ValuePreview"/>: what <c>gh_inspect</c> <c>outputs</c>, <c>geometry</c> and
    /// <c>reports</c> print about a port's values. The JSON is pinned literally, so a refactor of
    /// the reader cannot change a reply unnoticed.
    /// </summary>
    public class ValuePreviewTests
    {
        private sealed class Textless
        {
            public override string ToString() => null;
        }

        private static PortValues Values(params object[] items) => new PortValues(items.Length, 1, items);
        private static object[] Numbers(int n) => Enumerable.Range(0, n).Cast<object>().ToArray();

        [Fact]
        public void OutputEntry_HasTheReplysExactShape()
        {
            var values = new PortValues(3, 2, new object[] { "a", null, 7 });

            Assert.Equal(
                "{\"name\":\"Result\",\"type\":\"Number\",\"count\":3,\"nulls\":1,\"branches\":2,\"preview\":[\"a\",\"7\"],\"truncated\":false}",
                JsonConvert.SerializeObject(ValuePreview.OutputEntry("Result", "Number", values)));
        }

        [Fact]
        public void OutputEntry_LeavesNullsOut_WhenThereAreNone()
        {
            Assert.Equal(
                "{\"name\":\"Result\",\"type\":\"Number\",\"count\":2,\"branches\":1,\"preview\":[\"a\",\"b\"],\"truncated\":false}",
                JsonConvert.SerializeObject(ValuePreview.OutputEntry("Result", "Number", Values("a", "b"))));
        }

        [Fact]
        public void NullCount_CoversItemsBeyondThePreview()
        {
            // 12 numbers, then 5 nulls: the preview stops long before the nulls.
            Assert.Equal(5, Values(Numbers(12).Concat(new object[5]).ToArray()).NullCount);
            Assert.Equal(3, Values(null, null, null).NullCount);
            Assert.Equal(0, Values().NullCount);
        }

        [Fact]
        public void OutputEntry_OfAnEmptyPort_StillAppears()
        {
            Assert.Equal(
                "{\"name\":\"Result\",\"type\":\"Number\",\"count\":0,\"branches\":0,\"preview\":[],\"truncated\":false}",
                JsonConvert.SerializeObject(ValuePreview.OutputEntry("Result", "Number", new PortValues(0, 0, null))));
        }

        [Theory]
        [InlineData(9, 9, false)]
        [InlineData(10, 10, false)]
        [InlineData(11, 10, true)]
        public void Preview_StopsAtTheCap_AndSaysSoOnlyBeyondIt(int items, int shown, bool truncated)
        {
            var values = Values(Numbers(items));
            Assert.Equal(Enumerable.Range(0, shown).Select(i => i.ToString()), ValuePreview.Texts(values));
            Assert.Equal(truncated, ValuePreview.IsTruncated(values));
        }

        [Fact]
        public void Nulls_AreCounted_ButNeverShown_AndDoNotUseUpTheCap()
        {
            // Six nulls first: the preview still reaches every number, while the count covers all 16 items.
            var values = Values(new object[6].Concat(Numbers(10)).ToArray());

            Assert.Equal(16, values.ItemCount);
            Assert.Equal(Enumerable.Range(0, 10).Select(i => i.ToString()), ValuePreview.Texts(values));
            Assert.True(ValuePreview.IsTruncated(values));
        }

        [Fact]
        public void ItemWithNoText_ReadsNull_InAPreview_AndIsLeftOutOfAReport()
        {
            var values = Values(new Textless(), "x");
            Assert.Equal(new[] { "null", "x" }, ValuePreview.Texts(values));
            Assert.Equal("x", ValuePreview.ReportText(values));
        }

        [Fact]
        public void Preview_ReadsNoFurtherThanItShows()
        {
            IEnumerable<object> Endless()
            {
                for (int i = 0; i < ValuePreview.Cap; i++) yield return i;
                throw new InvalidOperationException("read past the cap");
            }
            var values = new PortValues(1_000_000, 1, Endless());

            Assert.Equal(ValuePreview.Cap, ValuePreview.Texts(values).Count);
            Assert.NotNull(ValuePreview.GeometryEntry("G", "Mesh", values, i => i));
            Assert.Throws<InvalidOperationException>(() => ValuePreview.ReportText(values)); // a report is never capped
        }

        [Fact]
        public void GeometryEntry_HasTheReplysExactShape()
        {
            var entry = ValuePreview.GeometryEntry("Mesh", "Mesh", Values("m", null), i => new { type = "Mesh", value = i });

            Assert.Equal(
                "{\"name\":\"Mesh\",\"type\":\"Mesh\",\"count\":1,\"items\":[{\"type\":\"Mesh\",\"value\":\"m\"}],\"truncated\":false}",
                JsonConvert.SerializeObject(entry));
        }

        [Fact]
        public void GeometryEntry_CapsBeforeDroppingWhatItCannotDescribe()
        {
            // Items 0-9 are looked at, the odd ones cannot be described, and 10-11 are never reached.
            var entry = ValuePreview.GeometryEntry("G", "Geometry", Values(Numbers(12)), i => (int)i % 2 == 0 ? i : null);

            Assert.Equal(
                "{\"name\":\"G\",\"type\":\"Geometry\",\"count\":5,\"items\":[0,2,4,6,8],\"truncated\":true}",
                JsonConvert.SerializeObject(entry));
        }

        [Fact]
        public void GeometryEntry_IsAbsent_WhenNothingCanBeDescribed()
        {
            Assert.Null(ValuePreview.GeometryEntry("G", "Geometry", Values(1, 2), _ => null));
            Assert.Null(ValuePreview.GeometryEntry("G", "Geometry", Values(), i => i));
        }

        [Fact]
        public void ReportText_JoinsEveryItem_BeyondThePreviewCap()
        {
            var values = Values(Numbers(12));
            Assert.Equal(string.Join("\n", Enumerable.Range(0, 12)), ValuePreview.ReportText(values));
        }

        [Fact]
        public void ReportText_IsNull_WhenThereIsNothingToSay_ButKeepsAnEmptyLine()
        {
            Assert.Null(ValuePreview.ReportText(Values()));
            Assert.Null(ValuePreview.ReportText(Values(null, new Textless())));
            Assert.Equal("", ValuePreview.ReportText(Values("")));
        }
    }
}
