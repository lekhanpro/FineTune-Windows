// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.DesignSystem;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FineTune.Components;

/// <summary>
/// Edit Mode clickable device icon (spec §6 <c>DeviceIconPicker</c>): the row's <see cref="DeviceBadge"/> as a button
/// that opens the custom icon override gallery ("Automatic" + <see cref="Glyphs.DeviceIconGallery"/>). The choice is
/// persisted through <see cref="DeviceRowViewModel.SetIconOverride"/> (<c>deviceIconOverrides</c>).
/// </summary>
public sealed partial class DeviceIconPicker : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(DeviceRowViewModel), typeof(DeviceIconPicker), new PropertyMetadata(null, OnViewModelChanged));

    public static readonly DependencyProperty BadgeSizeProperty = DependencyProperty.Register(
        nameof(BadgeSize), typeof(double), typeof(DeviceIconPicker), new PropertyMetadata(DesignTokens.DeviceBadgeSize));

    private const double TileGlyphSize = 18.0;

    public DeviceIconPicker()
    {
        InitializeComponent();
        GalleryFlyout.Opening += (_, _) => RebuildGallery();
        UpdateEnabled();
    }

    /// <summary>The device row (uses <c>Glyph</c>, <c>IsDefault</c>, <c>IconOverride</c>, <c>SetIconOverride</c>).</summary>
    public DeviceRowViewModel? ViewModel
    {
        get => (DeviceRowViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    /// <summary>Badge edge length in DIPs (default <see cref="DesignTokens.DeviceBadgeSize"/>).</summary>
    public double BadgeSize
    {
        get => (double)GetValue(BadgeSizeProperty);
        set => SetValue(BadgeSizeProperty, value);
    }

    private static void OnViewModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var picker = (DeviceIconPicker)d;
        if (picker.GalleryFlyout.IsOpen) picker.GalleryFlyout.Hide();
        picker.UpdateEnabled();
    }

    private void UpdateEnabled() => BadgeButton.IsEnabled = ViewModel is not null;

    private void OnAutomaticClick(object sender, RoutedEventArgs e)
    {
        GalleryFlyout.Hide();
        ViewModel?.SetIconOverride(null);
    }

    private void RebuildGallery()
    {
        var vm = ViewModel;
        Gallery.Children.Clear();
        string? current = vm?.IconOverride;
        bool hasOverride = Glyphs.GlyphForIconKey(current) is not null;
        AutomaticCheck.Text = hasOverride ? string.Empty : Glyphs.CheckMark;

        foreach (var choice in Glyphs.DeviceIconGallery)
        {
            bool selected = hasOverride && string.Equals(choice.Key, current, StringComparison.OrdinalIgnoreCase);
            Gallery.Children.Add(CreateTile(choice, selected));
        }
    }

    private Button CreateTile(DeviceIconChoice choice, bool selected)
    {
        var glyph = new TextBlock
        {
            Text = choice.Glyph,
            Style = (Style)Application.Current.Resources["FineTuneGlyphTextStyle"],
            FontSize = TileGlyphSize,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (selected) glyph.Foreground = (Brush)Application.Current.Resources["FineTuneAccentBrush"];

        var tile = new Button
        {
            Content = glyph,
            Width = 40,
            Height = 40,
            Margin = new Thickness(2),
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(DesignTokens.ButtonCornerRadius),
            BorderThickness = new Thickness(selected ? 1.5 : 1),
            Background = selected ? ThemeBrushes.Get(this, "FineTuneHoverSurfaceBrush") : ThemeBrushes.Get(this, "FineTuneBadgeBrush"),
            BorderBrush = selected
                ? (Brush)Application.Current.Resources["FineTuneAccentBrush"]
                : ThemeBrushes.Get(this, "FineTuneHairlineBrush"),
        };
        ToolTipService.SetToolTip(tile, choice.DisplayName);
        AutomationProperties.SetName(tile, choice.DisplayName);
        tile.Click += (_, _) =>
        {
            GalleryFlyout.Hide();
            ViewModel?.SetIconOverride(choice.Key);
        };
        return tile;
    }
}
