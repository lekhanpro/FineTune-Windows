// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// Code-built since the M3 redesign (no .xaml twin); the file name is kept for history.

using System.Windows.Input;
using FineTune.DesignSystem;
using FineTune.Material;
using FineTune.Material.ColorScience;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace FineTune.Components;

/// <summary>Value change of a <see cref="LiquidGlassSlider"/>.</summary>
public sealed class SliderValueChangedEventArgs : EventArgs
{
    public SliderValueChangedEventArgs(double oldValue, double newValue, bool isUserInput)
    {
        OldValue = oldValue;
        NewValue = newValue;
        IsUserInput = isUserInput;
    }

    public double OldValue { get; }

    public double NewValue { get; }

    /// <summary>True when caused by pointer / wheel / keyboard / double-click reset / automation (not by a binding update).</summary>
    public bool IsUserInput { get; }
}

/// <summary>
/// The popup's volume / EQ slider. Since the Material 3 Expressive redesign it renders the M3 slider core
/// (<see cref="M3SliderBase"/>: thick rounded track split around a slim handle, stop indicators, handle that narrows
/// on press, RangeValue automation, keyboard) and keeps the original API for existing hosts. Popup-specific input on top
/// of the M3 core: mouse wheel = <see cref="WheelStep"/> per notch with <b>Shift ×2</b>, precision-touchpad deltas are
/// applied continuously (upstream <c>ScrollWheelStep</c>), Shift+arrow = 2 × <see cref="KeyboardStep"/>, optional
/// double-click reset (<see cref="ResetValue"/>), bipolar fill from <see cref="FillOrigin"/> with an origin stop dot.
/// <see cref="IsMuted"/> paints the active track in M3 <c>error</c> and dims the slider to 50 % (rows bind
/// <c>IsSilent</c>). Horizontal (row volume) or vertical (EQ band). Set <c>AutomationProperties.Name</c> on this
/// control; it is forwarded to the inner slider (the wrapper itself is hidden from UI Automation).
/// </summary>
public sealed partial class LiquidGlassSlider : UserControl
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(LiquidGlassSlider), new PropertyMetadata(0.0, OnValueChanged));

    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum), typeof(double), typeof(LiquidGlassSlider), new PropertyMetadata(0.0, OnCorePropertyChanged));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(LiquidGlassSlider), new PropertyMetadata(1.0, OnCorePropertyChanged));

    public static readonly DependencyProperty WheelStepProperty = DependencyProperty.Register(
        nameof(WheelStep), typeof(double), typeof(LiquidGlassSlider), new PropertyMetadata(DesignTokens.VolumeWheelStep));

    public static readonly DependencyProperty KeyboardStepProperty = DependencyProperty.Register(
        nameof(KeyboardStep), typeof(double), typeof(LiquidGlassSlider), new PropertyMetadata(DesignTokens.VolumeWheelStep, OnCorePropertyChanged));

    public static readonly DependencyProperty OrientationProperty = DependencyProperty.Register(
        nameof(Orientation), typeof(Orientation), typeof(LiquidGlassSlider), new PropertyMetadata(Orientation.Horizontal, OnOrientationChanged));

    public static readonly DependencyProperty ResetValueProperty = DependencyProperty.Register(
        nameof(ResetValue), typeof(double), typeof(LiquidGlassSlider), new PropertyMetadata(double.NaN));

    public static readonly DependencyProperty FillOriginProperty = DependencyProperty.Register(
        nameof(FillOrigin), typeof(double), typeof(LiquidGlassSlider), new PropertyMetadata(double.NaN, OnCorePropertyChanged));

    public static readonly DependencyProperty ShowCenterTickProperty = DependencyProperty.Register(
        nameof(ShowCenterTick), typeof(bool), typeof(LiquidGlassSlider), new PropertyMetadata(false, OnCorePropertyChanged));

    public static readonly DependencyProperty IsMutedProperty = DependencyProperty.Register(
        nameof(IsMuted), typeof(bool), typeof(LiquidGlassSlider), new PropertyMetadata(false, OnCorePropertyChanged));

    public static readonly DependencyProperty AlwaysShowThumbProperty = DependencyProperty.Register(
        nameof(AlwaysShowThumb), typeof(bool), typeof(LiquidGlassSlider), new PropertyMetadata(false));

    public static readonly DependencyProperty TrackThicknessProperty = DependencyProperty.Register(
        nameof(TrackThickness), typeof(double), typeof(LiquidGlassSlider), new PropertyMetadata(DesignTokens.SliderTrackHeight, OnCorePropertyChanged));

    public static readonly DependencyProperty ShowValueLabelProperty = DependencyProperty.Register(
        nameof(ShowValueLabel), typeof(bool), typeof(LiquidGlassSlider), new PropertyMetadata(false, OnCorePropertyChanged));

    public static readonly DependencyProperty ValueLabelFormatProperty = DependencyProperty.Register(
        nameof(ValueLabelFormat), typeof(string), typeof(LiquidGlassSlider), new PropertyMetadata("{0:0}", OnCorePropertyChanged));

    public static readonly DependencyProperty InactiveRoleProperty = DependencyProperty.Register(
        nameof(InactiveRole), typeof(MaterialColorRole), typeof(LiquidGlassSlider), new PropertyMetadata(MaterialColorRole.SecondaryContainer, OnCorePropertyChanged));

    public static readonly DependencyProperty IsDraggingProperty = DependencyProperty.Register(
        nameof(IsDragging), typeof(bool), typeof(LiquidGlassSlider), new PropertyMetadata(false));

    public static readonly DependencyProperty DragStartedCommandProperty = DependencyProperty.Register(
        nameof(DragStartedCommand), typeof(ICommand), typeof(LiquidGlassSlider), new PropertyMetadata(null));

    public static readonly DependencyProperty DragCompletedCommandProperty = DependencyProperty.Register(
        nameof(DragCompletedCommand), typeof(ICommand), typeof(LiquidGlassSlider), new PropertyMetadata(null));

    /// <summary>Minimum cross size (the M3 handle is drawn up to 44 dp but rows only reserve 32).</summary>
    public const double MinimumCrossSize = 32;

    private Core _core;
    private Func<double, string>? _valueLabelConverter;
    private bool _pushing;
    private bool _fromCore;
    private bool _coercing;

    public LiquidGlassSlider()
    {
        IsTabStop = false;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        MinWidth = MinimumCrossSize;
        MinHeight = MinimumCrossSize;
        _core = CreateCore();
        Content = _core;
        RegisterPropertyChangedCallback(AutomationProperties.NameProperty, (_, _) => ForwardAutomation());
        RegisterPropertyChangedCallback(AutomationProperties.HelpTextProperty, (_, _) => ForwardAutomation());
    }

    /// <summary>Raised whenever <see cref="Value"/> changes.</summary>
    public event EventHandler<SliderValueChangedEventArgs>? ValueChanged;

    /// <summary>Pointer drag began (row view-models freeze device round-trips while dragging).</summary>
    public event EventHandler? DragStarted;

    /// <summary>Pointer drag ended.</summary>
    public event EventHandler? DragCompleted;

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Minimum
    {
        get => (double)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    /// <summary>Value change per wheel notch (Shift doubles it; touchpads apply fractional notches continuously).</summary>
    public double WheelStep
    {
        get => (double)GetValue(WheelStepProperty);
        set => SetValue(WheelStepProperty, value);
    }

    /// <summary>Value change per arrow key while the slider has keyboard focus (Shift doubles it).</summary>
    public double KeyboardStep
    {
        get => (double)GetValue(KeyboardStepProperty);
        set => SetValue(KeyboardStepProperty, value);
    }

    public Orientation Orientation
    {
        get => (Orientation)GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    /// <summary>Double-click resets to this value; NaN disables double-click reset.</summary>
    public double ResetValue
    {
        get => (double)GetValue(ResetValueProperty);
        set => SetValue(ResetValueProperty, value);
    }

    /// <summary>The active track spans from this value to <see cref="Value"/>; NaN = from <see cref="Minimum"/>.</summary>
    public double FillOrigin
    {
        get => (double)GetValue(FillOriginProperty);
        set => SetValue(FillOriginProperty, value);
    }

    /// <summary>Shows the M3 origin stop dot of a bipolar (<see cref="FillOrigin"/>) slider (EQ bands).</summary>
    public bool ShowCenterTick
    {
        get => (bool)GetValue(ShowCenterTickProperty);
        set => SetValue(ShowCenterTickProperty, value);
    }

    /// <summary>Error-coloured active track and 50 % opacity (rows bind <c>IsSilent</c>).</summary>
    public bool IsMuted
    {
        get => (bool)GetValue(IsMutedProperty);
        set => SetValue(IsMutedProperty, value);
    }

    /// <summary>Kept for API compatibility: the M3 handle is always visible.</summary>
    public bool AlwaysShowThumb
    {
        get => (bool)GetValue(AlwaysShowThumbProperty);
        set => SetValue(AlwaysShowThumbProperty, value);
    }

    /// <summary>Track thickness (default 12; M3 standard 16, compact 8).</summary>
    public double TrackThickness
    {
        get => (double)GetValue(TrackThicknessProperty);
        set => SetValue(TrackThicknessProperty, value);
    }

    /// <summary>M3 value bubble while dragging / keyboard-adjusting (off by default: rows show a percentage).</summary>
    public bool ShowValueLabel
    {
        get => (bool)GetValue(ShowValueLabelProperty);
        set => SetValue(ShowValueLabelProperty, value);
    }

    /// <summary>Composite format of the bubble and the automation status, e.g. "{0:0}%".</summary>
    public string ValueLabelFormat
    {
        get => (string)GetValue(ValueLabelFormatProperty);
        set => SetValue(ValueLabelFormatProperty, value);
    }

    /// <summary>Overrides <see cref="ValueLabelFormat"/> (e.g. a 0..1 volume shown as "75%").</summary>
    public Func<double, string>? ValueLabelConverter
    {
        get => _valueLabelConverter;
        set
        {
            _valueLabelConverter = value;
            _core.ValueLabelConverter = value;
        }
    }

    /// <summary>
    /// Inactive track colour (M3 default <c>secondaryContainer</c>; rows on a <c>secondaryContainer</c> surface use
    /// <c>surfaceContainerLowest</c> so the track stays visible).
    /// </summary>
    public MaterialColorRole InactiveRole
    {
        get => (MaterialColorRole)GetValue(InactiveRoleProperty);
        set => SetValue(InactiveRoleProperty, value);
    }

    /// <summary>True while a pointer drag is in progress (set by the control).</summary>
    public bool IsDragging
    {
        get => (bool)GetValue(IsDraggingProperty);
        private set => SetValue(IsDraggingProperty, value);
    }

    public ICommand? DragStartedCommand
    {
        get => (ICommand?)GetValue(DragStartedCommandProperty);
        set => SetValue(DragStartedCommandProperty, value);
    }

    public ICommand? DragCompletedCommand
    {
        get => (ICommand?)GetValue(DragCompletedCommandProperty);
        set => SetValue(DragCompletedCommandProperty, value);
    }

    /// <summary>The hosted M3 slider core (focus target and UI Automation element).</summary>
    public M3SliderBase Slider => _core;

    /// <summary>Moves keyboard focus to the inner slider.</summary>
    public bool FocusSlider(FocusState state) => _core.Focus(state);

    // ------------------------------------------------------------------ core plumbing

    private Core CreateCore()
    {
        var core = new Core(Orientation == Orientation.Vertical, this);
        // Stretch to whatever the host gives this wrapper (the M3 defaults are 44 dp cross / 80 dp min length).
        core.ClearValue(WidthProperty);
        core.ClearValue(HeightProperty);
        core.MinWidth = 0;
        core.MinHeight = 0;
        core.HorizontalAlignment = HorizontalAlignment.Stretch;
        core.VerticalAlignment = VerticalAlignment.Stretch;
        core.ValueChanged += OnCoreValueChanged;
        core.DragStarted += OnCoreDragStarted;
        core.DragCompleted += OnCoreDragCompleted;
        core.DoubleTapped += OnCoreDoubleTapped;
        ApplyCoreProperties(core);
        _pushing = true;
        try
        {
            core.Value = Value;
        }
        finally
        {
            _pushing = false;
        }
        core.ValueLabelConverter = _valueLabelConverter;
        ForwardAutomation(core);
        return core;
    }

    private void ApplyCoreProperties(Core core)
    {
        double min = double.IsNaN(Minimum) ? 0 : Minimum;
        double max = double.IsNaN(Maximum) ? 1 : Maximum;
        _pushing = true;
        try
        {
            core.Minimum = Math.Min(min, max);
            core.Maximum = Math.Max(min, max);
            core.StepFrequency = 0;
            double step = Math.Abs(KeyboardStep) > 0 ? Math.Abs(KeyboardStep) : DesignTokens.VolumeWheelStep;
            core.SmallChange = step;
            core.LargeChange = step * DesignTokens.LargeStepMultiplier * 2;
            core.OriginValue = FillOrigin;
            core.ShowStops = ShowCenterTick || double.IsNaN(FillOrigin);
            core.TrackThickness = TrackThickness > 0 ? TrackThickness : DesignTokens.SliderTrackHeight;
            core.ShowValueLabel = ShowValueLabel;
            core.ValueLabelFormat = string.IsNullOrEmpty(ValueLabelFormat) ? "{0:0}" : ValueLabelFormat;
            core.ActiveRole = IsMuted ? MaterialColorRole.Error : MaterialColorRole.Primary;
            core.InactiveRole = InactiveRole;
            core.Opacity = IsMuted ? DesignTokens.MutedSliderOpacity : 1.0;
        }
        finally
        {
            _pushing = false;
        }
    }

    private void ForwardAutomation() => ForwardAutomation(_core);

    private void ForwardAutomation(Core core)
    {
        AutomationProperties.SetName(core, AutomationProperties.GetName(this));
        AutomationProperties.SetHelpText(core, AutomationProperties.GetHelpText(this));
    }

    private static void OnCorePropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var slider = (LiquidGlassSlider)d;
        slider.ApplyCoreProperties(slider._core);
        if (e.Property == MinimumProperty || e.Property == MaximumProperty)
        {
            double coerced = slider.Coerce(slider.Value);
            if (!coerced.Equals(slider.Value)) slider.Value = coerced;
        }
    }

    private static void OnOrientationChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var slider = (LiquidGlassSlider)d;
        Core old = slider._core;
        old.ValueChanged -= slider.OnCoreValueChanged;
        old.DragStarted -= slider.OnCoreDragStarted;
        old.DragCompleted -= slider.OnCoreDragCompleted;
        old.DoubleTapped -= slider.OnCoreDoubleTapped;
        if (slider.IsDragging) slider.OnCoreDragCompleted(old, EventArgs.Empty);
        slider._core = slider.CreateCore();
        slider.Content = slider._core;
    }

    private double Coerce(double value)
    {
        double min = double.IsNaN(Minimum) ? 0 : Minimum;
        double max = double.IsNaN(Maximum) ? 1 : Maximum;
        double lo = Math.Min(min, max);
        double hi = Math.Max(min, max);
        return double.IsNaN(value) ? lo : Math.Clamp(value, lo, hi);
    }

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var slider = (LiquidGlassSlider)d;
        if (slider._coercing) return;
        double requested = (double)e.NewValue;
        double coerced = slider.Coerce(requested);
        if (!coerced.Equals(requested))
        {
            slider._coercing = true;
            try
            {
                slider.SetValue(ValueProperty, coerced);
            }
            finally
            {
                slider._coercing = false;
            }
        }
        double old = (double)e.OldValue;
        if (!slider._fromCore && !slider._core.Value.Equals(coerced))
        {
            slider._pushing = true;
            try
            {
                slider._core.Value = coerced;
            }
            finally
            {
                slider._pushing = false;
            }
        }
        if (old.Equals(coerced)) return;
        slider.ValueChanged?.Invoke(slider, new SliderValueChangedEventArgs(old, coerced, slider._fromCore));
    }

    private void OnCoreValueChanged(object? sender, M3ValueChangedEventArgs e)
    {
        if (_pushing || !ReferenceEquals(sender, _core)) return;
        _fromCore = true;
        try
        {
            Value = e.NewValue;
        }
        finally
        {
            _fromCore = false;
        }
    }

    private void OnCoreDragStarted(object? sender, EventArgs e)
    {
        if (IsDragging) return;
        IsDragging = true;
        DragStarted?.Invoke(this, EventArgs.Empty);
        var command = DragStartedCommand;
        if (command?.CanExecute(null) == true) command.Execute(null);
    }

    private void OnCoreDragCompleted(object? sender, EventArgs e)
    {
        if (!IsDragging) return;
        IsDragging = false;
        DragCompleted?.Invoke(this, EventArgs.Empty);
        var command = DragCompletedCommand;
        if (command?.CanExecute(null) == true) command.Execute(null);
    }

    private void OnCoreDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (!IsEnabled || double.IsNaN(ResetValue)) return;
        _core.Value = _core.Coerce(ResetValue);
        e.Handled = true;
    }

    /// <summary>M3 slider core with the popup's wheel (Shift ×2, continuous touchpad) and Shift+arrow behaviour.</summary>
    private sealed partial class Core : M3SliderBase
    {
        private readonly LiquidGlassSlider _owner;

        public Core(bool vertical, LiquidGlassSlider owner)
            : base(vertical)
        {
            _owner = owner;
        }

        protected override void OnPointerWheelChanged(PointerRoutedEventArgs e)
        {
            if (!IsEnabled || e.Handled) return;
            var props = e.GetCurrentPoint(this).Properties;
            int delta = props.MouseWheelDelta;
            if (delta == 0) return;
            // Mouse notch = ±1 step; precision touchpads report fractions of a notch and move proportionally.
            double notches = delta / DesignTokens.WheelDeltaPerNotch;
            if (props.IsHorizontalMouseWheel && !IsVertical && FlowDirection == FlowDirection.RightToLeft) notches = -notches;
            bool shift = (e.KeyModifiers & VirtualKeyModifiers.Shift) != 0;
            double step = Math.Abs(_owner.WheelStep) * (shift ? DesignTokens.LargeStepMultiplier : 1.0);
            if (step <= 0) return;
            Value = Coerce(Value + notches * step);
            e.Handled = true;
        }

        protected override void OnKeyDown(KeyRoutedEventArgs e)
        {
            bool arrow = e.Key is VirtualKey.Left or VirtualKey.Right or VirtualKey.Up or VirtualKey.Down;
            bool shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);
            if (!arrow || !shift)
            {
                base.OnKeyDown(e);
                return;
            }
            double small = SmallChange;
            SmallChange = small * DesignTokens.LargeStepMultiplier;
            try
            {
                base.OnKeyDown(e);
            }
            finally
            {
                SmallChange = small;
            }
        }
    }
}
