// SPDX-License-Identifier: GPL-3.0-or-later AND Apache-2.0
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// SemanticColors.Harmonize / Group follow material-color-utilities (blend/blend, custom colour groups),
// Copyright 2021 Google LLC, licensed under the Apache License, Version 2.0
// (https://github.com/material-foundation/material-color-utilities). Modifications: C# port, configurable rotation cap.

namespace FineTune.Material.ColorScience;

/// <summary>Material 3 colour roles. Resource keys are "M3" + name (brush) and "M3" + name + "Color" (colour).</summary>
public enum MaterialColorRole
{
    Primary,
    OnPrimary,
    PrimaryContainer,
    OnPrimaryContainer,
    InversePrimary,
    PrimaryFixed,
    PrimaryFixedDim,
    OnPrimaryFixed,
    OnPrimaryFixedVariant,
    Secondary,
    OnSecondary,
    SecondaryContainer,
    OnSecondaryContainer,
    SecondaryFixed,
    SecondaryFixedDim,
    OnSecondaryFixed,
    OnSecondaryFixedVariant,
    Tertiary,
    OnTertiary,
    TertiaryContainer,
    OnTertiaryContainer,
    TertiaryFixed,
    TertiaryFixedDim,
    OnTertiaryFixed,
    OnTertiaryFixedVariant,
    Error,
    OnError,
    ErrorContainer,
    OnErrorContainer,
    Background,
    OnBackground,
    Surface,
    OnSurface,
    SurfaceVariant,
    OnSurfaceVariant,
    SurfaceDim,
    SurfaceBright,
    SurfaceContainerLowest,
    SurfaceContainerLow,
    SurfaceContainer,
    SurfaceContainerHigh,
    SurfaceContainerHighest,
    SurfaceTint,
    InverseSurface,
    InverseOnSurface,
    Outline,
    OutlineVariant,
    Shadow,
    Scrim,
}

/// <summary>Resolved snapshot of every <see cref="MaterialColorRole"/> for one <see cref="DynamicScheme"/> (immutable).</summary>
public sealed class MaterialScheme
{
    /// <summary>Every role in declaration order.</summary>
    public static IReadOnlyList<MaterialColorRole> AllRoles { get; } = Enum.GetValues<MaterialColorRole>();

    private readonly uint[] _colors;

    private MaterialScheme(DynamicScheme scheme, uint[] colors)
    {
        Scheme = scheme;
        _colors = colors;
    }

    public DynamicScheme Scheme { get; }

    public bool IsDark => Scheme.IsDark;

    public uint SeedArgb => Scheme.SourceColorArgb;

    /// <summary>ARGB of <paramref name="role"/>.</summary>
    public uint this[MaterialColorRole role] => _colors[(int)role];

    public uint Get(MaterialColorRole role) => _colors[(int)role];

    public static MaterialScheme From(DynamicScheme scheme)
    {
        ArgumentNullException.ThrowIfNull(scheme);
        var colors = new uint[AllRoles.Count];
        foreach (MaterialColorRole role in AllRoles)
        {
            colors[(int)role] = MaterialDynamicColors.ForRole(role).GetArgb(scheme);
        }
        return new MaterialScheme(scheme, colors);
    }

    public static MaterialScheme Create(uint seedArgb, SchemeVariant variant, bool isDark, double contrastLevel = 0.0)
        => From(DynamicScheme.Create(seedArgb, variant, isDark, contrastLevel));

    /// <summary>Resolves every role for <paramref name="seedArgb"/> (alpha ignored) in light or dark.</summary>
    public static MaterialScheme Create(uint seedArgb, bool dark, SchemeVariant variant = SchemeVariant.TonalSpot, double contrastLevel = 0.0)
        => Create(seedArgb, variant, dark, contrastLevel);

    public uint Primary => this[MaterialColorRole.Primary];
    public uint OnPrimary => this[MaterialColorRole.OnPrimary];
    public uint PrimaryContainer => this[MaterialColorRole.PrimaryContainer];
    public uint OnPrimaryContainer => this[MaterialColorRole.OnPrimaryContainer];
    public uint InversePrimary => this[MaterialColorRole.InversePrimary];
    public uint PrimaryFixed => this[MaterialColorRole.PrimaryFixed];
    public uint PrimaryFixedDim => this[MaterialColorRole.PrimaryFixedDim];
    public uint OnPrimaryFixed => this[MaterialColorRole.OnPrimaryFixed];
    public uint OnPrimaryFixedVariant => this[MaterialColorRole.OnPrimaryFixedVariant];
    public uint Secondary => this[MaterialColorRole.Secondary];
    public uint OnSecondary => this[MaterialColorRole.OnSecondary];
    public uint SecondaryContainer => this[MaterialColorRole.SecondaryContainer];
    public uint OnSecondaryContainer => this[MaterialColorRole.OnSecondaryContainer];
    public uint SecondaryFixed => this[MaterialColorRole.SecondaryFixed];
    public uint SecondaryFixedDim => this[MaterialColorRole.SecondaryFixedDim];
    public uint OnSecondaryFixed => this[MaterialColorRole.OnSecondaryFixed];
    public uint OnSecondaryFixedVariant => this[MaterialColorRole.OnSecondaryFixedVariant];
    public uint Tertiary => this[MaterialColorRole.Tertiary];
    public uint OnTertiary => this[MaterialColorRole.OnTertiary];
    public uint TertiaryContainer => this[MaterialColorRole.TertiaryContainer];
    public uint OnTertiaryContainer => this[MaterialColorRole.OnTertiaryContainer];
    public uint TertiaryFixed => this[MaterialColorRole.TertiaryFixed];
    public uint TertiaryFixedDim => this[MaterialColorRole.TertiaryFixedDim];
    public uint OnTertiaryFixed => this[MaterialColorRole.OnTertiaryFixed];
    public uint OnTertiaryFixedVariant => this[MaterialColorRole.OnTertiaryFixedVariant];
    public uint Error => this[MaterialColorRole.Error];
    public uint OnError => this[MaterialColorRole.OnError];
    public uint ErrorContainer => this[MaterialColorRole.ErrorContainer];
    public uint OnErrorContainer => this[MaterialColorRole.OnErrorContainer];
    public uint Background => this[MaterialColorRole.Background];
    public uint OnBackground => this[MaterialColorRole.OnBackground];
    public uint Surface => this[MaterialColorRole.Surface];
    public uint OnSurface => this[MaterialColorRole.OnSurface];
    public uint SurfaceVariant => this[MaterialColorRole.SurfaceVariant];
    public uint OnSurfaceVariant => this[MaterialColorRole.OnSurfaceVariant];
    public uint SurfaceDim => this[MaterialColorRole.SurfaceDim];
    public uint SurfaceBright => this[MaterialColorRole.SurfaceBright];
    public uint SurfaceContainerLowest => this[MaterialColorRole.SurfaceContainerLowest];
    public uint SurfaceContainerLow => this[MaterialColorRole.SurfaceContainerLow];
    public uint SurfaceContainer => this[MaterialColorRole.SurfaceContainer];
    public uint SurfaceContainerHigh => this[MaterialColorRole.SurfaceContainerHigh];
    public uint SurfaceContainerHighest => this[MaterialColorRole.SurfaceContainerHighest];
    public uint SurfaceTint => this[MaterialColorRole.SurfaceTint];
    public uint InverseSurface => this[MaterialColorRole.InverseSurface];
    public uint InverseOnSurface => this[MaterialColorRole.InverseOnSurface];
    public uint Outline => this[MaterialColorRole.Outline];
    public uint OutlineVariant => this[MaterialColorRole.OutlineVariant];
    public uint Shadow => this[MaterialColorRole.Shadow];
    public uint Scrim => this[MaterialColorRole.Scrim];

    /// <summary>Brush resource key, e.g. "M3SurfaceContainer".</summary>
    public static string BrushKey(MaterialColorRole role) => "M3" + role;

    /// <summary>Colour resource key, e.g. "M3SurfaceContainerColor".</summary>
    public static string ColorKey(MaterialColorRole role) => "M3" + role + "Color";

    /// <summary>Role → "#RRGGBB" map (diagnostics, screenshots, generated XAML defaults).</summary>
    public IReadOnlyDictionary<MaterialColorRole, string> ToHexMap()
        => AllRoles.ToDictionary(r => r, r => ColorUtils.ToHex(this[r]));
}

/// <summary>A custom colour harmonized to the seed, with its four tonal roles.</summary>
public readonly record struct CustomColorRoles(uint Color, uint OnColor, uint Container, uint OnContainer);

/// <summary>
/// Semantic colours derived from the seed: VU-meter segment colours (green / yellow / orange / red) and
/// success / warning role groups. Hues are harmonized towards the seed (≤ 15°) so they feel native to the theme
/// while keeping their meaning.
/// </summary>
public sealed class SemanticColors
{
    public const uint GreenSource = 0xFF34A853;
    public const uint YellowSource = 0xFFF9D71C;
    public const uint OrangeSource = 0xFFFA7B17;
    public const uint RedSource = 0xFFEA4335;

    /// <summary>All brush keys (without the "Brush" suffix) produced by <see cref="ToKeyMap"/>.</summary>
    public static IReadOnlyList<string> Keys { get; } = new[]
    {
        "M3VuGreen", "M3VuYellow", "M3VuOrange", "M3VuRed", "M3VuUnlit",
        "M3Success", "M3OnSuccess", "M3SuccessContainer", "M3OnSuccessContainer",
        "M3Warning", "M3OnWarning", "M3WarningContainer", "M3OnWarningContainer",
    };

    private SemanticColors() { }

    public bool IsDark { get; private init; }
    public uint VuGreen { get; private init; }
    public uint VuYellow { get; private init; }
    public uint VuOrange { get; private init; }
    public uint VuRed { get; private init; }

    /// <summary>Unlit VU segment (surfaceContainerHighest).</summary>
    public uint VuUnlit { get; private init; }

    public CustomColorRoles Success { get; private init; }
    public CustomColorRoles Warning { get; private init; }

    public static SemanticColors Create(uint seedArgb, bool isDark, SchemeVariant variant = SchemeVariant.TonalSpot)
    {
        uint seed = ColorUtils.Opaque(seedArgb);
        MaterialScheme scheme = MaterialScheme.Create(seed, variant, isDark);
        return new SemanticColors
        {
            IsDark = isDark,
            VuGreen = Meter(GreenSource, seed, isDark ? 75 : 48),
            VuYellow = Meter(YellowSource, seed, isDark ? 86 : 78),
            VuOrange = Meter(OrangeSource, seed, isDark ? 75 : 55),
            VuRed = Meter(RedSource, seed, isDark ? 70 : 45),
            VuUnlit = scheme[MaterialColorRole.SurfaceContainerHighest],
            Success = Group(GreenSource, seed, isDark),
            Warning = Group(OrangeSource, seed, isDark, MeterMaxRotation),
        };
    }

    /// <summary>
    /// Material "custom colour" group: harmonize (hue moves half-way to the seed, at most <paramref name="maxRotation"/>°),
    /// then tones 40/100/90/30 (light) or 80/20/30/90 (dark).
    /// </summary>
    public static CustomColorRoles Group(uint sourceColor, uint seedArgb, bool isDark, double maxRotation = 15.0)
    {
        uint harmonized = Harmonize(ColorUtils.Opaque(sourceColor), ColorUtils.Opaque(seedArgb), maxRotation);
        TonalPalette palette = TonalPalette.FromInt(harmonized);
        return isDark
            ? new CustomColorRoles(palette.Tone(80), palette.Tone(20), palette.Tone(30), palette.Tone(90))
            : new CustomColorRoles(palette.Tone(40), palette.Tone(100), palette.Tone(90), palette.Tone(30));
    }

    /// <summary>
    /// Meter colours must stay unmistakably green / yellow / orange / red, so they rotate at most this far
    /// (standard harmonization allows 15°, which turns yellow amber next to a purple seed).
    /// </summary>
    public const double MeterMaxRotation = 8.0;

    /// <summary><see cref="Blend.Harmonize"/> with a configurable maximum rotation.</summary>
    public static uint Harmonize(uint designColor, uint sourceColor, double maxRotation)
    {
        if (maxRotation >= 15.0) return Blend.Harmonize(designColor, sourceColor);
        Hct from = Hct.FromInt(designColor);
        Hct to = Hct.FromInt(sourceColor);
        double rotation = Math.Min(MathUtils.DifferenceDegrees(from.Hue, to.Hue) * 0.5, Math.Max(0.0, maxRotation));
        double hue = MathUtils.SanitizeDegreesDouble(from.Hue + rotation * MathUtils.RotationDirection(from.Hue, to.Hue));
        return Hct.From(hue, from.Chroma, from.Tone).ToInt();
    }

    private static uint Meter(uint source, uint seed, int tone)
    {
        Hct harmonized = Hct.FromInt(Harmonize(source, seed, MeterMaxRotation));
        // Keep meters vivid: at least chroma 48 (clamped to gamut by the solver).
        return Hct.From(harmonized.Hue, Math.Max(48.0, harmonized.Chroma), tone).ToInt();
    }

    /// <summary>Key ("M3VuGreen" …) → ARGB.</summary>
    public IReadOnlyDictionary<string, uint> ToKeyMap() => new Dictionary<string, uint>(StringComparer.Ordinal)
    {
        ["M3VuGreen"] = VuGreen,
        ["M3VuYellow"] = VuYellow,
        ["M3VuOrange"] = VuOrange,
        ["M3VuRed"] = VuRed,
        ["M3VuUnlit"] = VuUnlit,
        ["M3Success"] = Success.Color,
        ["M3OnSuccess"] = Success.OnColor,
        ["M3SuccessContainer"] = Success.Container,
        ["M3OnSuccessContainer"] = Success.OnContainer,
        ["M3Warning"] = Warning.Color,
        ["M3OnWarning"] = Warning.OnColor,
        ["M3WarningContainer"] = Warning.Container,
        ["M3OnWarningContainer"] = Warning.OnContainer,
    };
}

/// <summary>Seed colour presets for Settings → Appearance → Color (besides "Windows accent").</summary>
public static class SeedPresets
{
    /// <summary>Material baseline purple (also the fallback when no Windows accent is available).</summary>
    public const uint Baseline = 0xFF6750A4;

    public static IReadOnlyList<(string Name, uint Argb)> All { get; } = new[]
    {
        ("Purple", 0xFF6750A4u),
        ("Blue", 0xFF0B57D0u),
        ("Green", 0xFF146C2Eu),
        ("Red", 0xFFB3261Eu),
        ("Orange", 0xFF8C5000u),
        ("Teal", 0xFF006A6Au),
    };
}
