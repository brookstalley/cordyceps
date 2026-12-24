using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using static System.FormattableString;

namespace Cordyceps.Core
{
    // The values of one rhino_render settings, ground, sun or skylight call, read together so that
    // a bad one refuses the call before any other has been written. Each Rhino setter writes
    // through to the document on its own, so nothing can be checked once the first one has run.
    // Null (or NaN for a number) means the value was not given. Every bad value is named in the
    // one refusal, so a caller can correct them all in a single retry.

    /// <summary>The background style <c>settings</c> accepts, before it is mapped to Rhino's enum.</summary>
    public enum BackgroundChoice
    {
        SolidColor,
        Gradient,
        Environment
    }

    /// <summary>The values of one <c>settings</c> call.</summary>
    public sealed class BackgroundSettings
    {
        private BackgroundSettings(BackgroundChoice? style, Color? colorTop, Color? colorBottom, bool? transparent)
        {
            Style = style;
            ColorTop = colorTop;
            ColorBottom = colorBottom;
            Transparent = transparent;
        }

        public BackgroundChoice? Style { get; }
        public Color? ColorTop { get; }
        public Color? ColorBottom { get; }
        public bool? Transparent { get; }

        /// <summary>True when the call writes something; false for a read.</summary>
        public bool ChangesAnything => Style.HasValue || ColorTop.HasValue || ColorBottom.HasValue || Transparent.HasValue;

        public static bool TryParse(string style, string colorTop, string colorBottom, bool? transparent,
            out BackgroundSettings settings, out string error)
        {
            settings = null;
            var errors = new List<string>();

            BackgroundChoice? parsedStyle = null;
            if (!string.IsNullOrEmpty(style))
            {
                switch (style.Trim().ToLowerInvariant())
                {
                    case "solid": case "solidcolor": parsedStyle = BackgroundChoice.SolidColor; break;
                    case "gradient": parsedStyle = BackgroundChoice.Gradient; break;
                    case "environment": parsedStyle = BackgroundChoice.Environment; break;
                    default: errors.Add($"Invalid style: {style}. Use 'solid', 'gradient', or 'environment'."); break;
                }
            }

            var top = RenderInputChecks.Color("colorTop", colorTop, errors);
            var bottom = RenderInputChecks.Color("colorBottom", colorBottom, errors);

            if (!RenderInputChecks.Done(errors, out error))
                return false;
            settings = new BackgroundSettings(parsedStyle, top, bottom, transparent);
            return true;
        }
    }

    /// <summary>The values of one <c>ground</c> call. The material is a name; the tool resolves it.</summary>
    public sealed class GroundSettings
    {
        private GroundSettings(bool? enabled, double? altitude, bool? autoAltitude, bool? shadowOnly, string material)
        {
            Enabled = enabled;
            Altitude = altitude;
            AutoAltitude = autoAltitude;
            ShadowOnly = shadowOnly;
            Material = material;
        }

        public bool? Enabled { get; }
        public double? Altitude { get; }
        public bool? AutoAltitude { get; }
        public bool? ShadowOnly { get; }
        /// <summary>The ground material's name, or null when not given.</summary>
        public string Material { get; }

        public bool ChangesAnything => Enabled.HasValue || Altitude.HasValue || AutoAltitude.HasValue
            || ShadowOnly.HasValue || Material != null;

        public static bool TryParse(bool? enabled, double altitude, bool? autoAltitude, bool? shadowOnly, string material,
            out GroundSettings settings, out string error)
        {
            settings = null;
            var errors = new List<string>();
            var parsedAltitude = RenderInputChecks.Finite("groundAltitude", altitude, errors);
            if (!RenderInputChecks.Done(errors, out error))
                return false;
            settings = new GroundSettings(enabled, parsedAltitude, autoAltitude, shadowOnly,
                string.IsNullOrEmpty(material) ? null : material);
            return true;
        }
    }

    /// <summary>The values of one <c>sun</c> call, and which of the sun's two modes it asks for.</summary>
    public sealed class SunSettings
    {
        private SunSettings(bool? enabled, double? intensity, double? azimuth, double? altitude,
            double? latitude, double? longitude, DateTime? dateTime)
        {
            Enabled = enabled;
            Intensity = intensity;
            Azimuth = azimuth;
            Altitude = altitude;
            Latitude = latitude;
            Longitude = longitude;
            DateTime = dateTime;
        }

        public bool? Enabled { get; }
        public double? Intensity { get; }
        public double? Azimuth { get; }
        public double? Altitude { get; }
        public double? Latitude { get; }
        public double? Longitude { get; }
        public DateTime? DateTime { get; }

        /// <summary>
        /// Azimuth or altitude is given: the sun goes to manual control and both are written
        /// together, the one not given keeping its present value.
        /// </summary>
        public bool SetsPosition => Azimuth.HasValue || Altitude.HasValue;

        /// <summary>
        /// Latitude, longitude or date is given without a position: the caller wants the computed
        /// position, which those values only drive while manual control is off.
        /// </summary>
        public bool WantsComputedPosition => !SetsPosition && (Latitude.HasValue || Longitude.HasValue || DateTime.HasValue);

        public bool ChangesAnything => Enabled.HasValue || Intensity.HasValue || SetsPosition
            || Latitude.HasValue || Longitude.HasValue || DateTime.HasValue;

        public static bool TryParse(bool? enabled, double azimuth, double altitude, double intensity,
            double latitude, double longitude, string dateTime, out SunSettings settings, out string error)
        {
            settings = null;
            var errors = new List<string>();

            var parsedIntensity = RenderInputChecks.AtLeastZero("intensity", intensity, errors);
            var parsedAzimuth = RenderInputChecks.InRange("azimuth", azimuth, 0, 360, errors);
            var parsedAltitude = RenderInputChecks.InRange("sunAltitude", altitude, -90, 90, errors);
            var parsedLatitude = RenderInputChecks.InRange("latitude", latitude, -90, 90, errors);
            var parsedLongitude = RenderInputChecks.InRange("longitude", longitude, -180, 180, errors);

            DateTime? parsedDate = null;
            if (!string.IsNullOrEmpty(dateTime))
            {
                if (System.DateTime.TryParse(dateTime, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt))
                    parsedDate = dt;
                else
                    errors.Add($"Invalid dateTime: {dateTime} (use ISO 8601, e.g. 2026-06-21T12:00:00).");
            }

            if (!RenderInputChecks.Done(errors, out error))
                return false;
            settings = new SunSettings(enabled, parsedIntensity, parsedAzimuth, parsedAltitude,
                parsedLatitude, parsedLongitude, parsedDate);
            return true;
        }
    }

    /// <summary>The values of one <c>skylight</c> call. The environment is a name; the tool resolves it.</summary>
    public sealed class SkylightSettings
    {
        private SkylightSettings(bool? enabled, double? shadowIntensity, string customEnvironment)
        {
            Enabled = enabled;
            ShadowIntensity = shadowIntensity;
            CustomEnvironment = customEnvironment;
        }

        public bool? Enabled { get; }
        public double? ShadowIntensity { get; }
        /// <summary>The skylight environment's name, or null when not given.</summary>
        public string CustomEnvironment { get; }

        public bool ChangesAnything => Enabled.HasValue || ShadowIntensity.HasValue || CustomEnvironment != null;

        public static bool TryParse(bool? enabled, double shadowIntensity, string customEnvironment,
            out SkylightSettings settings, out string error)
        {
            settings = null;
            var errors = new List<string>();
            var parsedShadow = RenderInputChecks.AtLeastZero("shadowIntensity", shadowIntensity, errors);
            if (!RenderInputChecks.Done(errors, out error))
                return false;
            settings = new SkylightSettings(enabled, parsedShadow,
                string.IsNullOrEmpty(customEnvironment) ? null : customEnvironment);
            return true;
        }
    }

    /// <summary>The checks the four settings share. NaN is "not given"; infinity is never a setting.</summary>
    internal static class RenderInputChecks
    {
        public static Color? Color(string argument, string value, List<string> errors)
        {
            if (string.IsNullOrEmpty(value))
                return null;
            if (ParseHelpers.TryParseColor(value, out var color))
                return color;
            errors.Add($"Invalid {argument}: {value} (use #RRGGBB, R,G,B or a color name).");
            return null;
        }

        public static double? Finite(string argument, double value, List<string> errors)
        {
            if (double.IsNaN(value))
                return null;
            if (double.IsInfinity(value))
            {
                errors.Add(Invariant($"Invalid {argument}: {value} (must be a finite number)."));
                return null;
            }
            return value;
        }

        public static double? AtLeastZero(string argument, double value, List<string> errors)
        {
            if (double.IsNaN(value))
                return null;
            if (value < 0 || double.IsInfinity(value))
            {
                errors.Add(Invariant($"Invalid {argument}: {value} (must be a finite number >= 0)."));
                return null;
            }
            return value;
        }

        public static double? InRange(string argument, double value, double min, double max, List<string> errors)
        {
            if (double.IsNaN(value))
                return null;
            if (value < min || value > max)
            {
                errors.Add(Invariant($"Invalid {argument}: {value} (must be {min} to {max})."));
                return null;
            }
            return value;
        }

        public static bool Done(List<string> errors, out string error)
        {
            error = errors.Count == 0 ? null : string.Join(" ", errors);
            return error == null;
        }
    }
}
