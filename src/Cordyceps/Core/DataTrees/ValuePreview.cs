using System;
using System.Collections.Generic;
using System.Linq;

namespace Cordyceps.Core.DataTrees
{
    /// <summary>
    /// One port's values as a reader found them, free of Grasshopper types. Counts cover every item,
    /// nulls included; <see cref="Items"/> leaves the nulls out.
    /// </summary>
    public sealed class PortValues
    {
        public PortValues(int itemCount, int branchCount, IEnumerable<object> items)
        {
            ItemCount = itemCount;
            BranchCount = branchCount;
            Items = (items ?? Enumerable.Empty<object>()).Where(i => i != null);
        }

        /// <summary>Items in the tree, nulls included.</summary>
        public int ItemCount { get; }

        public int BranchCount { get; }

        /// <summary>
        /// The non-null items, branch by branch. Lazy, so a preview of a tree with a million items
        /// touches only the ones it shows; read it within the UI-thread call that made it.
        /// </summary>
        public IEnumerable<object> Items { get; }
    }

    /// <summary>
    /// What <c>gh_inspect</c> says about a port's values: which items are shown, how each is
    /// written, and the reply entry for <c>outputs</c>, <c>geometry</c> and <c>reports</c>.
    /// </summary>
    public static class ValuePreview
    {
        /// <summary>The most items a preview shows.</summary>
        public const int Cap = 10;

        /// <summary>
        /// The first <see cref="Cap"/> non-null items as text; an item whose own text is null reads <c>null</c>.
        /// </summary>
        public static List<string> Texts(PortValues values) =>
            values.Items.Take(Cap).Select(i => i.ToString() ?? "null").ToList();

        /// <summary>
        /// Whether the port holds more items than a preview can show. Counted over every item, so
        /// a tree of more than <see cref="Cap"/> items that are mostly null is truncated too.
        /// </summary>
        public static bool IsTruncated(PortValues values) => values.ItemCount > Cap;

        /// <summary>One port's entry in the <c>outputs</c> reply.</summary>
        public static object OutputEntry(string name, string type, PortValues values) => new
        {
            name,
            type,
            count = values.ItemCount,
            branches = values.BranchCount,
            preview = Texts(values),
            truncated = IsTruncated(values)
        };

        /// <summary>
        /// One port's entry in the <c>geometry</c> reply, or null when no shown item could be
        /// described. <paramref name="describe"/> returns null for an item it cannot describe; the
        /// cap applies before those are dropped, and <c>count</c> is the number described.
        /// </summary>
        public static object GeometryEntry(string name, string type, PortValues values, Func<object, object> describe)
        {
            var items = values.Items.Take(Cap).Select(describe).Where(d => d != null).ToList();
            if (items.Count == 0) return null;
            return new { name, type, count = items.Count, items, truncated = IsTruncated(values) };
        }

        /// <summary>
        /// A script's report: every item's text, one per line and never capped, or null when no item
        /// has any text to give.
        /// </summary>
        public static string ReportText(PortValues values)
        {
            var lines = values.Items.Select(i => i.ToString()).Where(t => t != null).ToList();
            return lines.Count == 0 ? null : string.Join("\n", lines);
        }
    }
}
