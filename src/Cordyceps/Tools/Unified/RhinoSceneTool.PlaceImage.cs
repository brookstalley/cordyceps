using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core;
using Newtonsoft.Json;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace Cordyceps.Tools.Unified
{
    public partial class RhinoSceneTool
    {
        #region Place Image (PictureFrame)

        /// <summary>
        /// Place a raster image into the scene as a Rhino PictureFrame object. The image is laid
        /// flat on a world-XY-parallel plane at (x,y,z), sized width × height in model units, with
        /// an optional in-plane rotation about Z (degrees). When <paramref name="replace"/> is true
        /// and a <paramref name="name"/> is given, prior objects with that exact name on the target
        /// layer are deleted (only after the new add succeeds), so the call is idempotent for
        /// parametric re-placement without risking loss of the old picture on a failed add.
        /// </summary>
        private string ActionPlaceImage(
            string path, double x, double y, double z, double width, double height, double rotation,
            string layer, string name, bool replace, bool selfIllumination, bool embedBitmap, bool asMesh)
        {
            return _context.ExecuteOnUiThread(() => ToolHelpers.WithUndoRecord(RhinoDoc.ActiveDoc, "place_image", () =>
            {
                var doc = RhinoDoc.ActiveDoc;
                if (doc == null)
                    return ToolHelpers.ErrorResponse("No active Rhino document");

                var validationError = PlaceImageValidation.Validate(path, width, height);
                if (validationError != null)
                    return ToolHelpers.ErrorResponse(validationError);

                // Resolve the destination layer (current layer when none specified).
                int layerIndex = doc.Layers.CurrentLayerIndex;
                var layers = new DocLayers(doc);
                var createdLayers = new List<Layer>();
                if (!string.IsNullOrEmpty(layer))
                {
                    if (!LayerTarget.TryResolve(layers, layer, createIfMissing: true,
                            out var target, out createdLayers, out var layerError))
                        return ToolHelpers.ErrorResponse(layerError);
                    layerIndex = target.Index;
                }

                // Build the placement plane: world-XY at the origin, optional Z rotation (degrees).
                var plane = Plane.WorldXY;
                plane.Origin = new Point3d(x, y, z);
                if (rotation != 0)
                    plane.Rotate(RhinoMath.ToRadians(rotation), plane.ZAxis);

                var objectId = doc.Objects.AddPictureFrame(
                    plane, path, asMesh, width, height, selfIllumination, embedBitmap);
                if (objectId == Guid.Empty)
                {
                    LayerTarget.Discard(layers, createdLayers);
                    return ToolHelpers.ErrorResponse("AddPictureFrame failed to create the object");
                }

                // Idempotent replace: delete prior objects with the same name on the target layer.
                // Runs AFTER the new add succeeded so a failed add never destroys the old picture;
                // the freshly added object is excluded from the delete scan.
                int replaced = 0;
                string note = null;
                if (replace)
                {
                    if (string.IsNullOrEmpty(name))
                    {
                        note = "replace=true ignored: no 'name' provided to match existing objects";
                    }
                    else
                    {
                        var targetLayer = doc.Layers[layerIndex];
                        // FindByLayer is documented to return null when no objects are found.
                        foreach (var existing in doc.Objects.FindByLayer(targetLayer) ?? Array.Empty<RhinoObject>())
                        {
                            if (existing.IsDeleted || existing.Id == objectId) continue;
                            if (string.Equals(existing.Attributes.Name, name, StringComparison.Ordinal)
                                && doc.Objects.Delete(existing, true))
                                replaced++;
                        }
                    }
                }

                // AddPictureFrame has no ObjectAttributes overload — set layer/name post-add.
                // If attribute application fails, the picture exists but on the wrong layer or
                // unnamed: surface that as a warning instead of silently claiming it.
                string warning = null;
                var newObj = doc.Objects.FindId(objectId);
                if (newObj == null)
                {
                    warning = "Picture added, but the object could not be re-found to apply layer/name attributes";
                }
                else
                {
                    var attrs = newObj.Attributes.Duplicate();
                    attrs.LayerIndex = layerIndex;
                    if (!string.IsNullOrEmpty(name))
                        attrs.Name = name;
                    if (!doc.Objects.ModifyAttributes(newObj, attrs, true))
                        warning = "Picture added, but layer/name attributes could not be applied";
                }

                if (warning != null)
                {
                    // The picture never reached the target layer: leave no empty layer behind, and
                    // name the layer it is really on.
                    LayerTarget.Discard(layers, createdLayers);
                    layerIndex = newObj?.Attributes.LayerIndex ?? doc.Layers.CurrentLayerIndex;
                    DebugLog.Warn($"[place_image] {warning}");
                }

                doc.Views.Redraw();

                return JsonConvert.SerializeObject(new
                {
                    success = true,
                    objectId = objectId.ToString(),
                    layer = doc.Layers[layerIndex].Name,
                    replaced,
                    note,
                    warning
                });
            }));
        }

        /// <summary>
        /// The document's layer table as <see cref="LayerTarget"/> sees it, for set_layer and
        /// place_image. New layers are black.
        /// </summary>
        private sealed class DocLayers : ILayerTable<Layer>
        {
            private readonly RhinoDoc _doc;

            public DocLayers(RhinoDoc doc) => _doc = doc;

            public Layer Find(string name, out string ambiguity)
            {
                var index = ResolveLayerIndex(_doc, name, out var error, out var ambiguous);
                ambiguity = ambiguous ? error : null;
                return index >= 0 ? _doc.Layers[index] : null;
            }

            public Layer FindChild(Layer parent, string name)
            {
                var parentId = parent?.Id ?? Guid.Empty;
                return _doc.Layers.FirstOrDefault(l =>
                    !l.IsDeleted && l.ParentLayerId == parentId &&
                    l.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            }

            public bool IsValidName(string name) => ModelComponent.IsValidComponentName(name);

            public Layer Add(Layer parent, string name)
            {
                var layer = new Layer { Name = name, Color = System.Drawing.Color.Black };
                if (parent != null)
                    layer.ParentLayerId = parent.Id;
                var index = _doc.Layers.Add(layer);
                return index < 0 ? null : _doc.Layers[index];
            }

            public void Remove(Layer layer)
            {
                if (!_doc.Layers.Delete(layer.Index, true))
                    DebugLog.Warn($"[layers] could not remove the layer '{layer.FullPath}' created by a refused call");
            }
        }

        #endregion
    }
}
