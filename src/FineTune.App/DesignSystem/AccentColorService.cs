// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Material;
using FineTune.Material.ColorScience;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace FineTune.DesignSystem;

/// <summary>
/// Legacy resource bridge kept as a thin alias layer over the Material 3 theme. On every
/// <see cref="ThemeService.ThemeChanged"/> (including <c>Started</c>) it binds the retired <c>FineTune*Brush</c> keys of
/// the <c>ThemeResources.xaml</c> Light / Dark theme dictionaries to the <b>same live brush instances</b> as their M3
/// roles (<see cref="ThemeBrushes.LegacyAliases"/>), so <c>{ThemeResource FineTune…}</c> consumers follow the seed colour,
/// light/dark and contrast changes. <c>FineTuneAccent*</c> mirror M3 <c>Primary</c>. New code should use the
/// <c>M3*</c> resources directly. Call <see cref="Start"/> once on the UI thread (before or after
/// <c>ThemeService.Current.Start</c>; binding happens as soon as the theme service has started).
/// </summary>
public static class AccentColorService
{
    public const string AccentColorKey = "FineTuneAccentColor";
    public const string AccentBrushKey = "FineTuneAccentBrush";
    public const string AccentLight1BrushKey = "FineTuneAccentLight1Brush";
    public const string AccentDark1BrushKey = "FineTuneAccentDark1Brush";
    public const string AccentGradientBrushKey = "FineTuneAccentGradientBrush";

    /// <summary>Key that identifies the legacy dictionary (<c>ThemeResources.xaml</c>) among the merged dictionaries.</summary>
    private const string LegacyMarkerKey = "FineTuneHoverSurfaceBrush";

    /// <summary>Alpha of the second gradient stop (upstream badge: accent → accent at 78 %).</summary>
    private const byte GradientEndAlpha = 0xC7;

    private static ResourceDictionary? _resources;
    private static DispatcherQueue? _dispatcher;
    private static bool _subscribed;
    private static Color _current = DesignTokens.FallbackAccent;
    private static Color _light1 = DesignTokens.FallbackAccent;
    private static Color _dark1 = DesignTokens.FallbackAccent;

    /// <summary>Current seed colour (Windows accent or the user's seed).</summary>
    public static Color Current => _current;

    /// <summary>M3 Primary of the dark scheme (lighter tone).</summary>
    public static Color Light1 => _light1;

    /// <summary>M3 Primary of the light scheme (darker tone).</summary>
    public static Color Dark1 => _dark1;

    /// <summary>Raised on the UI thread after the aliases were re-bound / recoloured.</summary>
    public static event EventHandler? AccentChanged;

    /// <summary>Starts following <see cref="ThemeService.ThemeChanged"/> and binds the aliases when possible.</summary>
    public static void Start(ResourceDictionary resources, DispatcherQueue dispatcher)
    {
        ArgumentNullException.ThrowIfNull(resources);
        ArgumentNullException.ThrowIfNull(dispatcher);
        Stop();
        _resources = resources;
        _dispatcher = dispatcher;
        ThemeService.Current.ThemeChanged += OnThemeChanged;
        _subscribed = true;
        Refresh();
    }

    /// <summary>Stops following <see cref="ThemeService.ThemeChanged"/> (the aliases keep their brushes).</summary>
    public static void Stop()
    {
        if (_subscribed)
        {
            ThemeService.Current.ThemeChanged -= OnThemeChanged;
            _subscribed = false;
        }
        _resources = null;
        _dispatcher = null;
    }

    /// <summary>Re-reads the M3 colours and re-binds the aliases (UI thread).</summary>
    public static void Refresh()
    {
        var theme = ThemeService.Current;
        if (!theme.IsStarted || theme.LightScheme is null || theme.DarkScheme is null)
        {
            // Not started: reading ThemeService.Palette now would create a detached palette. Wait for ThemeChanged(Started).
            _current = _light1 = _dark1 = DesignTokens.FallbackAccent;
            return;
        }
        _current = ThemeService.ToColor(theme.SeedArgb);
        _dark1 = theme.GetColor(MaterialColorRole.Primary, dark: false);
        _light1 = theme.GetColor(MaterialColorRole.Primary, dark: true);
        if (_resources is not null) BindAliases(_resources, theme);
        AccentChanged?.Invoke(null, EventArgs.Empty);
    }

    private static void OnThemeChanged(object? sender, ThemeChangedEventArgs e)
    {
        var dispatcher = _dispatcher;
        if (dispatcher is null || dispatcher.HasThreadAccess) Refresh();
        else dispatcher.TryEnqueue(DispatcherQueuePriority.Normal, Refresh);
    }

    private static void BindAliases(ResourceDictionary appResources, ThemeService theme)
    {
        ResourceDictionary? legacy = FindLegacyDictionary(appResources);
        if (legacy is null) return;
        ResourceDictionary palette = theme.Palette;
        BindTheme(legacy, palette, ThemeService.LightKey, theme.GetColor(MaterialColorRole.Primary, dark: false));
        BindTheme(legacy, palette, ThemeService.DarkKey, theme.GetColor(MaterialColorRole.Primary, dark: true));
    }

    private static void BindTheme(ResourceDictionary legacy, ResourceDictionary palette, string themeKey, Color primary)
    {
        if (!legacy.ThemeDictionaries.TryGetValue(themeKey, out object? l) || l is not ResourceDictionary legacyTheme) return;
        if (!palette.ThemeDictionaries.TryGetValue(themeKey, out object? p) || p is not ResourceDictionary paletteTheme) return;

        foreach (var (legacyKey, m3Key) in ThemeBrushes.LegacyAliases)
        {
            if (legacyKey == AccentGradientBrushKey) continue;
            if (!paletteTheme.TryGetValue(m3Key, out object? value) || value is not Brush brush) continue;
            if (legacyTheme.TryGetValue(legacyKey, out object? existing) && ReferenceEquals(existing, brush)) continue;
            legacyTheme[legacyKey] = brush;
        }

        legacyTheme[AccentColorKey] = primary;
        Color end = Color.FromArgb(GradientEndAlpha, primary.R, primary.G, primary.B);
        if (legacyTheme.TryGetValue(AccentGradientBrushKey, out object? g) && g is LinearGradientBrush gradient && gradient.GradientStops.Count >= 2)
        {
            gradient.GradientStops[0].Color = primary;
            gradient.GradientStops[gradient.GradientStops.Count - 1].Color = end;
        }
        else
        {
            legacyTheme[AccentGradientBrushKey] = CreateGradient(primary, end);
        }
    }

    private static ResourceDictionary? FindLegacyDictionary(ResourceDictionary dictionary)
    {
        if (dictionary.ThemeDictionaries.TryGetValue(ThemeService.LightKey, out object? light)
            && light is ResourceDictionary lightDict && lightDict.ContainsKey(LegacyMarkerKey))
        {
            return dictionary;
        }
        foreach (ResourceDictionary merged in dictionary.MergedDictionaries)
        {
            ResourceDictionary? found = FindLegacyDictionary(merged);
            if (found is not null) return found;
        }
        return null;
    }

    /// <summary>Two-stop diagonal gradient (top-left → bottom-right).</summary>
    public static LinearGradientBrush CreateGradient(Color from, Color to)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(1, 1),
        };
        brush.GradientStops.Add(new GradientStop { Color = from, Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = to, Offset = 1 });
        return brush;
    }
}
