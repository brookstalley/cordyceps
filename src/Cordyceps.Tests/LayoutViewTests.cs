using System;
using System.Drawing;
using Cordyceps.Core.Canvas;
using Newtonsoft.Json;
using Xunit;

namespace Cordyceps.Tests
{
    /// <summary>
    /// What validate, zoom and capture_canvas make of objects whose bounds or name throw: the object
    /// is named, and every other one is still used.
    /// </summary>
    public class LayoutViewTests
    {
        private static readonly Guid A = TestCanvas.Id(1), B = TestCanvas.Id(2), C = TestCanvas.Id(3);

        private static PlacedObject At(Guid id, string name, float x, float width = 10) =>
            new PlacedObject(id, () => name, () => new RectangleF(x, 0, width, 10));

        private static PlacedObject NoBounds(Guid id) =>
            new PlacedObject(id, () => "bad", () => throw new InvalidOperationException("no layout"));

        private static PlacedObject NoName(Guid id, float x) =>
            new PlacedObject(id, () => throw new InvalidOperationException("no name"), () => new RectangleF(x, 0, 10, 10));

        private static string Validate(params PlacedObject[] objects) =>
            LayoutView.ValidateReply(objects, new UnreadObjects()).ToString(Formatting.None);

        [Fact]
        public void Validate_NamesEachOverlappingPair_AndHasNoUnread()
        {
            Assert.Equal(
                "{\"success\":true,\"componentCount\":3,\"overlapCount\":1,\"overlaps\":["
                + $"{{\"component1\":{{\"id\":\"{A}\",\"name\":\"a\"}},\"component2\":{{\"id\":\"{B}\",\"name\":\"b\"}}}}],"
                + "\"suggestions\":[\"'a' overlaps with 'b'\"],\"isClean\":false}",
                Validate(At(A, "a", 0), At(B, "b", 5), At(C, "c", 100)));
        }

        [Fact]
        public void Validate_WithNoOverlap_IsClean()
        {
            Assert.EndsWith("\"overlaps\":[],\"suggestions\":[],\"isClean\":true}", Validate(At(A, "a", 0), At(B, "b", 50)));
        }

        [Fact]
        public void Validate_AnObjectWithoutBounds_IsNamed_AndTheOthersAreStillCompared()
        {
            var unread = $"\"unread\":\"1 object(s) threw while being read, so they were not checked for overlaps, or have a null name here: {C}: no layout\"}}";

            Assert.EndsWith("\"suggestions\":[\"'a' overlaps with 'b'\"],\"isClean\":false," + unread,
                Validate(NoBounds(C), At(A, "a", 0), At(B, "b", 5)));
            // Nothing was found, but the object that was not compared may overlap.
            Assert.EndsWith("\"overlapCount\":0,\"overlaps\":[],\"suggestions\":[],\"isClean\":null," + unread,
                Validate(NoBounds(C), At(A, "a", 0), At(B, "b", 50)));
        }

        [Fact]
        public void Validate_AnObjectWithoutAName_IsStillCompared_WithANullName()
        {
            Assert.Equal(
                "{\"success\":true,\"componentCount\":2,\"overlapCount\":1,\"overlaps\":["
                + $"{{\"component1\":{{\"id\":\"{A}\",\"name\":null}},\"component2\":{{\"id\":\"{B}\",\"name\":\"b\"}}}}],"
                + $"\"suggestions\":[\"'{A}' overlaps with 'b'\"],\"isClean\":false,"
                + $"\"unread\":\"1 object(s) threw while being read, so they were not checked for overlaps, or have a null name here: {A}: no name\"}}",
                Validate(NoName(A, 0), At(B, "b", 5)));

            // Its name is not printed, so nothing is missing.
            Assert.EndsWith("\"isClean\":true}", Validate(NoName(A, 0), At(B, "b", 50)));
        }

        [Fact]
        public void Extent_CoversEveryObject_WithPaddingOnEachSide()
        {
            Assert.Equal(new RectangleF(-5, -5, 120, 20),
                LayoutView.Extent(new[] { At(A, "a", 0), At(B, "b", 100) }, 5, new UnreadObjects()));
        }

        [Fact]
        public void Extent_LeavesOutAnObjectWithoutBounds_AndNamesIt()
        {
            var unread = new UnreadObjects();

            Assert.Equal(new RectangleF(0, 0, 10, 10), LayoutView.Extent(new[] { NoBounds(B), At(A, "a", 0) }, 0, unread));
            Assert.Equal($"1 object(s) threw while being read, so x: {B}: no layout", unread.Text("x"));
        }

        [Fact]
        public void NothingToZoomTo_TellsAnEmptyCanvasFromOneThatCouldNotBeRead()
        {
            var unread = new UnreadObjects();
            Assert.Null(LayoutView.Extent(Array.Empty<PlacedObject>(), 0, unread));
            Assert.Equal("No components on canvas to zoom to", LayoutView.NothingToZoomTo(unread));

            Assert.Null(LayoutView.Extent(new[] { NoBounds(A) }, 0, unread));
            Assert.Equal($"1 object(s) threw while being read, so there is no position to zoom to: {A}: no layout", LayoutView.NothingToZoomTo(unread));
        }
    }
}
