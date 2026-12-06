// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Diagnostics;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace FineTune.Material;

/// <summary>A spring (mass 1): damping ratio ζ and stiffness k (N/m), as in Material 3 Expressive motion tokens.</summary>
public readonly record struct SpringSpec(double DampingRatio, double Stiffness)
{
    /// <summary>Undamped natural angular frequency ω = √k.</summary>
    public double AngularFrequency => Math.Sqrt(Stiffness);

    /// <summary>Composition NaturalMotion period (2π/ω).</summary>
    public TimeSpan Period => TimeSpan.FromSeconds(2 * Math.PI / AngularFrequency);
}

/// <summary>
/// Motion tokens and helpers. Composition springs (<see cref="SpringScalarNaturalMotionAnimation"/> /
/// <see cref="SpringVector3NaturalMotionAnimation"/>) drive transforms and opacity; <see cref="M3SpringValue"/> drives
/// layout values (corner radii, widths). Everything snaps instantly when <see cref="AnimationsEnabled"/> is false
/// (Windows "Animation effects" off — kept in sync by <see cref="ThemeService"/>).
/// </summary>
public static class M3Motion
{
    public static readonly SpringSpec FastSpatial = new(0.9, 1400);
    public static readonly SpringSpec DefaultSpatial = new(0.9, 700);
    public static readonly SpringSpec SlowSpatial = new(0.9, 300);
    public static readonly SpringSpec FastEffects = new(1.0, 3800);
    public static readonly SpringSpec DefaultEffects = new(1.0, 1600);
    public static readonly SpringSpec SlowEffects = new(1.0, 800);

    /// <summary>Mirrors <c>UISettings.AnimationsEnabled</c>.</summary>
    public static bool AnimationsEnabled { get; set; } = true;

    private static Compositor? _compositor;

    /// <summary>The XAML compositor of the UI thread.</summary>
    public static Compositor Compositor => _compositor ??= CompositionTarget.GetCompositorForCurrentThread();

    public static SpringScalarNaturalMotionAnimation CreateScalarSpring(Compositor compositor, SpringSpec spec)
    {
        ArgumentNullException.ThrowIfNull(compositor);
        SpringScalarNaturalMotionAnimation a = compositor.CreateSpringScalarAnimation();
        a.DampingRatio = (float)Math.Clamp(spec.DampingRatio, 0.01, 1.0);
        a.Period = spec.Period;
        return a;
    }

    public static SpringVector3NaturalMotionAnimation CreateVector3Spring(Compositor compositor, SpringSpec spec)
    {
        ArgumentNullException.ThrowIfNull(compositor);
        SpringVector3NaturalMotionAnimation a = compositor.CreateSpringVector3Animation();
        a.DampingRatio = (float)Math.Clamp(spec.DampingRatio, 0.01, 1.0);
        a.Period = spec.Period;
        return a;
    }

    /// <summary>Springs <see cref="UIElement.Scale"/> (centre = element centre).</summary>
    public static void AnimateScale(UIElement element, Vector3 to, SpringSpec spec)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (element is FrameworkElement fe) element.CenterPoint = new Vector3((float)(fe.ActualWidth / 2), (float)(fe.ActualHeight / 2), 0);
        if (!AnimationsEnabled)
        {
            element.Scale = to;
            return;
        }
        SpringVector3NaturalMotionAnimation a = CreateVector3Spring(Compositor, spec);
        a.Target = "Scale";
        a.FinalValue = to;
        element.StartAnimation(a);
    }

    /// <summary>Springs <see cref="UIElement.Translation"/>.</summary>
    public static void AnimateTranslation(UIElement element, Vector3 to, SpringSpec spec)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (!AnimationsEnabled)
        {
            element.Translation = to;
            return;
        }
        SpringVector3NaturalMotionAnimation a = CreateVector3Spring(Compositor, spec);
        a.Target = "Translation";
        a.FinalValue = to;
        element.StartAnimation(a);
    }

    /// <summary>Springs <see cref="UIElement.Opacity"/>.</summary>
    public static void AnimateOpacity(UIElement element, float to, SpringSpec spec)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (!AnimationsEnabled)
        {
            element.Opacity = to;
            return;
        }
        SpringScalarNaturalMotionAnimation a = CreateScalarSpring(Compositor, spec);
        a.Target = "Opacity";
        a.FinalValue = to;
        element.StartAnimation(a);
    }

    /// <summary>Springs <see cref="UIElement.Rotation"/> (degrees, around the element centre).</summary>
    public static void AnimateRotation(UIElement element, float degrees, SpringSpec spec)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (element is FrameworkElement fe) element.CenterPoint = new Vector3((float)(fe.ActualWidth / 2), (float)(fe.ActualHeight / 2), 0);
        if (!AnimationsEnabled)
        {
            element.Rotation = degrees;
            return;
        }
        SpringScalarNaturalMotionAnimation a = CreateScalarSpring(Compositor, spec);
        a.Target = "Rotation";
        a.FinalValue = degrees;
        element.StartAnimation(a);
    }

    /// <summary>
    /// Advances a damped spring analytically-stable (semi-implicit Euler with ≤ 2 ms sub-steps).
    /// Returns the new (position, velocity).
    /// </summary>
    public static (double Position, double Velocity) Step(double position, double velocity, double target, SpringSpec spec, double dtSeconds)
    {
        double k = spec.Stiffness;
        double c = 2 * spec.DampingRatio * Math.Sqrt(k);
        double remaining = Math.Clamp(dtSeconds, 0, 0.064);
        while (remaining > 0)
        {
            double h = Math.Min(0.002, remaining);
            double a = -k * (position - target) - c * velocity;
            velocity += a * h;
            position += velocity * h;
            remaining -= h;
        }
        return (position, velocity);
    }
}

/// <summary>
/// A double that follows <see cref="Target"/> with spring physics, calling <c>apply</c> every frame (UI thread,
/// <see cref="CompositionTarget.Rendering"/>). Use for values Composition can't animate (CornerRadius, Width…).
/// </summary>
public sealed class M3SpringValue
{
    private static readonly List<M3SpringValue> Active = new();
    private static readonly Stopwatch Clock = new();
    private static TimeSpan _last;
    private static bool _hooked;

    private readonly Action<double> _apply;
    private double _target;
    private double _velocity;
    private double _scale = 1;

    public M3SpringValue(double initial, SpringSpec spec, Action<double> apply)
    {
        _apply = apply ?? throw new ArgumentNullException(nameof(apply));
        Value = initial;
        _target = initial;
        Spec = spec;
        _apply(initial);
    }

    public SpringSpec Spec { get; set; }

    /// <summary>Current (animated) value.</summary>
    public double Value { get; private set; }

    public bool IsAnimating { get; private set; }

    /// <summary>Raised when the spring settles at <see cref="Target"/>.</summary>
    public event EventHandler? Completed;

    /// <summary>Setting starts (or retargets) the animation; instant when animations are disabled.</summary>
    public double Target
    {
        get => _target;
        set
        {
            if (double.IsNaN(value)) return;
            _target = value;
            if (!M3Motion.AnimationsEnabled)
            {
                Snap(value);
                return;
            }
            if (Math.Abs(Value - value) < 1e-6 && Math.Abs(_velocity) < 1e-6) return;
            _scale = Math.Max(1e-3, Math.Abs(Value - value));
            if (!IsAnimating)
            {
                IsAnimating = true;
                Active.Add(this);
                Hook();
            }
        }
    }

    /// <summary>Jumps to <paramref name="value"/> without animating.</summary>
    public void Snap(double value)
    {
        _target = value;
        Value = value;
        _velocity = 0;
        if (IsAnimating)
        {
            IsAnimating = false;
            Active.Remove(this);
        }
        _apply(value);
    }

    private static void Hook()
    {
        if (_hooked) return;
        _hooked = true;
        if (!Clock.IsRunning) Clock.Start();
        _last = Clock.Elapsed;
        CompositionTarget.Rendering += OnRendering;
    }

    private static void OnRendering(object? sender, object e)
    {
        TimeSpan now = Clock.Elapsed;
        double dt = (now - _last).TotalSeconds;
        _last = now;
        if (dt <= 0) return;
        foreach (M3SpringValue spring in Active.ToArray()) spring.Advance(dt);
        if (Active.Count == 0)
        {
            CompositionTarget.Rendering -= OnRendering;
            _hooked = false;
        }
    }

    private void Advance(double dt)
    {
        (Value, _velocity) = M3Motion.Step(Value, _velocity, _target, Spec, dt);
        double settle = 0.002 * _scale + 1e-4;
        if (Math.Abs(Value - _target) < settle && Math.Abs(_velocity) < settle * 20)
        {
            Value = _target;
            _velocity = 0;
            IsAnimating = false;
            Active.Remove(this);
            _apply(Value);
            Completed?.Invoke(this, EventArgs.Empty);
            return;
        }
        _apply(Value);
    }
}
