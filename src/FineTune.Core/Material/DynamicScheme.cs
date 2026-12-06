// SPDX-License-Identifier: GPL-3.0-or-later AND Apache-2.0
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// Portions ported from material-color-utilities (scheme/dynamic_scheme, scheme_tonal_spot, scheme_expressive,
// scheme_vibrant, scheme_neutral, scheme/variant), Copyright 2022-2023 Google LLC, licensed under the
// Apache License, Version 2.0 (https://github.com/material-foundation/material-color-utilities). Modifications: C# port.

namespace FineTune.Material.ColorScience;

/// <summary>Scheme recipes (how the seed maps to the six key palettes).</summary>
public enum SchemeVariant
{
    /// <summary>Default Material You: calm, low-chroma primary from the seed hue.</summary>
    TonalSpot,

    /// <summary>Expressive: primary rotated away from the seed, playful secondary/tertiary.</summary>
    Expressive,

    /// <summary>Maximum chroma primary.</summary>
    Vibrant,

    /// <summary>Near-greyscale.</summary>
    Neutral,
}

/// <summary>A seed + variant + light/dark + contrast level, with its key tonal palettes.</summary>
public class DynamicScheme
{
    public DynamicScheme(
        Hct sourceColorHct,
        SchemeVariant variant,
        bool isDark,
        double contrastLevel,
        TonalPalette primaryPalette,
        TonalPalette secondaryPalette,
        TonalPalette tertiaryPalette,
        TonalPalette neutralPalette,
        TonalPalette neutralVariantPalette)
    {
        SourceColorHct = sourceColorHct;
        SourceColorArgb = sourceColorHct.ToInt();
        Variant = variant;
        IsDark = isDark;
        ContrastLevel = MathUtils.ClampDouble(-1.0, 1.0, contrastLevel);
        PrimaryPalette = primaryPalette;
        SecondaryPalette = secondaryPalette;
        TertiaryPalette = tertiaryPalette;
        NeutralPalette = neutralPalette;
        NeutralVariantPalette = neutralVariantPalette;
        ErrorPalette = TonalPalette.FromHueAndChroma(25.0, 84.0);
    }

    public uint SourceColorArgb { get; }
    public Hct SourceColorHct { get; }
    public SchemeVariant Variant { get; }
    public bool IsDark { get; }

    /// <summary>−1 (reduced) … 0 (standard) … 1 (high).</summary>
    public double ContrastLevel { get; }

    public TonalPalette PrimaryPalette { get; }
    public TonalPalette SecondaryPalette { get; }
    public TonalPalette TertiaryPalette { get; }
    public TonalPalette NeutralPalette { get; }
    public TonalPalette NeutralVariantPalette { get; }
    public TonalPalette ErrorPalette { get; }

    /// <summary>Creates the scheme for <paramref name="seedArgb"/> (alpha ignored).</summary>
    public static DynamicScheme Create(uint seedArgb, SchemeVariant variant, bool isDark, double contrastLevel = 0.0)
    {
        Hct source = Hct.FromInt(ColorUtils.Opaque(seedArgb));
        return variant switch
        {
            SchemeVariant.Expressive => new SchemeExpressive(source, isDark, contrastLevel),
            SchemeVariant.Vibrant => new SchemeVibrant(source, isDark, contrastLevel),
            SchemeVariant.Neutral => new SchemeNeutral(source, isDark, contrastLevel),
            _ => new SchemeTonalSpot(source, isDark, contrastLevel),
        };
    }

    /// <summary>
    /// Rotates the source hue by the rotation of the hue band it falls in (<paramref name="hues"/> are band edges,
    /// <paramref name="rotations"/> one per band).
    /// </summary>
    public static double GetRotatedHue(Hct sourceColor, double[] hues, double[] rotations)
    {
        double sourceHue = sourceColor.Hue;
        if (rotations.Length == 1) return MathUtils.SanitizeDegreesDouble(sourceHue + rotations[0]);
        int size = hues.Length;
        for (int i = 0; i <= size - 2; i++)
        {
            double thisHue = hues[i];
            double nextHue = hues[i + 1];
            if (thisHue < sourceHue && sourceHue < nextHue)
            {
                return MathUtils.SanitizeDegreesDouble(sourceHue + rotations[i]);
            }
        }
        return sourceHue;
    }

    public uint GetArgb(DynamicColor color) => color.GetArgb(this);
}

/// <summary>Default Material You scheme: primary = seed hue at chroma 36, tertiary = hue + 60.</summary>
public sealed class SchemeTonalSpot : DynamicScheme
{
    public SchemeTonalSpot(Hct sourceColorHct, bool isDark, double contrastLevel)
        : base(
            sourceColorHct,
            SchemeVariant.TonalSpot,
            isDark,
            contrastLevel,
            TonalPalette.FromHueAndChroma(sourceColorHct.Hue, 36.0),
            TonalPalette.FromHueAndChroma(sourceColorHct.Hue, 16.0),
            TonalPalette.FromHueAndChroma(MathUtils.SanitizeDegreesDouble(sourceColorHct.Hue + 60.0), 24.0),
            TonalPalette.FromHueAndChroma(sourceColorHct.Hue, 6.0),
            TonalPalette.FromHueAndChroma(sourceColorHct.Hue, 8.0))
    {
    }
}

/// <summary>Expressive scheme: primary hue rotated by 240°, secondary/tertiary rotated per hue band.</summary>
public sealed class SchemeExpressive : DynamicScheme
{
    private static readonly double[] Hues = { 0, 21, 51, 121, 151, 191, 271, 321, 360 };
    private static readonly double[] SecondaryRotations = { 45, 95, 45, 20, 45, 90, 45, 45, 45 };
    private static readonly double[] TertiaryRotations = { 120, 120, 20, 45, 20, 15, 20, 120, 120 };

    public SchemeExpressive(Hct sourceColorHct, bool isDark, double contrastLevel)
        : base(
            sourceColorHct,
            SchemeVariant.Expressive,
            isDark,
            contrastLevel,
            TonalPalette.FromHueAndChroma(MathUtils.SanitizeDegreesDouble(sourceColorHct.Hue + 240.0), 40.0),
            TonalPalette.FromHueAndChroma(GetRotatedHue(sourceColorHct, Hues, SecondaryRotations), 24.0),
            TonalPalette.FromHueAndChroma(GetRotatedHue(sourceColorHct, Hues, TertiaryRotations), 32.0),
            TonalPalette.FromHueAndChroma(MathUtils.SanitizeDegreesDouble(sourceColorHct.Hue + 15.0), 8.0),
            TonalPalette.FromHueAndChroma(MathUtils.SanitizeDegreesDouble(sourceColorHct.Hue + 15.0), 12.0))
    {
    }
}

/// <summary>Vibrant scheme: maximum-chroma primary from the seed hue.</summary>
public sealed class SchemeVibrant : DynamicScheme
{
    private static readonly double[] Hues = { 0, 41, 61, 101, 131, 181, 251, 301, 360 };
    private static readonly double[] SecondaryRotations = { 18, 15, 10, 12, 15, 18, 15, 12, 12 };
    private static readonly double[] TertiaryRotations = { 35, 30, 20, 25, 30, 35, 30, 25, 25 };

    public SchemeVibrant(Hct sourceColorHct, bool isDark, double contrastLevel)
        : base(
            sourceColorHct,
            SchemeVariant.Vibrant,
            isDark,
            contrastLevel,
            TonalPalette.FromHueAndChroma(sourceColorHct.Hue, 200.0),
            TonalPalette.FromHueAndChroma(GetRotatedHue(sourceColorHct, Hues, SecondaryRotations), 24.0),
            TonalPalette.FromHueAndChroma(GetRotatedHue(sourceColorHct, Hues, TertiaryRotations), 32.0),
            TonalPalette.FromHueAndChroma(sourceColorHct.Hue, 10.0),
            TonalPalette.FromHueAndChroma(sourceColorHct.Hue, 12.0))
    {
    }
}

/// <summary>Neutral scheme: near-greyscale, slight seed tint.</summary>
public sealed class SchemeNeutral : DynamicScheme
{
    public SchemeNeutral(Hct sourceColorHct, bool isDark, double contrastLevel)
        : base(
            sourceColorHct,
            SchemeVariant.Neutral,
            isDark,
            contrastLevel,
            TonalPalette.FromHueAndChroma(sourceColorHct.Hue, 12.0),
            TonalPalette.FromHueAndChroma(sourceColorHct.Hue, 8.0),
            TonalPalette.FromHueAndChroma(sourceColorHct.Hue, 16.0),
            TonalPalette.FromHueAndChroma(sourceColorHct.Hue, 2.0),
            TonalPalette.FromHueAndChroma(sourceColorHct.Hue, 2.0))
    {
    }
}
