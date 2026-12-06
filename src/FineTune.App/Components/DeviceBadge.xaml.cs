// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.DesignSystem;
using FineTune.Material;
using FineTune.Material.ColorScience;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FineTune.Components;

/// <summary>
/// Device glyph disc (upstream <c>DeviceBadge</c>, 28 pt circle with a 20 pt glyph) in Material 3: the default device
/// uses <c>primary</c> with an <c>onPrimary</c> glyph, other devices <c>surfaceContainerHighest</c> with an
/// <c>onSurfaceVariant</c> glyph. Decorative (hidden from UI Automation; the row name carries the meaning).
/// <see cref="Glyph"/> is a Material Symbols Rounded code point (<see cref="M3Glyphs.ForDevice"/>); legacy Segoe Fluent
/// device glyphs from <see cref="Glyphs"/> are translated to their Material equivalents so older callers keep working.
/// </summary>
public sealed partial class DeviceBadge : UserControl
{
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(DeviceBadge), new PropertyMetadata(M3Glyphs.Speaker, OnVisualChanged));

    public static readonly DependencyProperty IsDefaultProperty = DependencyProperty.Register(
        nameof(IsDefault), typeof(bool), typeof(DeviceBadge), new PropertyMetadata(false, OnVisualChanged));

    public static readonly DependencyProperty BadgeSizeProperty = DependencyProperty.Register(
        nameof(BadgeSize), typeof(double), typeof(DeviceBadge), new PropertyMetadata(DesignTokens.DeviceBadgeSize, OnVisualChanged));

    /// <summary>Legacy Segoe Fluent device glyph → Material Symbols glyph (via the icon catalog keys).</summary>
    private static readonly Dictionary<string, string> LegacyGlyphs = BuildLegacyMap();

    /// <summary>Every Material glyph the popup can pass (never re-mapped even if it collides with a Segoe code point).</summary>
    private static readonly HashSet<string> MaterialGlyphs = BuildMaterialSet();

    public DeviceBadge()
    {
        InitializeComponent();
        ActualThemeChanged += (_, _) => UpdateVisual();
        Loaded += (_, _) =>
        {
            ThemeService.Current.ThemeChanged -= OnThemeChanged;
            ThemeService.Current.ThemeChanged += OnThemeChanged;
            UpdateVisual();
        };
        Unloaded += (_, _) => ThemeService.Current.ThemeChanged -= OnThemeChanged;
        UpdateVisual();
    }

    /// <summary>Material Symbols glyph (row view-model <c>Glyph</c>); legacy Segoe device glyphs are translated.</summary>
    public string? Glyph
    {
        get => (string?)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    /// <summary>Primary disc when true (system default device).</summary>
    public bool IsDefault
    {
        get => (bool)GetValue(IsDefaultProperty);
        set => SetValue(IsDefaultProperty, value);
    }

    /// <summary>Disc diameter in DIPs (default <see cref="DesignTokens.DeviceBadgeSize"/>).</summary>
    public double BadgeSize
    {
        get => (double)GetValue(BadgeSizeProperty);
        set => SetValue(BadgeSizeProperty, value);
    }

    /// <summary>Resolves a glyph for display: Material glyphs pass through, legacy Segoe device glyphs are mapped.</summary>
    public static string ResolveGlyph(string? glyph)
    {
        if (string.IsNullOrEmpty(glyph)) return M3Glyphs.Speaker;
        if (MaterialGlyphs.Contains(glyph)) return glyph;
        return LegacyGlyphs.TryGetValue(glyph, out string? mapped) ? mapped : glyph;
    }

    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((DeviceBadge)d).UpdateVisual();

    private void OnThemeChanged(object? sender, ThemeChangedEventArgs e) => UpdateVisual();

    private void UpdateVisual()
    {
        double size = double.IsNaN(BadgeSize) || BadgeSize <= 0 ? DesignTokens.DeviceBadgeSize : BadgeSize;
        Tile.Width = size;
        Tile.Height = size;
        Tile.CornerRadius = new CornerRadius(size / 2);
        Icon.Size = Math.Round(size * 0.625);
        Icon.Glyph = ResolveGlyph(Glyph);
        Icon.Fill = IsDefault;

        var theme = ThemeService.Current;
        Tile.Background = theme.GetBrush(IsDefault ? MaterialColorRole.Primary : MaterialColorRole.SurfaceContainerHighest, this);
        Icon.Foreground = theme.GetBrush(IsDefault ? MaterialColorRole.OnPrimary : MaterialColorRole.OnSurfaceVariant, this);
    }

    private static Dictionary<string, string> BuildLegacyMap()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var choice in Glyphs.DeviceIconGallery)
        {
            if (DeviceIconCatalog.Find(choice.Key) is { } entry) map.TryAdd(choice.Glyph, entry.Glyph);
        }
        map.TryAdd(Glyphs.Speaker, M3Glyphs.Speaker);
        map.TryAdd(Glyphs.Microphone2, M3Glyphs.Mic);
        map.TryAdd(Glyphs.Bluetooth, M3Glyphs.Bluetooth);
        return map;
    }

    private static HashSet<string> BuildMaterialSet()
    {
        var set = new HashSet<string>(StringComparer.Ordinal) { M3Glyphs.Speaker, M3Glyphs.Mic, M3Glyphs.Bluetooth, M3Glyphs.SpeakerGroup, M3Glyphs.Globe };
        foreach (var entry in DeviceIconCatalog.All) set.Add(entry.Glyph);
        return set;
    }
}
