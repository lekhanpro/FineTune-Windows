// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Material.ColorScience;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FineTune.Material;

public enum M3FabSize
{
    /// <summary>40 dp, 12 dp corners.</summary>
    Small,

    /// <summary>56 dp, 16 dp corners.</summary>
    Regular,

    /// <summary>96 dp, 28 dp corners.</summary>
    Large,
}

public enum M3FabColor
{
    PrimaryContainer,
    SecondaryContainer,
    TertiaryContainer,
    Primary,
    Secondary,
    Tertiary,
    Surface,
}

/// <summary>
/// Floating action button (and extended FAB when <see cref="Text"/> is set): tonal container, level-3 shadow
/// (level 4 on hover), corners tighten on press. Set <see cref="Label"/> for icon-only FABs.
/// </summary>
public sealed partial class M3Fab : M3ButtonBase
{
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(M3FabSize), typeof(M3Fab), new PropertyMetadata(M3FabSize.Regular, (d, _) => ((M3Fab)d).ApplyLayout()));

    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(M3Fab), new PropertyMetadata(string.Empty, (d, _) => ((M3Fab)d).ApplyLayout()));

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(M3Fab), new PropertyMetadata(string.Empty, (d, _) => ((M3Fab)d).ApplyLayout()));

    public static readonly DependencyProperty ColorStyleProperty = DependencyProperty.Register(
        nameof(ColorStyle), typeof(M3FabColor), typeof(M3Fab), new PropertyMetadata(M3FabColor.PrimaryContainer, (d, _) => ((M3Fab)d).RefreshVisuals()));

    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(M3Fab), new PropertyMetadata(string.Empty, (d, e) =>
        {
            string label = e.NewValue as string ?? string.Empty;
            ToolTipService.SetToolTip(d, string.IsNullOrEmpty(label) ? null : label);
        }));

    private readonly Border _container;
    private readonly Border _stateLayer;
    private readonly MaterialIcon _icon;
    private readonly TextBlock _text;
    private readonly M3SpringValue _radius;

    public M3Fab()
    {
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        _icon = new MaterialIcon { VerticalAlignment = VerticalAlignment.Center };
        _text = M3Typography.Create(M3TypeRole.TitleMedium);
        _text.VerticalAlignment = VerticalAlignment.Center;
        _text.TextTrimming = TextTrimming.None;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(_icon);
        row.Children.Add(_text);
        _stateLayer = new Border { IsHitTestVisible = false };
        var layers = new Grid();
        layers.Children.Add(_stateLayer);
        layers.Children.Add(row);
        _container = new Border { Child = layers };
        Root.Children.Add(_container);
        AddFocusRing();
        _radius = new M3SpringValue(16, M3Motion.FastSpatial, r =>
        {
            var cr = new CornerRadius(Math.Max(0, r));
            _container.CornerRadius = cr;
            _stateLayer.CornerRadius = cr;
            SetFocusRingShape(cr);
        });
        ApplyLayout();
    }

    public M3FabSize Size
    {
        get => (M3FabSize)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    /// <summary>Non-empty = extended FAB.</summary>
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public M3FabColor ColorStyle
    {
        get => (M3FabColor)GetValue(ColorStyleProperty);
        set => SetValue(ColorStyleProperty, value);
    }

    /// <summary>Accessible name and tooltip.</summary>
    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    protected override string? FallbackAutomationName => string.IsNullOrEmpty(Label) ? Text : Label;

    private double Side => Size switch { M3FabSize.Small => 40, M3FabSize.Large => 96, _ => 56 };

    private double RestRadius => Size switch { M3FabSize.Small => 12, M3FabSize.Large => 28, _ => 16 };

    private double TargetRadius => IsPressed ? RestRadius * 0.6 : RestRadius;

    private void ApplyLayout()
    {
        if (_radius is null) return;
        double side = Side;
        bool extended = !string.IsNullOrEmpty(Text);
        _container.Height = side;
        _container.MinWidth = side;
        _container.Width = extended ? double.NaN : side;
        _container.Padding = extended ? new Thickness(Size == M3FabSize.Large ? 28 : 16, 0, Size == M3FabSize.Large ? 28 : 20, 0) : new Thickness(0);
        _stateLayer.Margin = new Thickness(-_container.Padding.Left, 0, -_container.Padding.Right, 0);
        _icon.Size = Size == M3FabSize.Large ? 36 : 24;
        _icon.Glyph = Glyph ?? string.Empty;
        _icon.Visibility = string.IsNullOrEmpty(Glyph) ? Visibility.Collapsed : Visibility.Visible;
        _text.Text = Text ?? string.Empty;
        _text.Visibility = extended ? Visibility.Visible : Visibility.Collapsed;
        M3Typography.Apply(_text, Size == M3FabSize.Large ? M3TypeRole.HeadlineSmall : M3TypeRole.TitleMedium);
        _radius.Snap(TargetRadius);
        if (string.IsNullOrEmpty(AutomationProperties.GetName(this)) && extended) AutomationProperties.SetName(this, Text);
    }

    protected override void OnShapeStateChanged()
    {
        if (_radius is not null) _radius.Target = TargetRadius;
    }

    protected override void RefreshVisuals()
    {
        if (_radius is null) return;
        (MaterialColorRole container, MaterialColorRole content) = ColorStyle switch
        {
            M3FabColor.SecondaryContainer => (MaterialColorRole.SecondaryContainer, MaterialColorRole.OnSecondaryContainer),
            M3FabColor.TertiaryContainer => (MaterialColorRole.TertiaryContainer, MaterialColorRole.OnTertiaryContainer),
            M3FabColor.Primary => (MaterialColorRole.Primary, MaterialColorRole.OnPrimary),
            M3FabColor.Secondary => (MaterialColorRole.Secondary, MaterialColorRole.OnSecondary),
            M3FabColor.Tertiary => (MaterialColorRole.Tertiary, MaterialColorRole.OnTertiary),
            M3FabColor.Surface => (MaterialColorRole.SurfaceContainerHigh, MaterialColorRole.Primary),
            _ => (MaterialColorRole.PrimaryContainer, MaterialColorRole.OnPrimaryContainer),
        };
        _container.Background = BrushOf(container);
        _icon.Foreground = BrushOf(content);
        _text.Foreground = BrushOf(content);
        _stateLayer.Background = StateLayerBrush(content, StateLayerOpacity);
        SetElevation(_container, !IsEnabled ? 0f : IsPointerOver && !IsPressed ? M3Elevation.Level4 : M3Elevation.Level3);
        RefreshFocusRingBrush();
    }
}
