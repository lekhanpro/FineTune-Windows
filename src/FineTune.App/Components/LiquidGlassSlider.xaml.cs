// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Windows.Input;
using FineTune.DesignSystem;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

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

    /// <summary>True when caused by pointer / wheel / keyboard / double-click reset (not by a binding update).</summary>
    public bool IsUserInput { get; }
}

/// <summary>
/// FineTune's "liquid glass" slider (spec §6): thin rounded track, accent fill (grey while muted), and a glassy thumb
/// that only appears on hover / drag / keyboard focus. Click-to-position, drag, mouse-wheel stepping (Shift = 2×),
/// optional double-click reset, optional bipolar fill from <see cref="FillOrigin"/> with a centre tick (EQ bands).
/// Horizontal (row volume) or vertical (EQ band) orientation.
/// </summary>
public sealed partial class LiquidGlassSlider : UserControl
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(LiquidGlassSlider), new PropertyMetadata(0.0, OnValueChanged));

    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum), typeof(double), typeof(LiquidGlassSlider), new PropertyMetadata(0.0, OnRangeChanged));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(LiquidGlassSlider), new PropertyMetadata(1.0, OnRangeChanged));

    public static readonly DependencyProperty WheelStepProperty = DependencyProperty.Register(
        nameof(WheelStep), typeof(double), typeof(LiquidGlassSlider), new PropertyMetadata(DesignTokens.VolumeWheelStep));

    public static readonly DependencyProperty KeyboardStepProperty = DependencyProperty.Register(
        nameof(KeyboardStep), typeof(double), typeof(LiquidGlassSlider), new PropertyMetadata(DesignTokens.VolumeWheelStep));

    public static readonly DependencyProperty OrientationProperty = DependencyProperty.Register(
        nameof(Orientation), typeof(Orientation), typeof(LiquidGlassSlider), new PropertyMetadata(Orientation.Horizontal, OnLayoutInputChanged));

    public static readonly DependencyProperty ResetValueProperty = DependencyProperty.Register(
        nameof(ResetValue), typeof(double), typeof(LiquidGlassSlider), new PropertyMetadata(double.NaN));

    public static readonly DependencyProperty FillOriginProperty = DependencyProperty.Register(
        nameof(FillOrigin), typeof(double), typeof(LiquidGlassSlider), new PropertyMetadata(double.NaN, OnLayoutInputChanged));

    public static readonly DependencyProperty ShowCenterTickProperty = DependencyProperty.Register(
        nameof(ShowCenterTick), typeof(bool), typeof(LiquidGlassSlider), new PropertyMetadata(false, OnLayoutInputChanged));

    public static readonly DependencyProperty IsMutedProperty = DependencyProperty.Register(
        nameof(IsMuted), typeof(bool), typeof(LiquidGlassSlider), new PropertyMetadata(false, OnAppearanceChanged));

    public static readonly DependencyProperty AlwaysShowThumbProperty = DependencyProperty.Register(
        nameof(AlwaysShowThumb), typeof(bool), typeof(LiquidGlassSlider), new PropertyMetadata(false, OnAppearanceChanged));

    public static readonly DependencyProperty TrackThicknessProperty = DependencyProperty.Register(
        nameof(TrackThickness), typeof(double), typeof(LiquidGlassSlider), new PropertyMetadata(DesignTokens.SliderTrackHeight, OnLayoutInputChanged));

    public static readonly DependencyProperty IsDraggingProperty = DependencyProperty.Register(
        nameof(IsDragging), typeof(bool), typeof(LiquidGlassSlider), new PropertyMetadata(false, OnAppearanceChanged));

    public static readonly DependencyProperty DragStartedCommandProperty = DependencyProperty.Register(
        nameof(DragStartedCommand), typeof(ICommand), typeof(LiquidGlassSlider), new PropertyMetadata(null));

    public static readonly DependencyProperty DragCompletedCommandProperty = DependencyProperty.Register(
        nameof(DragCompletedCommand), typeof(ICommand), typeof(LiquidGlassSlider), new PropertyMetadata(null));

    private const double ThumbSize = DesignTokens.SliderThumbSize;
    private const double ThumbRadius = ThumbSize / 2.0;

    private bool _coercing;
    private bool _userInput;
    private bool _pointerOver;
    private bool _hasFocus;
    private uint? _capturedPointerId;
    private double _wheelRemainder;

    public LiquidGlassSlider()
    {
        InitializeComponent();
        Thumb.Width = ThumbSize;
        Thumb.Height = ThumbSize;
        Thumb.OpacityTransition = new ScalarTransition { Duration = DesignTokens.HoverFadeDuration };

        Root.SizeChanged += (_, _) => UpdateLayoutVisuals();
        Root.PointerEntered += OnRootPointerEntered;
        Root.PointerExited += OnRootPointerExited;
        Root.PointerPressed += OnRootPointerPressed;
        Root.PointerMoved += OnRootPointerMoved;
        Root.PointerReleased += OnRootPointerReleased;
        Root.PointerCanceled += OnRootPointerCanceled;
        Root.PointerCaptureLost += OnRootPointerCaptureLost;
        Root.PointerWheelChanged += OnRootPointerWheelChanged;
        Root.DoubleTapped += OnRootDoubleTapped;
        GotFocus += (_, _) => { _hasFocus = true; UpdateAppearance(); };
        LostFocus += (_, _) => { _hasFocus = false; UpdateAppearance(); };
        ActualThemeChanged += (_, _) => UpdateAppearance();
        Loaded += (_, _) => { UpdateLayoutVisuals(); UpdateAppearance(); };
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

    /// <summary>Value change per wheel notch (Shift doubles it).</summary>
    public double WheelStep
    {
        get => (double)GetValue(WheelStepProperty);
        set => SetValue(WheelStepProperty, value);
    }

    /// <summary>Value change per arrow key when the slider itself has focus (<c>IsTabStop="True"</c>).</summary>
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

    /// <summary>The fill spans from this value to <see cref="Value"/>; NaN = from <see cref="Minimum"/>.</summary>
    public double FillOrigin
    {
        get => (double)GetValue(FillOriginProperty);
        set => SetValue(FillOriginProperty, value);
    }

    /// <summary>Draws a tick at <see cref="FillOrigin"/> (or the middle of the range when the origin is NaN).</summary>
    public bool ShowCenterTick
    {
        get => (bool)GetValue(ShowCenterTickProperty);
        set => SetValue(ShowCenterTickProperty, value);
    }

    /// <summary>Grey fill instead of accent.</summary>
    public bool IsMuted
    {
        get => (bool)GetValue(IsMutedProperty);
        set => SetValue(IsMutedProperty, value);
    }

    /// <summary>Show the thumb permanently (EQ bands) instead of only on hover / drag / focus.</summary>
    public bool AlwaysShowThumb
    {
        get => (bool)GetValue(AlwaysShowThumbProperty);
        set => SetValue(AlwaysShowThumbProperty, value);
    }

    public double TrackThickness
    {
        get => (double)GetValue(TrackThicknessProperty);
        set => SetValue(TrackThicknessProperty, value);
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

    // ------------------------------------------------------------------ value / range

    private double RangeMin => double.IsNaN(Minimum) ? 0.0 : Math.Min(Minimum, SafeMax);

    private double SafeMax => double.IsNaN(Maximum) ? 1.0 : Maximum;

    private double RangeMax => Math.Max(RangeMin, SafeMax);

    private double Coerce(double value)
    {
        if (double.IsNaN(value)) return RangeMin;
        return Math.Clamp(value, RangeMin, RangeMax);
    }

    private double ToFraction(double value)
    {
        double span = RangeMax - RangeMin;
        return span <= 0 ? 0.0 : Math.Clamp((Coerce(value) - RangeMin) / span, 0.0, 1.0);
    }

    private double FromFraction(double fraction) => RangeMin + Math.Clamp(fraction, 0.0, 1.0) * (RangeMax - RangeMin);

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
        if (old.Equals(coerced)) return;
        slider.UpdateLayoutVisuals();
        slider.RaiseAutomationValueChanged(old, coerced);
        slider.ValueChanged?.Invoke(slider, new SliderValueChangedEventArgs(old, coerced, slider._userInput));
    }

    private static void OnRangeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var slider = (LiquidGlassSlider)d;
        double coerced = slider.Coerce(slider.Value);
        if (!coerced.Equals(slider.Value)) slider.Value = coerced;
        slider.UpdateLayoutVisuals();
    }

    private static void OnLayoutInputChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((LiquidGlassSlider)d).UpdateLayoutVisuals();

    private static void OnAppearanceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((LiquidGlassSlider)d).UpdateAppearance();

    /// <summary>Sets <see cref="Value"/> as user input (raises <see cref="ValueChanged"/> with IsUserInput = true).</summary>
    private void SetUserValue(double value)
    {
        _userInput = true;
        try
        {
            Value = Coerce(value);
        }
        finally
        {
            _userInput = false;
        }
    }

    // ------------------------------------------------------------------ layout

    private void UpdateLayoutVisuals()
    {
        double width = Root.ActualWidth;
        double height = Root.ActualHeight;
        if (width <= 0 || height <= 0) return;

        bool horizontal = Orientation == Orientation.Horizontal;
        double thickness = Math.Max(1.0, TrackThickness);
        double length = Math.Max(0.0, (horizontal ? width : height) - ThumbSize);
        var radius = new CornerRadius(thickness / 2.0);
        Track.CornerRadius = radius;
        Fill.CornerRadius = radius;

        double valueFraction = ToFraction(Value);
        double originFraction = double.IsNaN(FillOrigin) ? 0.0 : ToFraction(FillOrigin);
        double start = Math.Min(valueFraction, originFraction) * length;
        double extent = Math.Abs(valueFraction - originFraction) * length;
        double tickFraction = double.IsNaN(FillOrigin) ? 0.5 : originFraction;

        if (horizontal)
        {
            Track.HorizontalAlignment = HorizontalAlignment.Stretch;
            Track.VerticalAlignment = VerticalAlignment.Center;
            Track.Width = double.NaN;
            Track.Height = thickness;
            Track.Margin = new Thickness(ThumbRadius, 0, ThumbRadius, 0);

            Fill.HorizontalAlignment = HorizontalAlignment.Left;
            Fill.VerticalAlignment = VerticalAlignment.Center;
            Fill.Height = thickness;
            Fill.Width = extent;
            Fill.Margin = new Thickness(ThumbRadius + start, 0, 0, 0);
            Fill.Visibility = extent > 0.5 ? Visibility.Visible : Visibility.Collapsed;

            CenterTick.HorizontalAlignment = HorizontalAlignment.Left;
            CenterTick.VerticalAlignment = VerticalAlignment.Center;
            CenterTick.Width = 1;
            CenterTick.Height = thickness + 6;
            CenterTick.Margin = new Thickness(ThumbRadius + tickFraction * length - 0.5, 0, 0, 0);

            Thumb.HorizontalAlignment = HorizontalAlignment.Left;
            Thumb.VerticalAlignment = VerticalAlignment.Center;
            ThumbTranslate.X = valueFraction * length;
            ThumbTranslate.Y = 0;
        }
        else
        {
            Track.HorizontalAlignment = HorizontalAlignment.Center;
            Track.VerticalAlignment = VerticalAlignment.Stretch;
            Track.Width = thickness;
            Track.Height = double.NaN;
            Track.Margin = new Thickness(0, ThumbRadius, 0, ThumbRadius);

            Fill.HorizontalAlignment = HorizontalAlignment.Center;
            Fill.VerticalAlignment = VerticalAlignment.Bottom;
            Fill.Width = thickness;
            Fill.Height = extent;
            Fill.Margin = new Thickness(0, 0, 0, ThumbRadius + start);
            Fill.Visibility = extent > 0.5 ? Visibility.Visible : Visibility.Collapsed;

            CenterTick.HorizontalAlignment = HorizontalAlignment.Center;
            CenterTick.VerticalAlignment = VerticalAlignment.Bottom;
            CenterTick.Width = thickness + 6;
            CenterTick.Height = 1;
            CenterTick.Margin = new Thickness(0, 0, 0, ThumbRadius + tickFraction * length - 0.5);

            Thumb.HorizontalAlignment = HorizontalAlignment.Center;
            Thumb.VerticalAlignment = VerticalAlignment.Bottom;
            ThumbTranslate.X = 0;
            ThumbTranslate.Y = -valueFraction * length;
        }

        CenterTick.Visibility = ShowCenterTick ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateAppearance()
    {
        Fill.Background = IsMuted
            ? ThemeBrushes.Get(this, "FineTuneSliderMutedFillBrush")
            : ThemeBrushes.Get(this, "FineTuneAccentBrush");
        bool showThumb = AlwaysShowThumb || _pointerOver || IsDragging || (_hasFocus && FocusState == FocusState.Keyboard);
        Thumb.Opacity = IsEnabled && showThumb ? 1.0 : 0.0;
    }

    // ------------------------------------------------------------------ pointer

    private void OnRootPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _pointerOver = true;
        UpdateAppearance();
    }

    private void OnRootPointerExited(object sender, PointerRoutedEventArgs e)
    {
        _pointerOver = false;
        UpdateAppearance();
    }

    private void OnRootPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!IsEnabled) return;
        var point = e.GetCurrentPoint(Root);
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse && !point.Properties.IsLeftButtonPressed) return;
        if (!Root.CapturePointer(e.Pointer)) return;
        _capturedPointerId = e.Pointer.PointerId;
        if (IsTabStop) Focus(FocusState.Pointer);
        BeginDrag();
        SetUserValue(ValueAt(point.Position));
        e.Handled = true;
    }

    private void OnRootPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_capturedPointerId != e.Pointer.PointerId) return;
        SetUserValue(ValueAt(e.GetCurrentPoint(Root).Position));
        e.Handled = true;
    }

    private void OnRootPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_capturedPointerId != e.Pointer.PointerId) return;
        SetUserValue(ValueAt(e.GetCurrentPoint(Root).Position));
        Root.ReleasePointerCapture(e.Pointer);
        EndDrag();
        e.Handled = true;
    }

    private void OnRootPointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (_capturedPointerId != e.Pointer.PointerId) return;
        EndDrag();
    }

    private void OnRootPointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (_capturedPointerId != e.Pointer.PointerId) return;
        EndDrag();
    }

    private void BeginDrag()
    {
        if (IsDragging) return;
        IsDragging = true;
        DragStarted?.Invoke(this, EventArgs.Empty);
        var command = DragStartedCommand;
        if (command?.CanExecute(null) == true) command.Execute(null);
    }

    private void EndDrag()
    {
        _capturedPointerId = null;
        if (!IsDragging) return;
        IsDragging = false;
        DragCompleted?.Invoke(this, EventArgs.Empty);
        var command = DragCompletedCommand;
        if (command?.CanExecute(null) == true) command.Execute(null);
    }

    private double ValueAt(Windows.Foundation.Point position)
    {
        bool horizontal = Orientation == Orientation.Horizontal;
        double size = horizontal ? Root.ActualWidth : Root.ActualHeight;
        double length = size - ThumbSize;
        if (length <= 0) return Value;
        double fraction = horizontal
            ? (position.X - ThumbRadius) / length
            : (size - position.Y - ThumbRadius) / length;
        return FromFraction(fraction);
    }

    private void OnRootPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (!IsEnabled) return;
        var props = e.GetCurrentPoint(Root).Properties;
        double notches = props.MouseWheelDelta / DesignTokens.WheelDeltaPerNotch + _wheelRemainder;
        // Precision touchpads deliver fractional notches: accumulate so slow scrolling still moves in whole steps.
        double whole = Math.Truncate(notches);
        _wheelRemainder = notches - whole;
        if (whole == 0)
        {
            e.Handled = true;
            return;
        }
        bool shift = (e.KeyModifiers & VirtualKeyModifiers.Shift) != 0;
        double step = Math.Abs(WheelStep) * (shift ? DesignTokens.LargeStepMultiplier : 1.0);
        SetUserValue(Value + whole * step);
        e.Handled = true;
    }

    private void OnRootDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (!IsEnabled || double.IsNaN(ResetValue)) return;
        SetUserValue(ResetValue);
        e.Handled = true;
    }

    // ------------------------------------------------------------------ keyboard (only when IsTabStop)

    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        if (!IsTabStop || !IsEnabled)
        {
            base.OnKeyDown(e);
            return;
        }
        bool shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        double step = Math.Abs(KeyboardStep) * (shift ? DesignTokens.LargeStepMultiplier : 1.0);
        switch (e.Key)
        {
            case VirtualKey.Right:
            case VirtualKey.Up:
                SetUserValue(Value + step);
                e.Handled = true;
                break;
            case VirtualKey.Left:
            case VirtualKey.Down:
                SetUserValue(Value - step);
                e.Handled = true;
                break;
            case VirtualKey.Home:
                SetUserValue(RangeMin);
                e.Handled = true;
                break;
            case VirtualKey.End:
                SetUserValue(RangeMax);
                e.Handled = true;
                break;
            default:
                base.OnKeyDown(e);
                break;
        }
    }

    // ------------------------------------------------------------------ automation

    protected override AutomationPeer OnCreateAutomationPeer() => new LiquidGlassSliderAutomationPeer(this);

    private void RaiseAutomationValueChanged(double oldValue, double newValue)
    {
        if (!AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged)) return;
        if (FrameworkElementAutomationPeer.FromElement(this) is AutomationPeer peer)
        {
            peer.RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, oldValue, newValue);
        }
    }

    internal void SetValueFromAutomation(double value) => SetUserValue(value);

    internal double AutomationMinimum => RangeMin;

    internal double AutomationMaximum => RangeMax;
}

/// <summary>Exposes <see cref="LiquidGlassSlider"/> as a UIA Slider with the RangeValue pattern.</summary>
public sealed partial class LiquidGlassSliderAutomationPeer : FrameworkElementAutomationPeer, IRangeValueProvider
{
    public LiquidGlassSliderAutomationPeer(LiquidGlassSlider owner)
        : base(owner)
    {
    }

    private LiquidGlassSlider Slider => (LiquidGlassSlider)Owner;

    public bool IsReadOnly => !Slider.IsEnabled;

    public double LargeChange => Math.Abs(Slider.KeyboardStep) * DesignTokens.LargeStepMultiplier;

    public double Maximum => Slider.AutomationMaximum;

    public double Minimum => Slider.AutomationMinimum;

    public double SmallChange => Math.Abs(Slider.KeyboardStep);

    public double Value => Slider.Value;

    public void SetValue(double value)
    {
        if (IsReadOnly) throw new InvalidOperationException("The slider is disabled.");
        Slider.SetValueFromAutomation(value);
    }

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;

    protected override string GetClassNameCore() => nameof(LiquidGlassSlider);

    protected override object? GetPatternCore(PatternInterface patternInterface)
        => patternInterface == PatternInterface.RangeValue ? this : base.GetPatternCore(patternInterface);
}
