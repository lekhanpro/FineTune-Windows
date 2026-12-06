// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Globalization;
using FineTune.Material.ColorScience;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.System;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace FineTune.Material;

/// <summary>Old and new value of a Material range control.</summary>
public sealed class M3ValueChangedEventArgs : EventArgs
{
    public M3ValueChangedEventArgs(double oldValue, double newValue)
    {
        OldValue = oldValue;
        NewValue = newValue;
    }

    public double OldValue { get; }

    public double NewValue { get; }
}

/// <summary>
/// Material 3 Expressive slider core: thick rounded track split around a slim handle (with a gap), stop indicators,
/// value-label bubble while dragging / keyboard-adjusting, handle that narrows on press, wheel and keyboard input,
/// RangeValue automation (exposed like a XAML <c>RangeBase</c> / <c>Slider</c>). <see cref="M3Slider"/> is
/// horizontal, <see cref="M3VerticalSlider"/> vertical.
/// </summary>
public abstract partial class M3SliderBase : M3ControlBase
{
    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum), typeof(double), typeof(M3SliderBase), new PropertyMetadata(0.0, OnRangeChanged));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(M3SliderBase), new PropertyMetadata(100.0, OnRangeChanged));

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(M3SliderBase), new PropertyMetadata(0.0, OnValuePropertyChanged));

    public static readonly DependencyProperty StepFrequencyProperty = DependencyProperty.Register(
        nameof(StepFrequency), typeof(double), typeof(M3SliderBase), new PropertyMetadata(0.0, OnRangeChanged));

    public static readonly DependencyProperty SmallChangeProperty = DependencyProperty.Register(
        nameof(SmallChange), typeof(double), typeof(M3SliderBase), new PropertyMetadata(1.0));

    public static readonly DependencyProperty LargeChangeProperty = DependencyProperty.Register(
        nameof(LargeChange), typeof(double), typeof(M3SliderBase), new PropertyMetadata(10.0));

    public static readonly DependencyProperty OriginValueProperty = DependencyProperty.Register(
        nameof(OriginValue), typeof(double), typeof(M3SliderBase), new PropertyMetadata(double.NaN, OnLayoutPropertyChanged));

    public static readonly DependencyProperty ShowStopsProperty = DependencyProperty.Register(
        nameof(ShowStops), typeof(bool), typeof(M3SliderBase), new PropertyMetadata(true, OnLayoutPropertyChanged));

    public static readonly DependencyProperty ShowValueLabelProperty = DependencyProperty.Register(
        nameof(ShowValueLabel), typeof(bool), typeof(M3SliderBase), new PropertyMetadata(true, OnShowValueLabelChanged));

    public static readonly DependencyProperty ValueLabelFormatProperty = DependencyProperty.Register(
        nameof(ValueLabelFormat), typeof(string), typeof(M3SliderBase), new PropertyMetadata("{0:0}", OnLayoutPropertyChanged));

    public static readonly DependencyProperty TrackThicknessProperty = DependencyProperty.Register(
        nameof(TrackThickness), typeof(double), typeof(M3SliderBase), new PropertyMetadata(16.0, OnLayoutPropertyChanged));

    public static readonly DependencyProperty ActiveRoleProperty = DependencyProperty.Register(
        nameof(ActiveRole), typeof(MaterialColorRole), typeof(M3SliderBase), new PropertyMetadata(MaterialColorRole.Primary, OnColorPropertyChanged));

    public static readonly DependencyProperty InactiveRoleProperty = DependencyProperty.Register(
        nameof(InactiveRole), typeof(MaterialColorRole), typeof(M3SliderBase), new PropertyMetadata(MaterialColorRole.SecondaryContainer, OnColorPropertyChanged));

    /// <summary>Handle width at rest / while pressed (M3 Expressive: 4 → 2 dp).</summary>
    public const double HandleThickness = 4;
    public const double HandlePressedThickness = 2;

    /// <summary>Gap between the handle and each track segment.</summary>
    public const double HandleGap = 6;

    /// <summary>Handle length across the track (the control's 44 dp cross size).</summary>
    public const double HandleLength = 44;

    private const double InnerCorner = 2;
    private const double StopSize = 4;
    private const int MaxTickStops = 50;
    private const double BubbleHeight = 44;
    private const double BubbleMinWidth = 48;
    private static readonly TimeSpan KeyboardLabelTimeout = TimeSpan.FromMilliseconds(1500);

    private readonly bool _vertical;
    private readonly Canvas _canvas = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    private readonly Border _inactiveStart = new() { IsHitTestVisible = false };
    private readonly Border _active = new() { IsHitTestVisible = false };
    private readonly Border _inactiveEnd = new() { IsHitTestVisible = false };
    private readonly Border _handle = new() { CornerRadius = new CornerRadius(HandleThickness / 2), IsHitTestVisible = false };
    private readonly Border _bubble = new() { CornerRadius = new CornerRadius(BubbleHeight / 2), Height = BubbleHeight, IsHitTestVisible = false };
    private readonly ScaleTransform _bubbleScale = new() { ScaleX = 0.6, ScaleY = 0.6 };
    private readonly TextBlock _bubbleText;
    private readonly List<Ellipse> _stops = new();
    private readonly M3SpringValue _handleSpring;
    private readonly M3SpringValue _bubbleSpring;
    private Func<double, string>? _valueLabelConverter;
    private DispatcherQueueTimer? _keyboardLabelTimer;
    private double _handleThickness = HandleThickness;
    private bool _dragging;
    private bool _keyboardAdjusting;
    private bool _coercing;

    protected M3SliderBase(bool vertical)
    {
        _vertical = vertical;
        if (vertical)
        {
            Width = HandleLength;
            MinHeight = 80;
            TrackThickness = 12;
        }
        else
        {
            Height = HandleLength;
            MinWidth = 80;
        }

        _bubbleText = M3Typography.Create(M3TypeRole.LabelLarge, string.Empty, tabular: true);
        _bubbleText.HorizontalAlignment = HorizontalAlignment.Center;
        _bubbleText.VerticalAlignment = VerticalAlignment.Center;
        _bubbleText.TextTrimming = TextTrimming.None;
        _bubbleText.TextWrapping = TextWrapping.NoWrap;
        _bubble.Child = _bubbleText;
        _bubble.Padding = new Thickness(12, 0, 12, 0);
        _bubble.MinWidth = BubbleMinWidth;
        _bubble.Opacity = 0;
        _bubble.RenderTransformOrigin = new Point(_vertical ? 1.0 : 0.5, _vertical ? 0.5 : 1.0);
        _bubble.RenderTransform = _bubbleScale;
        AutomationProperties.SetAccessibilityView(_bubble, AccessibilityView.Raw);
        Canvas.SetZIndex(_bubble, 100);

        _canvas.Children.Add(_inactiveStart);
        _canvas.Children.Add(_inactiveEnd);
        _canvas.Children.Add(_active);
        _canvas.Children.Add(_handle);
        _canvas.Children.Add(_bubble);
        Root.Children.Add(_canvas);
        AddFocusRing();
        SetFocusRingShape(new CornerRadius(12));

        _handleSpring = new M3SpringValue(HandleThickness, M3Motion.FastSpatial, v =>
        {
            _handleThickness = v;
            LayoutParts();
        });
        _bubbleSpring = new M3SpringValue(0, M3Motion.FastEffects, v =>
        {
            double k = Math.Clamp(v, 0, 1);
            _bubble.Opacity = k;
            _bubbleScale.ScaleX = _bubbleScale.ScaleY = 0.6 + 0.4 * k;
        });

        SizeChanged += (_, _) => LayoutParts();
        IsEnabledChanged += (_, _) =>
        {
            if (!IsEnabled)
            {
                if (_dragging) EndDrag();
                _keyboardAdjusting = false;
            }
            UpdateBubbleVisibility();
        };
        Unloaded += (_, _) =>
        {
            _keyboardLabelTimer?.Stop();
            _keyboardAdjusting = false;
            _bubbleSpring.Snap(0);
        };
        // Own all pointer gestures (no DirectManipulation panning of a parent ScrollViewer while dragging).
        ManipulationMode = ManipulationModes.None;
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

    /// <summary>Current value (clamped to the range and snapped to <see cref="StepFrequency"/>; TwoWay bindable).</summary>
    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <summary>0 = continuous; otherwise values snap to Minimum + n·StepFrequency (tick stops shown when ≤ 50).</summary>
    public double StepFrequency
    {
        get => (double)GetValue(StepFrequencyProperty);
        set => SetValue(StepFrequencyProperty, value);
    }

    /// <summary>Arrow-key / wheel step (at least <see cref="StepFrequency"/> for discrete sliders).</summary>
    public double SmallChange
    {
        get => (double)GetValue(SmallChangeProperty);
        set => SetValue(SmallChangeProperty, value);
    }

    /// <summary>PageUp / PageDown step.</summary>
    public double LargeChange
    {
        get => (double)GetValue(LargeChangeProperty);
        set => SetValue(LargeChangeProperty, value);
    }

    /// <summary>Where the active fill starts (NaN = Minimum). Use 0 for ±dB EQ bands.</summary>
    public double OriginValue
    {
        get => (double)GetValue(OriginValueProperty);
        set => SetValue(OriginValueProperty, value);
    }

    /// <summary>End stop indicator (+ tick stops for discrete sliders, + origin stop for centred sliders).</summary>
    public bool ShowStops
    {
        get => (bool)GetValue(ShowStopsProperty);
        set => SetValue(ShowStopsProperty, value);
    }

    /// <summary>Value bubble while dragging or adjusting with the keyboard.</summary>
    public bool ShowValueLabel
    {
        get => (bool)GetValue(ShowValueLabelProperty);
        set => SetValue(ShowValueLabelProperty, value);
    }

    /// <summary>Composite format for the bubble and automation value, e.g. "{0:0}%" or "{0:+0.0;-0.0;0} dB".</summary>
    public string ValueLabelFormat
    {
        get => (string)GetValue(ValueLabelFormatProperty);
        set => SetValue(ValueLabelFormatProperty, value);
    }

    /// <summary>Overrides <see cref="ValueLabelFormat"/> when set.</summary>
    public Func<double, string>? ValueLabelConverter
    {
        get => _valueLabelConverter;
        set
        {
            _valueLabelConverter = value;
            LayoutParts();
        }
    }

    /// <summary>Track thickness (16 horizontal, 12 vertical by default).</summary>
    public double TrackThickness
    {
        get => (double)GetValue(TrackThicknessProperty);
        set => SetValue(TrackThicknessProperty, value);
    }

    /// <summary>Active track + handle colour (Primary; Error when muted).</summary>
    public MaterialColorRole ActiveRole
    {
        get => (MaterialColorRole)GetValue(ActiveRoleProperty);
        set => SetValue(ActiveRoleProperty, value);
    }

    /// <summary>Inactive track colour (SecondaryContainer).</summary>
    public MaterialColorRole InactiveRole
    {
        get => (MaterialColorRole)GetValue(InactiveRoleProperty);
        set => SetValue(InactiveRoleProperty, value);
    }

    /// <summary>True between <see cref="DragStarted"/> and <see cref="DragCompleted"/>.</summary>
    public bool IsDragging => _dragging;

    /// <summary>True for <see cref="M3VerticalSlider"/>.</summary>
    public bool IsVertical => _vertical;

    public event EventHandler<M3ValueChangedEventArgs>? ValueChanged;

    public event EventHandler? DragStarted;

    public event EventHandler? DragCompleted;

    /// <summary>Formatted value (bubble + automation).</summary>
    public string FormatValue(double value)
    {
        if (_valueLabelConverter is { } converter) return converter(value);
        try
        {
            return string.Format(CultureInfo.CurrentCulture, string.IsNullOrEmpty(ValueLabelFormat) ? "{0:0}" : ValueLabelFormat, value);
        }
        catch (FormatException)
        {
            return value.ToString("0", CultureInfo.CurrentCulture);
        }
    }

    /// <summary>Clamps and snaps <paramref name="value"/> to the slider's range and step.</summary>
    public double Coerce(double value)
    {
        double min = Math.Min(Minimum, Maximum);
        double max = Math.Max(Minimum, Maximum);
        if (double.IsNaN(value)) value = min;
        value = Math.Clamp(value, min, max);
        double step = StepFrequency;
        if (step > 0 && !double.IsInfinity(step))
        {
            value = min + Math.Round((value - min) / step) * step;
            value = Math.Clamp(value, min, max);
        }
        return value;
    }

    private double Fraction(double value)
    {
        double range = Maximum - Minimum;
        return range <= 0 ? 0 : Math.Clamp((value - Minimum) / range, 0, 1);
    }

    private static void OnRangeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var s = (M3SliderBase)d;
        double coerced = s.Coerce(s.Value);
        if (coerced != s.Value) s.Value = coerced;
        else s.LayoutParts();
    }

    private static void OnLayoutPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((M3SliderBase)d).LayoutParts();

    private static void OnShowValueLabelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((M3SliderBase)d).UpdateBubbleVisibility();

    private static void OnColorPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((M3SliderBase)d).RefreshVisuals();

    private static void OnValuePropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var s = (M3SliderBase)d;
        if (s._coercing) return;
        double oldValue = (double)e.OldValue;
        double requested = (double)e.NewValue;
        double coerced = s.Coerce(requested);
        if (coerced != requested)
        {
            s._coercing = true;
            try
            {
                s.Value = coerced;
            }
            finally
            {
                s._coercing = false;
            }
        }
        s.LayoutParts();
        if (coerced == oldValue) return;
        s.ValueChanged?.Invoke(s, new M3ValueChangedEventArgs(oldValue, coerced));
        if (AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged) &&
            FrameworkElementAutomationPeer.FromElement(s) is M3SliderAutomationPeer peer)
        {
            peer.RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, oldValue, coerced);
        }
    }

    // ---------------------------------------------------------------- layout

    private double MainLength => _vertical ? ActualHeight : ActualWidth;

    private double CrossLength => _vertical ? ActualWidth : ActualHeight;

    private void Place(FrameworkElement el, double mStart, double mLength, double cStart, double cLength)
    {
        mLength = Math.Max(0, mLength);
        cLength = Math.Max(0, cLength);
        el.Visibility = mLength <= 0.5 ? Visibility.Collapsed : Visibility.Visible;
        if (_vertical)
        {
            el.Width = cLength;
            el.Height = mLength;
            Canvas.SetLeft(el, cStart);
            Canvas.SetTop(el, MainLength - mStart - mLength);
        }
        else
        {
            el.Width = mLength;
            el.Height = cLength;
            Canvas.SetLeft(el, mStart);
            Canvas.SetTop(el, cStart);
        }
    }

    private CornerRadius Corners(double startRadius, double endRadius)
        => _vertical
            ? new CornerRadius(endRadius, endRadius, startRadius, startRadius)
            : new CornerRadius(startRadius, endRadius, endRadius, startRadius);

    private void LayoutParts()
    {
        if (_bubbleSpring is null) return; // still constructing
        double length = MainLength;
        double cross = CrossLength;
        if (length <= 0 || cross <= 0) return;

        double t = Math.Clamp(TrackThickness, 2, cross);
        double outer = t / 2;
        double trackCross = (cross - t) / 2;
        double hw = _handleThickness;
        double travel = Math.Max(0, length - HandleThickness);
        double handleCenter = HandleThickness / 2 + Fraction(Value) * travel;
        double gapStart = handleCenter - hw / 2 - HandleGap;
        double gapEnd = handleCenter + hw / 2 + HandleGap;

        double origin = double.IsNaN(OriginValue) ? Minimum : Math.Clamp(OriginValue, Math.Min(Minimum, Maximum), Math.Max(Minimum, Maximum));
        double originPos = HandleThickness / 2 + Fraction(origin) * travel;
        bool fromStart = double.IsNaN(OriginValue) || Fraction(origin) <= 0;

        if (fromStart)
        {
            Place(_inactiveStart, 0, 0, trackCross, t);
            Place(_active, 0, gapStart, trackCross, t);
            _active.CornerRadius = Corners(outer, InnerCorner);
            Place(_inactiveEnd, gapEnd, length - gapEnd, trackCross, t);
            _inactiveEnd.CornerRadius = Corners(InnerCorner, outer);
        }
        else if (handleCenter >= originPos)
        {
            // Centred slider, value above the origin: [inactive | active (origin → handle)] gap handle gap [inactive].
            double activeStart = Math.Min(originPos, gapStart);
            Place(_inactiveStart, 0, activeStart - 1, trackCross, t);
            _inactiveStart.CornerRadius = Corners(outer, InnerCorner);
            Place(_active, activeStart, gapStart - activeStart, trackCross, t);
            _active.CornerRadius = Corners(InnerCorner, InnerCorner);
            Place(_inactiveEnd, gapEnd, length - gapEnd, trackCross, t);
            _inactiveEnd.CornerRadius = Corners(InnerCorner, outer);
        }
        else
        {
            // Value below the origin: [inactive] gap handle gap [active (handle → origin) | inactive].
            Place(_inactiveStart, 0, gapStart, trackCross, t);
            _inactiveStart.CornerRadius = Corners(outer, InnerCorner);
            Place(_active, gapEnd, originPos - gapEnd, trackCross, t);
            _active.CornerRadius = Corners(InnerCorner, InnerCorner);
            double endStart = Math.Max(originPos, gapEnd) + 1;
            Place(_inactiveEnd, endStart, length - endStart, trackCross, t);
            _inactiveEnd.CornerRadius = Corners(InnerCorner, outer);
        }

        double handleCross = Math.Min(cross, HandleLength);
        Place(_handle, handleCenter - hw / 2, hw, (cross - handleCross) / 2, handleCross);
        _handle.Visibility = Visibility.Visible;
        _handle.CornerRadius = new CornerRadius(hw / 2);

        LayoutStops(length, trackCross, t, handleCenter, travel, gapStart, gapEnd, originPos, fromStart);
        LayoutBubble(handleCenter, cross);
    }

    private void LayoutStops(double length, double trackCross, double t, double handleCenter, double travel,
        double gapStart, double gapEnd, double originPos, bool fromStart)
    {
        var positions = new List<double>();
        if (ShowStops)
        {
            double range = Maximum - Minimum;
            double step = StepFrequency;
            if (step > 0 && range > 0 && range / step <= MaxTickStops)
            {
                int count = Math.Max(1, (int)Math.Round(range / step));
                for (int i = 0; i <= count; i++) positions.Add(HandleThickness / 2 + (double)i / count * travel);
            }
            else
            {
                positions.Add(length - t / 2); // end stop indicator
                if (!fromStart) positions.Add(originPos); // origin marker of centred (±) sliders
            }
        }

        while (_stops.Count < positions.Count)
        {
            var dot = new Ellipse { Width = StopSize, Height = StopSize, IsHitTestVisible = false };
            AutomationProperties.SetAccessibilityView(dot, AccessibilityView.Raw);
            _stops.Add(dot);
            _canvas.Children.Insert(_canvas.Children.IndexOf(_handle), dot);
        }
        double activeLo = fromStart ? 0 : Math.Min(originPos, handleCenter);
        double activeHi = fromStart ? handleCenter : Math.Max(originPos, handleCenter);
        MaterialColorRole onActive = ActiveRole switch
        {
            MaterialColorRole.Error => MaterialColorRole.OnError,
            MaterialColorRole.Tertiary => MaterialColorRole.OnTertiary,
            MaterialColorRole.Secondary => MaterialColorRole.OnSecondary,
            _ => MaterialColorRole.OnPrimary,
        };
        MaterialColorRole onInactive = InactiveRole switch
        {
            MaterialColorRole.SurfaceContainerHighest or MaterialColorRole.SurfaceVariant => MaterialColorRole.OnSurfaceVariant,
            MaterialColorRole.ErrorContainer => MaterialColorRole.OnErrorContainer,
            _ => MaterialColorRole.OnSecondaryContainer,
        };
        for (int i = 0; i < _stops.Count; i++)
        {
            Ellipse dot = _stops[i];
            if (i >= positions.Count)
            {
                dot.Visibility = Visibility.Collapsed;
                continue;
            }
            double p = Math.Clamp(positions[i], t / 2, length - t / 2);
            bool hidden = p > gapStart - StopSize && p < gapEnd + StopSize;
            bool isActive = p >= activeLo && p <= activeHi;
            dot.Fill = BrushOf(isActive ? onActive : onInactive);
            Place(dot, p - StopSize / 2, StopSize, trackCross + (t - StopSize) / 2, StopSize);
            dot.Visibility = hidden ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void LayoutBubble(double handleCenter, double cross)
    {
        string text = FormatValue(Value);
        if (_bubbleText.Text != text) _bubbleText.Text = text;
        _bubbleText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double w = Math.Max(BubbleMinWidth, Math.Ceiling(_bubbleText.DesiredSize.Width) + _bubble.Padding.Left + _bubble.Padding.Right);
        _bubble.Width = w;
        if (_vertical)
        {
            // To the left of the track, vertically centred on the handle.
            Canvas.SetLeft(_bubble, (cross - HandleLength) / 2 - w - 4);
            Canvas.SetTop(_bubble, MainLength - handleCenter - BubbleHeight / 2);
        }
        else
        {
            // Above the handle (outside the 44 dp control; UserControls do not clip).
            Canvas.SetLeft(_bubble, handleCenter - w / 2);
            Canvas.SetTop(_bubble, (cross - HandleLength) / 2 - BubbleHeight - 4);
        }
    }

    private void UpdateBubbleVisibility()
    {
        if (_bubbleSpring is null) return;
        bool show = ShowValueLabel && IsEnabled && (_dragging || _keyboardAdjusting);
        _bubbleSpring.Target = show ? 1 : 0;
    }

    private void ShowKeyboardLabel()
    {
        _keyboardAdjusting = true;
        UpdateBubbleVisibility();
        if (_keyboardLabelTimer is null)
        {
            DispatcherQueue? queue = DispatcherQueue ?? DispatcherQueue.GetForCurrentThread();
            if (queue is null) return;
            _keyboardLabelTimer = queue.CreateTimer();
            _keyboardLabelTimer.IsRepeating = false;
            _keyboardLabelTimer.Interval = KeyboardLabelTimeout;
            _keyboardLabelTimer.Tick += (_, _) =>
            {
                _keyboardAdjusting = false;
                UpdateBubbleVisibility();
            };
        }
        _keyboardLabelTimer.Stop();
        _keyboardLabelTimer.Start();
    }

    protected override void RefreshVisuals()
    {
        if (_bubbleSpring is null) return;
        _active.Background = BrushOf(ActiveRole);
        _handle.Background = BrushOf(ActiveRole);
        _inactiveStart.Background = BrushOf(InactiveRole);
        _inactiveEnd.Background = BrushOf(InactiveRole);
        _bubble.Background = BrushOf(MaterialColorRole.InverseSurface);
        _bubbleText.Foreground = BrushOf(MaterialColorRole.InverseOnSurface);
        RefreshFocusRingBrush();
        LayoutParts();
    }

    protected override void OnInteractionStateChanged()
    {
        if (!IsKeyboardFocused && !_dragging)
        {
            _keyboardAdjusting = false;
            _keyboardLabelTimer?.Stop();
        }
        UpdateBubbleVisibility();
        RefreshVisuals();
    }

    // ---------------------------------------------------------------- input

    /// <summary>Maps a pointer position (in this control's coordinates) to an unsnapped value.</summary>
    protected double ValueFromPoint(Point p)
    {
        double length = MainLength;
        double travel = Math.Max(1, length - HandleThickness);
        double m = _vertical ? length - p.Y : p.X;
        double f = Math.Clamp((m - HandleThickness / 2) / travel, 0, 1);
        return Minimum + f * (Maximum - Minimum);
    }

    protected override void OnPointerPressed(PointerRoutedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!IsEnabled || e.Handled) return;
        var point = e.GetCurrentPoint(this);
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse && !point.Properties.IsLeftButtonPressed) return;
        if (!CapturePointer(e.Pointer)) return;
        Focus(FocusState.Pointer);
        _dragging = true;
        IsPressed = true;
        _keyboardAdjusting = false;
        _keyboardLabelTimer?.Stop();
        _handleSpring.Target = HandlePressedThickness;
        DragStarted?.Invoke(this, EventArgs.Empty);
        Value = ValueFromPoint(point.Position);
        UpdateBubbleVisibility();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerRoutedEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging) return;
        Value = ValueFromPoint(e.GetCurrentPoint(this).Position);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerRoutedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging) return;
        Value = ValueFromPoint(e.GetCurrentPoint(this).Position);
        ReleasePointerCapture(e.Pointer);
        if (_dragging) EndDrag();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerRoutedEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_dragging) EndDrag();
    }

    private void EndDrag()
    {
        _dragging = false;
        IsPressed = false;
        _handleSpring.Target = HandleThickness;
        UpdateBubbleVisibility();
        DragCompleted?.Invoke(this, EventArgs.Empty);
        OnInteractionStateChanged();
    }

    protected override void OnPointerWheelChanged(PointerRoutedEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (!IsEnabled || e.Handled) return;
        var props = e.GetCurrentPoint(this).Properties;
        int delta = props.MouseWheelDelta;
        if (delta == 0) return;
        // Vertical wheel: positive = away from the user (increase). Horizontal wheel / tilt: positive = right.
        double step = StepFrequency > 0 ? Math.Max(StepFrequency, SmallChange) : SmallChange;
        double notches = Math.Max(1, Math.Round(Math.Abs(delta) / 120.0));
        int direction = Math.Sign(delta);
        if (props.IsHorizontalMouseWheel && !_vertical && FlowDirection == FlowDirection.RightToLeft) direction = -direction;
        Value = Coerce(Value + direction * step * notches);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        base.OnKeyDown(e);
        if (!IsEnabled || e.Handled) return;
        double step = StepFrequency > 0 ? Math.Max(StepFrequency, SmallChange) : SmallChange;
        double large = Math.Max(LargeChange, step);
        bool rtl = !_vertical && FlowDirection == FlowDirection.RightToLeft;
        double? next = e.Key switch
        {
            VirtualKey.Up or VirtualKey.GamepadDPadUp => Value + step,
            VirtualKey.Down or VirtualKey.GamepadDPadDown => Value - step,
            VirtualKey.Right or VirtualKey.GamepadDPadRight => rtl ? Value - step : Value + step,
            VirtualKey.Left or VirtualKey.GamepadDPadLeft => rtl ? Value + step : Value - step,
            VirtualKey.PageUp => Value + large,
            VirtualKey.PageDown => Value - large,
            VirtualKey.Home => Minimum,
            VirtualKey.End => Maximum,
            _ => null,
        };
        if (next is null) return;
        Value = Coerce(next.Value);
        ShowKeyboardLabel();
        e.Handled = true;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new M3SliderAutomationPeer(this);

    /// <summary>
    /// Slider automation with the RangeValue pattern (same surface as <c>RangeBaseAutomationPeer</c> on a XAML Slider):
    /// Minimum / Maximum / Value / SmallChange / LargeChange / SetValue; the formatted value is the item status.
    /// </summary>
    public sealed partial class M3SliderAutomationPeer : FrameworkElementAutomationPeer, IRangeValueProvider
    {
        private readonly M3SliderBase _owner;

        public M3SliderAutomationPeer(M3SliderBase owner) : base(owner) => _owner = owner;

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;

        protected override string GetClassNameCore() => _owner.GetType().Name;

        protected override bool IsKeyboardFocusableCore() => _owner.IsEnabled && _owner.IsTabStop;

        protected override bool IsControlElementCore() => true;

        protected override bool IsContentElementCore() => true;

        protected override object GetPatternCore(PatternInterface patternInterface)
            => patternInterface == PatternInterface.RangeValue ? this : base.GetPatternCore(patternInterface);

        protected override AutomationOrientation GetOrientationCore()
            => _owner._vertical ? AutomationOrientation.Vertical : AutomationOrientation.Horizontal;

        protected override string GetItemStatusCore() => _owner.FormatValue(_owner.Value);

        protected override IList<AutomationPeer> GetChildrenCore() => new List<AutomationPeer>();

        public bool IsReadOnly => !_owner.IsEnabled;

        public double LargeChange => _owner.LargeChange;

        public double Maximum => _owner.Maximum;

        public double Minimum => _owner.Minimum;

        public double SmallChange => _owner.StepFrequency > 0 ? Math.Max(_owner.StepFrequency, _owner.SmallChange) : _owner.SmallChange;

        public double Value => _owner.Value;

        public void SetValue(double value)
        {
            if (!_owner.IsEnabled) throw new InvalidOperationException("The slider is disabled.");
            if (double.IsNaN(value) ||
                value < Math.Min(_owner.Minimum, _owner.Maximum) || value > Math.Max(_owner.Minimum, _owner.Maximum))
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }
            _owner.Value = _owner.Coerce(value);
        }
    }
}

/// <summary>Horizontal Material 3 Expressive slider (44 dp tall, 16 dp track). Value grows to the right (left in RTL).</summary>
public sealed partial class M3Slider : M3SliderBase
{
    public M3Slider() : base(vertical: false) { }
}
