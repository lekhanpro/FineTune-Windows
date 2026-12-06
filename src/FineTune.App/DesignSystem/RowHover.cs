// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace FineTune.DesignSystem;

/// <summary>
/// Row surface (Material 3): rows rest flat (clear fill) and reveal the tonal <c>M3SurfaceContainerHigh</c> while the
/// pointer is over them or while they hold keyboard focus (<see cref="IsHighlightedProperty"/>); pressed rows use
/// <c>M3SurfaceContainerHighest</c> (when <see cref="ShowPressedProperty"/> is set).
/// Works on <see cref="Border"/>, <see cref="Panel"/> (fill only) and <see cref="Control"/>.
/// </summary>
public static class RowHover
{
    private static readonly SolidColorBrush ClearBrush = new(DesignTokens.Clear);

    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(RowHover), new PropertyMetadata(false, OnIsEnabledChanged));

    public static readonly DependencyProperty IsHighlightedProperty = DependencyProperty.RegisterAttached(
        "IsHighlighted", typeof(bool), typeof(RowHover), new PropertyMetadata(false, OnStateInputChanged));

    public static readonly DependencyProperty IsPointerOverProperty = DependencyProperty.RegisterAttached(
        "IsPointerOver", typeof(bool), typeof(RowHover), new PropertyMetadata(false, OnStateInputChanged));

    /// <summary>When true the fill shows <c>FineTunePressedSurfaceBrush</c> while the primary button is down.</summary>
    public static readonly DependencyProperty ShowPressedProperty = DependencyProperty.RegisterAttached(
        "ShowPressed", typeof(bool), typeof(RowHover), new PropertyMetadata(false));

    private static readonly DependencyProperty IsPressedProperty = DependencyProperty.RegisterAttached(
        "IsPressed", typeof(bool), typeof(RowHover), new PropertyMetadata(false, OnStateInputChanged));

    /// <summary>Raised when an element's hover / highlight visual state changes (sender = element, arg = revealed).</summary>
    public static event EventHandler<bool>? HoverChanged;

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    public static bool GetIsHighlighted(DependencyObject element) => (bool)element.GetValue(IsHighlightedProperty);

    public static void SetIsHighlighted(DependencyObject element, bool value) => element.SetValue(IsHighlightedProperty, value);

    public static bool GetIsPointerOver(DependencyObject element) => (bool)element.GetValue(IsPointerOverProperty);

    private static void SetIsPointerOver(DependencyObject element, bool value) => element.SetValue(IsPointerOverProperty, value);

    public static bool GetShowPressed(DependencyObject element) => (bool)element.GetValue(ShowPressedProperty);

    public static void SetShowPressed(DependencyObject element, bool value) => element.SetValue(ShowPressedProperty, value);

    /// <summary>True when the surface is currently revealed (hover or keyboard highlight).</summary>
    public static bool IsRevealed(DependencyObject element) => GetIsPointerOver(element) || GetIsHighlighted(element);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;
        if (e.NewValue is true)
        {
            element.PointerEntered += OnPointerEntered;
            element.PointerExited += OnPointerExited;
            element.PointerCanceled += OnPointerExited;
            element.PointerCaptureLost += OnPointerCaptureLost;
            element.PointerPressed += OnPointerPressed;
            element.PointerReleased += OnPointerReleased;
            element.ActualThemeChanged += OnActualThemeChanged;
            Apply(element);
        }
        else
        {
            element.PointerEntered -= OnPointerEntered;
            element.PointerExited -= OnPointerExited;
            element.PointerCanceled -= OnPointerExited;
            element.PointerCaptureLost -= OnPointerCaptureLost;
            element.PointerPressed -= OnPointerPressed;
            element.PointerReleased -= OnPointerReleased;
            element.ActualThemeChanged -= OnActualThemeChanged;
            element.SetValue(IsPressedProperty, false);
            SetIsPointerOver(element, false);
            SetSurface(element, ClearBrush, ClearBrush);
        }
    }

    private static void OnPointerEntered(object sender, PointerRoutedEventArgs e) => SetIsPointerOver((DependencyObject)sender, true);

    private static void OnPointerExited(object sender, PointerRoutedEventArgs e)
    {
        var element = (DependencyObject)sender;
        element.SetValue(IsPressedProperty, false);
        SetIsPointerOver(element, false);
    }

    private static void OnPointerCaptureLost(object sender, PointerRoutedEventArgs e)
        => ((DependencyObject)sender).SetValue(IsPressedProperty, false);

    private static void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var element = (UIElement)sender;
        if (GetShowPressed(element) && e.GetCurrentPoint(element).Properties.IsLeftButtonPressed)
        {
            element.SetValue(IsPressedProperty, true);
        }
    }

    private static void OnPointerReleased(object sender, PointerRoutedEventArgs e)
        => ((DependencyObject)sender).SetValue(IsPressedProperty, false);

    private static void OnActualThemeChanged(FrameworkElement sender, object args) => Apply(sender);

    private static void OnStateInputChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element || !GetIsEnabled(element)) return;
        bool wasRevealed = e.Property == IsPointerOverProperty
            ? (bool)e.OldValue || GetIsHighlighted(element)
            : e.Property == IsHighlightedProperty ? GetIsPointerOver(element) || (bool)e.OldValue : IsRevealed(element);
        Apply(element);
        bool revealed = IsRevealed(element);
        if (revealed != wasRevealed) HoverChanged?.Invoke(element, revealed);
    }

    private static void Apply(FrameworkElement element)
    {
        // M3: tonal surfaces only (no hairline) — hover / focus = surfaceContainerHigh, pressed = surfaceContainerHighest.
        if ((bool)element.GetValue(IsPressedProperty))
        {
            SetSurface(element, ThemeBrushes.Get(element, "M3SurfaceContainerHighest"), ClearBrush);
        }
        else if (IsRevealed(element))
        {
            SetSurface(element, ThemeBrushes.Get(element, "M3SurfaceContainerHigh"), ClearBrush);
        }
        else
        {
            SetSurface(element, ClearBrush, ClearBrush);
        }
    }

    private static void SetSurface(FrameworkElement element, Brush fill, Brush border)
    {
        switch (element)
        {
            case Border b:
                b.Background = fill;
                b.BorderBrush = border;
                break;
            case Control c:
                c.Background = fill;
                c.BorderBrush = border;
                break;
            case Panel p:
                p.Background = fill;
                break;
        }
    }
}
