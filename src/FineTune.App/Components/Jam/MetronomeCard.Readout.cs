// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Material;
using FineTune.Material.ColorScience;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace FineTune.Components.Jam;

/// <summary>Raised when the user asks a <see cref="JamValueReadout"/> for a new value (already clamped).</summary>
internal sealed class JamValueRequestEventArgs : EventArgs
{
    public JamValueRequestEventArgs(double value) => Value = value;

    public double Value { get; }
}

/// <summary>
/// Focusable big-number readout used by the Jam Room steppers (metronome BPM, tuner A4): shows any content, keeps
/// its value outside (the view model owns it) and turns Up/Right/Down/Left (small step), PageUp/PageDown (large
/// step), Home/End and the mouse wheel into <see cref="ValueRequested"/>. M3 state layer + focus ring; exposed to
/// Narrator as a slider (RangeValue pattern, settable) whose Value pattern reads <see cref="ValueText"/>.
/// </summary>
internal sealed partial class JamValueReadout : M3ControlBase
{
    private readonly Border _stateLayer;
    private readonly Border _presenter;
    private double _value;

    public JamValueReadout()
    {
        IsTabStop = true;
        _stateLayer = new Border { IsHitTestVisible = false, CornerRadius = M3Shapes.Large };
        _presenter = new Border { Padding = new Thickness(12, 4, 12, 4) };
        Root.Children.Add(_stateLayer);
        Root.Children.Add(_presenter);
        AddFocusRing();
        SetFocusRingShape(M3Shapes.Large);
    }

    public UIElement? Child
    {
        get => _presenter.Child;
        set => _presenter.Child = value;
    }

    public double Minimum { get; set; }

    public double Maximum { get; set; } = 100;

    public double SmallChange { get; set; } = 1;

    public double LargeChange { get; set; } = 10;

    /// <summary>Current value (set by the owner whenever the view model changes).</summary>
    public double Value
    {
        get => _value;
        set
        {
            if (_value.Equals(value)) return;
            double old = _value;
            _value = value;
            if (FrameworkElementAutomationPeer.FromElement(this) is ReadoutAutomationPeer peer)
            {
                peer.RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, old, value);
                peer.RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, string.Empty, ValueText);
            }
        }
    }

    /// <summary>Spoken value, e.g. "120 BPM, Allegro".</summary>
    public string ValueText { get; set; } = string.Empty;

    public event EventHandler<JamValueRequestEventArgs>? ValueRequested;

    /// <summary>Requests <paramref name="target"/> (clamped) unless it equals the current value.</summary>
    public void Request(double target)
    {
        if (!IsEnabled || !double.IsFinite(target)) return;
        double v = Math.Clamp(target, Minimum, Maximum);
        if (v.Equals(_value)) return;
        ValueRequested?.Invoke(this, new JamValueRequestEventArgs(v));
    }

    protected override void RefreshVisuals()
    {
        _stateLayer.Background = StateLayerBrush(MaterialColorRole.OnSurface, StateLayerOpacity);
        RefreshFocusRingBrush();
    }

    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || !IsEnabled) return;
        bool rtl = FlowDirection == FlowDirection.RightToLeft;
        double? target = e.Key switch
        {
            VirtualKey.Up => _value + SmallChange,
            VirtualKey.Down => _value - SmallChange,
            VirtualKey.Right => _value + (rtl ? -SmallChange : SmallChange),
            VirtualKey.Left => _value - (rtl ? -SmallChange : SmallChange),
            VirtualKey.PageUp => _value + LargeChange,
            VirtualKey.PageDown => _value - LargeChange,
            VirtualKey.Home => Minimum,
            VirtualKey.End => Maximum,
            _ => null,
        };
        if (target is not { } t) return;
        Request(t);
        e.Handled = true;
    }

    protected override void OnPointerWheelChanged(PointerRoutedEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (!IsEnabled) return;
        int delta = e.GetCurrentPoint(this).Properties.MouseWheelDelta;
        if (delta == 0) return;
        Request(_value + Math.Sign(delta) * SmallChange);
        e.Handled = true;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new ReadoutAutomationPeer(this);

    private sealed partial class ReadoutAutomationPeer : FrameworkElementAutomationPeer, IRangeValueProvider, IValueProvider
    {
        private readonly JamValueReadout _owner;

        public ReadoutAutomationPeer(JamValueReadout owner) : base(owner) => _owner = owner;

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;

        protected override string GetClassNameCore() => nameof(JamValueReadout);

        protected override bool IsKeyboardFocusableCore() => _owner.IsEnabled && _owner.IsTabStop;

        protected override bool IsControlElementCore() => true;

        protected override bool IsContentElementCore() => true;

        protected override string GetItemStatusCore() => _owner.ValueText;

        protected override IList<AutomationPeer> GetChildrenCore() => new List<AutomationPeer>();

        protected override object GetPatternCore(PatternInterface patternInterface) =>
            patternInterface is PatternInterface.RangeValue or PatternInterface.Value ? this : base.GetPatternCore(patternInterface);

        public bool IsReadOnly => !_owner.IsEnabled;

        public double LargeChange => _owner.LargeChange;

        public double Maximum => _owner.Maximum;

        public double Minimum => _owner.Minimum;

        public double SmallChange => _owner.SmallChange;

        public double Value => _owner.Value;

        string IValueProvider.Value => _owner.ValueText;

        bool IValueProvider.IsReadOnly => true;

        public void SetValue(double value)
        {
            if (!_owner.IsEnabled) throw new InvalidOperationException("The control is disabled.");
            if (double.IsNaN(value) || value < _owner.Minimum || value > _owner.Maximum) throw new ArgumentOutOfRangeException(nameof(value));
            _owner.Request(value);
        }

        void IValueProvider.SetValue(string value)
            => throw new InvalidOperationException("Use the RangeValue pattern to change this value.");
    }
}
