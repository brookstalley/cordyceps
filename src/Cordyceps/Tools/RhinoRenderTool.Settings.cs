using System;
using System.Collections.Generic;
using System.Linq;
using Cordyceps.Core;
using Newtonsoft.Json;
using Rhino;
using Rhino.Display;
using Rhino.Render;

namespace Cordyceps.Tools
{
    // Each of these actions reads and checks every argument (Core/RenderSettingsInputs.cs) and
    // resolves every name before it opens the undo record, because every RhinoCommon setter used
    // here writes through to the document at once: RenderSettings, GroundPlane, Skylight and Sun
    // each commit through RhinoDoc.RenderSettings' setter on every property set. A refusal
    // therefore returns before anything is written. A call that only reads opens no undo record.
    public partial class RhinoRenderTool
    {
        #region Settings Actions

        private string ActionSettings(string style, string colorTop, string colorBottom, bool? transparent)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                var rhinoDoc = RhinoDoc.ActiveDoc;
                if (rhinoDoc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                if (!BackgroundSettings.TryParse(style, colorTop, colorBottom, transparent, out var wanted, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                var modified = new List<string>();
                if (wanted.ChangesAnything)
                {
                    ToolHelpers.WithUndoRecord(rhinoDoc, "settings", () =>
                    {
                        var target = rhinoDoc.RenderSettings;
                        if (wanted.Style.HasValue)
                        {
                            target.BackgroundStyle = ToRhinoBackgroundStyle(wanted.Style.Value);
                            modified.Add("style");
                        }
                        if (wanted.ColorTop.HasValue)
                        {
                            target.BackgroundColorTop = wanted.ColorTop.Value;
                            modified.Add("colorTop");
                        }
                        if (wanted.ColorBottom.HasValue)
                        {
                            target.BackgroundColorBottom = wanted.ColorBottom.Value;
                            modified.Add("colorBottom");
                        }
                        if (wanted.Transparent.HasValue)
                        {
                            target.TransparentBackground = wanted.Transparent.Value;
                            modified.Add("transparent");
                        }
                        return null;
                    });
                    rhinoDoc.Views.Redraw();
                }

                var rs = rhinoDoc.RenderSettings;
                return JsonConvert.SerializeObject(new
                {
                    success = true,
                    backgroundStyle = rs.BackgroundStyle.ToString(),
                    colorTop = ParseHelpers.ColorToHex(rs.BackgroundColorTop),
                    colorBottom = ParseHelpers.ColorToHex(rs.BackgroundColorBottom),
                    transparentBackground = rs.TransparentBackground,
                    modified
                });
            });
        }

        private static BackgroundStyle ToRhinoBackgroundStyle(BackgroundChoice choice) => choice switch
        {
            BackgroundChoice.SolidColor => BackgroundStyle.SolidColor,
            BackgroundChoice.Gradient => BackgroundStyle.Gradient,
            BackgroundChoice.Environment => BackgroundStyle.Environment,
            _ => throw new ArgumentOutOfRangeException(nameof(choice), choice, null)
        };

        private string ActionGround(bool? enabled, double altitude, bool? autoAltitude, bool? shadowOnly, string material)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                var rhinoDoc = RhinoDoc.ActiveDoc;
                if (rhinoDoc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                if (!GroundSettings.TryParse(enabled, altitude, autoAltitude, shadowOnly, material, out var wanted, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                RenderMaterial groundMaterial = null;
                if (wanted.Material != null)
                {
                    groundMaterial = FindGroundMaterial(rhinoDoc, wanted.Material);
                    if (groundMaterial == null)
                        return ResponseHelpers.ErrorResponse($"Material '{wanted.Material}' not found");
                }

                var modified = new List<string>();
                if (wanted.ChangesAnything)
                {
                    ToolHelpers.WithUndoRecord(rhinoDoc, "ground", () =>
                    {
                        var gp = rhinoDoc.RenderSettings.GroundPlane;
                        if (wanted.Enabled.HasValue)
                        {
                            gp.Enabled = wanted.Enabled.Value;
                            modified.Add("groundEnabled");
                        }
                        if (wanted.Altitude.HasValue)
                        {
                            gp.Altitude = wanted.Altitude.Value;
                            modified.Add("groundAltitude");
                        }
                        if (wanted.AutoAltitude.HasValue)
                        {
                            gp.AutoAltitude = wanted.AutoAltitude.Value;
                            modified.Add("autoAltitude");
                        }
                        if (wanted.ShadowOnly.HasValue)
                        {
                            gp.ShadowOnly = wanted.ShadowOnly.Value;
                            modified.Add("shadowOnly");
                        }
                        if (groundMaterial != null)
                        {
                            gp.MaterialInstanceId = groundMaterial.Id;
                            modified.Add("material");
                        }
                        return null;
                    });
                    rhinoDoc.Views.Redraw();
                }

                var now = rhinoDoc.RenderSettings.GroundPlane;
                return JsonConvert.SerializeObject(new
                {
                    success = true,
                    enabled = now.Enabled,
                    altitude = now.Altitude,
                    autoAltitude = now.AutoAltitude,
                    shadowOnly = now.ShadowOnly,
                    modified
                });
            });
        }

        /// <summary>The render material <c>ground</c> puts on the ground plane, or null when none fits.</summary>
        private static RenderMaterial FindGroundMaterial(RhinoDoc rhinoDoc, string name)
        {
            return rhinoDoc.RenderMaterials.FirstOrDefault(m =>
                m.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        }

        private string ActionSun(bool? enabled, double azimuth, double altitude, double intensity, double latitude, double longitude, string dateTime)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                var rhinoDoc = RhinoDoc.ActiveDoc;
                if (rhinoDoc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                if (!SunSettings.TryParse(enabled, azimuth, altitude, intensity, latitude, longitude, dateTime, out var wanted, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                var modified = new List<string>();
                if (wanted.ChangesAnything)
                {
                    ToolHelpers.WithUndoRecord(rhinoDoc, "sun", () =>
                    {
                        var sun = rhinoDoc.Lights.Sun;
                        if (wanted.Enabled.HasValue)
                        {
                            sun.Enabled = wanted.Enabled.Value;
                            modified.Add("sunEnabled");
                        }
                        if (wanted.Intensity.HasValue)
                        {
                            sun.Intensity = wanted.Intensity.Value;
                            modified.Add("intensity");
                        }

                        if (wanted.SetsPosition)
                        {
                            // Both are written together; the one not given keeps its present value.
                            double az = wanted.Azimuth ?? sun.Azimuth;
                            double alt = wanted.Altitude ?? sun.Altitude;
                            sun.ManualControlOn = true;
                            sun.Azimuth = az;
                            sun.Altitude = alt;
                            if (wanted.Azimuth.HasValue) modified.Add("azimuth");
                            if (wanted.Altitude.HasValue) modified.Add("sunAltitude");
                            modified.Add("manualControl");
                        }
                        else if (wanted.WantsComputedPosition && sun.ManualControlOn)
                        {
                            // Latitude, longitude and date drive the sun only while manual control is
                            // off; given without a position, they would otherwise change nothing.
                            sun.ManualControlOn = false;
                            modified.Add("manualControl");
                        }

                        if (wanted.Latitude.HasValue)
                        {
                            sun.Latitude = wanted.Latitude.Value;
                            modified.Add("latitude");
                        }
                        if (wanted.Longitude.HasValue)
                        {
                            sun.Longitude = wanted.Longitude.Value;
                            modified.Add("longitude");
                        }
                        if (wanted.DateTime.HasValue)
                        {
                            sun.SetDateTime(wanted.DateTime.Value, DateTimeKind.Local);
                            modified.Add("dateTime");
                        }
                        return null;
                    });
                    rhinoDoc.Views.Redraw();
                }

                var now = rhinoDoc.Lights.Sun;
                return JsonConvert.SerializeObject(new
                {
                    success = true,
                    enabled = now.Enabled,
                    manualControl = now.ManualControlOn,
                    mode = now.ManualControlOn ? "manual" : "computed",
                    azimuth = now.Azimuth,
                    altitude = now.Altitude,
                    intensity = now.Intensity,
                    modified
                });
            });
        }

        private string ActionSkylight(bool? enabled, double shadowIntensity, string customEnvironment)
        {
            return _context.ExecuteOnUiThread(() =>
            {
                var rhinoDoc = RhinoDoc.ActiveDoc;
                if (rhinoDoc == null)
                    return ResponseHelpers.ErrorResponse("No active Rhino document");

                if (!SkylightSettings.TryParse(enabled, shadowIntensity, customEnvironment, out var wanted, out var error))
                    return ResponseHelpers.ErrorResponse(error);

                RenderEnvironment skylightEnvironment = null;
                if (wanted.CustomEnvironment != null)
                {
                    skylightEnvironment = FindSkylightEnvironment(rhinoDoc, wanted.CustomEnvironment);
                    if (skylightEnvironment == null)
                        return ResponseHelpers.ErrorResponse($"Environment '{wanted.CustomEnvironment}' not found");
                }

                var modified = new List<string>();
                if (wanted.ChangesAnything)
                {
                    ToolHelpers.WithUndoRecord(rhinoDoc, "skylight", () =>
                    {
                        var rs = rhinoDoc.RenderSettings;
                        var skylight = rs.Skylight;
                        if (wanted.Enabled.HasValue)
                        {
                            skylight.Enabled = wanted.Enabled.Value;
                            modified.Add("skylightEnabled");
                        }
                        if (wanted.ShadowIntensity.HasValue)
                        {
                            skylight.ShadowIntensity = wanted.ShadowIntensity.Value;
                            modified.Add("shadowIntensity");
                        }
                        if (skylightEnvironment != null)
                        {
                            rs.SetRenderEnvironment(RenderSettings.EnvironmentUsage.Skylighting, skylightEnvironment);
                            rs.SetRenderEnvironmentOverride(RenderSettings.EnvironmentUsage.Skylighting, true);
                            modified.Add("customEnvironment");
                        }
                        return null;
                    });
                    rhinoDoc.Views.Redraw();
                }

                var nowSettings = rhinoDoc.RenderSettings;
                var nowSkylight = nowSettings.Skylight;
                return JsonConvert.SerializeObject(new
                {
                    success = true,
                    enabled = nowSkylight.Enabled,
                    shadowIntensity = nowSkylight.ShadowIntensity,
                    customEnvironmentOn = nowSettings.RenderEnvironmentOverride(RenderSettings.EnvironmentUsage.Skylighting),
                    modified
                });
            });
        }

        /// <summary>The render environment <c>skylight</c> lights the scene with, or null when none fits.</summary>
        private static RenderEnvironment FindSkylightEnvironment(RhinoDoc rhinoDoc, string name)
        {
            return rhinoDoc.RenderEnvironments.FirstOrDefault(e =>
                e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        }

        #endregion
    }
}
