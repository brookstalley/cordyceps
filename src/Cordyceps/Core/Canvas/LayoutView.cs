using System;
using System.Collections.Generic;
using System.Drawing;
using Newtonsoft.Json.Linq;

namespace Cordyceps.Core.Canvas
{
    /// <summary>An object on the canvas and how to ask it for its name and its bounds, either of which can throw.</summary>
    public sealed class PlacedObject
    {
        public PlacedObject(Guid id, Func<string> name, Func<RectangleF> bounds)
        {
            Id = id;
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Bounds = bounds ?? throw new ArgumentNullException(nameof(bounds));
        }

        public Guid Id { get; }
        public Func<string> Name { get; }
        public Func<RectangleF> Bounds { get; }
    }

    /// <summary>
    /// What <c>validate</c>, <c>zoom</c> and <c>capture_canvas</c> make of where the objects are. An
    /// object that throws when asked is named in the caller's <see cref="UnreadObjects"/> and left out;
    /// the others are still used. Host-free.
    /// </summary>
    public static class LayoutView
    {
        /// <summary>
        /// The <c>gh_canvas(action='validate')</c> reply: every pair that overlaps. <c>isClean</c> is null
        /// when no overlap was found but an object's bounds could not be read, because it may have one.
        /// </summary>
        public static JObject ValidateReply(IReadOnlyList<PlacedObject> objects, UnreadObjects unread)
        {
            if (objects == null) throw new ArgumentNullException(nameof(objects));
            if (unread == null) throw new ArgumentNullException(nameof(unread));

            var placed = new List<(PlacedObject Object, RectangleF Bounds)>();
            foreach (var o in objects)
                if (unread.Read<RectangleF?>(o.Id, () => o.Bounds(), null) is { } bounds)
                    placed.Add((o, bounds));

            // Asked only of an object that is printed: a name nobody sees is not missing from the reply.
            var names = new Dictionary<Guid, string>();
            string NameOf(PlacedObject o)
            {
                if (!names.TryGetValue(o.Id, out var name))
                    names[o.Id] = name = unread.Read(o.Id, o.Name, null);
                return name;
            }
            JObject End(PlacedObject o) => new JObject { ["id"] = o.Id.ToString(), ["name"] = NameOf(o) };

            var overlaps = new JArray();
            var suggestions = new JArray();
            for (int i = 0; i < placed.Count; i++)
            {
                for (int j = i + 1; j < placed.Count; j++)
                {
                    if (!placed[i].Bounds.IntersectsWith(placed[j].Bounds)) continue;
                    var (a, b) = (placed[i].Object, placed[j].Object);
                    overlaps.Add(new JObject { ["component1"] = End(a), ["component2"] = End(b) });
                    suggestions.Add($"'{NameOf(a) ?? a.Id.ToString()}' overlaps with '{NameOf(b) ?? b.Id.ToString()}'");
                }
            }

            var reply = new JObject
            {
                ["success"] = true,
                ["componentCount"] = objects.Count,
                ["overlapCount"] = overlaps.Count,
                ["overlaps"] = overlaps,
                ["suggestions"] = suggestions,
                ["isClean"] = overlaps.Count > 0 ? false : placed.Count < objects.Count ? (bool?)null : true
            };
            var text = unread.Text("they were not checked for overlaps, or have a null name here", inStatus: false);
            if (text != null) reply["unread"] = text;
            return reply;
        }

        /// <summary>
        /// The rectangle around every object whose bounds can be read, with <paramref name="padding"/> on
        /// each side; null when there is none.
        /// </summary>
        public static RectangleF? Extent(IEnumerable<PlacedObject> objects, int padding, UnreadObjects unread)
        {
            if (objects == null) throw new ArgumentNullException(nameof(objects));
            if (unread == null) throw new ArgumentNullException(nameof(unread));

            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            bool any = false;
            foreach (var o in objects)
            {
                if (!(unread.Read<RectangleF?>(o.Id, () => o.Bounds(), null) is { } b)) continue;
                any = true;
                minX = Math.Min(minX, b.Left);
                minY = Math.Min(minY, b.Top);
                maxX = Math.Max(maxX, b.Right);
                maxY = Math.Max(maxY, b.Bottom);
            }
            return any
                ? new RectangleF(minX - padding, minY - padding, (maxX - minX) + padding * 2, (maxY - minY) + padding * 2)
                : (RectangleF?)null;
        }

        /// <summary>
        /// Why <c>zoom</c> has nothing to show: an empty canvas, or one where no object gave its bounds,
        /// which must not read as empty.
        /// </summary>
        public static string NothingToZoomTo(UnreadObjects unread)
        {
            var text = unread.Text("there is no position to zoom to", inStatus: false);
            return text == null ? "No components on canvas to zoom to" : text;
        }
    }
}
