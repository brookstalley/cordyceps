using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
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
        /// Why Rhino is sure to refuse to delete an object, or null when nothing about it says so.
        /// RhinoCommon documents each of these for <c>ObjectTable.Delete</c>, <c>IsDeletable</c> and
        /// <c>IsReference</c>, so <c>layer_delete deleteObjects=true</c> asks before it changes anything.
        /// </summary>
        public static string WhyNotDeletable(bool deletable, bool reference, bool locked, bool hidden,
            bool layerLocked, bool layerHidden)
        {
            if (reference) return "it belongs to a linked model";
            if (!deletable) return "Rhino does not let this object be deleted";
            if (layerLocked) return "its layer is locked";
            if (layerHidden) return "its layer is hidden";
            if (locked) return "it is locked";
            if (hidden) return "it is hidden";
            return null;
        }

        /// <summary>
        /// The refusal of a <c>layer_delete deleteObjects=true</c> whose objects cannot all be deleted.
        /// Deleting the rest would not be what was asked, so nothing is.
        /// </summary>
        /// <param name="layerName">The layer's short name.</param>
        /// <param name="blocked">The objects Rhino would keep, each with its <see cref="WhyNotDeletable"/>.</param>
        /// <param name="onLayer">How many objects are on the layer.</param>
        public static string DeleteRefused(string layerName, IReadOnlyList<(Guid Id, string Why)> blocked, int onLayer)
        {
            if (blocked == null) throw new ArgumentNullException(nameof(blocked));
            var listed = blocked.Count > BulkOutcome.MaxListedSkips ? $"the first {BulkOutcome.MaxListedSkips} are listed in failed" : "see failed";
            return DeleteReply(
                error: $"Layer '{layerName}' was not deleted and nothing was changed: Rhino would not delete {blocked.Count} of the {onLayer} objects on it ({listed}). "
                    + "Unlock and show what is locked or hidden, then repeat the call",
                layerDeleted: false, layerName, objectsDeleted: 0, objectsMoved: 0, movedToLayer: null,
                failed: blocked.Take(BulkOutcome.MaxListedSkips).Select(b => $"{b.Id}: {b.Why}").ToList(),
                skipped: null, note: null);
        }

        /// <summary>
        /// The <c>layer_delete</c> reply once it has run. The caller named the layer, so the call did
        /// what was asked when the layer went. An object on it that Rhino refused to delete or move is
        /// a consequence, like a match of a filter: it is counted in <c>note</c> and listed in
        /// <c>skipped</c>, up to <see cref="BulkOutcome.MaxListedSkips"/>, with where it is now.
        /// </summary>
        /// <param name="layerName">The layer's short name.</param>
        /// <param name="deleteError">Why Rhino kept the layer; null when it was deleted.</param>
        /// <param name="objects">
        /// What happened to the objects on the layer, under <see cref="BulkAction.LayerObjectsDelete"/>
        /// or <see cref="BulkAction.LayerObjectsMove"/>.
        /// </param>
        /// <param name="moved">Whether the objects were moved rather than deleted.</param>
        /// <param name="destination">The full path of the layer objects were moved to; null when none was needed.</param>
        /// <param name="whereNow">
        /// The full path of the layer a refused object is on after the call, and whether that layer is
        /// deleted; null when the document no longer has the object.
        /// </param>
        public static string Deleted(string layerName, string deleteError, BulkOutcome objects, bool moved, string destination,
            Func<Guid, (string Layer, bool Deleted)?> whereNow)
        {
            if (objects == null) throw new ArgumentNullException(nameof(objects));
            if (whereNow == null) throw new ArgumentNullException(nameof(whereNow));

            string Place(Guid id) => whereNow(id) is not { } place ? "no longer in the document"
                : place.Deleted ? $"still on the deleted layer '{place.Layer}'"
                : $"on layer '{place.Layer}'";

            return DeleteReply(deleteError, layerDeleted: deleteError == null, layerName,
                objectsDeleted: moved ? 0 : objects.DoneCount,
                objectsMoved: moved ? objects.DoneCount : 0,
                movedToLayer: moved && objects.ChangedAny ? destination : null,
                failed: null,
                skipped: objects.Refused.Count == 0 ? null
                    : objects.Refused.Take(BulkOutcome.MaxListedSkips).Select(id => $"{id}: {Place(id)}").ToList(),
                note: objects.Note);
        }

        private static string DeleteReply(string error, bool layerDeleted, string layerName, int objectsDeleted,
            int objectsMoved, string movedToLayer, List<string> failed, List<string> skipped, string note) =>
            JsonConvert.SerializeObject(new
            {
                success = error == null,
                layerDeleted,
                layerName,
                objectsDeleted,
                objectsMoved,
                movedToLayer,
                failed,
                skipped,
                note,
                error
            });
    }
}
