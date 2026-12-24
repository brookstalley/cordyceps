using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cordyceps.Core;
using Newtonsoft.Json;
using Rhino;
using Rhino.Display;
using Rhino.DocObjects;
using Rhino.Geometry;
using Rhino.Render;

namespace Cordyceps.Tools
{
    public partial class RhinoRenderTool
    {
        // Map user-friendly slot names to internal PBR child slot names
        private static readonly Dictionary<string, string> PbrSlotMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["base-color"] = "pbr-base-color",
            ["roughness"] = "pbr-roughness",
            ["metallic"] = "pbr-metallic",
            ["bump"] = "pbr-bump",
            ["opacity"] = "pbr-opacity",
            ["emission"] = "pbr-emission",
            ["displacement"] = "pbr-displacement",
            ["ambient-occlusion"] = "pbr-ambient-occlusion",
            ["clearcoat"] = "pbr-clearcoat",
            ["clearcoat-roughness"] = "pbr-clearcoat-roughness"
        };

        #region Material Actions

        /// <summary>
        /// The render material a caller names, by id or by a name only one has (case ignored). Every
        /// by-name render-material lookup in the tools goes through here.
        /// </summary>
        internal static RhinoNameMatch<RenderMaterial> FindRenderMaterial(RhinoDoc doc, string wanted) =>
            RhinoNames.Content("material", wanted, doc.RenderMaterials, m => m.Id, m => m.Name);

        /// <summary>
        /// The material a caller names: a render material first, then, when no render material fits,
        /// a legacy material of the table, by the same rule. Exactly one of the two is set on success;
        /// the error otherwise. A name two materials share is refused, never resolved to either.
        /// The two tables are asked in turn and never pooled: a render material that is in use has
        /// an entry of the same name in the legacy table, so pooling them would make its name fit
        /// two entries, and the render material is the one the caller sees in <c>material_list</c>.
        /// </summary>
        private static string ResolveMaterial(RhinoDoc doc, string wanted, out RenderMaterial render, out Material legacy)
        {
            render = null;
            legacy = null;
            var rendered = FindRenderMaterial(doc, wanted);
            if (rendered.Found)
            {
                render = rendered.Match;
                return null;
            }
            if (rendered.Ambiguous)
                return rendered.Error;

            var table = RhinoNames.Content("material", wanted, doc.Materials.Where(m => !m.IsDeleted), m => m.Id, m => m.Name);
            if (table.Found)
            {
                legacy = table.Match;
                return null;
            }
            return table.Ambiguous ? table.Error : rendered.Error;
        }

        private string ActionMaterialList()
        {
            return _context.ExecuteOnUiThread(() =>
            {
                var rhinoDoc = RhinoDoc.ActiveDoc;
                if (rhinoDoc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                var materials = new List<object>();

                foreach (var renderMaterial in rhinoDoc.RenderMaterials)
                {
                    var pbr = renderMaterial.ConvertToPhysicallyBased(RenderTexture.TextureGeneration.Allow);

                    var materialInfo = new Dictionary<string, object>
                    {
                        ["id"] = renderMaterial.Id.ToString(),
                        ["name"] = renderMaterial.Name,
                        ["type"] = "RenderMaterial"
                    };

                    if (pbr != null)
                    {
                        materialInfo["baseColor"] = ToolHelpers.ColorToHex(pbr.BaseColor);
                        materialInfo["roughness"] = pbr.Roughness;
                        materialInfo["metallic"] = pbr.Metallic;
                        materialInfo["opacity"] = pbr.Opacity;
                        materialInfo["ior"] = pbr.OpacityIOR;
                    }

                    // Report which PBR slots have textures assigned
                    var textureSlots = new List<string>();
                    foreach (var kvp in PbrSlotMap)
                    {
                        var child = renderMaterial.FindChild(kvp.Value);
                        if (child != null)
                            textureSlots.Add(kvp.Key);
                    }
                    if (textureSlots.Count > 0)
                        materialInfo["textures"] = textureSlots;

                    materials.Add(materialInfo);
                }

                return JsonConvert.SerializeObject(new
                {
                    success = true,
                    count = materials.Count,
                    materials
                });
            });
        }

        private string ActionMaterialTexture(string name, string slot, string path, string repeat, double amount)
        {
            return _context.ExecuteOnUiThread(() => ToolHelpers.WithUndoRecord(RhinoDoc.ActiveDoc, "material_texture", () =>
            {
                var rhinoDoc = RhinoDoc.ActiveDoc;
                if (rhinoDoc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                if (string.IsNullOrEmpty(name))
                    return ResponseHelpers.ErrorResponse("name is required");

                if (string.IsNullOrEmpty(slot))
                    return ResponseHelpers.ErrorResponse("slot is required. Valid slots: " + string.Join(", ", PbrSlotMap.Keys));

                if (!PbrSlotMap.TryGetValue(slot, out var internalSlot))
                {
                    return ResponseHelpers.ErrorResponse($"Unknown slot: '{slot}'. Valid slots: {string.Join(", ", PbrSlotMap.Keys)}");
                }

                var found = FindRenderMaterial(rhinoDoc, name);
                if (!found.Found)
                    return ResponseHelpers.ErrorResponse(found.Ambiguous
                        ? found.Error
                        : $"{found.Error}. Use material_list to see available materials.");
                var renderMaterial = found.Match;

                bool isRemove = string.IsNullOrEmpty(path);

                if (!isRemove && !File.Exists(path))
                    return ResponseHelpers.ErrorResponse($"Texture file not found: {path}");

                // Parse UV repeat
                double repeatU = 1.0, repeatV = 1.0;
                if (!string.IsNullOrEmpty(repeat))
                {
                    var parts = repeat.Split(',');
                    if (parts.Length == 2 &&
                        double.TryParse(parts[0].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ru) &&
                        double.TryParse(parts[1].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var rv))
                    {
                        repeatU = ru;
                        repeatV = rv;
                    }
                    else
                    {
                        return ResponseHelpers.ErrorResponse($"Invalid repeat format: '{repeat}'. Expected 'u,v' (e.g., '4,4')");
                    }
                }

                // Clamp amount to 0-100
                amount = Math.Max(0, Math.Min(100, amount));

                try
                {
                    renderMaterial.BeginChange(RenderContent.ChangeContexts.Program);

                    if (isRemove)
                    {
                        // Remove the texture from this slot
                        renderMaterial.SetChild(null, internalSlot);
                        renderMaterial.SetChildSlotOn(internalSlot, false, RenderContent.ChangeContexts.Program);
                        renderMaterial.EndChange();

                        return JsonConvert.SerializeObject(new
                        {
                            success = true,
                            material = renderMaterial.Name,
                            slot,
                            removed = true
                        });
                    }

                    // Create a bitmap texture
                    var bmtex = RenderContentType.NewContentFromTypeId(ContentUuids.BitmapTextureType) as RenderTexture;
                    if (bmtex == null)
                    {
                        renderMaterial.EndChange();
                        return ResponseHelpers.ErrorResponse("Failed to create bitmap texture");
                    }

                    bmtex.BeginChange(RenderContent.ChangeContexts.Program);
                    bmtex.SetParameter("filename", path);

                    // Apply UV repeat
                    if (repeatU != 1.0 || repeatV != 1.0)
                    {
                        bmtex.SetRepeat(new Vector3d(repeatU, repeatV, 1.0), RenderContent.ChangeContexts.Program);
                    }

                    bmtex.EndChange();

                    // Assign the texture to the material slot
                    renderMaterial.SetChild(bmtex, internalSlot);
                    renderMaterial.SetChildSlotOn(internalSlot, true, RenderContent.ChangeContexts.Program);
                    renderMaterial.SetChildSlotAmount(internalSlot, amount, RenderContent.ChangeContexts.Program);
                    renderMaterial.EndChange();

                    return JsonConvert.SerializeObject(new
                    {
                        success = true,
                        material = renderMaterial.Name,
                        slot,
                        path,
                        repeat = $"{repeatU},{repeatV}",
                        amount
                    });
                }
                catch (Exception ex)
                {
                    try { renderMaterial.EndChange(); }
                    catch (Exception endEx) { DebugLog.Debug($"EndChange during texture-error cleanup failed: {endEx.Message}"); }
                    return ResponseHelpers.ErrorResponse($"Failed to set texture: {ex.Message}");
                }
            }));
        }

        private string ActionMaterialLibrary()
        {
            var types = BuiltInMaterialTypes.Select(kvp => new
            {
                name = kvp.Key,
                guid = kvp.Value.ToString(),
                description = GetMaterialTypeDescription(kvp.Key)
            }).ToList();

            return JsonConvert.SerializeObject(new
            {
                success = true,
                count = types.Count,
                types,
                usage = "Use action='material_instantiate', type='<type>' to create"
            });
        }

        private static string GetMaterialTypeDescription(string typeName)
        {
            return typeName switch
            {
                "Metal" => "Metallic materials (gold, copper, silver, aluminum)",
                "Glass" => "Transparent with refraction (ior=1.5)",
                "Plastic" => "Non-metallic with varying glossiness",
                "Paint" => "Painted surface with color and sheen",
                "Gem" => "Gemstone materials with dispersion",
                "Plaster" => "Matte diffuse (concrete, stone)",
                "Picture" => "Image-based materials",
                "PhysicallyBased" => "Full PBR material",
                "Blend" => "Blend between two materials",
                "DoubleSided" => "Different materials front/back",
                "Emission" => "Light-emitting materials",
                _ => "Material type"
            };
        }

        private string ActionMaterialInstantiate(string type, string name, string color)
        {
            return _context.ExecuteOnUiThread(() => ToolHelpers.WithUndoRecord(RhinoDoc.ActiveDoc, "material_instantiate", () =>
            {
                var rhinoDoc = RhinoDoc.ActiveDoc;
                if (rhinoDoc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                if (string.IsNullOrEmpty(type))
                    return ResponseHelpers.ErrorResponse("type is required. Use action='material_library' to see types.");

                if (!BuiltInMaterialTypes.TryGetValue(type, out var typeGuid))
                {
                    var availableTypes = string.Join(", ", BuiltInMaterialTypes.Keys);
                    return ResponseHelpers.ErrorResponse($"Unknown type: '{type}'. Available: {availableTypes}");
                }

                // Parsed before anything is looked up or created, so a color that does not parse
                // is never read as "no color".
                if (!ParseHelpers.TryParseOptionalColor(color, out var parsedColor, out var colorError))
                    return ResponseHelpers.ErrorResponse(colorError);

                var materialName = !string.IsNullOrEmpty(name) ? name : $"{type} Material";

                var already = RhinoNames.ExistingContent("material", materialName, rhinoDoc.RenderMaterials, m => m.Id, m => m.Name);
                if (already.Ambiguous)
                    return ResponseHelpers.ErrorResponse(already.Error);
                if (already.Match is { } existing)
                {
                    return JsonConvert.SerializeObject(new
                    {
                        success = true,
                        created = false,
                        alreadyExists = true,
                        id = existing.Id.ToString(),
                        name = existing.Name,
                        type
                    });
                }

                try
                {
                    var renderMaterial = RenderContentType.NewContentFromTypeId(typeGuid) as RenderMaterial;
                    if (renderMaterial == null)
                        return ResponseHelpers.ErrorResponse($"Failed to create material of type '{type}'");

                    renderMaterial.BeginChange(RenderContent.ChangeContexts.Program);
                    renderMaterial.Name = materialName;

                    bool colorDropped = false;
                    if (parsedColor is { } baseColor)
                    {
                        var color4f = Color4f.FromArgb(1, baseColor.R / 255f, baseColor.G / 255f, baseColor.B / 255f);
                        colorDropped = !MaterialColor.TryApply(
                            paramName => renderMaterial.SetParameter(paramName, color4f),
                            (paramName, ex) => DebugLog.Debug($"SetParameter('{paramName}') failed: {ex.Message}"));
                        if (colorDropped)
                            DebugLog.Warn($"material_instantiate: type '{type}' accepted no color parameter; '{color}' not applied");
                    }

                    renderMaterial.EndChange();
                    rhinoDoc.RenderMaterials.Add(renderMaterial);

                    return JsonConvert.SerializeObject(new
                    {
                        success = true,
                        created = true,
                        id = renderMaterial.Id.ToString(),
                        name = renderMaterial.Name,
                        type,
                        typeGuid = typeGuid.ToString(),
                        notApplied = colorDropped ? new[] { "color" } : null,
                        note = colorDropped ? MaterialColor.NotAppliedNote : null
                    });
                }
                catch (Exception ex)
                {
                    return ResponseHelpers.ErrorResponse($"Failed to instantiate material: {ex.Message}");
                }
            }));
        }

        private string ActionMaterialCreate(string name, string color, double roughness, double metallic, double transparency, string emission, double ior)
        {
            return _context.ExecuteOnUiThread(() => ToolHelpers.WithUndoRecord(RhinoDoc.ActiveDoc, "material_create", () =>
            {
                var rhinoDoc = RhinoDoc.ActiveDoc;
                if (rhinoDoc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                if (!ParseHelpers.TryParseColor(color, out var baseColor))
                    return ResponseHelpers.ErrorResponse($"Invalid color format: {color}");

                // The message names the argument: this action takes two colors.
                if (!ParseHelpers.TryParseOptionalColor(emission, out var emissionColor, out var emissionError))
                    return ResponseHelpers.ErrorResponse($"{emissionError} (emission)");

                var already = RhinoNames.ExistingContent("material", name, rhinoDoc.RenderMaterials, m => m.Id, m => m.Name);
                if (already.Ambiguous)
                    return ResponseHelpers.ErrorResponse(already.Error);
                if (already.Match is { } existing)
                {
                    return JsonConvert.SerializeObject(new
                    {
                        success = true,
                        created = false,
                        alreadyExists = true,
                        id = existing.Id.ToString(),
                        name = existing.Name
                    });
                }

                roughness = Math.Max(0, Math.Min(1, roughness));
                metallic = Math.Max(0, Math.Min(1, metallic));
                transparency = Math.Max(0, Math.Min(1, transparency));
                ior = Math.Max(1, Math.Min(3, ior));

                var basicMaterial = new Material
                {
                    Name = name,
                    DiffuseColor = baseColor,
                    Transparency = transparency,
                    Reflectivity = metallic * 0.5,
                    IndexOfRefraction = ior
                };

                // Set the PBR parameters on the Rhino.DocObjects.Material BEFORE creating the
                // document RenderMaterial. The previous approach called
                // RenderMaterial.ConvertToPhysicallyBased(), which returns a DETACHED converted
                // copy — setting PBR values on it never reached the material added to the doc,
                // so roughness/metallic/emission/opacity were silently discarded.
                var notApplied = new List<string>();
                // Which PBR params did the caller actually provide? (Detected as differs-from-
                // default: roughness=0.5, metallic=0, transparency=0 -> opacity, ior=1.0,
                // emission given.) Fallback paths report only these in notApplied instead of
                // unconditionally listing every PBR param the caller may never have passed.
                var providedPbrParams = new List<string>();
                if (roughness != 0.5) providedPbrParams.Add("roughness");
                if (metallic != 0) providedPbrParams.Add("metallic");
                if (emissionColor.HasValue) providedPbrParams.Add("emission");
                if (transparency != 0 || ior != 1.0) providedPbrParams.Add("opacity");
                RenderMaterial renderMaterial;
                try
                {
                    basicMaterial.ToPhysicallyBased(); // in-place conversion (RhinoCommon 7.0+)
                    var pbr = basicMaterial.PhysicallyBased;
                    if (pbr != null)
                    {
                        pbr.BaseColor = Color4f.FromArgb(1, baseColor.R / 255f, baseColor.G / 255f, baseColor.B / 255f);
                        pbr.Roughness = roughness;
                        pbr.Metallic = metallic;
                        pbr.Opacity = 1.0 - transparency;
                        pbr.OpacityIOR = ior;

                        if (emissionColor is { } glow)
                            pbr.Emission = Color4f.FromArgb(1, glow.R / 255f, glow.G / 255f, glow.B / 255f);

                        pbr.SynchronizeLegacyMaterial();
                    }
                    else
                    {
                        notApplied.AddRange(providedPbrParams);
                        DebugLog.Warn("material_create: PhysicallyBased accessor unavailable after ToPhysicallyBased(); PBR params not applied");
                    }

                    // FromMaterial creates a Physically Based render material when
                    // material.IsPhysicallyBased is true, carrying the PBR values into the doc.
                    renderMaterial = RenderMaterial.FromMaterial(basicMaterial, rhinoDoc);
                }
                catch (Exception ex)
                {
                    DebugLog.Warn($"material_create: PBR conversion failed, falling back to basic material: {ex.Message}");
                    notApplied.Clear(); // may already hold the provided params; list each once
                    notApplied.AddRange(providedPbrParams);
                    renderMaterial = null;
                }

                if (renderMaterial == null)
                    renderMaterial = RenderMaterial.CreateBasicMaterial(basicMaterial, rhinoDoc);
                if (renderMaterial == null)
                    return ResponseHelpers.ErrorResponse($"Failed to create render material '{name}'");

                renderMaterial.Name = name;
                rhinoDoc.RenderMaterials.Add(renderMaterial);

                return JsonConvert.SerializeObject(new
                {
                    success = true,
                    created = true,
                    id = renderMaterial.Id.ToString(),
                    name = renderMaterial.Name,
                    color = ParseHelpers.ColorToHex(baseColor),
                    roughness,
                    metallic,
                    transparency,
                    ior,
                    notApplied = notApplied.Count > 0 ? notApplied : null,
                    note = notApplied.Count > 0
                        ? "Some PBR parameters could not be applied through the SDK; the listed values were dropped."
                        : null
                });
            }));
        }

        private string ActionMaterialApply(string objectIds, string material)
        {
            return _context.ExecuteOnUiThread(() => ToolHelpers.WithUndoRecord(RhinoDoc.ActiveDoc, "material_apply", () =>
            {
                var rhinoDoc = RhinoDoc.ActiveDoc;
                if (rhinoDoc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                if (!ParseHelpers.TryParseGuidArray(objectIds, out var guids, out var parseError))
                    return ResponseHelpers.ErrorResponse(parseError);

                // A material is named by id or name, never by table index: a name that reads as a
                // number is a name.
                var materialError = ResolveMaterial(rhinoDoc, material, out var renderMaterial, out var legacyMaterial);
                if (materialError != null)
                    return ResponseHelpers.ErrorResponse(materialError);

                var outcome = new BulkOutcome(BulkAction.MaterialApply);
                outcome.Apply(guids, guid =>
                {
                    var obj = RhinoSceneTool.FindLive(rhinoDoc, guid);
                    if (obj == null)
                        return BulkStep.Missing;

                    var attrs = obj.Attributes.Duplicate();
                    attrs.MaterialSource = ObjectMaterialSource.MaterialFromObject;

                    if (renderMaterial != null)
                        attrs.RenderMaterial = renderMaterial;
                    else
                        attrs.MaterialIndex = legacyMaterial.Index;

                    return BulkOutcome.Changed(rhinoDoc.Objects.ModifyAttributes(obj, attrs, true));
                });

                rhinoDoc.Views.Redraw();

                return outcome.Reply(renderMaterial?.Name ?? legacyMaterial.Name);
            }));
        }

        private string ActionMaterialDelete(string name)
        {
            return _context.ExecuteOnUiThread(() => ToolHelpers.WithUndoRecord(RhinoDoc.ActiveDoc, "material_delete", () =>
            {
                var rhinoDoc = RhinoDoc.ActiveDoc;
                if (rhinoDoc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                var materialError = ResolveMaterial(rhinoDoc, name, out var renderMaterial, out var legacyMaterial);
                if (materialError != null)
                    return ResponseHelpers.ErrorResponse(materialError);

                if (renderMaterial != null)
                {
                    var materialName = renderMaterial.Name;
                    var materialId = renderMaterial.Id.ToString();
                    if (!rhinoDoc.RenderMaterials.Remove(renderMaterial))
                        return ResponseHelpers.ErrorResponse($"Failed to delete material '{materialName}' — it may be in use by objects or layers; unassign it first");
                    return JsonConvert.SerializeObject(new { success = true, name = materialName, id = materialId, deleted = true });
                }

                var legacyName = legacyMaterial.Name;
                var legacyId = legacyMaterial.Id.ToString();
                if (!rhinoDoc.Materials.DeleteAt(legacyMaterial.Index))
                    return ResponseHelpers.ErrorResponse($"Failed to delete legacy material '{legacyName}' — it may be in use by objects or layers; unassign it first");
                return JsonConvert.SerializeObject(new { success = true, name = legacyName, id = legacyId, deleted = true });
            }));
        }

        #endregion

        #region Environment Actions

        /// <summary>
        /// The render environment a caller names, by id or by a name only one has (case ignored).
        /// Every by-name environment lookup in the tools goes through here.
        /// </summary>
        internal static RhinoNameMatch<RenderEnvironment> FindEnvironment(RhinoDoc doc, string wanted) =>
            RhinoNames.Content("environment", wanted, doc.RenderEnvironments, e => e.Id, e => e.Name);

        private string ActionEnvList()
        {
            return _context.ExecuteOnUiThread(() =>
            {
                var rhinoDoc = RhinoDoc.ActiveDoc;
                if (rhinoDoc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                var environments = new List<object>();

                foreach (var env in rhinoDoc.RenderEnvironments)
                {
                    var simEnv = env.SimulateEnvironment(true);
                    var envInfo = new Dictionary<string, object>
                    {
                        ["id"] = env.Id.ToString(),
                        ["name"] = env.Name,
                        ["typeName"] = env.TypeName
                    };

                    if (simEnv != null)
                        envInfo["backgroundColor"] = ParseHelpers.ColorToHex(simEnv.BackgroundColor);

                    environments.Add(envInfo);
                }

                return JsonConvert.SerializeObject(new
                {
                    success = true,
                    count = environments.Count,
                    environments
                });
            });
        }

        private string ActionEnvCurrent()
        {
            return _context.ExecuteOnUiThread(() =>
            {
                var rhinoDoc = RhinoDoc.ActiveDoc;
                if (rhinoDoc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                var rs = rhinoDoc.RenderSettings;

                object GetEnvInfo(RenderSettings.EnvironmentUsage usage)
                {
                    var env = rs.RenderEnvironment(usage, RenderSettings.EnvironmentPurpose.Standard);
                    if (env == null) return null;
                    return new { id = env.Id.ToString(), name = env.Name };
                }

                return JsonConvert.SerializeObject(new
                {
                    success = true,
                    background = GetEnvInfo(RenderSettings.EnvironmentUsage.Background),
                    lighting = GetEnvInfo(RenderSettings.EnvironmentUsage.Skylighting),
                    reflection = GetEnvInfo(RenderSettings.EnvironmentUsage.Reflection)
                });
            });
        }

        private string ActionEnvSet(string environment, string usage)
        {
            return _context.ExecuteOnUiThread(() => ToolHelpers.WithUndoRecord(RhinoDoc.ActiveDoc, "env_set", () =>
            {
                var rhinoDoc = RhinoDoc.ActiveDoc;
                if (rhinoDoc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                var foundEnv = FindEnvironment(rhinoDoc, environment);
                if (!foundEnv.Found)
                {
                    if (foundEnv.Ambiguous)
                        return ResponseHelpers.ErrorResponse(foundEnv.Error);
                    var available = string.Join(", ", rhinoDoc.RenderEnvironments.Select(e => e.Name));
                    return ResponseHelpers.ErrorResponse($"{foundEnv.Error}. Available: {available}");
                }
                var targetEnv = foundEnv.Match;

                var rs = rhinoDoc.RenderSettings;
                var modified = new List<string>();

                usage = usage?.ToLowerInvariant() ?? "all";

                switch (usage)
                {
                    case "background":
                        rs.SetRenderEnvironment(RenderSettings.EnvironmentUsage.Background, targetEnv);
                        modified.Add("background");
                        break;
                    case "lighting":
                        rs.SetRenderEnvironment(RenderSettings.EnvironmentUsage.Skylighting, targetEnv);
                        rs.SetRenderEnvironmentOverride(RenderSettings.EnvironmentUsage.Skylighting, true);
                        modified.Add("lighting");
                        break;
                    case "reflection":
                        rs.SetRenderEnvironment(RenderSettings.EnvironmentUsage.Reflection, targetEnv);
                        rs.SetRenderEnvironmentOverride(RenderSettings.EnvironmentUsage.Reflection, true);
                        modified.Add("reflection");
                        break;
                    case "all":
                        rs.SetRenderEnvironment(RenderSettings.EnvironmentUsage.Background, targetEnv);
                        rs.SetRenderEnvironment(RenderSettings.EnvironmentUsage.Skylighting, targetEnv);
                        rs.SetRenderEnvironment(RenderSettings.EnvironmentUsage.Reflection, targetEnv);
                        rs.SetRenderEnvironmentOverride(RenderSettings.EnvironmentUsage.Skylighting, true);
                        rs.SetRenderEnvironmentOverride(RenderSettings.EnvironmentUsage.Reflection, true);
                        modified.AddRange(new[] { "background", "lighting", "reflection" });
                        break;
                    default:
                        return ResponseHelpers.ErrorResponse($"Invalid usage: {usage}. Use 'background', 'lighting', 'reflection', or 'all'");
                }

                rhinoDoc.Views.Redraw();

                return JsonConvert.SerializeObject(new
                {
                    success = true,
                    environment = targetEnv.Name,
                    environmentId = targetEnv.Id.ToString(),
                    modified
                });
            }));
        }

        private string ActionEnvCreate(string name, string color)
        {
            return _context.ExecuteOnUiThread(() => ToolHelpers.WithUndoRecord(RhinoDoc.ActiveDoc, "env_create", () =>
            {
                var rhinoDoc = RhinoDoc.ActiveDoc;
                if (rhinoDoc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                if (!ParseHelpers.TryParseColor(color, out var bgColor))
                    return ResponseHelpers.ErrorResponse($"Invalid color format: {color}");

                var already = RhinoNames.ExistingContent("environment", name, rhinoDoc.RenderEnvironments, e => e.Id, e => e.Name);
                if (already.Ambiguous)
                    return ResponseHelpers.ErrorResponse(already.Error);
                if (already.Match is { } existing)
                {
                    return JsonConvert.SerializeObject(new
                    {
                        success = true,
                        created = false,
                        alreadyExists = true,
                        id = existing.Id.ToString(),
                        name = existing.Name
                    });
                }

                var simEnv = new SimulatedEnvironment();
                simEnv.BackgroundColor = bgColor;

                var renderEnv = RenderEnvironment.NewBasicEnvironment(simEnv, rhinoDoc);
                if (renderEnv == null)
                    return ResponseHelpers.ErrorResponse("Failed to create environment");

                renderEnv.Name = name;
                rhinoDoc.RenderEnvironments.Add(renderEnv);

                return JsonConvert.SerializeObject(new
                {
                    success = true,
                    created = true,
                    id = renderEnv.Id.ToString(),
                    name = renderEnv.Name,
                    color = ParseHelpers.ColorToHex(bgColor)
                });
            }));
        }

        private string ActionEnvDelete(string name)
        {
            return _context.ExecuteOnUiThread(() => ToolHelpers.WithUndoRecord(RhinoDoc.ActiveDoc, "env_delete", () =>
            {
                var rhinoDoc = RhinoDoc.ActiveDoc;
                if (rhinoDoc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                var found = FindEnvironment(rhinoDoc, name);
                if (!found.Found)
                    return ResponseHelpers.ErrorResponse(found.Error);

                var env = found.Match;
                var envName = env.Name;
                var envId = env.Id.ToString();
                var deleted = rhinoDoc.RenderEnvironments.Remove(env);
                if (!deleted)
                    return ResponseHelpers.ErrorResponse($"Failed to delete environment '{envName}' — it may be in use (e.g. assigned as background, skylight, or reflection environment)");

                return JsonConvert.SerializeObject(new { success = true, name = envName, id = envId, deleted = true });
            }));
        }

        #endregion
    }
}
