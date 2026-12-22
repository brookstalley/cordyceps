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
        /// must not confuse. Shared by layer_set, layer_delete and <see cref="FindOrCreateLayer"/>.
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
                    return ToolHelpers.ErrorResponse("No active Rhino document");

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
                    return ToolHelpers.ErrorResponse("No active Rhino document");

                if (string.IsNullOrEmpty(name))
                    return ToolHelpers.ErrorResponse("Layer name is required");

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
                    if (ToolHelpers.TryParseColor(color, out var parsedColor))
                        layer.Color = parsedColor;
                    else
                        return ToolHelpers.ErrorResponse($"Invalid color: {color}");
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
                        return ToolHelpers.ErrorResponse($"Parent layer '{parent}' not found");
                    layer.ParentLayerId = doc.Layers[parentIndex].Id;
                }

                var index = doc.Layers.Add(layer);
                if (index < 0)
                    return ToolHelpers.ErrorResponse("Failed to create layer");

                var created = doc.Layers[index];
                return JsonConvert.SerializeObject(new
                {
                    success = true,
                    created = true,
                    index,
                    name = created.Name,
                    fullPath = created.FullPath,
                    color = ToolHelpers.ColorToHex(created.Color),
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
                    return ToolHelpers.ErrorResponse("No active Rhino document");

                if (string.IsNullOrEmpty(name))
                    return ToolHelpers.ErrorResponse("Layer name is required");

                var layerIndex = ResolveLayerIndex(doc, name, out var resolveError, out _);
                if (layerIndex < 0)
                    return ToolHelpers.ErrorResponse(resolveError);

                var targetLayer = doc.Layers[layerIndex];
                var modified = new List<string>();

                if (!string.IsNullOrEmpty(color))
                {
                    if (ToolHelpers.TryParseColor(color, out var parsedColor))
                    {
                        targetLayer.Color = parsedColor;
                        modified.Add("color");
                    }
                    else
                        return ToolHelpers.ErrorResponse($"Invalid color: {color}");
                }

                if (!string.IsNullOrEmpty(visible))
                {
                    if (bool.TryParse(visible, out var val))
                    {
                        targetLayer.IsVisible = val;
                        modified.Add("visible");
                    }
                    else
                        return ToolHelpers.ErrorResponse($"Invalid visible: {visible}");
                }

                if (!string.IsNullOrEmpty(locked))
                {
                    if (bool.TryParse(locked, out var val))
                    {
                        targetLayer.IsLocked = val;
                        modified.Add("locked");
                    }
                    else
                        return ToolHelpers.ErrorResponse($"Invalid locked: {locked}");
                }

                doc.Views.Redraw();

                return JsonConvert.SerializeObject(new
                {
                    success = true,
                    index = layerIndex,
                    name = targetLayer.Name,
                    fullPath = targetLayer.FullPath,
                    color = ToolHelpers.ColorToHex(targetLayer.Color),
                    visible = targetLayer.IsVisible,
                    locked = targetLayer.IsLocked,
                    modified
                });
            }));
        }

        private string ActionLayerDelete(string name, bool deleteObjects)
        {
            return _context.ExecuteOnUiThread(() => ToolHelpers.WithUndoRecord(RhinoDoc.ActiveDoc, "layer_delete", () =>
            {
                var doc = RhinoDoc.ActiveDoc;
                if (doc == null)
                    return ToolHelpers.ErrorResponse("No active Rhino document");

                if (string.IsNullOrEmpty(name))
                    return ToolHelpers.ErrorResponse("Layer name is required");

                var layerIndex = ResolveLayerIndex(doc, name, out var resolveError, out _);
                if (layerIndex < 0)
                    return ToolHelpers.ErrorResponse(resolveError);

                var targetLayer = doc.Layers[layerIndex];
                var layerName = targetLayer.Name;
                // FindByLayer is documented to return null when no objects are found.
                var objectsOnLayer = doc.Objects.FindByLayer(targetLayer) ?? Array.Empty<RhinoObject>();

                // Resolve everything BEFORE mutating anything, so a doomed delete (e.g. the only
                // layer, or the current layer with nowhere to go) fails cleanly with no side
                // effects. A valid destination/current-layer replacement must not be the target,
                // not deleted, and not a descendant of the target (descendants get deleted with
                // it). Prefer an unlocked layer; SetCurrentLayerIndex normalizes the mode anyway.
                var currentLayer = doc.Layers.CurrentLayer;
                bool currentNeedsReplacement =
                    currentLayer.Index == layerIndex || currentLayer.IsChildOf(targetLayer);
                bool needDestination =
                    currentNeedsReplacement || (!deleteObjects && objectsOnLayer.Length > 0);

                Layer destLayer = null;
                if (needDestination)
                {
                    destLayer = doc.Layers.FirstOrDefault(l =>
                            l.Index != layerIndex && !l.IsDeleted && !l.IsChildOf(targetLayer) && !l.IsLocked)
                        ?? doc.Layers.FirstOrDefault(l =>
                            l.Index != layerIndex && !l.IsDeleted && !l.IsChildOf(targetLayer));

                    if (destLayer == null)
                        return ToolHelpers.ErrorResponse(
                            $"Cannot delete layer '{layerName}': no other layer exists to become current or receive its objects. Create another layer first.");
                }

                // The current layer can never be deleted — repoint it first (before any object
                // mutation, so a failure here leaves the document untouched).
                if (currentNeedsReplacement)
                {
                    if (!doc.Layers.SetCurrentLayerIndex(destLayer.Index, true))
                        return ToolHelpers.ErrorResponse(
                            $"Cannot delete layer '{layerName}': failed to change the current layer to '{destLayer.Name}'.");
                }

                int objectsDeleted = 0, objectsMoved = 0;

                if (deleteObjects)
                {
                    foreach (var obj in objectsOnLayer)
                    {
                        if (doc.Objects.Delete(obj, true))
                            objectsDeleted++;
                    }
                }
                else
                {
                    foreach (var obj in objectsOnLayer)
                    {
                        var attrs = obj.Attributes.Duplicate();
                        attrs.LayerIndex = destLayer.Index;
                        if (doc.Objects.ModifyAttributes(obj, attrs, true))
                            objectsMoved++;
                    }
                }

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

                return JsonConvert.SerializeObject(new
                {
                    success = deleted,
                    layerDeleted = deleted,
                    layerName,
                    objectsDeleted,
                    objectsMoved,
                    movedToLayer = objectsMoved > 0 ? destLayer.FullPath : null,
                    error = deleteError
                });
            }));
        }

        #endregion
    }
}
