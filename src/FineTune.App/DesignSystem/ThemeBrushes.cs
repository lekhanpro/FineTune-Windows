// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace FineTune.DesignSystem;

/// <summary>
/// Resolves <c>ThemeResources.xaml</c> theme brushes from code for a given element's <see cref="FrameworkElement.ActualTheme"/>
/// (code-behind equivalent of <c>{ThemeResource}</c>). Falls back to brushes built from <see cref="DesignTokens"/> when
/// the dictionary is not merged (design-time / unit hosting).
/// </summary>
public static class ThemeBrushes
{
    private static AccessibilitySettings? _accessibility;
    private static readonly Dictionary<(string Key, bool Dark), SolidColorBrush> FallbackCache = new();

    /// <summary>True when the element renders dark.</summary>
    public static bool IsDark(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.ActualTheme == ElementTheme.Dark;
    }

    /// <summary>Theme-aware lookup of <paramref name="key"/> for <paramref name="element"/>.</summary>
    public static Brush Get(FrameworkElement element, string key)
    {
        bool dark = IsDark(element);
        bool highContrast = SafeHighContrast();
        if (Application.Current?.Resources is { } resources)
        {
            if (TryFind(resources, key, highContrast ? "HighContrast" : dark ? "Dark" : "Light", out var brush)) return brush;
            if (dark && TryFind(resources, key, "Default", out brush)) return brush;
            if (FindPlain(resources, key) is Brush plainBrush) return plainBrush;
        }
        return Fallback(key, dark);
    }

    /// <summary>Theme-aware colour of a solid brush key (fallback: transparent).</summary>
    public static Color GetColor(FrameworkElement element, string key)
        => Get(element, key) is SolidColorBrush solid ? solid.Color : DesignTokens.Clear;

    private static bool SafeHighContrast()
    {
        try
        {
            _accessibility ??= new AccessibilitySettings();
            return _accessibility.HighContrast;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool TryFind(ResourceDictionary dictionary, string key, string themeKey, out Brush brush)
    {
        if (dictionary.ThemeDictionaries.TryGetValue(themeKey, out object? themed) &&
            themed is ResourceDictionary themeDictionary &&
            themeDictionary.TryGetValue(key, out object? value) && value is Brush found)
        {
            brush = found;
            return true;
        }
        foreach (var merged in dictionary.MergedDictionaries)
        {
            if (TryFind(merged, key, themeKey, out brush)) return true;
        }
        brush = null!;
        return false;
    }

    private static object? FindPlain(ResourceDictionary dictionary, string key)
    {
        if (dictionary.TryGetValue(key, out object? value)) return value;
        foreach (var merged in dictionary.MergedDictionaries)
        {
            object? found = FindPlain(merged, key);
            if (found is not null) return found;
        }
        return null;
    }

    private static Brush Fallback(string key, bool dark)
    {
        if (key == "FineTuneAccentBrush") return new SolidColorBrush(AccentColorService.Current);
        if (key == "FineTuneAccentGradientBrush") return AccentColorService.CreateGradient(AccentColorService.Light1, AccentColorService.Dark1);
        lock (FallbackCache)
        {
            if (FallbackCache.TryGetValue((key, dark), out var cached)) return cached;
            Color color = key switch
            {
                "FineTuneHoverSurfaceBrush" => DesignTokens.HoverSurface(dark),
                "FineTunePressedSurfaceBrush" => dark ? DesignTokens.PressedSurfaceDark : DesignTokens.PressedSurfaceLight,
                "FineTuneHairlineBrush" => dark ? DesignTokens.HairlineDark : DesignTokens.HairlineLight,
                "FineTuneRecessedBrush" => dark ? DesignTokens.RecessedDark : DesignTokens.RecessedLight,
                "FineTunePopupOverlayBrush" => DesignTokens.PopupOverlay(dark),
                "FineTunePopupFallbackBrush" => dark ? DesignTokens.PopupFallbackDark : DesignTokens.PopupFallbackLight,
                "FineTuneMuteRedBrush" => dark ? DesignTokens.MuteRedDark : DesignTokens.MuteRedLight,
                "FineTuneVUGreenBrush" => dark ? DesignTokens.VUGreenDark : DesignTokens.VUGreenLight,
                "FineTuneVUYellowBrush" => dark ? DesignTokens.VUYellowDark : DesignTokens.VUYellowLight,
                "FineTuneVUOrangeBrush" => dark ? DesignTokens.VUOrangeDark : DesignTokens.VUOrangeLight,
                "FineTuneVURedBrush" => dark ? DesignTokens.VURedDark : DesignTokens.VURedLight,
                "FineTuneVUMutedBrush" => dark ? DesignTokens.VUMutedDark : DesignTokens.VUMutedLight,
                "FineTuneVUUnlitBrush" => dark ? DesignTokens.VUUnlitDark : DesignTokens.VUUnlitLight,
                "FineTuneTextPrimaryBrush" => dark ? Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xE4, 0x00, 0x00, 0x00),
                "FineTuneTextSecondaryBrush" => dark ? Color.FromArgb(0xC5, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x9E, 0x00, 0x00, 0x00),
                "FineTuneTextTertiaryBrush" => dark ? Color.FromArgb(0x87, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x72, 0x00, 0x00, 0x00),
                "FineTuneOnAccentBrush" => Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF),
                "FineTuneBadgeBrush" => dark ? Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x0F, 0x00, 0x00, 0x00),
                "FineTuneSliderTrackBrush" => dark ? Color.FromArgb(0x29, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x1F, 0x00, 0x00, 0x00),
                "FineTuneSliderMutedFillBrush" => Color.FromArgb(0xFF, 0x8E, 0x8E, 0x93),
                "FineTunePillIndicatorBrush" => dark ? Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF),
                _ => DesignTokens.Clear,
            };
            var brush = new SolidColorBrush(color);
            FallbackCache[(key, dark)] = brush;
            return brush;
        }
    }
}
