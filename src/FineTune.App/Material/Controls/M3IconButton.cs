// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Material.ColorScience;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FineTune.Material;

public enum M3IconButtonVariant
{
    Standard,
    Filled,
    Tonal,
    Outlined,
}

/// <summary>
/// Material 3 Expressive icon button (Standard / Filled / Tonal / Outlined). As a toggle it morphs round ↔ square
/// and fills its icon when checked. Always set <see cref="Label"/> (automation name + tooltip).
/// </summary>
public sealed partial class M3IconButton : M3ButtonBase
{
    public static readonly DependencyProperty VariantProperty = DependencyProperty.Register(
        nameof(Variant), typeof(M3IconButtonVariant), typeof(M3IconButton), new PropertyMetadata(M3IconButtonVariant.Standard, (d, _) => ((M3IconButton)d).RefreshVisuals()));

    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(M3IconButton), new PropertyMetadata(string.Empty, (d, _) => ((M3IconButton)d).RefreshVisuals()));

    public static readonly DependencyProperty CheckedGlyphProperty = DependencyProperty.Register(
        nameof(CheckedGlyph), typeof(string), typeof(M3IconButton), new PropertyMetadata(string.Empty, (d, _) => ((M3IconButton)d).RefreshVisuals()));

    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(M3IconButton), new PropertyMetadata(string.Empty, OnLabelChanged));

    public static readonly DependencyProperty IconSizeProperty = DependencyProperty.Register(
        nameof(IconSize), typeof(double), typeof(M3IconButton), new PropertyMetadata(24.0, (d, _) => ((M3IconButton)d).UpdateSize()));

    public static readonly DependencyProperty ButtonSizeProperty = DependencyProperty.Register(
        nameof(ButtonSize), typeof(double), typeof(M3IconButton), new PropertyMetadata(40.0, (d, _) => ((M3IconButton)d).UpdateSize()));

    public static readonly DependencyProperty IsDestructiveProperty = DependencyProperty.Register(
        nameof(IsDestructive), typeof(bool), typeof(M3IconButton), new PropertyMetadata(false, (d, _) => ((M3IconButton)d).RefreshVisuals()));

    private readonly Border _container;
    private readonly Border _stateLayer;
    private readonly MaterialIcon _icon;
    private readonly M3SpringValue _radius;

    public M3IconButton()
    {
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        _icon = new MaterialIcon { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _stateLayer = new Border { IsHitTestVisible = false };
        var layers = new Grid();
        layers.Children.Add(_stateLayer);
        layers.Children.Add(_icon);
        _container = new Border { Child = layers };
        Root.Children.Add(_container);
        AddFocusRing();
        _radius = new M3SpringValue(20, M3Motion.FastSpatial, ApplyRadius);
        UpdateSize();
    }

    public M3IconButtonVariant Variant
    {
        get => (M3IconButtonVariant)GetValue(VariantProperty);
        set => SetValue(VariantProperty, value);
    }

    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    /// <summary>Glyph while checked (defaults to <see cref="Glyph"/>, filled).</summary>
    public string CheckedGlyph
    {
        get => (string)GetValue(CheckedGlyphProperty);
        set => SetValue(CheckedGlyphProperty, value);
    }

    /// <summary>Accessible name and tooltip.</summary>
    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public double IconSize
    {
        get => (double)GetValue(IconSizeProperty);
        set => SetValue(IconSizeProperty, value);
    }

    /// <summary>Container size (40 default; 32 compact rows, 56 / 96 for hero buttons).</summary>
    public double ButtonSize
    {
        get => (double)GetValue(ButtonSizeProperty);
        set => SetValue(ButtonSizeProperty, value);
    }

    /// <summary>Uses the error colour (e.g. mute engaged).</summary>
    public bool IsDestructive
    {
        get => (bool)GetValue(IsDestructiveProperty);
        set => SetValue(IsDestructiveProperty, value);
    }

    protected override string? FallbackAutomationName => Label;

    private static void OnLabelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var b = (M3IconButton)d;
        string label = e.NewValue as string ?? string.Empty;
        // M3 plain tooltip (inverseSurface); the label is also the automation name fallback (FallbackAutomationName).
        M3Tooltip.Set(b, label);
        if (AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged) &&
            FrameworkElementAutomationPeer.FromElement(b) is { } peer)
        {
            peer.RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, e.OldValue as string ?? string.Empty, label);
        }
    }

    private double TargetRadius
    {
        get
        {
            double s = ButtonSize;
            if (IsPressed) return Math.Max(6, s * 0.2);
            if (IsToggleButton && IsChecked) return Math.Max(8, s * 0.3);
            return s / 2;
        }
    }

    private void UpdateSize()
    {
        if (_radius is null) return;
        _container.Width = ButtonSize;
        _container.Height = ButtonSize;
        _icon.Size = IconSize;
        _radius.Snap(TargetRadius);
    }

    private void ApplyRadius(double r)
    {
        var radius = new CornerRadius(Math.Max(0, r));
        _container.CornerRadius = radius;
        _stateLayer.CornerRadius = radius;
        SetFocusRingShape(radius);
    }

    protected override void OnShapeStateChanged()
    {
        if (_radius is not null) _radius.Target = TargetRadius;
    }

    protected override void RefreshVisuals()
    {
        if (_radius is null) return;
        bool toggle = IsToggleButton;
        bool on = IsChecked;
        bool destructive = IsDestructive;
        MaterialColorRole? container = null;
        MaterialColorRole content;
        MaterialColorRole? outline = null;
        switch (Variant)
        {
            case M3IconButtonVariant.Filled:
                if (toggle && !on)
                {
                    container = MaterialColorRole.SurfaceContainer;
                    content = destructive ? MaterialColorRole.Error : MaterialColorRole.Primary;
                }
                else
                {
                    container = destructive ? MaterialColorRole.Error : MaterialColorRole.Primary;
                    content = destructive ? MaterialColorRole.OnError : MaterialColorRole.OnPrimary;
                }
                break;
            case M3IconButtonVariant.Tonal:
                if (toggle && !on)
                {
                    container = MaterialColorRole.SurfaceContainerHighest;
                    content = MaterialColorRole.OnSurfaceVariant;
                }
                else
                {
                    container = destructive ? MaterialColorRole.ErrorContainer : MaterialColorRole.SecondaryContainer;
                    content = destructive ? MaterialColorRole.OnErrorContainer : MaterialColorRole.OnSecondaryContainer;
                }
                break;
            case M3IconButtonVariant.Outlined:
                if (toggle && on)
                {
                    container = destructive ? MaterialColorRole.Error : MaterialColorRole.InverseSurface;
                    content = destructive ? MaterialColorRole.OnError : MaterialColorRole.InverseOnSurface;
                }
                else
                {
                    outline = MaterialColorRole.OutlineVariant;
                    content = destructive ? MaterialColorRole.Error : MaterialColorRole.OnSurfaceVariant;
                }
                break;
            default:
                content = destructive ? MaterialColorRole.Error
                    : toggle && on ? MaterialColorRole.Primary : MaterialColorRole.OnSurfaceVariant;
                break;
        }
        _container.Background = container is { } c ? BrushOf(c) : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        _container.BorderBrush = outline is { } o ? BrushOf(o) : null;
        _container.BorderThickness = new Thickness(outline is null ? 0 : 1);
        string checkedGlyph = string.IsNullOrEmpty(CheckedGlyph) ? Glyph : CheckedGlyph;
        _icon.Glyph = (toggle && on ? checkedGlyph : Glyph) ?? string.Empty;
        _icon.Fill = toggle && on;
        _icon.Foreground = BrushOf(content);
        _stateLayer.Background = StateLayerBrush(content, StateLayerOpacity);
        RefreshFocusRingBrush();
    }
}
