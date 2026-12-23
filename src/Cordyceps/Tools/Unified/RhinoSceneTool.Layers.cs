using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core;
using Newtonsoft.Json;
using Rhino;
using Rhino.DocObjects;

namespace Cordyceps.Tools.Unified
{
    public partial class RhinoSceneTool
    {
        #region Layer Actions

        /// <summary>
        /// Resolve an existing layer by name: exact full path ("Parent::Child") wins, then a
        /// case-insensitive short-name match. A short name shared by multiple layers (under
        /// different parents) is ambiguous and yields an error listing the candidate full paths
        /// instead of nondeterministically picking the first. Returns the layer index, or -1
        /// with <paramref name="error"/> set; <paramref name="ambiguous"/> separates "several
        /// layers have this name" from "none does", which a caller that creates missing layers
        /// must not confuse. Shared by layer_set, layer_delete and <see cref="DocLayers"/>.
        /// </summary>
        private static int ResolveLayerIndex(RhinoDoc doc, string name, out string error, out bool ambiguous)
        {
            error = null;
            ambiguous = false;

            var layerIndex = doc.Layers.FindByFullPath(name, -1);
            if (layerIndex >= 0)
                return layerIndex;

            var matches = doc.Layers
                .Where(l => !l.IsDeleted && l.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (matches.Count == 1)
                return matches[0].Index;

            ambiguous = matches.Count > 1;
            error = ambiguous
                ? $"Layer name '{name}' is ambiguous — multiple layers share it. Use a full path: {string.Join(", ", matches.Select(l => l.FullPath))}"
                : $"Layer '{name}' not found";
            return -1;
        }

        private string ActionLayers()
        {
            return _context.ExecuteOnUiThread(() =>
            {
                var doc = RhinoDoc.ActiveDoc;
                if (doc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                var layers = doc.Layers
                    .Where(l => !l.IsDeleted)
                    .Select(l => new
                    {
                        name = l.Name,
                        fullPath = l.FullPath,
                        index = l.Index,
                        visible = l.IsVisible,
                        locked = l.IsLocked,
                        color = $"#{l.Color.R:X2}{l.Color.G:X2}{l.Color.B:X2}",
                        objectCount = doc.Objects.FindByLayer(l)?.Length ?? 0
                    }).ToList();

                return JsonConvert.SerializeObject(new { success = true, count = layers.Count, layers });
            });
        }

        private string ActionLayerCreate(string name, string color, bool visible, string parent)
        {
            return _context.ExecuteOnUiThread(() => ToolHelpers.WithUndoRecord(RhinoDoc.ActiveDoc, "layer_create", () =>
            {
                var doc = RhinoDoc.ActiveDoc;
                if (doc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                if (string.IsNullOrEmpty(name))
                    return ResponseHelpers.ErrorResponse("Layer name is required");

                var existingIndex = doc.Layers.FindByFullPath(name, -1);
                if (existingIndex >= 0)
                {
                    var existing = doc.Layers[existingIndex];
                    return JsonConvert.SerializeObject(new
                    {
                        success = true,
                        created = false,
                        alreadyExists = true,
                        index = existingIndex,
                        name = existing.Name,
                        fullPath = existing.FullPath
                    });
                }

                var layer = new Layer { Name = name, IsVisible = visible };

                if (!string.IsNullOrEmpty(color))
                {
                    if (ParseHelpers.TryParseColor(color, out var parsedColor))
                        layer.Color = parsedColor;
                    else
                        return ResponseHelpers.ErrorResponse($"Invalid color: {color}");
                }

                if (!string.IsNullOrEmpty(parent))
                {
                    var parentIndex = doc.Layers.FindByFullPath(parent, -1);
                    if (parentIndex < 0)
                    {
                        var parentLayer = doc.Layers.FirstOrDefault(l =>
                            l.Name.Equals(parent, StringComparison.OrdinalIgnoreCase));
                        parentIndex = parentLayer?.Index ?? -1;
                    }
                    if (parentIndex < 0)
                        return ResponseHelpers.ErrorResponse($"Parent layer '{parent}' not found");
                    layer.ParentLayerId = doc.Layers[parentIndex].Id;
                }

                var index = doc.Layers.Add(layer);
                if (index < 0)
                    return ResponseHelpers.ErrorResponse("Failed to create layer");

                var created = doc.Layers[index];
                return JsonConvert.SerializeObject(new
                {
                    success = true,
                    created = true,
                    index,
                    name = created.Name,
                    fullPath = created.FullPath,
                    color = ParseHelpers.ColorToHex(created.Color),
                    visible = created.IsVisible
                });
            }));
        }

        private string ActionLayerSet(string name, string color, string visible, string locked)
        {
            return _context.ExecuteOnUiThread(() => ToolHelpers.WithUndoRecord(RhinoDoc.ActiveDoc, "layer_set", () =>
            {
                var doc = RhinoDoc.ActiveDoc;
                if (doc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                if (string.IsNullOrEmpty(name))
                    return ResponseHelpers.ErrorResponse("Layer name is required");

                var layerIndex = ResolveLayerIndex(doc, name, out var resolveError, out _);
                if (layerIndex < 0)
                    return ResponseHelpers.ErrorResponse(resolveError);

                // Every value is parsed before any of them is applied.
                if (!LayerSettings.TryParse(color, visible, locked, out var settings, out var valueError))
                    return ResponseHelpers.ErrorResponse(valueError);

                var before = ReadLayer(doc, layerIndex);

                // A Layer keeps a value Rhino refused: it would read back as applied, and be sent
                // again with the next setting. So each setting is made on a layer fresh from the table.
                if (settings.Color.HasValue)
                    doc.Layers[layerIndex].Color = settings.Color.Value;
                if (settings.Visible.HasValue)
                    doc.Layers[layerIndex].IsVisible = settings.Visible.Value;
                if (settings.Locked.HasValue)
                    doc.Layers[layerIndex].IsLocked = settings.Locked.Value;

                doc.Views.Redraw();

                return LayerReplies.Set(layerIndex, settings, before, ReadLayer(doc, layerIndex));
            }));
        }

        /// <summary>The layer as the document's table holds it now.</summary>
        private static LayerState ReadLayer(RhinoDoc doc, int index)
        {
            var layer = doc.Layers[index];
            var parent = layer.ParentLayerId == Guid.Empty ? null : doc.Layers.FindId(layer.ParentLayerId);
            return new LayerState
            {
                Name = layer.Name,
                FullPath = layer.FullPath,
                Color = layer.Color,
                Visible = layer.IsVisible,
                Locked = layer.IsLocked,
                OwnVisible = layer.GetPersistentVisibility(),
                OwnLocked = layer.GetPersistentLocking(),
                IsCurrent = doc.Layers.CurrentLayerIndex == index,
                ParentHidden = parent != null && !parent.IsVisible,
                ParentLocked = parent != null && parent.IsLocked
            };
        }

        private string ActionLayerDelete(string name, bool deleteObjects)
        {
            return _context.ExecuteOnUiThread(() => ToolHelpers.WithUndoRecord(RhinoDoc.ActiveDoc, "layer_delete", () =>
            {
                var doc = RhinoDoc.ActiveDoc;
                if (doc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                if (string.IsNullOrEmpty(name))
                    return ResponseHelpers.ErrorResponse("Layer name is required");

                var layerIndex = ResolveLayerIndex(doc, name, out var resolveError, out _);
                if (layerIndex < 0)
                    return ResponseHelpers.ErrorResponse(resolveError);

                var targetLayer = doc.Layers[layerIndex];
                var layerName = targetLayer.Name;
                // FindByLayer is documented to return null when no objects are found.
                var objectsOnLayer = (doc.Objects.FindByLayer(targetLayer) ?? Array.Empty<RhinoObject>())
                    .Where(obj => !obj.IsDeleted).ToArray();

                // Every layer below this one, at any depth: Rhino deletes the empty ones with it.
                var layersBelow = (targetLayer.GetChildren(true) ?? Array.Empty<Layer>()).Where(l => !l.IsDeleted).ToList();
                var going = layersBelow.Select(l => l.Index).Append(layerIndex).ToHashSet();

                // Resolve everything BEFORE mutating anything, so a doomed delete (e.g. the only
                // layer, or the current layer with nowhere to go) fails cleanly with no side
                // effects. A valid destination/current-layer replacement must not be the target,
                // not deleted, and not a descendant of the target (descendants get deleted with
                // it). Prefer an unlocked layer; SetCurrentLayerIndex normalizes the mode anyway.
                var currentLayer = doc.Layers.CurrentLayer;
                bool currentNeedsReplacement = going.Contains(currentLayer.Index);
                bool needDestination =
                    currentNeedsReplacement || (!deleteObjects && objectsOnLayer.Length > 0);

                Layer destLayer = null;
                if (needDestination)
                {
                    destLayer = doc.Layers.FirstOrDefault(l =>
                            !going.Contains(l.Index) && !l.IsDeleted && !l.IsLocked)
                        ?? doc.Layers.FirstOrDefault(l =>
                            !going.Contains(l.Index) && !l.IsDeleted);

                    if (destLayer == null)
                        return ResponseHelpers.ErrorResponse(
                            $"Cannot delete layer '{layerName}': no other layer exists to become current or receive its objects. Create another layer first.");
                }

                // Rhino deletes an object only when nothing holds it. Asked for all of them to go, a
                // call that would leave some behind is refused while nothing has changed yet.
                if (deleteObjects)
                {
                    var blocked = new List<(Guid Id, string Why)>();
                    foreach (var obj in objectsOnLayer)
                    {
                        var why = LayerReplies.WhyNotDeletable(deletable: obj.IsDeletable, reference: obj.IsReference,
                            locked: obj.IsLocked, hidden: obj.IsHidden,
                            layerLocked: targetLayer.IsLocked, layerHidden: !targetLayer.IsVisible);
                        if (why != null)
                            blocked.Add((obj.Id, why));
                    }
                    if (blocked.Count > 0)
                        return LayerReplies.DeleteRefused(layerName, blocked, objectsOnLayer.Length);
                }

                // Rhino refuses to delete a layer when one below it holds objects.
                var below = layersBelow
                    .Select(l => (l.Index, l.FullPath, Linked: l.IsReference,
                        Objects: (doc.Objects.FindByLayer(l) ?? Array.Empty<RhinoObject>()).Count(obj => !obj.IsDeleted)))
                    .ToList();
                var keptBecause = LayerReplies.WhyNotRemovable(targetLayer.IsReference,
                    below.Select(l => (l.FullPath, l.Linked, l.Objects)).ToList());
                if (keptBecause != null)
                    return LayerReplies.DeleteRefused(layerName, keptBecause);

                // The current layer can never be deleted — repoint it first (before any object
                // mutation, so a failure here leaves the document untouched).
                if (currentNeedsReplacement)
                {
                    if (!doc.Layers.SetCurrentLayerIndex(destLayer.Index, true))
                        return ResponseHelpers.ErrorResponse(
                            $"Cannot delete layer '{layerName}': failed to change the current layer to '{destLayer.Name}'.");
                }

                var objects = new BulkOutcome(deleteObjects ? BulkAction.LayerObjectsDelete : BulkAction.LayerObjectsMove);
                ChangeEach(objects, objectsOnLayer, obj =>
                {
                    if (deleteObjects)
                        return doc.Objects.Delete(obj, true);

                    var attrs = obj.Attributes.Duplicate();
                    attrs.LayerIndex = destLayer.Index;
                    return doc.Objects.ModifyAttributes(obj, attrs, true);
                });

                var deleted = doc.Layers.Delete(layerIndex, true);

                // On failure, report the actual reason instead of guessing.
                string deleteError = null;
                if (!deleted)
                {
                    var refreshed = doc.Layers[layerIndex];
                    var children = refreshed.GetChildren();
                    if (doc.Layers.CurrentLayerIndex == layerIndex)
                        deleteError = $"Failed to delete layer '{layerName}': it is still the current layer.";
                    else if (children != null && children.Length > 0)
                        deleteError = $"Failed to delete layer '{layerName}': it has {children.Length} child layer(s) that still contain objects or could not be removed.";
                    else if ((doc.Objects.FindByLayer(refreshed)?.Length ?? 0) > 0)
                        deleteError = $"Failed to delete layer '{layerName}': it still contains objects that could not be deleted or moved.";
                    else
                        deleteError = $"Failed to delete layer '{layerName}': the layer table rejected the delete.";
                    DebugLog.Warn($"[layer_delete] {deleteError}");
                }

                doc.Views.Redraw();

                var childrenDeleted = below.Where(l => doc.Layers[l.Index].IsDeleted).Select(l => l.FullPath).ToList();
                return LayerReplies.Deleted(layerName, deleteError, childrenDeleted, objects, moved: !deleteObjects, destLayer?.FullPath, id =>
                {
                    var obj = FindLive(doc, id);
                    if (obj == null)
                        return null;
                    var layer = doc.Layers[obj.Attributes.LayerIndex];
                    return (layer.FullPath, layer.IsDeleted);
                });
            }));
        }

        #endregion
    }
}
