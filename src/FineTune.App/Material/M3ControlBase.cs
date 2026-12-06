// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Material.ColorScience;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI;

namespace FineTune.Material;

/// <summary>
/// Base of the code-built Material controls: interaction states (hover / pressed / keyboard focus), the M3 focus
/// ring, theme-aware brush lookup, disabled dimming and theme-change plumbing. Subclasses build their visual tree
/// into <see cref="Root"/> and repaint in <see cref="RefreshVisuals"/>.
/// </summary>
public abstract partial class M3ControlBase : UserControl
{
    /// <summary>Focus ring stroke and gap outside the shape.</summary>
    public const double FocusRingThickness = 3;
    public const double FocusRingGap = 2;

    private readonly Border _focusRing;
    private bool _themeSubscribed;

    protected M3ControlBase()
    {
        IsTabStop = true;
        UseSystemFocusVisuals = false;
        Root = new Grid();
        _focusRing = new Border
        {
            BorderThickness = new Thickness(FocusRingThickness),
            Margin = new Thickness(-(FocusRingThickness + FocusRingGap)),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
            Background = null,
        };
        Canvas.SetZIndex(_focusRing, 1000);
        Content = Root;

        Loaded += OnLoadedBase;
        Unloaded += OnUnloadedBase;
        ActualThemeChanged += (_, _) => RefreshVisuals();
        IsEnabledChanged += (_, _) =>
        {
            if (!IsEnabled)
            {
                IsPressed = false;
                IsPointerOver = false;
            }
            Root.Opacity = IsEnabled ? 1.0 : M3StateLayer.DisabledContent;
            RefreshVisuals();
        };
        GotFocus += (_, _) => UpdateFocus();
        LostFocus += (_, _) => UpdateFocus();
    }

    /// <summary>Visual root (a Grid hosting the control's layers).</summary>
    protected Grid Root { get; }

    protected bool IsPointerOver { get; private set; }

    protected bool IsPressed { get; set; }

    /// <summary>Focused via keyboard (Tab / arrows) — the only case the focus ring shows.</summary>
    protected bool IsKeyboardFocused { get; private set; }

    protected bool IsDarkTheme => ActualTheme == ElementTheme.Dark;

    protected static ThemeService Theme => ThemeService.Current;

    /// <summary>Adds the focus ring as the top layer of <see cref="Root"/> (call after building the tree).</summary>
    protected void AddFocusRing(int rowSpan = 1, int columnSpan = 1)
    {
        if (_focusRing.Parent is null)
        {
            Grid.SetRowSpan(_focusRing, Math.Max(1, rowSpan));
            Grid.SetColumnSpan(_focusRing, Math.Max(1, columnSpan));
            Root.Children.Add(_focusRing);
        }
    }

    /// <summary>Corner radius of the focus ring = shape radius + ring offset.</summary>
    protected void SetFocusRingShape(CornerRadius shapeRadius)
    {
        double o = FocusRingThickness + FocusRingGap;
        _focusRing.CornerRadius = new CornerRadius(
            shapeRadius.TopLeft + o, shapeRadius.TopRight + o, shapeRadius.BottomRight + o, shapeRadius.BottomLeft + o);
    }

    /// <summary>Places the focus ring around a specific child rectangle instead of the whole control.</summary>
    protected void SetFocusRingMargin(Thickness childMargin)
    {
        double o = FocusRingThickness + FocusRingGap;
        _focusRing.Margin = new Thickness(childMargin.Left - o, childMargin.Top - o, childMargin.Right - o, childMargin.Bottom - o);
    }

    protected SolidColorBrush BrushOf(MaterialColorRole role) => Theme.GetBrush(role, this);

    protected SolidColorBrush BrushOf(string key) => Theme.GetBrush(key, this);

    protected Color ColorOf(MaterialColorRole role) => Theme.IsHighContrast ? BrushOf(role).Color : Theme.GetColor(role, IsDarkTheme);

    /// <summary>Content colour at <paramref name="opacity"/> — the M3 state layer.</summary>
    protected Brush StateLayerBrush(MaterialColorRole contentRole, double opacity)
    {
        Color c = ColorOf(contentRole);
        return new SolidColorBrush(Color.FromArgb((byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255), c.R, c.G, c.B));
    }

    /// <summary>Hover 8 %, focus 10 %, pressed 10 % (0 when disabled).</summary>
    protected double StateLayerOpacity
        => !IsEnabled ? 0 : IsPressed ? M3StateLayer.Pressed : IsKeyboardFocused ? M3StateLayer.Focus : IsPointerOver ? M3StateLayer.Hover : 0;

    /// <summary>Repaint every themed part.</summary>
    protected abstract void RefreshVisuals();

    /// <summary>Hover / press / focus changed (default: repaint).</summary>
    protected virtual void OnInteractionStateChanged() => RefreshVisuals();

    protected virtual void OnThemeChanged(ThemeChangedEventArgs e) => RefreshVisuals();

    private void OnLoadedBase(object sender, RoutedEventArgs e)
    {
        if (!_themeSubscribed)
        {
            Theme.ThemeChanged += OnThemeChangedHandler;
            _themeSubscribed = true;
        }
        Root.Opacity = IsEnabled ? 1.0 : M3StateLayer.DisabledContent;
        RefreshVisuals();
    }

    private void OnUnloadedBase(object sender, RoutedEventArgs e)
    {
        // Reparenting (Children.Clear + Add in the same tick) can raise a late Unloaded after the new Loaded; the
        // control is still in the live tree then and must keep following the theme.
        if (IsLoaded) return;
        if (_themeSubscribed)
        {
            Theme.ThemeChanged -= OnThemeChangedHandler;
            _themeSubscribed = false;
        }
    }

    private void OnThemeChangedHandler(object? sender, ThemeChangedEventArgs e) => OnThemeChanged(e);

    private void UpdateFocus()
    {
        bool keyboard = FocusState == FocusState.Keyboard && HasFocusWithin();
        if (keyboard == IsKeyboardFocused) return;
        IsKeyboardFocused = keyboard;
        _focusRing.BorderBrush = BrushOf(MaterialColorRole.Secondary);
        _focusRing.Visibility = keyboard ? Visibility.Visible : Visibility.Collapsed;
        OnInteractionStateChanged();
    }

    private bool HasFocusWithin()
    {
        if (XamlRoot is null) return false;
        return ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot), this);
    }

    /// <summary>Refreshes focus-ring colour (call from <see cref="RefreshVisuals"/> overrides is not required).</summary>
    protected void RefreshFocusRingBrush() => _focusRing.BorderBrush = BrushOf(MaterialColorRole.Secondary);

    protected override void OnPointerEntered(PointerRoutedEventArgs e)
    {
        base.OnPointerEntered(e);
        if (!IsEnabled) return;
        IsPointerOver = true;
        OnInteractionStateChanged();
    }

    protected override void OnPointerExited(PointerRoutedEventArgs e)
    {
        base.OnPointerExited(e);
        IsPointerOver = false;
        OnInteractionStateChanged();
    }

    protected override void OnPointerCaptureLost(PointerRoutedEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (!IsPressed) return;
        IsPressed = false;
        OnPressEnded(committed: false);
        OnInteractionStateChanged();
    }

    protected override void OnPointerCanceled(PointerRoutedEventArgs e)
    {
        base.OnPointerCanceled(e);
        if (!IsPressed) return;
        IsPressed = false;
        OnPressEnded(committed: false);
        OnInteractionStateChanged();
    }

    /// <summary>Pressable controls: capture on left press, commit on release inside.</summary>
    protected virtual bool IsPressable => false;

    protected override void OnPointerPressed(PointerRoutedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!IsPressable || !IsEnabled || e.Handled) return;
        var point = e.GetCurrentPoint(this);
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse && !point.Properties.IsLeftButtonPressed) return;
        if (CapturePointer(e.Pointer))
        {
            IsPressed = true;
            Focus(FocusState.Pointer);
            OnPressStarted();
            OnInteractionStateChanged();
            e.Handled = true;
        }
    }

    protected override void OnPointerReleased(PointerRoutedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!IsPressable || !IsPressed) return;
        var pos = e.GetCurrentPoint(this).Position;
        bool inside = pos.X >= 0 && pos.Y >= 0 && pos.X <= ActualWidth && pos.Y <= ActualHeight;
        IsPressed = false;
        ReleasePointerCapture(e.Pointer);
        OnPressEnded(committed: inside);
        OnInteractionStateChanged();
        if (inside) OnActivated();
        e.Handled = true;
    }

    /// <summary>Space (on key up) and Enter (on key down) activate pressable controls.</summary>
    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        base.OnKeyDown(e);
        if (!IsPressable || !IsEnabled || e.Handled) return;
        if (e.Key == VirtualKey.Enter)
        {
            OnActivated();
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Space && !e.KeyStatus.WasKeyDown)
        {
            IsPressed = true;
            OnPressStarted();
            OnInteractionStateChanged();
            e.Handled = true;
        }
    }

    protected override void OnKeyUp(KeyRoutedEventArgs e)
    {
        base.OnKeyUp(e);
        if (!IsPressable || !IsEnabled || e.Handled) return;
        if (e.Key == VirtualKey.Space && IsPressed)
        {
            IsPressed = false;
            OnPressEnded(committed: true);
            OnInteractionStateChanged();
            OnActivated();
            e.Handled = true;
        }
    }

    protected virtual void OnPressStarted() { }

    protected virtual void OnPressEnded(bool committed) { }

    /// <summary>Click / toggle (pointer release inside, Enter, Space).</summary>
    protected virtual void OnActivated() { }
}
