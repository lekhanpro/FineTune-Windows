// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Material;
using FineTune.Material.ColorScience;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FineTune.Components;

/// <summary>
/// Metronome beat pulse (spec "visual beat pulse, M3 expressive shape morph per beat"): one dot per beat of the bar.
/// On each beat the sounding dot springs (fast-spatial) from a 14 dp circle into a 30 dp rounded square — the
/// accented first beat into a 45°-rotated "gem" in tertiary — then relaxes (slow-spatial) back to the circle.
/// With animation effects off the current beat is simply highlighted.
/// </summary>
public sealed partial class JamBeatDots : UserControl
{
    public static readonly DependencyProperty BeatsPerBarProperty = DependencyProperty.Register(
        nameof(BeatsPerBar), typeof(int), typeof(JamBeatDots), new PropertyMetadata(4, (d, _) => ((JamBeatDots)d).Rebuild()));

    public static readonly DependencyProperty AccentFirstBeatProperty = DependencyProperty.Register(
        nameof(AccentFirstBeat), typeof(bool), typeof(JamBeatDots), new PropertyMetadata(true, (d, _) => ((JamBeatDots)d).RepaintAll()));

    private const double CellSize = 36;
    private const double IdleSize = 14;
    private const double PeakSize = 30;
    private const double PeakRadius = 9;

    private readonly StackPanel _panel = new() { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly List<Dot> _dots = new();
    private int _current = -1;
    private bool _countIn;
    private bool _themeHooked;

    public JamBeatDots()
    {
        IsTabStop = false;
        Content = _panel;
        AutomationProperties.SetName(this, "Beat indicator");
        Rebuild();
        Loaded += (_, _) =>
        {
            if (!_themeHooked)
            {
                ThemeService.Current.ThemeChanged += OnThemeChanged;
                _themeHooked = true;
            }
            RepaintAll();
        };
        Unloaded += (_, _) =>
        {
            if (IsLoaded) return; // late Unloaded after a reparent (Children.Clear + Add): still in the live tree
            if (_themeHooked)
            {
                ThemeService.Current.ThemeChanged -= OnThemeChanged;
                _themeHooked = false;
            }
        };
        ActualThemeChanged += (_, _) => RepaintAll();
    }

    public int BeatsPerBar
    {
        get => (int)GetValue(BeatsPerBarProperty);
        set => SetValue(BeatsPerBarProperty, value);
    }

    public bool AccentFirstBeat
    {
        get => (bool)GetValue(AccentFirstBeatProperty);
        set => SetValue(AccentFirstBeatProperty, value);
    }

    /// <summary>Index of the beat currently highlighted (-1 = none).</summary>
    public int CurrentBeat => _current;

    /// <summary>Pulses the dot of <paramref name="e"/>.BeatInBar.</summary>
    public void Pulse(JamBeatEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.BeatsPerBar != BeatsPerBar) BeatsPerBar = e.BeatsPerBar;
        if (e.BeatInBar < 0 || e.BeatInBar >= _dots.Count) return;
        _countIn = e.IsCountIn;
        _current = e.BeatInBar;
        for (int i = 0; i < _dots.Count; i++)
        {
            var dot = _dots[i];
            if (i == _current)
            {
                dot.Paint(this, active: true, accent: e.IsAccent, countIn: _countIn);
                if (M3Motion.AnimationsEnabled)
                {
                    dot.Spring.Spec = M3Motion.FastSpatial;
                    dot.Spring.Target = 1;
                }
                else
                {
                    dot.Spring.Snap(1);
                }
            }
            else if (M3Motion.AnimationsEnabled)
            {
                dot.Spring.Spec = M3Motion.SlowSpatial;
                dot.Spring.Target = 0;
            }
            else
            {
                dot.Spring.Snap(0);
                dot.Paint(this, active: false, accent: false, countIn: false);
            }
        }
    }

    /// <summary>Metronome stopped: every dot back to the idle circle.</summary>
    public void Clear()
    {
        _current = -1;
        foreach (var dot in _dots)
        {
            dot.Spring.Snap(0);
            dot.Paint(this, active: false, accent: false, countIn: false);
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    private void OnThemeChanged(object? sender, ThemeChangedEventArgs e) => RepaintAll();

    private void Rebuild()
    {
        int n = Math.Clamp(BeatsPerBar, 1, 12);
        if (_dots.Count == n) return;
        _panel.Children.Clear();
        _dots.Clear();
        _current = -1;
        for (int i = 0; i < n; i++)
        {
            var dot = new Dot(this, i);
            _dots.Add(dot);
            _panel.Children.Add(dot.Cell);
        }
        RepaintAll();
    }

    private void RepaintAll()
    {
        for (int i = 0; i < _dots.Count; i++)
        {
            bool active = i == _current && _dots[i].Spring.Value > 0.02;
            _dots[i].Paint(this, active, accent: active && i == 0 && AccentFirstBeat, countIn: active && _countIn);
        }
    }

    private sealed class Dot
    {
        private readonly JamBeatDots _owner;
        private readonly Border _shape;
        private readonly RotateTransform _rotate = new();
        private bool _accent;

        public Dot(JamBeatDots owner, int index)
        {
            _owner = owner;
            Index = index;
            _shape = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = _rotate,
                RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5),
            };
            Cell = new Grid { Width = CellSize, Height = CellSize, IsHitTestVisible = false };
            Cell.Children.Add(_shape);
            AutomationProperties.SetAccessibilityView(Cell, AccessibilityView.Raw);
            Spring = new M3SpringValue(0, M3Motion.FastSpatial, Apply);
            Spring.Completed += (_, _) =>
            {
                if (Spring.Target >= 1)
                {
                    Spring.Spec = M3Motion.SlowSpatial;
                    Spring.Target = 0;
                }
                else if (_owner._current != Index || Spring.Value <= 0.02)
                {
                    Paint(_owner, active: false, accent: false, countIn: false);
                }
            };
        }

        public int Index { get; }

        public Grid Cell { get; }

        public M3SpringValue Spring { get; }

        public void Paint(FrameworkElement themeSource, bool active, bool accent, bool countIn)
        {
            _accent = accent;
            var theme = ThemeService.Current;
            MaterialColorRole role = !active
                ? (Index == 0 && _owner.AccentFirstBeat ? MaterialColorRole.Outline : MaterialColorRole.OutlineVariant)
                : countIn ? MaterialColorRole.Secondary
                : accent ? MaterialColorRole.Tertiary
                : MaterialColorRole.Primary;
            _shape.Background = theme.GetBrush(role, themeSource);
            Apply(Spring?.Value ?? 0);
        }

        private void Apply(double p)
        {
            p = Math.Clamp(p, -0.2, 1.2);
            double size = Math.Max(4, IdleSize + (PeakSize - IdleSize) * p);
            double radius = size / 2 + (PeakRadius - size / 2) * Math.Clamp(p, 0, 1);
            _shape.Width = size;
            _shape.Height = size;
            _shape.CornerRadius = new CornerRadius(Math.Max(0, radius));
            _rotate.Angle = _accent ? 45 * Math.Clamp(p, 0, 1) : 0;
        }
    }
}
