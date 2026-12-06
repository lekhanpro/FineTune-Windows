// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Diagnostics;
using FineTune.Material.ColorScience;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace FineTune.Material;

/// <summary>
/// Material 3 Expressive wavy linear progress: wavy active indicator (phase animates while running), flat track
/// after a 4 dp gap, 4 dp stop dot at the end. Determinate (<see cref="Value"/> / <see cref="Maximum"/>) or
/// indeterminate. Used for recordings and the sleep timer. ProgressBar + RangeValue automation.
/// </summary>
public sealed partial class M3WavyProgress : UserControl
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(M3WavyProgress), new PropertyMetadata(0.0, OnValueChanged));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(M3WavyProgress), new PropertyMetadata(1.0, (d, _) => ((M3WavyProgress)d).Render()));

    public static readonly DependencyProperty IsIndeterminateProperty = DependencyProperty.Register(
        nameof(IsIndeterminate), typeof(bool), typeof(M3WavyProgress), new PropertyMetadata(false, (d, _) => ((M3WavyProgress)d).UpdateRunning()));

    public static readonly DependencyProperty IsWavyProperty = DependencyProperty.Register(
        nameof(IsWavy), typeof(bool), typeof(M3WavyProgress), new PropertyMetadata(true, (d, _) => ((M3WavyProgress)d).UpdateRunning()));

    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(
        nameof(Thickness), typeof(double), typeof(M3WavyProgress), new PropertyMetadata(4.0, (d, _) => ((M3WavyProgress)d).ApplyGeometry()));

    public static readonly DependencyProperty AmplitudeProperty = DependencyProperty.Register(
        nameof(Amplitude), typeof(double), typeof(M3WavyProgress), new PropertyMetadata(3.0, (d, _) => ((M3WavyProgress)d).ApplyGeometry()));

    public static readonly DependencyProperty WavelengthProperty = DependencyProperty.Register(
        nameof(Wavelength), typeof(double), typeof(M3WavyProgress), new PropertyMetadata(40.0, (d, _) => ((M3WavyProgress)d).Render()));

    public static readonly DependencyProperty ActiveRoleProperty = DependencyProperty.Register(
        nameof(ActiveRole), typeof(MaterialColorRole), typeof(M3WavyProgress), new PropertyMetadata(MaterialColorRole.Primary, (d, _) => ((M3WavyProgress)d).ApplyColors()));

    private const double Gap = 4;
    private const double StopSize = 4;
    private const double PhaseSpeed = 1.2; // wavelengths per second
    private const double IndeterminatePeriod = 1.8;

    private readonly Canvas _canvas = new();
    private readonly Polyline _wave = new() { StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
    private readonly Line _track = new() { StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    private readonly Line _trackLead = new() { StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    private readonly Ellipse _stop = new() { Width = StopSize, Height = StopSize };
    private readonly Stopwatch _clock = new();
    private bool _running;

    public M3WavyProgress()
    {
        IsTabStop = false;
        MinWidth = 40;
        _canvas.Children.Add(_trackLead);
        _canvas.Children.Add(_track);
        _canvas.Children.Add(_stop);
        _canvas.Children.Add(_wave);
        Content = _canvas;
        SizeChanged += (_, _) => Render();
        Loaded += (_, _) =>
        {
            ThemeService.Current.ThemeChanged -= OnThemeChanged;
            ThemeService.Current.ThemeChanged += OnThemeChanged;
            ApplyColors();
            UpdateRunning();
        };
        Unloaded += (_, _) =>
        {
            if (IsLoaded) return; // late Unloaded after a reparent (Children.Clear + Add): still in the live tree
            ThemeService.Current.ThemeChanged -= OnThemeChanged;
            Stop();
        };
        ActualThemeChanged += (_, _) => ApplyColors();
        ApplyGeometry();
    }

    /// <summary>Re-resolves colours and restarts or freezes the wave when "Animation effects" changes.</summary>
    private void OnThemeChanged(object? sender, ThemeChangedEventArgs e)
    {
        ApplyColors();
        if (e.Reason == ThemeChangeReason.Animations) UpdateRunning();
    }

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public bool IsIndeterminate
    {
        get => (bool)GetValue(IsIndeterminateProperty);
        set => SetValue(IsIndeterminateProperty, value);
    }

    /// <summary>False draws a flat active indicator.</summary>
    public bool IsWavy
    {
        get => (bool)GetValue(IsWavyProperty);
        set => SetValue(IsWavyProperty, value);
    }

    public double Thickness
    {
        get => (double)GetValue(ThicknessProperty);
        set => SetValue(ThicknessProperty, value);
    }

    public double Amplitude
    {
        get => (double)GetValue(AmplitudeProperty);
        set => SetValue(AmplitudeProperty, value);
    }

    public double Wavelength
    {
        get => (double)GetValue(WavelengthProperty);
        set => SetValue(WavelengthProperty, value);
    }

    public MaterialColorRole ActiveRole
    {
        get => (MaterialColorRole)GetValue(ActiveRoleProperty);
        set => SetValue(ActiveRoleProperty, value);
    }

    /// <summary>0…1 progress (determinate).</summary>
    public double Fraction => Maximum <= 0 ? 0 : Math.Clamp(Value / Maximum, 0, 1);

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var p = (M3WavyProgress)d;
        p.Render();
        if (AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged) &&
            FrameworkElementAutomationPeer.FromElement(p) is WavyAutomationPeer peer)
        {
            peer.RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, (double)e.OldValue, (double)e.NewValue);
        }
    }

    private void ApplyGeometry()
    {
        double t = Math.Max(1, Thickness);
        Height = t + 2 * Math.Max(0, Amplitude) + 2;
        _wave.StrokeThickness = t;
        _track.StrokeThickness = t;
        _trackLead.StrokeThickness = t;
        Render();
    }

    private void ApplyColors()
    {
        ThemeService theme = ThemeService.Current;
        _wave.Stroke = theme.GetBrush(ActiveRole, this);
        _stop.Fill = theme.GetBrush(ActiveRole, this);
        _track.Stroke = theme.GetBrush(MaterialColorRole.SecondaryContainer, this);
        _trackLead.Stroke = theme.GetBrush(MaterialColorRole.SecondaryContainer, this);
    }

    private bool Animated => IsLoaded && M3Motion.AnimationsEnabled && (IsIndeterminate || IsWavy);

    private void UpdateRunning()
    {
        if (Animated && !_running)
        {
            _running = true;
            _clock.Restart();
            CompositionTarget.Rendering += OnRendering;
        }
        else if (!Animated)
        {
            Stop();
        }
        Render();
    }

    private void Stop()
    {
        if (!_running) return;
        _running = false;
        CompositionTarget.Rendering -= OnRendering;
        _clock.Stop();
    }

    private void OnRendering(object? sender, object e)
    {
        if (!M3Motion.AnimationsEnabled)
        {
            UpdateRunning();
            return;
        }
        Render();
    }

    private void Render()
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        double t = Math.Max(1, Thickness);
        double cy = h / 2;
        double start = t / 2;
        double end = w - t / 2;
        double seconds = _running ? _clock.Elapsed.TotalSeconds : 0;

        double headX, tailX;
        if (IsIndeterminate)
        {
            double cycle = M3Motion.AnimationsEnabled ? seconds / IndeterminatePeriod % 1.0 : 0.35;
            double head = EaseInOut(Math.Clamp(cycle * 1.25, 0, 1));
            double tail = EaseInOut(Math.Clamp(cycle * 1.25 - 0.25, 0, 1));
            headX = start + head * (end - start);
            tailX = start + tail * (end - start);
        }
        else
        {
            tailX = start;
            headX = start + Fraction * (end - start);
        }

        // Active (wavy) indicator.
        double amplitude = IsWavy ? Math.Max(0, Amplitude) : 0;
        if (!IsIndeterminate)
        {
            // Flatten towards 0 % and 100 % like the M3 spec.
            double f = Fraction;
            amplitude *= Math.Clamp(Math.Min(f, 1 - f) * 10, 0, 1);
        }
        double wavelength = Math.Max(8, Wavelength);
        double phase = seconds * PhaseSpeed * 2 * Math.PI;
        var points = new PointCollection();
        if (headX - tailX > 0.5)
        {
            int steps = Math.Max(2, (int)((headX - tailX) / 2));
            for (int i = 0; i <= steps; i++)
            {
                double x = tailX + (headX - tailX) * i / steps;
                double y = cy + amplitude * Math.Sin(2 * Math.PI * x / wavelength - phase);
                points.Add(new Point(x, y));
            }
        }
        _wave.Points = points;
        _wave.Visibility = points.Count > 1 ? Visibility.Visible : Visibility.Collapsed;

        // Track after the head (+ gap), and before the tail for indeterminate.
        double trackStart = headX + (points.Count > 1 ? Gap + t : 0);
        SetLine(_track, trackStart, end, cy);
        double leadEnd = tailX - Gap - t;
        SetLine(_trackLead, start, IsIndeterminate ? leadEnd : start - 1, cy);

        // Stop indicator (determinate only).
        bool showStop = !IsIndeterminate && trackStart < end - StopSize;
        _stop.Visibility = showStop ? Visibility.Visible : Visibility.Collapsed;
        Canvas.SetLeft(_stop, end - StopSize / 2);
        Canvas.SetTop(_stop, cy - StopSize / 2);
    }

    private static void SetLine(Line line, double x1, double x2, double y)
    {
        if (x2 - x1 < 0.5)
        {
            line.Visibility = Visibility.Collapsed;
            return;
        }
        line.Visibility = Visibility.Visible;
        line.X1 = x1;
        line.X2 = x2;
        line.Y1 = y;
        line.Y2 = y;
    }

    private static double EaseInOut(double x) => x < 0.5 ? 4 * x * x * x : 1 - Math.Pow(-2 * x + 2, 3) / 2;

    protected override AutomationPeer OnCreateAutomationPeer() => new WavyAutomationPeer(this);

    private sealed partial class WavyAutomationPeer : FrameworkElementAutomationPeer, IRangeValueProvider
    {
        private readonly M3WavyProgress _owner;

        public WavyAutomationPeer(M3WavyProgress owner) : base(owner) => _owner = owner;

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ProgressBar;

        protected override string GetClassNameCore() => nameof(M3WavyProgress);

        protected override object GetPatternCore(PatternInterface patternInterface)
            => patternInterface == PatternInterface.RangeValue && !_owner.IsIndeterminate ? this : base.GetPatternCore(patternInterface);

        public bool IsReadOnly => true;

        public double LargeChange => double.NaN;

        public double Maximum => _owner.Maximum;

        public double Minimum => 0;

        public double SmallChange => double.NaN;

        public double Value => _owner.Value;

        public void SetValue(double value) => throw new InvalidOperationException("Progress is read-only.");
    }
}
