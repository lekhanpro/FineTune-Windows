// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Material;
using FineTune.Material.ColorScience;
using FineTune.ViewModels.JamRoom;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FineTune.Components.Jam;

/// <summary>
/// Metronome beat pulse (spec "visual beat pulse, M3 expressive shape morph per beat"): one dot per beat of the bar.
/// On each beat the sounding dot springs (fast-spatial) from a 14 dp circle into a 30 dp rounded square — the
/// accented first beat into a 45°-rotated "gem" in tertiary, count-in beats in secondary — then relaxes
/// (slow-spatial) back to the circle. With animation effects off the current beat is simply highlighted.
/// Decorative for Narrator (the card's status line carries the beat text).
/// </summary>
internal sealed partial class MetronomeBeatDots : UserControl
{
    private const double CellSize = 36;
    private const double IdleSize = 14;
    private const double PeakSize = 30;
    private const double PeakRadius = 9;

    private readonly StackPanel _panel = new() { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly List<Dot> _dots = new();
    private int _beatsPerBar = 4;
    private bool _accentFirstBeat = true;
    private int _current = -1;
    private bool _countIn;

    public MetronomeBeatDots()
    {
        IsTabStop = false;
        Content = _panel;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        Rebuild();
        ActualThemeChanged += (_, _) => RepaintAll();
    }

    public int BeatsPerBar
    {
        get => _beatsPerBar;
        set
        {
            int n = Math.Clamp(value, 1, 12);
            if (n == _beatsPerBar) return;
            _beatsPerBar = n;
            Rebuild();
        }
    }

    public bool AccentFirstBeat
    {
        get => _accentFirstBeat;
        set
        {
            if (value == _accentFirstBeat) return;
            _accentFirstBeat = value;
            RepaintAll();
        }
    }

    /// <summary>Pulses the dot of <paramref name="e"/>.BeatInBar.</summary>
    public void Pulse(MetronomeBeatEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        BeatsPerBar = e.BeatsPerBar;
        if (e.BeatInBar < 0 || e.BeatInBar >= _dots.Count) return;
        _countIn = e.IsCountIn;
        _current = e.BeatInBar;
        bool animate = M3Motion.AnimationsEnabled;
        for (int i = 0; i < _dots.Count; i++)
        {
            Dot dot = _dots[i];
            if (i == _current)
            {
                dot.Paint(active: true, accent: e.IsAccent, countIn: _countIn);
                if (animate)
                {
                    dot.Spring.Spec = M3Motion.FastSpatial;
                    dot.Spring.Target = 1;
                }
                else
                {
                    dot.Spring.Snap(1);
                }
            }
            else if (animate)
            {
                dot.Spring.Spec = M3Motion.SlowSpatial;
                dot.Spring.Target = 0;
            }
            else
            {
                dot.Spring.Snap(0);
                dot.Paint(active: false, accent: false, countIn: false);
            }
        }
    }

    /// <summary>Metronome stopped: every dot back to the idle circle.</summary>
    public void Clear()
    {
        _current = -1;
        foreach (Dot dot in _dots)
        {
            dot.Spring.Snap(0);
            dot.Paint(active: false, accent: false, countIn: false);
        }
    }

    /// <summary>Re-reads the theme brushes (theme / seed change).</summary>
    public void RepaintAll()
    {
        for (int i = 0; i < _dots.Count; i++)
        {
            bool active = i == _current && _dots[i].Spring.Value > 0.02;
            _dots[i].Paint(active, accent: active && i == 0 && _accentFirstBeat, countIn: active && _countIn);
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    private void Rebuild()
    {
        _panel.Children.Clear();
        _dots.Clear();
        _current = -1;
        for (int i = 0; i < _beatsPerBar; i++)
        {
            var dot = new Dot(this, i);
            _dots.Add(dot);
            _panel.Children.Add(dot.Cell);
        }
        RepaintAll();
    }

    private sealed class Dot
    {
        private readonly MetronomeBeatDots _owner;
        private readonly Border _shape;
        private readonly RotateTransform _rotate = new();
        private bool _accent;

        public Dot(MetronomeBeatDots owner, int index)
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
                    Paint(active: false, accent: false, countIn: false);
                }
            };
        }

        public int Index { get; }

        public Grid Cell { get; }

        public M3SpringValue Spring { get; }

        public void Paint(bool active, bool accent, bool countIn)
        {
            _accent = accent;
            MaterialColorRole role = !active
                ? (Index == 0 && _owner._accentFirstBeat ? MaterialColorRole.Outline : MaterialColorRole.OutlineVariant)
                : countIn ? MaterialColorRole.Secondary
                : accent ? MaterialColorRole.Tertiary
                : MaterialColorRole.Primary;
            _shape.Background = ThemeService.Current.GetBrush(role, _owner);
            Apply(Spring?.Value ?? 0);
        }

        private void Apply(double p)
        {
            p = Math.Clamp(p, -0.2, 1.2);
            double size = Math.Max(4, IdleSize + (PeakSize - IdleSize) * p);
            double t = Math.Clamp(p, 0, 1);
            double radius = size / 2 + (PeakRadius - size / 2) * t;
            _shape.Width = size;
            _shape.Height = size;
            _shape.CornerRadius = new CornerRadius(Math.Max(0, radius));
            _rotate.Angle = _accent ? 45 * t : 0;
        }
    }
}
