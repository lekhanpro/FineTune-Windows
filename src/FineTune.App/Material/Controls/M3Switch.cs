// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Material.ColorScience;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace FineTune.Material;

/// <summary>
/// Material 3 switch: 52 × 32 track, thumb grows 16 → 24 (on) → 28 (pressed) and slides with a spring; optional
/// check / close icons in the thumb. Space / Enter toggle; Toggle automation pattern.
/// </summary>
public sealed partial class M3Switch : M3ControlBase
{
    public static readonly DependencyProperty IsOnProperty = DependencyProperty.Register(
        nameof(IsOn), typeof(bool), typeof(M3Switch), new PropertyMetadata(false, OnIsOnChanged));

    public static readonly DependencyProperty ShowIconsProperty = DependencyProperty.Register(
        nameof(ShowIcons), typeof(bool), typeof(M3Switch), new PropertyMetadata(true, (d, _) => ((M3Switch)d).RefreshVisuals()));

    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header), typeof(string), typeof(M3Switch), new PropertyMetadata(string.Empty));

    private const double TrackWidth = 52;
    private const double TrackHeight = 32;
    private const double OutlineWidth = 2;

    private readonly Border _track;
    private readonly Border _stateLayer;
    private readonly Border _thumb;
    private readonly MaterialIcon _icon;
    private readonly M3SpringValue _thumbSize;
    private readonly M3SpringValue _thumbPosition;

    public M3Switch()
    {
        Width = TrackWidth;
        Height = TrackHeight;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;

        _track = new Border
        {
            Width = TrackWidth,
            Height = TrackHeight,
            CornerRadius = new CornerRadius(TrackHeight / 2),
            BorderThickness = new Thickness(OutlineWidth),
        };
        var canvas = new Canvas { Width = TrackWidth, Height = TrackHeight, IsHitTestVisible = false };
        _stateLayer = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(20), IsHitTestVisible = false };
        _icon = new MaterialIcon { Size = 16, Glyph = MaterialSymbols.Check, Fill = true, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _thumb = new Border { Child = _icon, IsHitTestVisible = false };
        canvas.Children.Add(_stateLayer);
        canvas.Children.Add(_thumb);
        Root.Children.Add(_track);
        Root.Children.Add(canvas);
        AddFocusRing();
        SetFocusRingShape(new CornerRadius(TrackHeight / 2));

        _thumbSize = new M3SpringValue(ThumbTargetSize(), M3Motion.FastSpatial, _ => LayoutThumb());
        _thumbPosition = new M3SpringValue(IsOn ? 1 : 0, M3Motion.DefaultSpatial, _ => LayoutThumb());
        LayoutThumb();
    }

    /// <summary>On / off (TwoWay bindable).</summary>
    public bool IsOn
    {
        get => (bool)GetValue(IsOnProperty);
        set => SetValue(IsOnProperty, value);
    }

    /// <summary>Check icon when on, close icon when off (thumb is 24 dp in both states).</summary>
    public bool ShowIcons
    {
        get => (bool)GetValue(ShowIconsProperty);
        set => SetValue(ShowIconsProperty, value);
    }

    /// <summary>Accessible name fallback when <see cref="AutomationProperties.NameProperty"/> is not set.</summary>
    public string Header
    {
        get => (string)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public event EventHandler<RoutedEventArgs>? Toggled;

    protected override bool IsPressable => true;

    private static void OnIsOnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var s = (M3Switch)d;
        if (s.IsLoaded)
        {
            s._thumbPosition.Target = s.IsOn ? 1 : 0;
            s._thumbSize.Target = s.ThumbTargetSize();
        }
        else
        {
            s._thumbPosition.Snap(s.IsOn ? 1 : 0);
            s._thumbSize.Snap(s.ThumbTargetSize());
        }
        s.RefreshVisuals();
        s.Toggled?.Invoke(s, new RoutedEventArgs());
        if (AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged) &&
            FrameworkElementAutomationPeer.FromElement(s) is M3SwitchAutomationPeer peer)
        {
            bool oldOn = (bool)e.OldValue;
            peer.RaisePropertyChangedEvent(TogglePatternIdentifiers.ToggleStateProperty,
                oldOn ? ToggleState.On : ToggleState.Off, s.IsOn ? ToggleState.On : ToggleState.Off);
        }
    }

    private double ThumbTargetSize() => IsPressed ? 28 : IsOn || ShowIcons ? 24 : 16;

    private void LayoutThumb()
    {
        if (_thumbSize is null || _thumbPosition is null) return;
        double size = _thumbSize.Value;
        double p = Math.Clamp(_thumbPosition.Value, -0.1, 1.1);
        // Thumb centre travels from 16 (off) to 36 (on).
        double cx = 16 + p * 20;
        _thumb.Width = size;
        _thumb.Height = size;
        _thumb.CornerRadius = new CornerRadius(size / 2);
        Canvas.SetLeft(_thumb, cx - size / 2);
        Canvas.SetTop(_thumb, (TrackHeight - size) / 2);
        Canvas.SetLeft(_stateLayer, cx - 20);
        Canvas.SetTop(_stateLayer, (TrackHeight - 40) / 2);
    }

    protected override void RefreshVisuals()
    {
        if (_thumbSize is null) return;
        bool on = IsOn;
        _track.Background = on ? BrushOf(MaterialColorRole.Primary) : BrushOf(MaterialColorRole.SurfaceContainerHighest);
        _track.BorderBrush = on ? BrushOf(MaterialColorRole.Primary) : BrushOf(MaterialColorRole.Outline);
        bool highlighted = IsPointerOver || IsPressed || IsKeyboardFocused;
        _thumb.Background = on
            ? (highlighted ? BrushOf(MaterialColorRole.PrimaryContainer) : BrushOf(MaterialColorRole.OnPrimary))
            : (highlighted ? BrushOf(MaterialColorRole.OnSurfaceVariant) : BrushOf(MaterialColorRole.Outline));
        _icon.Visibility = ShowIcons ? Visibility.Visible : Visibility.Collapsed;
        _icon.Glyph = on ? MaterialSymbols.Check : MaterialSymbols.Close;
        _icon.Foreground = on ? BrushOf(MaterialColorRole.OnPrimaryContainer) : BrushOf(MaterialColorRole.SurfaceContainerHighest);
        _stateLayer.Background = StateLayerBrush(on ? MaterialColorRole.Primary : MaterialColorRole.OnSurface, StateLayerOpacity);
        _thumbSize.Target = ThumbTargetSize();
        RefreshFocusRingBrush();
    }

    protected override void OnActivated() => IsOn = !IsOn;

    protected override AutomationPeer OnCreateAutomationPeer() => new M3SwitchAutomationPeer(this);

    /// <summary>Toggle automation for <see cref="M3Switch"/>.</summary>
    public sealed partial class M3SwitchAutomationPeer : FrameworkElementAutomationPeer, IToggleProvider
    {
        private readonly M3Switch _owner;

        public M3SwitchAutomationPeer(M3Switch owner) : base(owner) => _owner = owner;

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;

        protected override string GetClassNameCore() => "ToggleSwitch";

        protected override string GetLocalizedControlTypeCore() => "toggle switch";

        protected override string GetNameCore()
        {
            string name = base.GetNameCore();
            return string.IsNullOrEmpty(name) ? _owner.Header ?? string.Empty : name;
        }

        protected override object GetPatternCore(PatternInterface patternInterface)
            => patternInterface == PatternInterface.Toggle ? this : base.GetPatternCore(patternInterface);

        public ToggleState ToggleState => _owner.IsOn ? ToggleState.On : ToggleState.Off;

        public void Toggle()
        {
            if (_owner.IsEnabled) _owner.IsOn = !_owner.IsOn;
        }
    }
}
