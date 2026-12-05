// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.DesignSystem;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FineTune.Components;

/// <summary>
/// Device glyph tile (spec §6 <c>DeviceBadge</c>): rounded square with the device's Segoe Fluent glyph; the default
/// device gets the system-accent gradient with a white glyph, other devices a subtle neutral tile.
/// </summary>
public sealed partial class DeviceBadge : UserControl
{
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(DeviceBadge), new PropertyMetadata(Glyphs.Speakers, OnVisualChanged));

    public static readonly DependencyProperty IsDefaultProperty = DependencyProperty.Register(
        nameof(IsDefault), typeof(bool), typeof(DeviceBadge), new PropertyMetadata(false, OnVisualChanged));

    public static readonly DependencyProperty BadgeSizeProperty = DependencyProperty.Register(
        nameof(BadgeSize), typeof(double), typeof(DeviceBadge), new PropertyMetadata(DesignTokens.DeviceBadgeSize, OnVisualChanged));

    public DeviceBadge()
    {
        InitializeComponent();
        ActualThemeChanged += (_, _) => UpdateVisual();
        UpdateVisual();
    }

    /// <summary>Segoe Fluent Icons glyph (row view-model <c>Glyph</c>).</summary>
    public string? Glyph
    {
        get => (string?)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    /// <summary>Accent gradient when true.</summary>
    public bool IsDefault
    {
        get => (bool)GetValue(IsDefaultProperty);
        set => SetValue(IsDefaultProperty, value);
    }

    /// <summary>Tile edge length in DIPs (default 28).</summary>
    public double BadgeSize
    {
        get => (double)GetValue(BadgeSizeProperty);
        set => SetValue(BadgeSizeProperty, value);
    }

    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((DeviceBadge)d).UpdateVisual();

    private void UpdateVisual()
    {
        double size = double.IsNaN(BadgeSize) || BadgeSize <= 0 ? DesignTokens.DeviceBadgeSize : BadgeSize;
        Tile.Width = size;
        Tile.Height = size;
        Tile.CornerRadius = new CornerRadius(Math.Min(DesignTokens.ButtonCornerRadius, size / 4.0));
        GlyphText.FontSize = Math.Round(size * 0.5);
        GlyphText.Text = string.IsNullOrEmpty(Glyph) ? Glyphs.Speakers : Glyph;

        if (IsDefault)
        {
            Tile.Background = ThemeBrushes.Get(this, "FineTuneAccentGradientBrush");
            Tile.BorderBrush = ThemeBrushes.Get(this, "FineTuneClearBrush");
            GlyphText.Foreground = ThemeBrushes.Get(this, "FineTuneOnAccentBrush");
        }
        else
        {
            Tile.Background = ThemeBrushes.Get(this, "FineTuneBadgeBrush");
            Tile.BorderBrush = ThemeBrushes.Get(this, "FineTuneHairlineBrush");
            GlyphText.Foreground = ThemeBrushes.Get(this, "FineTuneTextSecondaryBrush");
        }
    }
}
