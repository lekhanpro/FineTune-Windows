// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Material;
using FineTune.Material.ColorScience;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace FineTune.DesignSystem;

/// <summary>
/// Theme-aware brush lookup from code (code-behind equivalent of <c>{ThemeResource}</c>). Since the Material 3
/// Expressive redesign this is a thin alias over <see cref="ThemeService"/>: M3 keys (<c>"M3Primary"</c>,
/// <c>"M3VuGreen"</c> …) resolve directly, and the retired <c>FineTune*Brush</c> keys map to their M3 colour role so
/// older call sites keep working. Brushes are the live, shared <see cref="ThemeService"/> brushes (updated in place on
/// seed / theme changes) — never mutate them; use <see cref="WithOpacity"/> for tinted copies.
/// </summary>
public static class ThemeBrushes
{
    private static readonly SolidColorBrush ClearBrush = new(DesignTokens.Clear);

    private static readonly Dictionary<string, string> LegacyKeys = new(StringComparer.Ordinal)
    {
        ["FineTuneHoverSurfaceBrush"] = "M3SurfaceContainerHigh",
        ["FineTunePressedSurfaceBrush"] = "M3SurfaceContainerHighest",
        ["FineTuneHairlineBrush"] = "M3OutlineVariant",
        ["FineTuneSeparatorBrush"] = "M3OutlineVariant",
        ["FineTuneRecessedBrush"] = "M3SurfaceContainerHighest",
        ["FineTunePopupOverlayBrush"] = "M3SurfaceContainer",
        ["FineTunePopupFallbackBrush"] = "M3SurfaceContainer",
        ["FineTuneMuteRedBrush"] = "M3Error",
        ["FineTuneTextPrimaryBrush"] = "M3OnSurface",
        ["FineTuneTextSecondaryBrush"] = "M3OnSurfaceVariant",
        // Tertiary text used the outline role before; M3 Outline is < 4.5:1 on the popup surface, so it maps to
        // OnSurfaceVariant to keep body text accessible.
        ["FineTuneTextTertiaryBrush"] = "M3OnSurfaceVariant",
        ["FineTuneVUGreenBrush"] = "M3VuGreen",
        ["FineTuneVUYellowBrush"] = "M3VuYellow",
        ["FineTuneVUOrangeBrush"] = "M3VuOrange",
        ["FineTuneVURedBrush"] = "M3VuRed",
        ["FineTuneVUMutedBrush"] = "M3Outline",
        ["FineTuneVUUnlitBrush"] = "M3VuUnlit",
        ["FineTuneSliderTrackBrush"] = "M3SecondaryContainer",
        ["FineTuneSliderThumbBrush"] = "M3Primary",
        ["FineTuneSliderThumbBorderBrush"] = "M3Primary",
        ["FineTuneSliderMutedFillBrush"] = "M3Outline",
        ["FineTuneSliderTickBrush"] = "M3OnSurfaceVariant",
        ["FineTunePillBackgroundBrush"] = "M3SurfaceContainerHighest",
        ["FineTunePillIndicatorBrush"] = "M3Primary",
        ["FineTunePillIndicatorBorderBrush"] = "M3Primary",
        ["FineTuneBadgeBrush"] = "M3SurfaceContainerHighest",
        ["FineTuneEditorBackgroundBrush"] = "M3SurfaceContainerHighest",
        ["FineTuneCalloutBackgroundBrush"] = "M3TertiaryContainer",
        ["FineTuneCalloutBorderBrush"] = "M3Tertiary",
        ["FineTuneWarningBrush"] = "M3Warning",
        ["FineTuneAccentBrush"] = "M3Primary",
        ["FineTuneAccentLight1Brush"] = "M3Primary",
        ["FineTuneAccentDark1Brush"] = "M3Primary",
        ["FineTuneAccentGradientBrush"] = "M3Primary",
        ["FineTuneOnAccentBrush"] = "M3OnPrimary",
    };

    /// <summary>
    /// Retired <c>FineTune*Brush</c> key → M3 brush key. <see cref="AccentColorService"/> binds the
    /// <c>ThemeResources.xaml</c> theme dictionaries to these live M3 brushes (same instances).
    /// </summary>
    public static IReadOnlyDictionary<string, string> LegacyAliases => LegacyKeys;

    /// <summary>True when the element renders dark.</summary>
    public static bool IsDark(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.ActualTheme == ElementTheme.Dark;
    }

    /// <summary>Theme-aware brush of an M3 key or a legacy <c>FineTune*</c> key for <paramref name="element"/>.</summary>
    public static Brush Get(FrameworkElement element, string key)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(key);
        if (key is "FineTuneClearBrush") return ClearBrush;
        string m3 = LegacyKeys.TryGetValue(key, out var mapped) ? mapped : key;
        return ThemeService.Current.GetBrush(m3, element);
    }

    /// <summary>Live brush of a colour role for <paramref name="element"/>.</summary>
    public static SolidColorBrush Get(FrameworkElement element, MaterialColorRole role)
    {
        ArgumentNullException.ThrowIfNull(element);
        return ThemeService.Current.GetBrush(role, element);
    }

    /// <summary>Theme-aware colour of a solid brush key (fallback: transparent).</summary>
    public static Color GetColor(FrameworkElement element, string key)
        => Get(element, key) is SolidColorBrush solid ? solid.Color : DesignTokens.Clear;

    /// <summary>A new brush of <paramref name="role"/> at <paramref name="opacity"/> (state layers, tinted fills).</summary>
    public static SolidColorBrush WithOpacity(FrameworkElement element, MaterialColorRole role, double opacity)
    {
        Color c = Get(element, role).Color;
        c.A = (byte)Math.Round(Math.Clamp(opacity, 0, 1) * c.A);
        return new SolidColorBrush(c);
    }

    /// <summary>Transparent brush (shared).</summary>
    public static SolidColorBrush Clear => ClearBrush;
}
