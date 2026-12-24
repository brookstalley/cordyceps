using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Cordyceps.Core;
using Newtonsoft.Json;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace Cordyceps.Tools
{
    /// <summary>
    /// Rhino scene tool - object management, layers, visibility
    /// </summary>
    [McpServerToolType]
    public partial class RhinoSceneTool
    {
        private readonly GrasshopperContext _context;

        private static readonly UnifiedToolInfo ToolInfo = new UnifiedToolInfo
        {
            ToolName = "rhino_scene",
            Description = "Rhino scene operations - objects, layers, selection, visibility",
            Actions = new Dictionary<string, ActionInfo>
            {
                ["objects"] = new ActionInfo
                {
                    Name = "objects",
                    Description = "List objects in scene with optional filtering",
                    Optional = new[] { "type", "layer", "objectName", "selected", "includeHidden", "limit" },
                    Example = "action='objects' OR action='objects', type='brep', layer='Default'",
                    Tips = new[] {
                        "types: brep, curve, mesh, point, surface, etc.",
                        "limit defaults to 100; below 1 is refused; truncated=true only when more matches exist beyond the limit",
                        "includeHidden defaults to true: hidden objects and objects on hidden layers are listed with visible=false. includeHidden=false leaves both out",
                        "An unknown type, or a layer that fits no layer, is refused before anything is listed: never an empty or unfiltered list",
                        "layer is a full path 'Parent::Child' (case ignored), or a short name that only one layer has; a short name several layers share is refused with their full paths"
                    }
                },
                ["select"] = new ActionInfo
                {
                    Name = "select",
                    Description = "Select objects by ID or filter (requires ids, type, or layer)",
                    Optional = new[] { "ids", "type", "layer", "add" },
                    NotUsed = new[] { UnusedWhen.Given("ids", "type", "layer") },
                    Example = "action='select', ids='[\"abc\"]' OR action='select', layer='Layer01' OR action='select', type='all'",
                    Tips = new[] {
                        "add=true adds to selection, false replaces",
                        "At least one of ids/type/layer is required; type='all' explicitly selects everything",
                        "Locked/hidden objects cannot be selected and are listed in notSelectable. Named in ids, they make success:false (the others stay selected); matched by type/layer, they are skipped, success stays true, note says how many and at most 50 are listed. Stale ids are in notFound and make success:false",
                        "An unknown type, or a layer that fits no layer, is refused and the selection is left as it was",
                        "layer is a full path 'Parent::Child' (case ignored), or a short name that only one layer has; a short name several layers share is refused with their full paths"
                    }
                },
                ["deselect"] = new ActionInfo
                {
                    Name = "deselect",
                    Description = "Clear the current selection",
                    Example = "action='deselect'"
                },
                ["set_layer"] = new ActionInfo
                {
                    Name = "set_layer",
                    Description = "Move objects to a layer",
                    Required = new[] { "ids", "layer" },
                    Example = "action='set_layer', ids='[\"abc\"]', layer='NewLayer'",
                    Tips = new[] {
                        "Creates the layer (including 'Parent::Child' hierarchies) if it doesn't exist and some id names an object; a path with an empty or invalid segment is refused, and a refused call leaves no new layer behind",
                        "A bare short name matching multiple existing layers is an error listing the candidate full paths"
                    }
                },
                ["set_name"] = new ActionInfo
                {
                    Name = "set_name",
                    Description = "Set the name of objects",
                    Required = new[] { "ids", "name" },
                    Example = "action='set_name', ids='[\"abc\"]', name='MyObject'"
                },
                ["layers"] = new ActionInfo
                {
                    Name = "layers",
                    Description = "List all layers",
                    Example = "action='layers'"
                },
                ["layer_create"] = new ActionInfo
                {
                    Name = "layer_create",
                    Description = "Create a new layer",
                    Required = new[] { "name" },
                    Optional = new[] { "color", "visible", "parent" },
                    Example = "action='layer_create', name='MyLayer', color='#FF0000'",
                    Tips = new[] {
                        "parent is a full path 'Parent::Child' or a short name only one layer has; a short name several layers share is refused with their full paths",
                        "A layer already at that place (under parent, or at the top level) returns alreadyExists=true and is not changed; a same-named layer elsewhere does not count",
                        "A color that does not parse is refused, whether or not the layer exists"
                    }
                },
                ["layer_set"] = new ActionInfo
                {
                    Name = "layer_set",
                    Description = "Modify layer properties",
                    Required = new[] { "name" },
                    Optional = new[] { "color", "visible", "locked" },
                    Example = "action='layer_set', name='MyLayer', visible='false'",
                    Tips = new[] {
                        "name accepts a full path 'Parent::Child'; a bare short name matching multiple layers is an error listing the candidate full paths",
                        "A color, visible or locked value that does not parse refuses the call and changes nothing",
                        "The reply reads the layer back: modified lists what changed, alreadySet what had that value before, notApplied what Rhino ignored (e.g. hiding or locking the current layer). notApplied makes success:false; what is in modified stays changed",
                        "Under a hidden or locked parent layer, note says what this layer will be once the parent is shown or unlocked"
                    }
                },
                ["layer_delete"] = new ActionInfo
                {
                    Name = "layer_delete",
                    Description = "Delete a layer",
                    Required = new[] { "name" },
                    Optional = new[] { "deleteObjects" },
                    Example = "action='layer_delete', name='MyLayer'",
                    Tips = new[] {
                        "deleteObjects=true deletes objects; false moves them to another layer (reported as movedToLayer)",
                        "deleteObjects=true with an object on the layer that Rhino would keep (locked, hidden, or on a locked or hidden layer) is refused and changes nothing: up to 50 are in failed, each with the reason",
                        "Empty child layers go with the layer and are listed in childLayersDeleted. A child layer (at any depth) with objects on it is an error naming it, and nothing is changed: empty or delete the child first",
                        "success is whether the layer went. An object Rhino refuses while the call runs is in skipped (up to 50) with where it is now, and note counts them",
                        "Deleting the current layer works: another layer is made current first; deleting the only layer fails without changing anything",
                        "name accepts a full path 'Parent::Child'; a bare short name matching multiple layers is an error listing the candidate full paths"
                    }
                },
                ["hide"] = new ActionInfo
                {
                    Name = "hide",
                    Description = "Hide objects by ID or selection",
                    Optional = new[] { "ids", "selected" },
                    NotUsed = new[] { UnusedWhen.Given("ids", "selected") },
                    Example = "action='hide', selected=true OR action='hide', ids='[\"abc\"]'",
                    Tips = new[] { "selected=true skips objects Rhino will not hide: success stays true, they are listed in skipped, and note says how many" }
                },
                ["show"] = new ActionInfo
                {
                    Name = "show",
                    Description = "Show hidden objects",
                    Optional = new[] { "ids", "all" },
                    NotUsed = new[] { UnusedWhen.Is("all", "true", "ids") },
                    Example = "action='show', all=true",
                    Tips = new[] { "all=true skips objects Rhino will not show: success stays true, they are listed in skipped, and note says how many" }
                },
                ["delete"] = new ActionInfo
                {
                    Name = "delete",
                    Description = "Delete objects by ID",
                    Required = new[] { "ids" },
                    Example = "action='delete', ids='[\"abc\",\"def\"]'"
                },
                ["set_color"] = new ActionInfo
                {
                    Name = "set_color",
                    Description = "Set the display color of objects",
                    Required = new[] { "ids", "color" },
                    Example = "action='set_color', ids='[\"abc\"]', color='#FF0000'",
                    Tips = new[] { "Color as hex '#RRGGBB' or RGB 'R,G,B'" }
                },
                ["bbox"] = new ActionInfo
                {
                    Name = "bbox",
                    Description = "Get the combined bounding box of objects",
                    Required = new[] { "ids" },
                    Example = "action='bbox', ids='[\"abc\",\"def\"]'",
                    Tips = new[] {
                        "Returns min, max, center, and size",
                        "Ids that name nothing are in notFound, objects without a valid box in failed. Either makes success:false with an error, and the box covers only the objectCount objects measured"
                    }
                },
                ["place_image"] = new ActionInfo
                {
                    Name = "place_image",
                    Description = "Place a raster image into the scene as a PictureFrame object",
                    Required = new[] { "path", "x", "y", "z", "width", "height" },
                    Optional = new[] { "rotation", "layer", "name", "replace", "selfIllumination", "embedBitmap", "asMesh" },
                    Example = "action='place_image', path='/tmp/art.png', x=0, y=0, z=0, width=200, height=150",
                    Tips = new[]
                    {
                        "path must be an absolute path to an existing image (png/jpg/...). A file whose first bytes are not those of an image format Cordyceps recognises (such as PNG, JPEG, TIFF, BMP, GIF, WebP, HDR, EXR, TGA or PCX) is refused before anything changes, so a replace keeps the old picture",
                        "width/height are model units along the plane's X/Y; both must be > 0",
                        "rotation is in-plane about Z in degrees (default 0); placement is flat on world-XY",
                        "layer auto-creates if missing; defaults to the current layer",
                        "replace=true with a 'name' deletes prior same-named objects on the target layer once the new add succeeds (idempotent re-placement); returns 'replaced' count. An old one Rhino will not delete (locked, hidden, or on such a layer) stays beside the new picture: success is still true, note says how many, notReplaced lists up to 50 ids",
                        "selfIllumination (default true) keeps the picture visible without scene lights",
                        "If layer/name attributes can't be applied after the add, the response includes a 'warning' field and 'layer' names the layer the picture is on"
                    }
                },
                ["script"] = new ActionInfo
                {
                    Name = "script",
                    Description = "Execute a Rhino command script",
                    Required = new[] { "cmd" },
                    Example = "action='script', cmd='_Circle 0,0,0 10'"
                },
                ["help"] = new ActionInfo
                {
                    Name = "help",
                    Description = "Show this help information"
                }
            },
            Notes = new[]
            {
                "Boolean arguments take true/false, 1/0 or yes/no; anything else is an error naming the argument, and nothing is changed",
                "Object IDs are GUIDs that can be used across calls",
                "Use 'layers' to see valid layer names for filtering",
                "Bulk id actions (delete, hide, show, set_layer, set_name, set_color, bbox) report stale ids in a 'notFound' array and objects Rhino refused to change (e.g. locked) in a 'failed' array. success:false with an error when any id is in either list; the others stay changed. A repeated id is acted on once. Calls that name no ids (select by type/layer, hide selected=true, show all=true) succeed, count what they skipped in 'note' and list at most 50 of those ids",
                "Document-mutating actions (objects, layers, place_image) run inside one undo record ('Cordyceps <action>'), so a single Ctrl-Z in Rhino reverts the whole action — including bulk operations. Exceptions: action='script' (native Rhino commands create their own undo records) and select/deselect (selection is not undoable)"
            }
        };

        public RhinoSceneTool(GrasshopperContext context)
        {
            _context = context;
        }

        [McpServerTool, Description("Scene operations. Actions: objects|select|deselect|set_layer|set_name|set_color|bbox|layers|layer_create|layer_set|layer_delete|hide|show|delete|place_image|script|help")]
        public string RhinoScene(
            [Description("Action to perform")] string action,
            [Description("JSON array of object IDs")] string ids = null,
            [Description("Object type filter")] string type = null,
            [Description("Layer name filter")] string layer = null,
            [Description("Object name filter (substring match)")] string objectName = null,
            [Description("Filter by selected (true/false)")] string selected = null,
            [Description("Include hidden objects (true/false, default true)")] string includeHidden = null,
            [Description("Add to selection (true/false)")] string add = null,
            [Description("Show all hidden (true/false)")] string all = null,
            [Description("Rhino command script")] string cmd = null,
            [Description("Max objects to return")] int limit = 100,
            // Layer parameters
            [Description("Layer name for create/set/delete")] string name = null,
            [Description("Layer color as hex or RGB")] string color = null,
            [Description("Layer visibility (true/false)")] string visible = null,
            [Description("Parent layer name")] string parent = null,
            [Description("Layer locked state (true/false)")] string locked = null,
            [Description("Delete objects on layer (true/false)")] string deleteObjects = null,
            // place_image parameters
            [Description("Absolute path to the image file (place_image)")] string path = null,
            [Description("Placement origin X in model units (place_image)")] double x = double.NaN,
            [Description("Placement origin Y in model units (place_image)")] double y = double.NaN,
            [Description("Placement origin Z in model units (place_image)")] double z = double.NaN,
            [Description("Picture width along plane X, model units, >0 (place_image)")] double width = double.NaN,
            [Description("Picture height along plane Y, model units, >0 (place_image)")] double height = double.NaN,
            [Description("In-plane rotation about Z in degrees (place_image, default 0)")] double rotation = 0,
            [Description("Replace existing same-named objects on the target layer (place_image, true/false)")] string replace = null,
            [Description("Picture is self-lit, visible without scene lights (place_image, true/false, default true)")] string selfIllumination = null,
            [Description("Embed the bitmap in the .3dm vs link to the file (place_image, true/false, default false)")] string embedBitmap = null,
            [Description("Mesh-backed vs surface-backed picture (place_image, true/false, default false)")] string asMesh = null)
        {
            if (string.Equals(action, "help", StringComparison.OrdinalIgnoreCase))
                return UnifiedToolHelpers.GenerateHelp(ToolInfo);

            var providedParams = UnifiedToolHelpers.BuildParams(
                ("ids", ids),
                ("type", type),
                ("layer", layer),
                ("objectName", objectName),
                ("selected", UnifiedToolHelpers.GivenFlag(selected, false)),
                ("includeHidden", UnifiedToolHelpers.GivenFlag(includeHidden, true)),
                ("add", UnifiedToolHelpers.GivenFlag(add, false)),
                ("all", UnifiedToolHelpers.GivenFlag(all, false)),
                ("cmd", cmd),
                ("limit", UnifiedToolHelpers.Given(limit, 100)),
                ("name", name),
                ("color", color),  // Used by layer_create, layer_set, and set_color
                ("visible", visible),
                ("parent", parent),
                ("locked", locked),
                ("deleteObjects", UnifiedToolHelpers.GivenFlag(deleteObjects, false)),
                // place_image params
                ("path", path),
                ("x", UnifiedToolHelpers.Given(x)),
                ("y", UnifiedToolHelpers.Given(y)),
                ("z", UnifiedToolHelpers.Given(z)),
                ("width", UnifiedToolHelpers.Given(width)),
                ("height", UnifiedToolHelpers.Given(height)),
                ("rotation", UnifiedToolHelpers.Given(rotation, 0)),
                ("replace", UnifiedToolHelpers.GivenFlag(replace, false)),
                ("selfIllumination", UnifiedToolHelpers.GivenFlag(selfIllumination, true)),
                ("embedBitmap", UnifiedToolHelpers.GivenFlag(embedBitmap, false)),
                ("asMesh", UnifiedToolHelpers.GivenFlag(asMesh, false))
            );

            var validationError = UnifiedToolHelpers.ValidateAction(ToolInfo, action, providedParams);
            if (validationError != null)
                return validationError;

            // Every boolean is read before anything runs, so one that cannot be read refuses the call.
            var flags = new BoolArguments();
            bool selectedBool = flags.Read("selected", selected) ?? false;
            bool includeHiddenBool = flags.Read("includeHidden", includeHidden) ?? true;
            bool addBool = flags.Read("add", add) ?? false;
            bool allBool = flags.Read("all", all) ?? false;
            bool visibleBool = flags.Read("visible", visible) ?? true;
            flags.Read("locked", locked); // layer_set tells "not given" from false itself
            bool deleteObjectsBool = flags.Read("deleteObjects", deleteObjects) ?? false;
            bool replaceBool = flags.Read("replace", replace) ?? false;
            bool selfIlluminationBool = flags.Read("selfIllumination", selfIllumination) ?? true;
            bool embedBitmapBool = flags.Read("embedBitmap", embedBitmap) ?? false;
            bool asMeshBool = flags.Read("asMesh", asMesh) ?? false;
            if (flags.Error != null)
                return ResponseHelpers.ErrorResponse(flags.Error);

            return action.ToLowerInvariant() switch
            {
                "objects" => ActionObjects(type, layer, objectName, selectedBool, includeHiddenBool, limit),
                "select" => ActionSelect(ids, type, layer, addBool),
                "deselect" => ActionDeselect(),
                "set_layer" => ActionSetLayer(ids, layer),
                "set_name" => ActionSetName(ids, name),
                "set_color" => ActionSetColor(ids, color),
                "bbox" => ActionBbox(ids),
                "layers" => ActionLayers(),
                "layer_create" => ActionLayerCreate(name, color, visibleBool, parent),
                "layer_set" => ActionLayerSet(name, color, visible, locked),
                "layer_delete" => ActionLayerDelete(name, deleteObjectsBool),
                "hide" => ActionHide(ids, selectedBool),
                "show" => ActionShow(ids, allBool),
                "delete" => ActionDelete(ids),
                "place_image" => ActionPlaceImage(path, x, y, z, width, height, rotation, layer, name, replaceBool, selfIlluminationBool, embedBitmapBool, asMeshBool),
                "script" => ActionScript(cmd),
                _ => JsonConvert.SerializeObject(new { success = false, error = $"Unknown action: {action}" })
            };
        }

        private string ActionObjects(string type, string layer, string objectName, bool selectedOnly, bool includeHidden, int limit)
        {
            var limitError = WholeArguments.AtLeast("limit", limit, 1, 100, "Leave it out for 100.");
            if (limitError != null)
                return ResponseHelpers.ErrorResponse(limitError);

            return _context.ExecuteOnUiThread(() =>
            {
                var doc = RhinoDoc.ActiveDoc;
                if (doc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                if (!TryReadFilters(doc, type, layer, "list every type", out var typeFilter, out var layerFilter, out var filterError))
                    return ResponseHelpers.ErrorResponse(filterError);

                var objects = new List<object>();
                bool truncated = false;

                // The hidden enumeration also returns objects on hidden layers, so includeHidden=false
                // keeps to the default one, which returns neither.
                foreach (var obj in includeHidden ? ObjectsIncludingHidden(doc) : doc.Objects)
                {
                    if (obj.IsDeleted) continue;

                    if (!includeHidden && obj.IsHidden) continue;
                    if (typeFilter.HasValue && obj.ObjectType != typeFilter.Value) continue;
                    if (layerFilter.HasValue && obj.Attributes.LayerIndex != layerFilter.Value) continue;
                    if (!string.IsNullOrEmpty(objectName))
                    {
                        var name = obj.Attributes.Name ?? "";
                        if (!name.Contains(objectName, StringComparison.OrdinalIgnoreCase)) continue;
                    }
                    if (selectedOnly && obj.IsSelected(true) == 0) continue;

                    // Only report truncation when a match beyond the limit actually exists —
                    // a document with exactly `limit` matches is complete, not truncated.
                    if (objects.Count >= limit)
                    {
                        truncated = true;
                        break;
                    }

                    var bbox = obj.Geometry?.GetBoundingBox(true) ?? BoundingBox.Unset;
                    objects.Add(new
                    {
                        id = obj.Id.ToString(),
                        type = obj.ObjectType.ToString(),
                        layer = doc.Layers[obj.Attributes.LayerIndex].Name,
                        name = obj.Attributes.Name ?? "",
                        // IsHidden is documented as the object's own mode, which says nothing of a
                        // hidden layer, so Rhino's overall answer is asked for too.
                        visible = !obj.IsHidden && obj.Visible,
                        selected = obj.IsSelected(true) > 0,
                        bbox = bbox.IsValid ? new { minX = bbox.Min.X, minY = bbox.Min.Y, minZ = bbox.Min.Z, maxX = bbox.Max.X, maxY = bbox.Max.Y, maxZ = bbox.Max.Z } : null
                    });
                }

                return JsonConvert.SerializeObject(new
                {
                    success = true,
                    count = objects.Count,
                    truncated,
                    objects
                });
            });
        }

        private string ActionSelect(string ids, string type, string layer, bool add)
        {
            // A bare select must never silently grab the whole document — selecting everything
            // is an explicit opt-in via type='all'.
            if (string.IsNullOrEmpty(ids) && string.IsNullOrEmpty(type) && string.IsNullOrEmpty(layer))
                return ResponseHelpers.ErrorResponse("select requires ids, type, or layer — to select everything pass type='all'");

            return _context.ExecuteOnUiThread(() =>
            {
                var doc = RhinoDoc.ActiveDoc;
                if (doc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                BulkOutcome outcome;

                if (!string.IsNullOrEmpty(ids))
                {
                    if (!ParseHelpers.TryParseGuidArray(ids, out var guids, out var error))
                        return ResponseHelpers.ErrorResponse(error);

                    // Look before UnselectAll: if all ids are stale the call fails without
                    // destroying the user's existing selection as a side effect.
                    if (!add && guids.Any(guid => FindLive(doc, guid) != null))
                        doc.Objects.UnselectAll();

                    // Select() fails for locked/hidden objects.
                    outcome = new BulkOutcome(BulkAction.Select);
                    outcome.Apply(guids, guid => FindLive(doc, guid) == null
                        ? BulkStep.Missing
                        : BulkOutcome.Changed(doc.Objects.Select(guid)));
                }
                else
                {
                    if (!TryReadFilters(doc, type, layer, "select everything", out var typeFilter, out var layerFilter, out var filterError))
                        return ResponseHelpers.ErrorResponse(filterError);

                    if (!add)
                        doc.Objects.UnselectAll();

                    // Hidden matches are included so the reply can say they were skipped.
                    var matches = ObjectsIncludingHidden(doc)
                        .Where(obj => (!typeFilter.HasValue || obj.ObjectType == typeFilter.Value)
                            && (!layerFilter.HasValue || obj.Attributes.LayerIndex == layerFilter.Value))
                        .Select(obj => obj.Id)
                        .ToList();
                    outcome = new BulkOutcome(BulkAction.SelectMatching);
                    outcome.Apply(matches, id => BulkOutcome.Changed(doc.Objects.Select(id)));
                }

                doc.Views.Redraw();

                return outcome.Reply();
            });
        }

        private string ActionDeselect()
        {
            return _context.ExecuteOnUiThread(() =>
            {
                var doc = RhinoDoc.ActiveDoc;
                if (doc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                doc.Objects.UnselectAll();
                doc.Views.Redraw();
                return JsonConvert.SerializeObject(new { success = true });
            });
        }

        private string ActionSetLayer(string ids, string layer)
        {
            return _context.ExecuteOnUiThread(() => ToolHelpers.WithUndoRecord(RhinoDoc.ActiveDoc, "set_layer", () =>
            {
                var doc = RhinoDoc.ActiveDoc;
                if (doc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                if (string.IsNullOrEmpty(layer))
                    return ResponseHelpers.ErrorResponse("layer is required");

                if (!ParseHelpers.TryParseGuidArray(ids, out var guids, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                // A missing layer is created only when some id names an object to put on it.
                var anyObject = guids.Any(guid => FindLive(doc, guid) != null);
                var layers = new DocLayers(doc);
                if (!LayerTarget.TryResolve(layers, layer, anyObject, out var target, out var createdLayers, out var layerError))
                    return ResponseHelpers.ErrorResponse(layerError);
                var layerPath = target?.FullPath;

                // With no object found, every id is reported missing and no attribute is written.
                var outcome = new BulkOutcome(BulkAction.SetLayer);
                ModifyEach(doc, outcome, guids, attrs => attrs.LayerIndex = target.Index);

                // Rhino refused every object, so a layer created for them must not stay behind.
                if (!outcome.ChangedAny)
                    LayerTarget.Discard(layers, createdLayers);

                doc.Views.Redraw();

                return outcome.Reply(layerPath);
            }));
        }

        private string ActionSetName(string ids, string name)
        {
            return _context.ExecuteOnUiThread(() => ToolHelpers.WithUndoRecord(RhinoDoc.ActiveDoc, "set_name", () =>
            {
                var doc = RhinoDoc.ActiveDoc;
                if (doc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                if (string.IsNullOrEmpty(name))
                    return ResponseHelpers.ErrorResponse("name is required");

                if (!ParseHelpers.TryParseGuidArray(ids, out var guids, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                var outcome = new BulkOutcome(BulkAction.SetName);
                ModifyEach(doc, outcome, guids, attrs => attrs.Name = name);

                doc.Views.Redraw();

                return outcome.Reply(name);
            }));
        }

        private string ActionSetColor(string ids, string color)
        {
            return _context.ExecuteOnUiThread(() => ToolHelpers.WithUndoRecord(RhinoDoc.ActiveDoc, "set_color", () =>
            {
                var doc = RhinoDoc.ActiveDoc;
                if (doc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                if (string.IsNullOrEmpty(color))
                    return ResponseHelpers.ErrorResponse("color is required");

                if (!ParseHelpers.TryParseColor(color, out var parsedColor))
                    return ResponseHelpers.ErrorResponse($"Invalid color format: {color}");

                if (!ParseHelpers.TryParseGuidArray(ids, out var guids, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                var outcome = new BulkOutcome(BulkAction.SetColor);
                ModifyEach(doc, outcome, guids, attrs =>
                {
                    attrs.ColorSource = ObjectColorSource.ColorFromObject;
                    attrs.ObjectColor = parsedColor;
                });

                doc.Views.Redraw();

                return outcome.Reply(ParseHelpers.ColorToHex(parsedColor));
            }));
        }

        /// <summary>
        /// The object an id names, or null. Rhino keeps a deleted object for undo; to a caller it no
        /// longer exists. <c>FindId</c> is documented not to find one, and the check here holds that
        /// for every host version.
        /// </summary>
        internal static RhinoObject FindLive(RhinoDoc doc, Guid id)
        {
            var obj = doc.Objects.FindId(id);
            return obj == null || obj.IsDeleted ? null : obj;
        }

        /// <summary>
        /// Every live object, hidden ones included: the table's default enumeration is documented to
        /// return only normal and locked objects.
        /// </summary>
        private static IEnumerable<RhinoObject> ObjectsIncludingHidden(RhinoDoc doc) =>
            doc.Objects.GetObjectList(new ObjectEnumeratorSettings { HiddenObjects = true });

        /// <summary>Change each of these objects, found by a filter, and record what Rhino answered.</summary>
        private static void ChangeEach(BulkOutcome outcome, IEnumerable<RhinoObject> objects, Func<RhinoObject, bool> change)
        {
            var byId = objects.GroupBy(obj => obj.Id).ToDictionary(group => group.Key, group => group.First());
            outcome.Apply(byId.Keys, id => BulkOutcome.Changed(change(byId[id])));
        }

        private static void ModifyEach(RhinoDoc doc, BulkOutcome outcome, IEnumerable<Guid> ids, Action<ObjectAttributes> change)
        {
            outcome.Apply(ids, id =>
            {
                var obj = FindLive(doc, id);
                if (obj == null)
                    return BulkStep.Missing;

                var attrs = obj.Attributes.Duplicate();
                change(attrs);
                return BulkOutcome.Changed(doc.Objects.ModifyAttributes(obj, attrs, true));
            });
        }

        private string ActionBbox(string ids)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                var doc = RhinoDoc.ActiveDoc;
                if (doc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                if (!ParseHelpers.TryParseGuidArray(ids, out var guids, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                if (guids.Count == 0)
                    return ResponseHelpers.ErrorResponse("bbox needs at least one id");

                var outcome = Measure(doc, BulkAction.Bbox, guids, out var bbox);
                var center = bbox.Center;
                var size = bbox.Max - bbox.Min;

                return outcome.Reply(result: new
                {
                    min = new { x = bbox.Min.X, y = bbox.Min.Y, z = bbox.Min.Z },
                    max = new { x = bbox.Max.X, y = bbox.Max.Y, z = bbox.Max.Z },
                    center = new { x = center.X, y = center.Y, z = center.Z },
                    size = new { x = size.X, y = size.Y, z = size.Z }
                });
            });
        }

        /// <summary>The box around the objects these ids name, and which of them it does not cover.</summary>
        internal static BulkOutcome Measure(RhinoDoc doc, BulkAction action, IEnumerable<Guid> ids, out BoundingBox box)
        {
            var union = BoundingBox.Empty;
            var outcome = new BulkOutcome(action);
            outcome.Apply(ids, id =>
            {
                var obj = FindLive(doc, id);
                if (obj == null)
                    return BulkStep.Missing;

                var objBox = obj.Geometry?.GetBoundingBox(true) ?? BoundingBox.Unset;
                if (!objBox.IsValid)
                    return BulkStep.Refused;

                union.Union(objBox);
                return BulkStep.Done;
            });
            box = union;
            return outcome;
        }

        // Layer actions (ActionLayers, ActionLayerCreate, ActionLayerSet, ActionLayerDelete)
        // are in RhinoSceneTool.Layers.cs

        private string ActionHide(string ids, bool selectedOnly)
        {
            return _context.ExecuteOnUiThread(() => ToolHelpers.WithUndoRecord(RhinoDoc.ActiveDoc, "hide", () =>
            {
                var doc = RhinoDoc.ActiveDoc;
                if (doc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                if (string.IsNullOrEmpty(ids) && !selectedOnly)
                    return ResponseHelpers.ErrorResponse("Either 'ids' or 'selected=true' is required for hide action");

                if (!string.IsNullOrEmpty(ids))
                {
                    if (!ParseHelpers.TryParseGuidArray(ids, out var guids, out var error))
                        return ResponseHelpers.ErrorResponse(error);

                    var outcome = new BulkOutcome(BulkAction.Hide);
                    outcome.Apply(guids, guid =>
                    {
                        var obj = FindLive(doc, guid);
                        if (obj == null)
                            return BulkStep.Missing;
                        // Idempotent: the desired state already holds.
                        return obj.IsHidden ? BulkStep.Already : BulkOutcome.Changed(doc.Objects.Hide(guid, true));
                    });

                    doc.Views.Redraw();

                    return outcome.Reply();
                }

                var selected = doc.Objects.GetSelectedObjects(false, false).Select(obj => obj.Id).ToList();
                var selectedOutcome = new BulkOutcome(BulkAction.HideSelected);
                selectedOutcome.Apply(selected, id => BulkOutcome.Changed(doc.Objects.Hide(id, true)));

                doc.Views.Redraw();
                return selectedOutcome.Reply();
            }));
        }

        private string ActionShow(string ids, bool showAll)
        {
            return _context.ExecuteOnUiThread(() => ToolHelpers.WithUndoRecord(RhinoDoc.ActiveDoc, "show", () =>
            {
                var doc = RhinoDoc.ActiveDoc;
                if (doc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                if (string.IsNullOrEmpty(ids) && !showAll)
                    return ResponseHelpers.ErrorResponse("Either 'ids' or 'all=true' is required for show action");

                if (showAll)
                {
                    var hidden = ObjectsIncludingHidden(doc).Where(obj => obj.IsHidden).Select(obj => obj.Id).ToList();
                    var allOutcome = new BulkOutcome(BulkAction.ShowAll);
                    allOutcome.Apply(hidden, id => BulkOutcome.Changed(doc.Objects.Show(id, true)));

                    doc.Views.Redraw();
                    return allOutcome.Reply();
                }

                if (!ParseHelpers.TryParseGuidArray(ids, out var guids, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                var outcome = new BulkOutcome(BulkAction.Show);
                outcome.Apply(guids, guid =>
                {
                    var obj = FindLive(doc, guid);
                    if (obj == null)
                        return BulkStep.Missing;
                    // Idempotent: the desired state already holds.
                    return obj.IsHidden ? BulkOutcome.Changed(doc.Objects.Show(guid, true)) : BulkStep.Already;
                });

                doc.Views.Redraw();

                return outcome.Reply();
            }));
        }

        private string ActionDelete(string ids)
        {
            return _context.ExecuteOnUiThread(() => ToolHelpers.WithUndoRecord(RhinoDoc.ActiveDoc, "delete", () =>
            {
                var doc = RhinoDoc.ActiveDoc;
                if (doc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                if (!ParseHelpers.TryParseGuidArray(ids, out var guids, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                var outcome = new BulkOutcome(BulkAction.Delete);
                outcome.Apply(guids, guid => FindLive(doc, guid) == null
                    ? BulkStep.Missing
                    : BulkOutcome.Changed(doc.Objects.Delete(guid, true)));

                doc.Views.Redraw();

                return outcome.Reply();
            }));
        }

        private string ActionScript(string cmd)
        {
            if (string.IsNullOrEmpty(cmd))
                return ResponseHelpers.ErrorResponse("cmd is required");

            return _context.ExecuteOnUiThread(() =>
            {
                bool result = RhinoApp.RunScript(cmd, false);
                return JsonConvert.SerializeObject(new { success = result, cmd });
            });
        }

        /// <summary>
        /// The type and layer filters of <c>objects</c> and <c>select</c>, read before anything is
        /// listed or selected. A type that is not one of the names below, or a layer name that fits
        /// no layer or several, refuses the call: a filter that could not be read would otherwise
        /// list everything (an unread type) or nothing (an unread layer) and still say success.
        /// </summary>
        /// <param name="everything">What <c>type='all'</c> does, for the refusal's sentence.</param>
        /// <param name="typeFilter">The type, or null for every type (none given, or 'all').</param>
        /// <param name="layerIndex">The layer, or null when none was given.</param>
        /// <param name="error">The refusal; null when both filters were read.</param>
        private static bool TryReadFilters(RhinoDoc doc, string type, string layer, string everything,
            out ObjectType? typeFilter, out int? layerIndex, out string error)
        {
            typeFilter = null;
            layerIndex = null;
            error = null;

            bool all = type != null && type.Equals("all", StringComparison.OrdinalIgnoreCase);
            if (!all && !string.IsNullOrEmpty(type))
            {
                typeFilter = ParseObjectType(type);
                if (!typeFilter.HasValue)
                {
                    error = $"Unknown type filter: '{type}'. Use brep, curve, mesh, point, surface, annotation, extrusion, subd, pointcloud, hatch, light — or 'all' to {everything}";
                    return false;
                }
            }

            if (!string.IsNullOrEmpty(layer))
            {
                var found = FindLayer(doc, layer);
                if (!found.Found)
                {
                    error = found.Error;
                    return false;
                }
                layerIndex = found.Match.Index;
            }
            return true;
        }

        private static ObjectType? ParseObjectType(string type)
        {
            if (string.IsNullOrEmpty(type)) return null;
            return type.ToLowerInvariant() switch
            {
                "brep" => ObjectType.Brep,
                "curve" => ObjectType.Curve,
                "mesh" => ObjectType.Mesh,
                "point" => ObjectType.Point,
                "surface" => ObjectType.Surface,
                "annotation" => ObjectType.Annotation,
                "extrusion" => ObjectType.Extrusion,
                "subd" => ObjectType.SubD,
                "pointcloud" => ObjectType.PointSet,
                "hatch" => ObjectType.Hatch,
                "light" => ObjectType.Light,
                _ => null
            };
        }
    }
}
