using System;
using Newtonsoft.Json;

namespace Cordyceps.Core
{
    /// <summary>
    /// The replies of the layer actions whose outcome has more than one part. Callers read these field
    /// names and sentences, so changing one changes the tool's contract.
    /// </summary>
    public static class LayerReplies
    {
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
