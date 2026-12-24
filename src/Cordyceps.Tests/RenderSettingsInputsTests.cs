using System;
using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests;

/// <summary>
/// What the rhino_render settings, ground, sun and skylight actions refuse. Each reads every value
/// before it writes one, so a bad last value must refuse the whole call: a parse that returned
/// settings for the earlier values would let the tool write them.
/// </summary>
public class RenderSettingsInputsTests
{
    private const double Unset = double.NaN;

    // ---- settings ----

    [Fact]
    public void Background_ParsesWhatIsGiven_AndLeavesTheRestUnset()
    {
        Assert.True(BackgroundSettings.TryParse("Gradient", "#87CEEB", null, true, out var s, out var error));
        Assert.Null(error);
        Assert.Equal(BackgroundChoice.Gradient, s.Style);
        Assert.Equal(0x87, s.ColorTop.Value.R);
        Assert.Null(s.ColorBottom);
        Assert.True(s.Transparent);
        Assert.True(s.ChangesAnything);

        Assert.True(BackgroundSettings.TryParse("solid", null, null, null, out s, out _));
        Assert.Equal(BackgroundChoice.SolidColor, s.Style);
        Assert.True(BackgroundSettings.TryParse("solidcolor", null, null, null, out s, out _));
        Assert.Equal(BackgroundChoice.SolidColor, s.Style);
        Assert.True(BackgroundSettings.TryParse("environment", null, null, null, out s, out _));
        Assert.Equal(BackgroundChoice.Environment, s.Style);
    }

    [Fact]
    public void Background_NothingGiven_IsARead()
    {
        Assert.True(BackgroundSettings.TryParse(null, "", null, null, out var s, out _));
        Assert.False(s.ChangesAnything);
    }

    [Fact]
    public void Background_BadLastColor_RefusesTheGoodStyleAndColorBeforeIt()
    {
        Assert.False(BackgroundSettings.TryParse("gradient", "#87CEEB", "notacolor", null, out var s, out var error));
        Assert.Null(s);
        Assert.Equal("Invalid colorBottom: notacolor (use #RRGGBB, R,G,B or a color name).", error);
    }

    [Fact]
    public void Background_EveryBadValueIsNamed()
    {
        Assert.False(BackgroundSettings.TryParse("tiles", "nope", "#GG0000", null, out _, out var error));
        Assert.Contains("Invalid style: tiles", error);
        Assert.Contains("Invalid colorTop: nope", error);
        Assert.Contains("Invalid colorBottom: #GG0000", error);
    }

    // ---- ground ----

    [Fact]
    public void Ground_ParsesWhatIsGiven()
    {
        Assert.True(GroundSettings.TryParse(true, -2.5, null, false, "Concrete", out var g, out var error));
        Assert.Null(error);
        Assert.True(g.Enabled);
        Assert.Equal(-2.5, g.Altitude);
        Assert.Null(g.AutoAltitude);
        Assert.False(g.ShadowOnly);
        Assert.Equal("Concrete", g.Material);
        Assert.True(g.ChangesAnything);

        Assert.True(GroundSettings.TryParse(null, Unset, null, null, "", out g, out _));
        Assert.Null(g.Altitude);
        Assert.Null(g.Material);
        Assert.False(g.ChangesAnything);
    }

    [Theory]
    [InlineData(double.PositiveInfinity, "Invalid groundAltitude: Infinity (must be a finite number).")]
    [InlineData(double.NegativeInfinity, "Invalid groundAltitude: -Infinity (must be a finite number).")]
    public void Ground_NonFiniteAltitude_RefusesTheCall(double altitude, string expected)
    {
        Assert.False(GroundSettings.TryParse(true, altitude, true, true, "Concrete", out var g, out var error));
        Assert.Null(g);
        Assert.Equal(expected, error);
    }

    // ---- sun ----

    [Fact]
    public void Sun_ParsesEveryValue()
    {
        Assert.True(SunSettings.TryParse(true, 180, 45, 1.5, 47.6, -122.3, "2026-06-21T12:00:00",
            out var s, out var error));
        Assert.Null(error);
        Assert.True(s.Enabled);
        Assert.Equal(180, s.Azimuth);
        Assert.Equal(45, s.Altitude);
        Assert.Equal(1.5, s.Intensity);
        Assert.Equal(47.6, s.Latitude);
        Assert.Equal(-122.3, s.Longitude);
        Assert.Equal(new DateTime(2026, 6, 21, 12, 0, 0), s.DateTime);
        Assert.True(s.SetsPosition);
        Assert.False(s.WantsComputedPosition);
    }

    [Theory]
    [InlineData(0, 90)]
    [InlineData(360, -90)]
    public void Sun_RangeEndsAreAccepted(double azimuth, double altitude)
    {
        Assert.True(SunSettings.TryParse(null, azimuth, altitude, 0, -90, 180, null, out _, out var error));
        Assert.Null(error);
    }

    [Fact]
    public void Sun_BadLastValue_RefusesTheGoodValuesBeforeIt()
    {
        // dateTime is the last value the action applies; everything before it is valid.
        Assert.False(SunSettings.TryParse(true, 180, 45, 2, 10, 20, "not a date", out var s, out var error));
        Assert.Null(s);
        Assert.Equal("Invalid dateTime: not a date (use ISO 8601, e.g. 2026-06-21T12:00:00).", error);
    }

    [Theory]
    [InlineData(361, Unset, Unset, Unset, Unset, "Invalid azimuth: 361 (must be 0 to 360).")]
    [InlineData(-0.5, Unset, Unset, Unset, Unset, "Invalid azimuth: -0.5 (must be 0 to 360).")]
    [InlineData(Unset, 91, Unset, Unset, Unset, "Invalid sunAltitude: 91 (must be -90 to 90).")]
    [InlineData(Unset, Unset, -1, Unset, Unset, "Invalid intensity: -1 (must be a finite number >= 0).")]
    [InlineData(Unset, Unset, double.PositiveInfinity, Unset, Unset, "Invalid intensity: Infinity (must be a finite number >= 0).")]
    [InlineData(Unset, Unset, Unset, -90.1, Unset, "Invalid latitude: -90.1 (must be -90 to 90).")]
    [InlineData(Unset, Unset, Unset, Unset, 180.5, "Invalid longitude: 180.5 (must be -180 to 180).")]
    public void Sun_EachOutOfRangeValue_RefusesTheCall(double azimuth, double altitude, double intensity,
        double latitude, double longitude, string expected)
    {
        Assert.False(SunSettings.TryParse(true, azimuth, altitude, intensity, latitude, longitude, null,
            out var s, out var error));
        Assert.Null(s);
        Assert.Equal(expected, error);
    }

    [Fact]
    public void Sun_GoodAzimuthWithBadAltitude_RefusesBoth()
    {
        // The two are written together or not at all.
        Assert.False(SunSettings.TryParse(null, 90, 120, Unset, Unset, Unset, null, out var s, out var error));
        Assert.Null(s);
        Assert.Equal("Invalid sunAltitude: 120 (must be -90 to 90).", error);
    }

    [Fact]
    public void Sun_EveryBadValueIsNamed()
    {
        Assert.False(SunSettings.TryParse(null, 400, 100, -1, 95, 200, "x", out _, out var error));
        foreach (var argument in new[] { "azimuth", "sunAltitude", "intensity", "latitude", "longitude", "dateTime" })
            Assert.Contains($"Invalid {argument}:", error);
    }

    [Fact]
    public void Sun_PositionOrComputed_IsDecidedFromWhatIsGiven()
    {
        Assert.True(SunSettings.TryParse(null, Unset, 30, Unset, Unset, Unset, null, out var s, out _));
        Assert.True(s.SetsPosition);
        Assert.False(s.WantsComputedPosition);

        Assert.True(SunSettings.TryParse(null, Unset, Unset, Unset, 40, Unset, null, out s, out _));
        Assert.False(s.SetsPosition);
        Assert.True(s.WantsComputedPosition);

        Assert.True(SunSettings.TryParse(null, Unset, Unset, Unset, Unset, Unset, "2026-12-21T09:00:00", out s, out _));
        Assert.True(s.WantsComputedPosition);

        // A position given beside a location keeps manual control.
        Assert.True(SunSettings.TryParse(null, 100, Unset, Unset, 40, Unset, null, out s, out _));
        Assert.True(s.SetsPosition);
        Assert.False(s.WantsComputedPosition);

        Assert.True(SunSettings.TryParse(null, Unset, Unset, Unset, Unset, Unset, null, out s, out _));
        Assert.False(s.ChangesAnything);
        Assert.True(SunSettings.TryParse(false, Unset, Unset, Unset, Unset, Unset, null, out s, out _));
        Assert.True(s.ChangesAnything);
        Assert.False(s.WantsComputedPosition);
    }

    // ---- skylight ----

    [Fact]
    public void Skylight_ParsesWhatIsGiven()
    {
        Assert.True(SkylightSettings.TryParse(true, 0.5, "Studio", out var s, out var error));
        Assert.Null(error);
        Assert.True(s.Enabled);
        Assert.Equal(0.5, s.ShadowIntensity);
        Assert.Equal("Studio", s.CustomEnvironment);

        Assert.True(SkylightSettings.TryParse(null, Unset, "", out s, out _));
        Assert.Null(s.CustomEnvironment);
        Assert.False(s.ChangesAnything);
    }

    [Theory]
    [InlineData(-0.1, "Invalid shadowIntensity: -0.1 (must be a finite number >= 0).")]
    [InlineData(double.PositiveInfinity, "Invalid shadowIntensity: Infinity (must be a finite number >= 0).")]
    public void Skylight_BadShadowIntensity_RefusesTheGoodEnabledBeforeIt(double shadowIntensity, string expected)
    {
        Assert.False(SkylightSettings.TryParse(true, shadowIntensity, null, out var s, out var error));
        Assert.Null(s);
        Assert.Equal(expected, error);
    }
}
