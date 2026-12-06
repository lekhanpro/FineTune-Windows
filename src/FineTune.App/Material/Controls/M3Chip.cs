// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Numerics;
using FineTune.Material.ColorScience;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace FineTune.Material;

public enum M3ChipKind
{
    /// <summary>Action chip (Invoke).</summary>
    Assist,

    /// <summary>Toggleable chip with a check when selected.</summary>
    Filter,

    /// <summary>Entity chip with a trailing remove button (Delete / Backspace also remove).</summary>
    Input,
}

/// <summary>Material 3 chip: 32 dp, 8 dp corners, outlined or tonal-selected; Assist / Filter / Input.</summary>
public sealed partial class M3Chip : M3ControlBase
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(M3ChipKind), typeof(M3Chip), new PropertyMetadata(M3ChipKind.Assist, (d, _) => ((M3Chip)d).UpdateContent()));

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(M3Chip), new PropertyMetadata(string.Empty, (d, _) => ((M3Chip)d).UpdateContent()));

    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(M3Chip), new PropertyMetadata(string.Empty, (d, _) => ((M3Chip)d).UpdateContent()));

    public static readonly DependencyProperty IsSelectedProperty = DependencyProperty.Register(
        nameof(IsSelected), typeof(bool), typeof(M3Chip), new PropertyMetadata(false, OnIsSelectedChanged));

    public static readonly DependencyProperty IsElevatedProperty = DependencyProperty.Register(
        nameof(IsElevated), typeof(bool), typeof(M3Chip), new PropertyMetadata(false, (d, _) => ((M3Chip)d).RefreshVisuals()));

    private readonly Border _container;
    private readonly Border _stateLayer;
    private readonly MaterialIcon _leading;
    private readonly TextBlock _text;
    private readonly MaterialIcon _trailing;

    public M3Chip()
    {
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
        _leading = new MaterialIcon { Size = 18, VerticalAlignment = VerticalAlignment.Center };
        _text = M3Typography.Create(M3TypeRole.LabelLarge);
        _text.VerticalAlignment = VerticalAlignment.Center;
        _trailing = new MaterialIcon { Size = 18, Glyph = MaterialSymbols.Close, VerticalAlignment = VerticalAlignment.Center };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(_leading);
        row.Children.Add(_text);
        row.Children.Add(_trailing);
        _stateLayer = new Border { IsHitTestVisible = false, CornerRadius = M3Shapes.Small };
        var layers = new Grid();
        layers.Children.Add(_stateLayer);
        layers.Children.Add(row);
        _container = new Border { Height = 32, CornerRadius = M3Shapes.Small, Child = layers };
        Root.Children.Add(_container);
        AddFocusRing();
        SetFocusRingShape(M3Shapes.Small);
        UpdateContent();
    }

    public M3ChipKind Kind
    {
        get => (M3ChipKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>Leading icon (Filter chips show a check instead while selected).</summary>
    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    /// <summary>Selected state (Filter / Input).</summary>
    public bool IsSelected
    {
        get => (bool)GetValue(IsSelectedProperty);
        set => SetValue(IsSelectedProperty, value);
    }

    public bool IsElevated
    {
        get => (bool)GetValue(IsElevatedProperty);
        set => SetValue(IsElevatedProperty, value);
    }

    public event EventHandler<RoutedEventArgs>? Click;

    /// <summary>Input chips: the remove button, Delete or Backspace was used.</summary>
    public event EventHandler<RoutedEventArgs>? RemoveRequested;

    protected override bool IsPressable => true;

    private static void OnIsSelectedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var chip = (M3Chip)d;
        chip.UpdateContent();
        if (chip.Kind == M3ChipKind.Filter && AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged) &&
            FrameworkElementAutomationPeer.FromElement(chip) is ChipAutomationPeer peer)
        {
            peer.RaisePropertyChangedEvent(TogglePatternIdentifiers.ToggleStateProperty,
                (bool)e.OldValue ? ToggleState.On : ToggleState.Off, chip.IsSelected ? ToggleState.On : ToggleState.Off);
        }
    }

    private void UpdateContent()
    {
        if (_container is null) return;
        bool check = Kind == M3ChipKind.Filter && IsSelected;
        string glyph = check ? MaterialSymbols.Check : Glyph;
        _leading.Glyph = glyph ?? string.Empty;
        _leading.Visibility = string.IsNullOrEmpty(glyph) ? Visibility.Collapsed : Visibility.Visible;
        _text.Text = Text ?? string.Empty;
        _trailing.Visibility = Kind == M3ChipKind.Input ? Visibility.Visible : Visibility.Collapsed;
        double left = string.IsNullOrEmpty(glyph) ? 16 : 8;
        double right = Kind == M3ChipKind.Input ? 8 : 16;
        _container.Padding = new Thickness(left, 0, right, 0);
        _stateLayer.Margin = new Thickness(-left, 0, -right, 0);
        AutomationProperties.SetName(this, Text ?? string.Empty);
        RefreshVisuals();
    }

    protected override void RefreshVisuals()
    {
        if (_container is null) return;
        bool selected = IsSelected && Kind != M3ChipKind.Assist;
        MaterialColorRole content = selected ? MaterialColorRole.OnSecondaryContainer : MaterialColorRole.OnSurfaceVariant;
        if (selected)
        {
            _container.Background = BrushOf(MaterialColorRole.SecondaryContainer);
            _container.BorderThickness = new Thickness(0);
        }
        else if (IsElevated)
        {
            _container.Background = BrushOf(MaterialColorRole.SurfaceContainerLow);
            _container.BorderThickness = new Thickness(0);
        }
        else
        {
            _container.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            _container.BorderBrush = BrushOf(MaterialColorRole.OutlineVariant);
            _container.BorderThickness = new Thickness(1);
        }
        if (IsElevated && !selected)
        {
            _container.Shadow ??= new ThemeShadow();
            _container.Translation = new Vector3(0, 0, M3Elevation.Level1);
        }
        else
        {
            _container.Translation = Vector3.Zero;
        }
        _text.Foreground = BrushOf(content);
        _leading.Foreground = BrushOf(Kind == M3ChipKind.Assist ? MaterialColorRole.Primary : content);
        _trailing.Foreground = BrushOf(content);
        _stateLayer.Background = StateLayerBrush(content, StateLayerOpacity);
        RefreshFocusRingBrush();
    }

    protected override void OnActivated()
    {
        if (Kind == M3ChipKind.Filter) IsSelected = !IsSelected;
        Click?.Invoke(this, new RoutedEventArgs());
    }

    protected override void OnPointerReleased(PointerRoutedEventArgs e)
    {
        if (Kind == M3ChipKind.Input && IsPressed)
        {
            var pos = e.GetCurrentPoint(_trailing).Position;
            if (pos.X >= -4 && pos.Y >= -4 && pos.X <= _trailing.ActualWidth + 4 && pos.Y <= _trailing.ActualHeight + 4)
            {
                IsPressed = false;
                ReleasePointerCapture(e.Pointer);
                OnInteractionStateChanged();
                RemoveRequested?.Invoke(this, new RoutedEventArgs());
                e.Handled = true;
                return;
            }
        }
        base.OnPointerReleased(e);
    }

    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        if (Kind == M3ChipKind.Input && (e.Key == VirtualKey.Delete || e.Key == VirtualKey.Back) && IsEnabled)
        {
            RemoveRequested?.Invoke(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new ChipAutomationPeer(this);

    private sealed partial class ChipAutomationPeer : FrameworkElementAutomationPeer, IInvokeProvider, IToggleProvider
    {
        private readonly M3Chip _owner;

        public ChipAutomationPeer(M3Chip owner) : base(owner) => _owner = owner;

        protected override AutomationControlType GetAutomationControlTypeCore()
            => _owner.Kind == M3ChipKind.Filter ? AutomationControlType.CheckBox : AutomationControlType.Button;

        protected override string GetClassNameCore() => nameof(M3Chip);

        protected override object GetPatternCore(PatternInterface patternInterface)
        {
            if (patternInterface == PatternInterface.Toggle && _owner.Kind == M3ChipKind.Filter) return this;
            if (patternInterface == PatternInterface.Invoke && _owner.Kind != M3ChipKind.Filter) return this;
            return base.GetPatternCore(patternInterface);
        }

        public void Invoke()
        {
            if (_owner.IsEnabled) _owner.OnActivated();
        }

        public ToggleState ToggleState => _owner.IsSelected ? ToggleState.On : ToggleState.Off;

        public void Toggle()
        {
            if (_owner.IsEnabled) _owner.OnActivated();
        }
    }
}
