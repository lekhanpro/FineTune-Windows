// SPDX-License-Identifier: GPL-3.0-or-later AND Apache-2.0
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// Portions ported from material-color-utilities (dynamiccolor/material_dynamic_colors, 2021 spec with the 2024
// on-container tone update), Copyright 2022-2024 Google LLC, licensed under the Apache License, Version 2.0
// (https://github.com/material-foundation/material-color-utilities). Modifications: C# port.

// The role lambdas reference sibling static fields; they only run after type initialization completes,
// so the compiler's "possible null" flow warnings for those self-references are false positives.
#pragma warning disable CS8603, CS8604

namespace FineTune.Material.ColorScience;

/// <summary>All Material 3 colour roles as <see cref="DynamicColor"/>s.</summary>
public static class MaterialDynamicColors
{
    private static readonly ContrastCurve SurfaceForeground = new(4.5, 7, 11, 21);
    private static readonly ContrastCurve AccentCurve = new(3, 4.5, 7, 7);
    private static readonly ContrastCurve ContainerCurve = new(1, 1, 3, 4.5);
    private static readonly ContrastCurve OnFixedVariantCurve = new(3, 4.5, 7, 11);

    private static double Cc(double contrastLevel, double low, double normal, double medium, double high)
        => new ContrastCurve(low, normal, medium, high).Get(contrastLevel);

    /// <summary>Surface used as the contrast reference for accents: surfaceBright (dark) / surfaceDim (light).</summary>
    public static DynamicColor HighestSurface(DynamicScheme s) => s.IsDark ? SurfaceBright : SurfaceDim;

    // ---------------------------------------------------------------- surfaces
    public static readonly DynamicColor Background = new("background", s => s.NeutralPalette, s => s.IsDark ? 6.0 : 98.0, isBackground: true);

    public static readonly DynamicColor OnBackground = new("on_background", s => s.NeutralPalette, s => s.IsDark ? 90.0 : 10.0, false,
        background: _ => Background, contrastCurve: new ContrastCurve(3, 3, 4.5, 7));

    public static readonly DynamicColor Surface = new("surface", s => s.NeutralPalette, s => s.IsDark ? 6.0 : 98.0, isBackground: true);

    public static readonly DynamicColor SurfaceDim = new("surface_dim", s => s.NeutralPalette,
        s => s.IsDark ? 6.0 : Cc(s.ContrastLevel, 87, 87, 80, 75), isBackground: true);

    public static readonly DynamicColor SurfaceBright = new("surface_bright", s => s.NeutralPalette,
        s => s.IsDark ? Cc(s.ContrastLevel, 24, 24, 29, 34) : 98.0, isBackground: true);

    public static readonly DynamicColor SurfaceContainerLowest = new("surface_container_lowest", s => s.NeutralPalette,
        s => s.IsDark ? Cc(s.ContrastLevel, 4, 4, 2, 0) : 100.0, isBackground: true);

    public static readonly DynamicColor SurfaceContainerLow = new("surface_container_low", s => s.NeutralPalette,
        s => s.IsDark ? Cc(s.ContrastLevel, 10, 10, 11, 12) : Cc(s.ContrastLevel, 96, 96, 96, 95), isBackground: true);

    public static readonly DynamicColor SurfaceContainer = new("surface_container", s => s.NeutralPalette,
        s => s.IsDark ? Cc(s.ContrastLevel, 12, 12, 16, 20) : Cc(s.ContrastLevel, 94, 94, 92, 90), isBackground: true);

    public static readonly DynamicColor SurfaceContainerHigh = new("surface_container_high", s => s.NeutralPalette,
        s => s.IsDark ? Cc(s.ContrastLevel, 17, 17, 21, 25) : Cc(s.ContrastLevel, 92, 92, 88, 85), isBackground: true);

    public static readonly DynamicColor SurfaceContainerHighest = new("surface_container_highest", s => s.NeutralPalette,
        s => s.IsDark ? Cc(s.ContrastLevel, 22, 22, 26, 30) : Cc(s.ContrastLevel, 90, 90, 84, 80), isBackground: true);

    public static readonly DynamicColor OnSurface = new("on_surface", s => s.NeutralPalette, s => s.IsDark ? 90.0 : 10.0, false,
        background: HighestSurface, contrastCurve: SurfaceForeground);

    public static readonly DynamicColor SurfaceVariant = new("surface_variant", s => s.NeutralVariantPalette, s => s.IsDark ? 30.0 : 90.0, isBackground: true);

    public static readonly DynamicColor OnSurfaceVariant = new("on_surface_variant", s => s.NeutralVariantPalette, s => s.IsDark ? 80.0 : 30.0, false,
        background: HighestSurface, contrastCurve: new ContrastCurve(3, 4.5, 7, 11));

    public static readonly DynamicColor InverseSurface = new("inverse_surface", s => s.NeutralPalette, s => s.IsDark ? 90.0 : 20.0, isBackground: false);

    public static readonly DynamicColor InverseOnSurface = new("inverse_on_surface", s => s.NeutralPalette, s => s.IsDark ? 20.0 : 95.0, false,
        background: _ => InverseSurface, contrastCurve: SurfaceForeground);

    public static readonly DynamicColor Outline = new("outline", s => s.NeutralVariantPalette, s => s.IsDark ? 60.0 : 50.0, false,
        background: HighestSurface, contrastCurve: new ContrastCurve(1.5, 3, 4.5, 7));

    public static readonly DynamicColor OutlineVariant = new("outline_variant", s => s.NeutralVariantPalette, s => s.IsDark ? 30.0 : 80.0, false,
        background: HighestSurface, contrastCurve: ContainerCurve);

    public static readonly DynamicColor Shadow = DynamicColor.FromPalette("shadow", s => s.NeutralPalette, _ => 0.0);

    public static readonly DynamicColor Scrim = DynamicColor.FromPalette("scrim", s => s.NeutralPalette, _ => 0.0);

    public static readonly DynamicColor SurfaceTint = new("surface_tint", s => s.PrimaryPalette, s => s.IsDark ? 80.0 : 40.0, isBackground: true);

    // ---------------------------------------------------------------- primary
    public static readonly DynamicColor Primary = new("primary", s => s.PrimaryPalette, s => s.IsDark ? 80.0 : 40.0, true,
        background: HighestSurface, contrastCurve: AccentCurve,
        toneDeltaPair: _ => new ToneDeltaPair(PrimaryContainer, Primary, 10, TonePolarity.Nearer, false));

    public static readonly DynamicColor OnPrimary = new("on_primary", s => s.PrimaryPalette, s => s.IsDark ? 20.0 : 100.0, false,
        background: _ => Primary, contrastCurve: SurfaceForeground);

    public static readonly DynamicColor PrimaryContainer = new("primary_container", s => s.PrimaryPalette, s => s.IsDark ? 30.0 : 90.0, true,
        background: HighestSurface, contrastCurve: ContainerCurve,
        toneDeltaPair: _ => new ToneDeltaPair(PrimaryContainer, Primary, 10, TonePolarity.Nearer, false));

    public static readonly DynamicColor OnPrimaryContainer = new("on_primary_container", s => s.PrimaryPalette, s => s.IsDark ? 90.0 : 30.0, false,
        background: _ => PrimaryContainer, contrastCurve: SurfaceForeground);

    public static readonly DynamicColor InversePrimary = new("inverse_primary", s => s.PrimaryPalette, s => s.IsDark ? 40.0 : 80.0, false,
        background: _ => InverseSurface, contrastCurve: AccentCurve);

    // ---------------------------------------------------------------- secondary
    public static readonly DynamicColor Secondary = new("secondary", s => s.SecondaryPalette, s => s.IsDark ? 80.0 : 40.0, true,
        background: HighestSurface, contrastCurve: AccentCurve,
        toneDeltaPair: _ => new ToneDeltaPair(SecondaryContainer, Secondary, 10, TonePolarity.Nearer, false));

    public static readonly DynamicColor OnSecondary = new("on_secondary", s => s.SecondaryPalette, s => s.IsDark ? 20.0 : 100.0, false,
        background: _ => Secondary, contrastCurve: SurfaceForeground);

    public static readonly DynamicColor SecondaryContainer = new("secondary_container", s => s.SecondaryPalette, s => s.IsDark ? 30.0 : 90.0, true,
        background: HighestSurface, contrastCurve: ContainerCurve,
        toneDeltaPair: _ => new ToneDeltaPair(SecondaryContainer, Secondary, 10, TonePolarity.Nearer, false));

    public static readonly DynamicColor OnSecondaryContainer = new("on_secondary_container", s => s.SecondaryPalette, s => s.IsDark ? 90.0 : 30.0, false,
        background: _ => SecondaryContainer, contrastCurve: SurfaceForeground);

    // ---------------------------------------------------------------- tertiary
    public static readonly DynamicColor Tertiary = new("tertiary", s => s.TertiaryPalette, s => s.IsDark ? 80.0 : 40.0, true,
        background: HighestSurface, contrastCurve: AccentCurve,
        toneDeltaPair: _ => new ToneDeltaPair(TertiaryContainer, Tertiary, 10, TonePolarity.Nearer, false));

    public static readonly DynamicColor OnTertiary = new("on_tertiary", s => s.TertiaryPalette, s => s.IsDark ? 20.0 : 100.0, false,
        background: _ => Tertiary, contrastCurve: SurfaceForeground);

    public static readonly DynamicColor TertiaryContainer = new("tertiary_container", s => s.TertiaryPalette, s => s.IsDark ? 30.0 : 90.0, true,
        background: HighestSurface, contrastCurve: ContainerCurve,
        toneDeltaPair: _ => new ToneDeltaPair(TertiaryContainer, Tertiary, 10, TonePolarity.Nearer, false));

    public static readonly DynamicColor OnTertiaryContainer = new("on_tertiary_container", s => s.TertiaryPalette, s => s.IsDark ? 90.0 : 30.0, false,
        background: _ => TertiaryContainer, contrastCurve: SurfaceForeground);

    // ---------------------------------------------------------------- error
    public static readonly DynamicColor Error = new("error", s => s.ErrorPalette, s => s.IsDark ? 80.0 : 40.0, true,
        background: HighestSurface, contrastCurve: AccentCurve,
        toneDeltaPair: _ => new ToneDeltaPair(ErrorContainer, Error, 10, TonePolarity.Nearer, false));

    public static readonly DynamicColor OnError = new("on_error", s => s.ErrorPalette, s => s.IsDark ? 20.0 : 100.0, false,
        background: _ => Error, contrastCurve: SurfaceForeground);

    public static readonly DynamicColor ErrorContainer = new("error_container", s => s.ErrorPalette, s => s.IsDark ? 30.0 : 90.0, true,
        background: HighestSurface, contrastCurve: ContainerCurve,
        toneDeltaPair: _ => new ToneDeltaPair(ErrorContainer, Error, 10, TonePolarity.Nearer, false));

    public static readonly DynamicColor OnErrorContainer = new("on_error_container", s => s.ErrorPalette, s => s.IsDark ? 90.0 : 30.0, false,
        background: _ => ErrorContainer, contrastCurve: SurfaceForeground);

    // ---------------------------------------------------------------- fixed (same in light and dark)
    public static readonly DynamicColor PrimaryFixed = Fixed("primary_fixed", s => s.PrimaryPalette, 90, () => PrimaryFixed, () => PrimaryFixedDim);
    public static readonly DynamicColor PrimaryFixedDim = Fixed("primary_fixed_dim", s => s.PrimaryPalette, 80, () => PrimaryFixed, () => PrimaryFixedDim);
    public static readonly DynamicColor OnPrimaryFixed = OnFixed("on_primary_fixed", s => s.PrimaryPalette, 10, () => PrimaryFixedDim, () => PrimaryFixed, SurfaceForeground);
    public static readonly DynamicColor OnPrimaryFixedVariant = OnFixed("on_primary_fixed_variant", s => s.PrimaryPalette, 30, () => PrimaryFixedDim, () => PrimaryFixed, OnFixedVariantCurve);

    public static readonly DynamicColor SecondaryFixed = Fixed("secondary_fixed", s => s.SecondaryPalette, 90, () => SecondaryFixed, () => SecondaryFixedDim);
    public static readonly DynamicColor SecondaryFixedDim = Fixed("secondary_fixed_dim", s => s.SecondaryPalette, 80, () => SecondaryFixed, () => SecondaryFixedDim);
    public static readonly DynamicColor OnSecondaryFixed = OnFixed("on_secondary_fixed", s => s.SecondaryPalette, 10, () => SecondaryFixedDim, () => SecondaryFixed, SurfaceForeground);
    public static readonly DynamicColor OnSecondaryFixedVariant = OnFixed("on_secondary_fixed_variant", s => s.SecondaryPalette, 30, () => SecondaryFixedDim, () => SecondaryFixed, OnFixedVariantCurve);

    public static readonly DynamicColor TertiaryFixed = Fixed("tertiary_fixed", s => s.TertiaryPalette, 90, () => TertiaryFixed, () => TertiaryFixedDim);
    public static readonly DynamicColor TertiaryFixedDim = Fixed("tertiary_fixed_dim", s => s.TertiaryPalette, 80, () => TertiaryFixed, () => TertiaryFixedDim);
    public static readonly DynamicColor OnTertiaryFixed = OnFixed("on_tertiary_fixed", s => s.TertiaryPalette, 10, () => TertiaryFixedDim, () => TertiaryFixed, SurfaceForeground);
    public static readonly DynamicColor OnTertiaryFixedVariant = OnFixed("on_tertiary_fixed_variant", s => s.TertiaryPalette, 30, () => TertiaryFixedDim, () => TertiaryFixed, OnFixedVariantCurve);

    private static DynamicColor Fixed(string name, Func<DynamicScheme, TonalPalette> palette, double tone, Func<DynamicColor> fixedColor, Func<DynamicColor> fixedDim)
        => new(name, palette, _ => tone, true,
            background: HighestSurface, contrastCurve: ContainerCurve,
            toneDeltaPair: _ => new ToneDeltaPair(fixedColor(), fixedDim(), 10, TonePolarity.Lighter, true));

    private static DynamicColor OnFixed(string name, Func<DynamicScheme, TonalPalette> palette, double tone, Func<DynamicColor> background, Func<DynamicColor> secondBackground, ContrastCurve curve)
        => new(name, palette, _ => tone, false,
            background: _ => background(), secondBackground: _ => secondBackground(), contrastCurve: curve);

    /// <summary>The <see cref="DynamicColor"/> behind a <see cref="MaterialColorRole"/>.</summary>
    public static DynamicColor ForRole(MaterialColorRole role) => role switch
    {
        MaterialColorRole.Primary => Primary,
        MaterialColorRole.OnPrimary => OnPrimary,
        MaterialColorRole.PrimaryContainer => PrimaryContainer,
        MaterialColorRole.OnPrimaryContainer => OnPrimaryContainer,
        MaterialColorRole.InversePrimary => InversePrimary,
        MaterialColorRole.PrimaryFixed => PrimaryFixed,
        MaterialColorRole.PrimaryFixedDim => PrimaryFixedDim,
        MaterialColorRole.OnPrimaryFixed => OnPrimaryFixed,
        MaterialColorRole.OnPrimaryFixedVariant => OnPrimaryFixedVariant,
        MaterialColorRole.Secondary => Secondary,
        MaterialColorRole.OnSecondary => OnSecondary,
        MaterialColorRole.SecondaryContainer => SecondaryContainer,
        MaterialColorRole.OnSecondaryContainer => OnSecondaryContainer,
        MaterialColorRole.SecondaryFixed => SecondaryFixed,
        MaterialColorRole.SecondaryFixedDim => SecondaryFixedDim,
        MaterialColorRole.OnSecondaryFixed => OnSecondaryFixed,
        MaterialColorRole.OnSecondaryFixedVariant => OnSecondaryFixedVariant,
        MaterialColorRole.Tertiary => Tertiary,
        MaterialColorRole.OnTertiary => OnTertiary,
        MaterialColorRole.TertiaryContainer => TertiaryContainer,
        MaterialColorRole.OnTertiaryContainer => OnTertiaryContainer,
        MaterialColorRole.TertiaryFixed => TertiaryFixed,
        MaterialColorRole.TertiaryFixedDim => TertiaryFixedDim,
        MaterialColorRole.OnTertiaryFixed => OnTertiaryFixed,
        MaterialColorRole.OnTertiaryFixedVariant => OnTertiaryFixedVariant,
        MaterialColorRole.Error => Error,
        MaterialColorRole.OnError => OnError,
        MaterialColorRole.ErrorContainer => ErrorContainer,
        MaterialColorRole.OnErrorContainer => OnErrorContainer,
        MaterialColorRole.Background => Background,
        MaterialColorRole.OnBackground => OnBackground,
        MaterialColorRole.Surface => Surface,
        MaterialColorRole.OnSurface => OnSurface,
        MaterialColorRole.SurfaceVariant => SurfaceVariant,
        MaterialColorRole.OnSurfaceVariant => OnSurfaceVariant,
        MaterialColorRole.SurfaceDim => SurfaceDim,
        MaterialColorRole.SurfaceBright => SurfaceBright,
        MaterialColorRole.SurfaceContainerLowest => SurfaceContainerLowest,
        MaterialColorRole.SurfaceContainerLow => SurfaceContainerLow,
        MaterialColorRole.SurfaceContainer => SurfaceContainer,
        MaterialColorRole.SurfaceContainerHigh => SurfaceContainerHigh,
        MaterialColorRole.SurfaceContainerHighest => SurfaceContainerHighest,
        MaterialColorRole.SurfaceTint => SurfaceTint,
        MaterialColorRole.InverseSurface => InverseSurface,
        MaterialColorRole.InverseOnSurface => InverseOnSurface,
        MaterialColorRole.Outline => Outline,
        MaterialColorRole.OutlineVariant => OutlineVariant,
        MaterialColorRole.Shadow => Shadow,
        MaterialColorRole.Scrim => Scrim,
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, null),
    };
}
