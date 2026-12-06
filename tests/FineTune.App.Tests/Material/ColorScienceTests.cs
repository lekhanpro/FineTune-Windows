// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// Reference values are the published expectations of material-color-utilities' own test suites
// (Apache-2.0, Google LLC) and the Material 3 baseline scheme.

using FineTune.Material.ColorScience;

namespace FineTune.Tests.Material;

public class Cam16Tests
{
    [Theory]
    // argb, hue, chroma, J, M, S, Q
    [InlineData(0xFFFF0000u, 27.408, 113.357, 46.445, 89.494, 91.889, 105.988)]
    [InlineData(0xFF00FF00u, 142.139, 108.410, 79.331, 85.587, 78.604, 138.520)]
    [InlineData(0xFF0000FFu, 282.788, 87.230, 25.465, 68.867, 93.674, 78.481)]
    [InlineData(0xFFFFFFFFu, 209.492, 2.869, 100.0, 2.265, 12.068, 155.521)]
    public void FromInt_MatchesReference(uint argb, double hue, double chroma, double j, double m, double s, double q)
    {
        Cam16 cam = Cam16.FromInt(argb);
        Assert.Equal(hue, cam.Hue, 0.001);
        Assert.Equal(chroma, cam.Chroma, 0.001);
        Assert.Equal(j, cam.J, 0.001);
        Assert.Equal(m, cam.M, 0.001);
        Assert.Equal(s, cam.S, 0.001);
        Assert.Equal(q, cam.Q, 0.001);
    }

    [Fact]
    public void Black_HasNoChromaOrLightness()
    {
        Cam16 cam = Cam16.FromInt(0xFF000000);
        Assert.Equal(0.0, cam.J, 6);
        Assert.Equal(0.0, cam.Chroma, 6);
    }

    [Theory]
    [InlineData(0xFFFF0000u)]
    [InlineData(0xFF00FF00u)]
    [InlineData(0xFF0000FFu)]
    [InlineData(0xFF6750A4u)]
    [InlineData(0xFFFFFFFFu)]
    [InlineData(0xFF123456u)]
    public void ToInt_RoundTrips(uint argb) => Assert.Equal(argb, Cam16.FromInt(argb).ToInt());

    [Fact]
    public void Distance_ToSelfIsZero_AndBlackWhiteIsLarge()
    {
        Assert.Equal(0.0, Cam16.FromInt(0xFF6750A4).Distance(Cam16.FromInt(0xFF6750A4)), 9);
        Assert.True(Cam16.FromInt(0xFF000000).Distance(Cam16.FromInt(0xFFFFFFFF)) > 20);
    }
}

public class HctTests
{
    [Theory]
    [InlineData(0xFF0000FFu, 282.788, 87.230, 32.302)]
    [InlineData(0xFFFF0000u, 27.408, 113.357, 53.233)]
    [InlineData(0xFF00FF00u, 142.139, 108.410, 87.737)]
    public void FromInt_HueChromaTone(uint argb, double hue, double chroma, double tone)
    {
        Hct hct = Hct.FromInt(argb);
        Assert.Equal(hue, hct.Hue, 0.001);
        Assert.Equal(chroma, hct.Chroma, 0.001);
        Assert.Equal(tone, hct.Tone, 0.001);
    }

    public static IEnumerable<object[]> SampleColors()
    {
        // Deterministic sweep across the RGB cube.
        for (int r = 0; r <= 255; r += 51)
        {
            for (int g = 0; g <= 255; g += 51)
            {
                for (int b = 0; b <= 255; b += 85)
                {
                    yield return new object[] { ColorUtils.ArgbFromRgb(r, g, b) };
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(SampleColors))]
    public void From_OwnHueChromaTone_RoundTripsExactly(uint argb)
    {
        Hct hct = Hct.FromInt(argb);
        Hct solved = Hct.From(hct.Hue, hct.Chroma, hct.Tone);
        Assert.Equal(ColorUtils.ToHex(argb), ColorUtils.ToHex(solved.ToInt()));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(30.0)]
    [InlineData(90.0)]
    [InlineData(150.0)]
    [InlineData(210.0)]
    [InlineData(282.8)]
    [InlineData(330.0)]
    public void From_PreservesToneAndHue_WhenChromaReachable(double hue)
    {
        foreach (double tone in new[] { 20.0, 40.0, 50.0, 70.0, 90.0 })
        {
            Hct hct = Hct.From(hue, 16.0, tone);
            Assert.Equal(tone, hct.Tone, 0.5);
            // Low chroma: 8-bit quantisation alone moves the hue by a few degrees.
            Assert.True(MathUtils.DifferenceDegrees(hue, hct.Hue) < 4.0, $"hue {hct.Hue} vs {hue} at tone {tone}");
            double reachable = Hct.From(hue, 200.0, tone).Chroma;
            if (reachable > 17.0) Assert.Equal(16.0, hct.Chroma, 1.0);
            else Assert.Equal(reachable, hct.Chroma, 1.0); // gamut-limited: solver returns the most chromatic colour
        }
    }

    [Fact]
    public void From_UnreachableChroma_StaysInGamutAndKeepsTone()
    {
        Hct hct = Hct.From(282.8, 200.0, 60.0);
        Assert.Equal(60.0, hct.Tone, 0.6);
        Assert.True(hct.Chroma < 200.0);
        Assert.True(hct.Chroma > 40.0);
    }

    [Theory]
    [InlineData(0.0, 0xFF000000u)]
    [InlineData(100.0, 0xFFFFFFFFu)]
    public void From_ExtremeTones_AreBlackAndWhite(double tone, uint expected)
        => Assert.Equal(expected, Hct.From(120.0, 50.0, tone).ToInt());
}

public class ColorUtilsTests
{
    [Fact]
    public void Lstar_Y_RoundTrip()
    {
        for (double l = 0; l <= 100; l += 12.5)
        {
            Assert.Equal(l, ColorUtils.LstarFromY(ColorUtils.YFromLstar(l)), 8);
        }
    }

    [Theory]
    [InlineData("#6750A4", 0xFF6750A4u)]
    [InlineData("6750a4", 0xFF6750A4u)]
    [InlineData("#fff", 0xFFFFFFFFu)]
    [InlineData("#806750A4", 0x806750A4u)]
    public void TryParseHex_Parses(string text, uint expected)
    {
        Assert.True(ColorUtils.TryParseHex(text, out uint argb));
        Assert.Equal(expected, argb);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("#12345")]
    [InlineData("zzzzzz")]
    public void TryParseHex_RejectsInvalid(string? text) => Assert.False(ColorUtils.TryParseHex(text, out _));

    [Fact]
    public void ToHex_FormatsOpaqueAndTranslucent()
    {
        Assert.Equal("#6750A4", ColorUtils.ToHex(0xFF6750A4));
        Assert.Equal("#806750A4", ColorUtils.ToHex(0x806750A4));
    }

    [Fact]
    public void Lab_RoundTrip()
    {
        uint argb = 0xFF3A7BD5;
        double[] lab = ColorUtils.LabFromArgb(argb);
        Assert.Equal(argb, ColorUtils.ArgbFromLab(lab[0], lab[1], lab[2]));
    }
}

public class ContrastTests
{
    [Fact]
    public void BlackOnWhite_Is21()
    {
        Assert.Equal(21.0, Contrast.RatioOfTones(0, 100), 6);
        Assert.Equal(21.0, Contrast.RatioOfArgb(0xFF000000, 0xFFFFFFFF), 6);
    }

    [Theory]
    [InlineData(50.0, 3.0)]
    [InlineData(20.0, 4.5)]
    [InlineData(30.0, 7.0)]
    public void Lighter_ReachesRequestedRatio(double tone, double ratio)
    {
        double lighter = Contrast.Lighter(tone, ratio);
        Assert.True(lighter > tone);
        Assert.True(Contrast.RatioOfTones(tone, lighter) >= ratio - 0.04);
    }

    [Theory]
    [InlineData(50.0, 3.0)]
    [InlineData(90.0, 4.5)]
    [InlineData(100.0, 7.0)]
    public void Darker_ReachesRequestedRatio(double tone, double ratio)
    {
        double darker = Contrast.Darker(tone, ratio);
        Assert.True(darker < tone);
        Assert.True(Contrast.RatioOfTones(tone, darker) >= ratio - 0.04);
    }

    [Fact]
    public void Impossible_ReturnsMinusOne()
    {
        Assert.Equal(-1.0, Contrast.Lighter(90, 10));
        Assert.Equal(-1.0, Contrast.Darker(10, 10));
        Assert.Equal(100.0, Contrast.LighterUnsafe(90, 10));
        Assert.Equal(0.0, Contrast.DarkerUnsafe(10, 10));
    }
}

public class TonalPaletteTests
{
    [Theory]
    [InlineData(100, 0xFFFFFFFFu)]
    [InlineData(95, 0xFFF1EFFFu)]
    [InlineData(90, 0xFFE0E0FFu)]
    [InlineData(80, 0xFFBEC2FFu)]
    [InlineData(70, 0xFF9DA3FFu)]
    [InlineData(60, 0xFF7C84FFu)]
    [InlineData(50, 0xFF5A64FFu)]
    [InlineData(40, 0xFF343DFFu)]
    [InlineData(30, 0xFF0000EFu)]
    [InlineData(20, 0xFF0001ACu)]
    [InlineData(10, 0xFF00006Eu)]
    [InlineData(0, 0xFF000000u)]
    public void Blue_Tones_MatchReference(int tone, uint expected)
        => Assert.Equal(ColorUtils.ToHex(expected), ColorUtils.ToHex(TonalPalette.FromInt(0xFF0000FF).Tone(tone)));

    [Fact]
    public void Tones_HaveRequestedLstar()
    {
        TonalPalette palette = TonalPalette.FromHueAndChroma(282.8, 36);
        foreach (int tone in new[] { 10, 20, 30, 40, 50, 60, 70, 80, 90, 95 })
        {
            Assert.Equal(tone, ColorUtils.LstarFromArgb(palette.Tone(tone)), 0.6);
        }
    }

    [Fact]
    public void KeyColor_HasRequestedChroma_NearTone50()
    {
        TonalPalette palette = TonalPalette.FromHueAndChroma(50.0, 16.0);
        Assert.Equal(16.0, palette.KeyColor.Chroma, 1.0);
        Assert.InRange(palette.KeyColor.Tone, 45, 55);
    }

    [Fact]
    public void KeyColor_HighChroma_FindsTheReachableTone()
    {
        TonalPalette palette = TonalPalette.FromHueAndChroma(149.0, 200.0);
        Assert.True(palette.KeyColor.Chroma > 80);
        Assert.InRange(palette.KeyColor.Tone, 0, 100);
    }
}
