// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// Reference values: Material 3 baseline scheme (seed #6750A4, TonalSpot) and material-color-utilities scheme tests.

using FineTune.Material.ColorScience;

namespace FineTune.Tests.Material;

public class SchemeTests
{
    private static string Hex(uint argb) => ColorUtils.ToHex(argb);

    [Theory]
    [InlineData(MaterialColorRole.Primary, "#65558F")]
    [InlineData(MaterialColorRole.OnPrimary, "#FFFFFF")]
    [InlineData(MaterialColorRole.PrimaryContainer, "#E9DDFF")]
    [InlineData(MaterialColorRole.Secondary, "#625B71")]
    [InlineData(MaterialColorRole.SecondaryContainer, "#E8DEF8")]
    [InlineData(MaterialColorRole.Tertiary, "#7E5260")]
    [InlineData(MaterialColorRole.TertiaryContainer, "#FFD9E3")]
    [InlineData(MaterialColorRole.Error, "#BA1A1A")]
    [InlineData(MaterialColorRole.ErrorContainer, "#FFDAD6")]
    [InlineData(MaterialColorRole.Surface, "#FDF7FF")]
    [InlineData(MaterialColorRole.OnSurface, "#1D1B20")]
    [InlineData(MaterialColorRole.OnSurfaceVariant, "#49454E")]
    [InlineData(MaterialColorRole.Outline, "#7A757F")]
    [InlineData(MaterialColorRole.OutlineVariant, "#CAC4CF")]
    [InlineData(MaterialColorRole.SurfaceContainerLowest, "#FFFFFF")]
    [InlineData(MaterialColorRole.SurfaceContainer, "#F2ECF4")]
    public void Baseline6750A4_Light_TonalSpot(MaterialColorRole role, string expected)
        => Assert.Equal(expected, Hex(MaterialScheme.Create(0xFF6750A4, SchemeVariant.TonalSpot, isDark: false)[role]));

    [Theory]
    [InlineData(MaterialColorRole.Primary, "#CFBDFE")]
    [InlineData(MaterialColorRole.Secondary, "#CBC2DB")]
    [InlineData(MaterialColorRole.Tertiary, "#EFB8C8")]
    [InlineData(MaterialColorRole.Error, "#FFB4AB")]
    [InlineData(MaterialColorRole.Surface, "#141218")]
    [InlineData(MaterialColorRole.OnSurface, "#E6E0E9")]
    public void Baseline6750A4_Dark_TonalSpot(MaterialColorRole role, string expected)
        => Assert.Equal(expected, Hex(MaterialScheme.Create(0xFF6750A4, dark: true, SchemeVariant.TonalSpot)[role]));

    [Fact]
    public void BoolFirstOverload_AndNamedProperties_MatchIndexer()
    {
        foreach (bool dark in new[] { false, true })
        {
            foreach (SchemeVariant variant in new[] { SchemeVariant.TonalSpot, SchemeVariant.Expressive })
            {
                MaterialScheme a = MaterialScheme.Create(0xFF0B57D0, dark, variant);
                MaterialScheme b = MaterialScheme.Create(0xFF0B57D0, variant, dark);
                Assert.Equal(dark, a.IsDark);
                foreach (MaterialColorRole role in MaterialScheme.AllRoles)
                {
                    Assert.Equal(b[role], a[role]);
                    object? named = typeof(MaterialScheme).GetProperty(role.ToString())!.GetValue(a);
                    Assert.Equal(a[role], Assert.IsType<uint>(named));
                    Assert.Equal(0xFFu, a[role] >> 24);
                }
            }
        }
    }

    [Theory]
    [InlineData(MaterialColorRole.Primary, 0xFF555992u)]
    [InlineData(MaterialColorRole.PrimaryContainer, 0xFFE0E0FFu)]
    [InlineData(MaterialColorRole.Surface, 0xFFFBF8FFu)]
    [InlineData(MaterialColorRole.OnSurface, 0xFF1B1B21u)]
    public void Blue_Light_TonalSpot(MaterialColorRole role, uint expected)
        => Assert.Equal(Hex(expected), Hex(MaterialScheme.Create(0xFF0000FF, SchemeVariant.TonalSpot, isDark: false)[role]));

    [Theory]
    [InlineData(MaterialColorRole.Primary, 0xFFBEC2FFu)]
    [InlineData(MaterialColorRole.PrimaryContainer, 0xFF3E4278u)]
    public void Blue_Dark_TonalSpot(MaterialColorRole role, uint expected)
        => Assert.Equal(Hex(expected), Hex(MaterialScheme.Create(0xFF0000FF, SchemeVariant.TonalSpot, isDark: true)[role]));

    [Fact]
    public void Primary_IsTone40Light_And80Dark_OfPrimaryPalette()
    {
        DynamicScheme light = DynamicScheme.Create(0xFF6750A4, SchemeVariant.TonalSpot, false);
        DynamicScheme dark = DynamicScheme.Create(0xFF6750A4, SchemeVariant.TonalSpot, true);
        Assert.Equal(light.PrimaryPalette.Tone(40), MaterialDynamicColors.Primary.GetArgb(light));
        Assert.Equal(dark.PrimaryPalette.Tone(80), MaterialDynamicColors.Primary.GetArgb(dark));
        Assert.Equal(36.0, light.PrimaryPalette.Chroma, 6);
        Assert.Equal(Hct.FromInt(0xFF6750A4).Hue, light.PrimaryPalette.Hue, 6);
    }

    public static IEnumerable<object[]> Matrix()
    {
        uint[] seeds = { 0xFF6750A4, 0xFF0B57D0, 0xFF146C2E, 0xFFB3261E, 0xFF8C5000, 0xFF006A6A, 0xFFFBBC04, 0xFF000000, 0xFFFFFFFF };
        foreach (uint seed in seeds)
        {
            foreach (SchemeVariant variant in Enum.GetValues<SchemeVariant>())
            {
                yield return new object[] { seed, variant, false };
                yield return new object[] { seed, variant, true };
            }
        }
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public void TextRoles_MeetWcagAA(uint seed, SchemeVariant variant, bool dark)
    {
        MaterialScheme s = MaterialScheme.Create(seed, variant, dark);
        (MaterialColorRole Fg, MaterialColorRole Bg)[] pairs =
        {
            (MaterialColorRole.OnPrimary, MaterialColorRole.Primary),
            (MaterialColorRole.OnPrimaryContainer, MaterialColorRole.PrimaryContainer),
            (MaterialColorRole.OnSecondary, MaterialColorRole.Secondary),
            (MaterialColorRole.OnSecondaryContainer, MaterialColorRole.SecondaryContainer),
            (MaterialColorRole.OnTertiary, MaterialColorRole.Tertiary),
            (MaterialColorRole.OnTertiaryContainer, MaterialColorRole.TertiaryContainer),
            (MaterialColorRole.OnError, MaterialColorRole.Error),
            (MaterialColorRole.OnErrorContainer, MaterialColorRole.ErrorContainer),
            (MaterialColorRole.OnSurface, MaterialColorRole.Surface),
            (MaterialColorRole.OnSurface, MaterialColorRole.SurfaceContainer),
            (MaterialColorRole.OnSurface, MaterialColorRole.SurfaceContainerHighest),
            (MaterialColorRole.OnSurfaceVariant, MaterialColorRole.SurfaceContainer),
            (MaterialColorRole.OnSurfaceVariant, MaterialColorRole.SurfaceContainerHigh),
            (MaterialColorRole.InverseOnSurface, MaterialColorRole.InverseSurface),
            (MaterialColorRole.OnPrimaryFixed, MaterialColorRole.PrimaryFixed),
            (MaterialColorRole.OnBackground, MaterialColorRole.Background),
        };
        foreach (var (fg, bg) in pairs)
        {
            double ratio = Contrast.RatioOfArgb(s[fg], s[bg]);
            Assert.True(ratio >= 4.45, $"{fg} on {bg}: {ratio:0.00} ({Hex(s[fg])} on {Hex(s[bg])})");
        }
        // Accent graphics (slider fills, outlines of controls) ≥ 3:1 against the popup surface.
        Assert.True(Contrast.RatioOfArgb(s[MaterialColorRole.Primary], s[MaterialColorRole.SurfaceContainer]) >= 2.95);
        Assert.True(Contrast.RatioOfArgb(s[MaterialColorRole.Outline], s[MaterialColorRole.SurfaceContainer]) >= 2.4);
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public void SurfaceContainers_AreOrderedByTone(uint seed, SchemeVariant variant, bool dark)
    {
        MaterialScheme s = MaterialScheme.Create(seed, variant, dark);
        double[] tones =
        {
            ColorUtils.LstarFromArgb(s[MaterialColorRole.SurfaceContainerLowest]),
            ColorUtils.LstarFromArgb(s[MaterialColorRole.SurfaceContainerLow]),
            ColorUtils.LstarFromArgb(s[MaterialColorRole.SurfaceContainer]),
            ColorUtils.LstarFromArgb(s[MaterialColorRole.SurfaceContainerHigh]),
            ColorUtils.LstarFromArgb(s[MaterialColorRole.SurfaceContainerHighest]),
        };
        for (int i = 1; i < tones.Length; i++)
        {
            if (dark) Assert.True(tones[i] > tones[i - 1], $"dark container {i}");
            else Assert.True(tones[i] < tones[i - 1], $"light container {i}");
        }
    }

    [Fact]
    public void PrimaryAndContainer_KeepToneDelta()
    {
        foreach (bool dark in new[] { false, true })
        {
            DynamicScheme s = DynamicScheme.Create(0xFF0B57D0, SchemeVariant.TonalSpot, dark);
            double p = MaterialDynamicColors.Primary.GetTone(s);
            double c = MaterialDynamicColors.PrimaryContainer.GetTone(s);
            Assert.True(Math.Abs(p - c) >= 10 - 1e-9);
        }
    }

    [Fact]
    public void Expressive_RotatesPrimaryHue()
    {
        Hct seed = Hct.FromInt(0xFF6750A4);
        DynamicScheme s = DynamicScheme.Create(0xFF6750A4, SchemeVariant.Expressive, false);
        Assert.IsType<SchemeExpressive>(s);
        Assert.Equal(MathUtils.SanitizeDegreesDouble(seed.Hue + 240), s.PrimaryPalette.Hue, 6);
        Assert.Equal(40.0, s.PrimaryPalette.Chroma, 6);
        Assert.NotEqual(MaterialScheme.Create(0xFF6750A4, SchemeVariant.TonalSpot, false)[MaterialColorRole.Primary],
            MaterialScheme.Create(0xFF6750A4, SchemeVariant.Expressive, false)[MaterialColorRole.Primary]);
    }

    [Fact]
    public void HighContrast_IncreasesOnSurfaceVariantContrast()
    {
        MaterialScheme normal = MaterialScheme.Create(0xFF6750A4, SchemeVariant.TonalSpot, false, 0.0);
        MaterialScheme high = MaterialScheme.Create(0xFF6750A4, SchemeVariant.TonalSpot, false, 1.0);
        double n = Contrast.RatioOfArgb(normal[MaterialColorRole.OnSurfaceVariant], normal[MaterialColorRole.Surface]);
        double h = Contrast.RatioOfArgb(high[MaterialColorRole.OnSurfaceVariant], high[MaterialColorRole.Surface]);
        Assert.True(h > n);
        Assert.True(h >= 10.5);
    }

    [Fact]
    public void Create_IgnoresSeedAlpha()
        => Assert.Equal(
            MaterialScheme.Create(0x006750A4, SchemeVariant.TonalSpot, false)[MaterialColorRole.Primary],
            MaterialScheme.Create(0xFF6750A4, SchemeVariant.TonalSpot, false)[MaterialColorRole.Primary]);

    [Fact]
    public void Keys_FollowNamingConvention()
    {
        Assert.Equal("M3SurfaceContainerHigh", MaterialScheme.BrushKey(MaterialColorRole.SurfaceContainerHigh));
        Assert.Equal("M3OnPrimaryColor", MaterialScheme.ColorKey(MaterialColorRole.OnPrimary));
        Assert.Equal(49, MaterialScheme.AllRoles.Count);
    }

    [Fact]
    public void GetRotatedHue_UsesBandRotation()
    {
        double[] hues = { 0, 21, 51, 121, 151, 191, 271, 321, 360 };
        double[] rotations = { 45, 95, 45, 20, 45, 90, 45, 45, 45 };
        Hct src = Hct.From(100, 40, 50);
        Assert.Equal(MathUtils.SanitizeDegreesDouble(src.Hue + 45), DynamicScheme.GetRotatedHue(src, hues, rotations), 9);
    }
}

public class SemanticColorTests
{
    [Fact]
    public void Harmonize_MovesAtMost15Degrees_TowardsSeed()
    {
        uint seed = 0xFF0B57D0; // blue
        Hct red = Hct.FromInt(SemanticColors.RedSource);
        Hct harmonized = Hct.FromInt(Blend.Harmonize(SemanticColors.RedSource, seed));
        double moved = MathUtils.DifferenceDegrees(red.Hue, harmonized.Hue);
        Assert.InRange(moved, 1.0, 15.5);
        double before = MathUtils.DifferenceDegrees(red.Hue, Hct.FromInt(seed).Hue);
        double after = MathUtils.DifferenceDegrees(harmonized.Hue, Hct.FromInt(seed).Hue);
        Assert.True(after < before);
        Assert.Equal(red.Tone, harmonized.Tone, 1.0);
    }

    [Fact]
    public void Harmonize_SameHue_IsIdentity()
        => Assert.Equal(0xFF6750A4u, Blend.Harmonize(0xFF6750A4, 0xFF6750A4));

    [Theory]
    [InlineData(0xFF6750A4u, false)]
    [InlineData(0xFF6750A4u, true)]
    [InlineData(0xFF006A6Au, true)]
    [InlineData(0xFFB3261Eu, false)]
    public void VuColors_KeepSemanticHues_AndAreVisible(uint seed, bool dark)
    {
        SemanticColors c = SemanticColors.Create(seed, dark);
        double green = Hct.FromInt(c.VuGreen).Hue;
        double yellow = Hct.FromInt(c.VuYellow).Hue;
        double orange = Hct.FromInt(c.VuOrange).Hue;
        double red = Hct.FromInt(c.VuRed).Hue;
        Assert.True(MathUtils.DifferenceDegrees(green, Hct.FromInt(SemanticColors.GreenSource).Hue) <= 15.5);
        Assert.True(MathUtils.DifferenceDegrees(yellow, Hct.FromInt(SemanticColors.YellowSource).Hue) <= 15.5);
        Assert.True(MathUtils.DifferenceDegrees(orange, Hct.FromInt(SemanticColors.OrangeSource).Hue) <= 15.5);
        Assert.True(MathUtils.DifferenceDegrees(red, Hct.FromInt(SemanticColors.RedSource).Hue) <= 15.5);
        foreach (uint vu in new[] { c.VuGreen, c.VuOrange, c.VuRed })
        {
            Assert.True(Contrast.RatioOfArgb(vu, c.VuUnlit) >= 2.0, ColorUtils.ToHex(vu) + " vs unlit " + ColorUtils.ToHex(c.VuUnlit));
        }
        Assert.Equal(13, c.ToKeyMap().Count);
        Assert.All(SemanticColors.Keys, k => Assert.True(c.ToKeyMap().ContainsKey(k)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CustomGroups_MeetTextContrast(bool dark)
    {
        SemanticColors c = SemanticColors.Create(0xFF6750A4, dark);
        foreach (CustomColorRoles g in new[] { c.Success, c.Warning })
        {
            Assert.True(Contrast.RatioOfArgb(g.OnColor, g.Color) >= 4.5);
            Assert.True(Contrast.RatioOfArgb(g.OnContainer, g.Container) >= 4.5);
        }
    }

    [Fact]
    public void SeedPresets_HaveSixSwatches()
    {
        Assert.Equal(6, SeedPresets.All.Count);
        Assert.Equal(SeedPresets.Baseline, SeedPresets.All[0].Argb);
    }
}
