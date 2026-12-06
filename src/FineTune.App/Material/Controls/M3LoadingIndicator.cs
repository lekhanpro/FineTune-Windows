// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Diagnostics;
using FineTune.Material.ColorScience;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace FineTune.Material;

/// <summary>
/// Material 3 Expressive loading indicator: a filled shape that morphs through seven polar shapes (soft burst,
/// 9-cookie, pentagon, pill, sunny, 4-cookie, oval) while rotating. Static shape when animations are off.
/// Optional contained style (primaryContainer disc). Exposed to automation as an indeterminate progress bar.
/// </summary>
public sealed partial class M3LoadingIndicator : UserControl
{
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive), typeof(bool), typeof(M3LoadingIndicator), new PropertyMetadata(true, (d, _) => ((M3LoadingIndicator)d).UpdateRunning()));

    public static readonly DependencyProperty IsContainedProperty = DependencyProperty.Register(
        nameof(IsContained), typeof(bool), typeof(M3LoadingIndicator), new PropertyMetadata(false, (d, _) => ((M3LoadingIndicator)d).ApplyColors()));

    public static readonly DependencyProperty IndicatorSizeProperty = DependencyProperty.Register(
        nameof(IndicatorSize), typeof(double), typeof(M3LoadingIndicator), new PropertyMetadata(48.0, (d, _) => ((M3LoadingIndicator)d).ApplySize()));

    private const int Samples = 96;
    private const double HoldSeconds = 0.30;
    private const double MorphSeconds = 0.42;
    private const double DegreesPerSecond = 140;

    private static readonly double[][] ShapeRadii = BuildShapes();

    private readonly Ellipse _container = new();
    private readonly Microsoft.UI.Xaml.Shapes.Path _shape = new();
    private readonly PathFigure _figure = new() { IsClosed = true, IsFilled = true };
    private readonly PolyLineSegment _segment = new();
    private readonly Stopwatch _clock = new();
    private bool _running;

    public M3LoadingIndicator()
    {
        IsTabStop = false;
        _figure.Segments.Add(_segment);
        var geometry = new PathGeometry();
        geometry.Figures.Add(_figure);
        _shape.Data = geometry;
        var grid = new Grid();
        grid.Children.Add(_container);
        grid.Children.Add(_shape);
        Content = grid;
        AutomationProperties.SetName(this, "Loading");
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
        ApplySize();
    }

    /// <summary>Re-resolves colours (high contrast, seed) and restarts or freezes the morph when "Animation effects" changes.</summary>
    private void OnThemeChanged(object? sender, ThemeChangedEventArgs e)
    {
        ApplyColors();
        if (e.Reason == ThemeChangeReason.Animations) UpdateRunning();
    }

    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    public bool IsContained
    {
        get => (bool)GetValue(IsContainedProperty);
        set => SetValue(IsContainedProperty, value);
    }

    /// <summary>Container size (48 default); the shape is 38/48 of it.</summary>
    public double IndicatorSize
    {
        get => (double)GetValue(IndicatorSizeProperty);
        set => SetValue(IndicatorSizeProperty, value);
    }

    private void ApplySize()
    {
        double size = Math.Max(16, IndicatorSize);
        Width = size;
        Height = size;
        _container.Width = size;
        _container.Height = size;
        _shape.Width = size;
        _shape.Height = size;
        Render(0, 0);
    }

    private void ApplyColors()
    {
        ThemeService theme = ThemeService.Current;
        _container.Fill = IsContained ? theme.GetBrush(MaterialColorRole.PrimaryContainer, this) : null;
        _container.Visibility = IsContained ? Visibility.Visible : Visibility.Collapsed;
        _shape.Fill = theme.GetBrush(IsContained ? MaterialColorRole.OnPrimaryContainer : MaterialColorRole.Primary, this);
    }

    private void UpdateRunning()
    {
        Visibility = IsActive ? Visibility.Visible : Visibility.Collapsed;
        bool shouldRun = IsActive && IsLoaded && M3Motion.AnimationsEnabled;
        if (shouldRun && !_running)
        {
            _running = true;
            _clock.Restart();
            CompositionTarget.Rendering += OnRendering;
        }
        else if (!shouldRun)
        {
            Stop();
            Render(0, 0);
        }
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
        double t = _clock.Elapsed.TotalSeconds;
        double cycle = HoldSeconds + MorphSeconds;
        int index = (int)(t / cycle);
        double within = t - index * cycle;
        double morph = within <= HoldSeconds ? 0 : EaseSpring((within - HoldSeconds) / MorphSeconds);
        // Each morph also adds a quarter-turn kick on top of the steady rotation (Expressive "bounce").
        double rotation = t * DegreesPerSecond + (index + morph) * 90;
        Render(index % ShapeRadii.Length, morph, rotation);
    }

    /// <summary>Critically-damped-like overshoot curve for the morph progress (0→1, slight overshoot).</summary>
    private static double EaseSpring(double x)
    {
        x = Math.Clamp(x, 0, 1);
        const double zeta = 0.6;
        double omega = 9.0;
        double envelope = Math.Exp(-zeta * omega * x);
        double wd = omega * Math.Sqrt(1 - zeta * zeta);
        return 1 - envelope * (Math.Cos(wd * x) + zeta * omega / wd * Math.Sin(wd * x));
    }

    private void Render(int shapeIndex, double morph, double rotationDegrees = 0)
    {
        double size = Math.Max(16, IndicatorSize);
        double radius = size * 38.0 / 48.0 / 2.0;
        double c = size / 2;
        double[] from = ShapeRadii[shapeIndex % ShapeRadii.Length];
        double[] to = ShapeRadii[(shapeIndex + 1) % ShapeRadii.Length];
        double rot = rotationDegrees * Math.PI / 180;
        var points = new PointCollection();
        Point first = default;
        for (int i = 0; i < Samples; i++)
        {
            double r = (from[i] + (to[i] - from[i]) * morph) * radius;
            double a = i * 2 * Math.PI / Samples + rot;
            var p = new Point(c + r * Math.Cos(a), c + r * Math.Sin(a));
            if (i == 0) first = p;
            else points.Add(p);
        }
        _figure.StartPoint = first;
        _segment.Points = points;
    }

    private static double[][] BuildShapes()
    {
        static double[] Lobes(int n, double amplitude, double phase = 0)
        {
            var r = new double[Samples];
            for (int i = 0; i < Samples; i++)
            {
                double a = i * 2 * Math.PI / Samples;
                r[i] = 1 - amplitude + amplitude * Math.Cos(n * (a + phase));
            }
            return r;
        }

        static double[] Ellipse(double aspect, double rotation)
        {
            var r = new double[Samples];
            for (int i = 0; i < Samples; i++)
            {
                double a = i * 2 * Math.PI / Samples - rotation;
                double x = Math.Cos(a), y = Math.Sin(a);
                r[i] = aspect / Math.Sqrt(aspect * aspect * x * x + y * y);
            }
            return r;
        }

        return new[]
        {
            Lobes(10, 0.10),                 // soft burst
            Lobes(9, 0.07),                  // cookie 9
            Lobes(5, 0.09, Math.PI / 10),    // rounded pentagon
            Ellipse(0.62, Math.PI / 4),      // pill
            Lobes(8, 0.06),                  // sunny
            Lobes(4, 0.11, Math.PI / 4),     // cookie 4
            Ellipse(0.82, -Math.PI / 4),     // oval
        };
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new LoadingAutomationPeer(this);

    private sealed partial class LoadingAutomationPeer : FrameworkElementAutomationPeer
    {
        public LoadingAutomationPeer(M3LoadingIndicator owner) : base(owner) { }

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ProgressBar;

        protected override string GetClassNameCore() => nameof(M3LoadingIndicator);
    }
}
