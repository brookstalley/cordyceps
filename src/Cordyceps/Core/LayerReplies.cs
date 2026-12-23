using System;
using System.Collections.Generic;
using System.Drawing;
using Newtonsoft.Json;

namespace Cordyceps.Core
{
    /// <summary>What a layer looks like at one moment, with what around it can hold a setting in place.</summary>
    public sealed class LayerState
    {
        public string Name { get; set; }
        public string FullPath { get; set; }
        public Color Color { get; set; }
        public bool Visible { get; set; }
        public bool Locked { get; set; }

        /// <summary>Whether it is the document's current layer.</summary>
        public bool IsCurrent { get; set; }

        /// <summary>Whether it has a parent layer that is hidden.</summary>
        public bool ParentHidden { get; set; }

        /// <summary>Whether it has a parent layer that is locked.</summary>
        public bool ParentLocked { get; set; }
    }

    /// <summary>
    /// The replies of the layer actions whose outcome has more than one part. Callers read these field
    /// names and sentences, so changing one changes the tool's contract.
    /// </summary>
    public static class LayerReplies
    {
        /// <summary>
        /// The <c>layer_set</c> reply, decided by reading the layer after the change rather than by
        /// what was asked: Rhino accepts some assignments without a word and does not apply them. Each
        /// setting given is in exactly one list: <c>modified</c> (it changed), <c>alreadySet</c> (it
        /// had that value before) or <c>notApplied</c>, which fails the call.
        /// </summary>
        public static string Set(int index, LayerSettings requested, LayerState before, LayerState after)
        {
            if (requested == null) throw new ArgumentNullException(nameof(requested));
            if (before == null) throw new ArgumentNullException(nameof(before));
            if (after == null) throw new ArgumentNullException(nameof(after));

            var modified = new List<string>();
            var alreadySet = new List<string>();
            var notApplied = new List<string>();

            void Sort(string setting, bool given, bool wasSo, bool isSo)
            {
                if (given)
                    (!isSo ? notApplied : wasSo ? alreadySet : modified).Add(setting);
            }

            Sort("color", requested.Color.HasValue, SameRgb(before.Color, requested.Color), SameRgb(after.Color, requested.Color));
            Sort("visible", requested.Visible.HasValue, before.Visible == requested.Visible, after.Visible == requested.Visible);
            Sort("locked", requested.Locked.HasValue, before.Locked == requested.Locked, after.Locked == requested.Locked);

            return JsonConvert.SerializeObject(new
            {
                success = notApplied.Count == 0,
                error = notApplied.Count == 0 ? null : NotAppliedError(requested, notApplied, after),
                index,
                name = after.Name,
                fullPath = after.FullPath,
                color = ParseHelpers.ColorToHex(after.Color),
                visible = after.Visible,
                locked = after.Locked,
                modified,
                alreadySet = alreadySet.Count > 0 ? alreadySet : null,
                notApplied = notApplied.Count > 0 ? notApplied : null
            });
        }

        // The hex form a caller reads has no alpha, so neither does the comparison.
        private static bool SameRgb(Color actual, Color? requested) =>
            requested is { } color && ParseHelpers.ColorToHex(actual) == ParseHelpers.ColorToHex(color);

        private static string NotAppliedError(LayerSettings requested, List<string> notApplied, LayerState after)
        {
            var error = $"Rhino did not apply {string.Join(", ", notApplied)} to layer '{after.Name}'";
            bool visible = notApplied.Contains("visible"), locked = notApplied.Contains("locked");
            if (after.IsCurrent && (visible && requested.Visible == false || locked && requested.Locked == true))
                error += ": it is the current layer, which Rhino does not hide or lock. Make another layer current first";
            else if (visible && requested.Visible == true && after.ParentHidden)
                error += ": its parent layer is hidden. Show the parent first";
            else if (locked && requested.Locked == false && after.ParentLocked)
                error += ": its parent layer is locked. Unlock the parent first";
            return error;
        }

        /// <summary>
        /// The <c>layer_delete</c> reply. The call did what was asked only when the layer went and
        /// every object on it was deleted or moved, so an object Rhino refused fails it whatever
        /// became of the layer. The caller named a layer, not objects, so the refused ones are
        /// listed up to <see cref="BulkOutcome.MaxListedSkips"/> and counted in the error.
        /// </summary>
        /// <param name="layerName">The layer's short name.</param>
        /// <param name="deleteError">Why Rhino kept the layer, as a full sentence; null when it was deleted.</param>
        /// <param name="objects">
        /// What happened to the objects on the layer, under <see cref="BulkAction.LayerObjectsDelete"/>
        /// or <see cref="BulkAction.LayerObjectsMove"/>.
        /// </param>
        /// <param name="moved">Whether the objects were moved rather than deleted.</param>
        /// <param name="destination">The full path of the layer objects were moved to; null when none was needed.</param>
        public static string Deleted(string layerName, string deleteError, BulkOutcome objects, bool moved, string destination)
        {
            if (objects == null) throw new ArgumentNullException(nameof(objects));

            string error = deleteError;
            if (objects.Note != null)
                error = deleteError == null
                    ? $"Layer '{layerName}' was deleted, but {objects.Note}"
                    : $"{deleteError} {objects.Note}";

            return JsonConvert.SerializeObject(new
            {
                success = error == null,
                layerDeleted = deleteError == null,
                layerName,
                objectsDeleted = moved ? 0 : objects.DoneCount,
                objectsMoved = moved ? objects.DoneCount : 0,
                movedToLayer = moved && objects.ChangedAny ? destination : null,
                failed = objects.Skipped,
                error
            });
        }
    }
}
