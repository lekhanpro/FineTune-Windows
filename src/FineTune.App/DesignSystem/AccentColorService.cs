// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace FineTune.DesignSystem;

/// <summary>
/// Keeps the <c>FineTuneAccent*</c> resources in sync with the Windows system accent colour
/// (<c>UISettings.GetColorValue(UIColorType.Accent)</c>, spec §6). The brushes declared in <c>ThemeResources.xaml</c>
/// are mutated in place so every <c>{StaticResource}</c> / <c>{ThemeResource}</c> consumer updates live.
/// Call <see cref="Start"/> once on the UI thread after the resources are merged.
/// </summary>
public static class AccentColorService
{
    public const string AccentColorKey = "FineTuneAccentColor";
    public const string AccentBrushKey = "FineTuneAccentBrush";
    public const string AccentLight1BrushKey = "FineTuneAccentLight1Brush";
    public const string AccentDark1BrushKey = "FineTuneAccentDark1Brush";
    public const string AccentGradientBrushKey = "FineTuneAccentGradientBrush";

    private static UISettings? _settings;
    private static ResourceDictionary? _resources;
    private static DispatcherQueue? _dispatcher;
    private static Color _current = DesignTokens.FallbackAccent;
    private static Color _light1 = Lighten(DesignTokens.FallbackAccent, 0.18);
    private static Color _dark1 = Darken(DesignTokens.FallbackAccent, 0.18);

    /// <summary>Current system accent colour.</summary>
    public static Color Current => _current;

    /// <summary>Lighter accent shade (<c>UIColorType.AccentLight1</c>).</summary>
    public static Color Light1 => _light1;

    /// <summary>Darker accent shade (<c>UIColorType.AccentDark1</c>).</summary>
    public static Color Dark1 => _dark1;

    /// <summary>Raised on the UI thread after the accent resources changed.</summary>
    public static event EventHandler? AccentChanged;

    /// <summary>Reads the current accent, writes the resources and subscribes to changes.</summary>
    public static void Start(ResourceDictionary resources, DispatcherQueue dispatcher)
    {
        ArgumentNullException.ThrowIfNull(resources);
        ArgumentNullException.ThrowIfNull(dispatcher);
        Stop();
        _resources = resources;
        _dispatcher = dispatcher;
        try
        {
            _settings = new UISettings();
            _settings.ColorValuesChanged += OnColorValuesChanged;
        }
        catch (Exception)
        {
            _settings = null; // UISettings unavailable (very old OS / restricted session): keep the fallback accent.
        }
        Refresh();
    }

    /// <summary>Unsubscribes from <c>UISettings.ColorValuesChanged</c>.</summary>
    public static void Stop()
    {
        if (_settings is not null)
        {
            _settings.ColorValuesChanged -= OnColorValuesChanged;
            _settings = null;
        }
        _resources = null;
        _dispatcher = null;
    }

    /// <summary>Re-reads the accent colours and updates the resources (UI thread).</summary>
    public static void Refresh()
    {
        if (_settings is not null)
        {
            try
            {
                _current = _settings.GetColorValue(UIColorType.Accent);
                _light1 = _settings.GetColorValue(UIColorType.AccentLight1);
                _dark1 = _settings.GetColorValue(UIColorType.AccentDark1);
            }
            catch (Exception)
            {
                _current = DesignTokens.FallbackAccent;
                _light1 = Lighten(_current, 0.18);
                _dark1 = Darken(_current, 0.18);
            }
        }
        if (_resources is not null) ApplyTo(_resources);
        AccentChanged?.Invoke(null, EventArgs.Empty);
    }

    private static void OnColorValuesChanged(UISettings sender, object args)
    {
        // Raised on a background thread.
        var dispatcher = _dispatcher;
        dispatcher?.TryEnqueue(DispatcherQueuePriority.Normal, Refresh);
    }

    private static void ApplyTo(ResourceDictionary resources)
    {
        resources[AccentColorKey] = _current;
        SetBrushColor(resources, AccentBrushKey, _current);
        SetBrushColor(resources, AccentLight1BrushKey, _light1);
        SetBrushColor(resources, AccentDark1BrushKey, _dark1);
        if (Find(resources, AccentGradientBrushKey) is LinearGradientBrush gradient && gradient.GradientStops.Count >= 2)
        {
            gradient.GradientStops[0].Color = _light1;
            gradient.GradientStops[gradient.GradientStops.Count - 1].Color = _dark1;
        }
        else
        {
            resources[AccentGradientBrushKey] = CreateGradient(_light1, _dark1);
        }
    }

    private static void SetBrushColor(ResourceDictionary resources, string key, Color color)
    {
        if (Find(resources, key) is SolidColorBrush brush) brush.Color = color;
        else resources[key] = new SolidColorBrush(color);
    }

    private static object? Find(ResourceDictionary dictionary, string key)
    {
        if (dictionary.TryGetValue(key, out object? value)) return value;
        foreach (var merged in dictionary.MergedDictionaries)
        {
            object? found = Find(merged, key);
            if (found is not null) return found;
        }
        return null;
    }

    /// <summary>Default-device badge gradient (top-left light → bottom-right dark).</summary>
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

    private static Color Lighten(Color c, double amount) => Color.FromArgb(
        c.A,
        (byte)Math.Round(c.R + (255 - c.R) * amount),
        (byte)Math.Round(c.G + (255 - c.G) * amount),
        (byte)Math.Round(c.B + (255 - c.B) * amount));

    private static Color Darken(Color c, double amount) => Color.FromArgb(
        c.A,
        (byte)Math.Round(c.R * (1 - amount)),
        (byte)Math.Round(c.G * (1 - amount)),
        (byte)Math.Round(c.B * (1 - amount)));
}
