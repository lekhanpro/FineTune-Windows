// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using FineTune.DesignSystem;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace FineTune.Components;

/// <summary>
/// Spec §6 VU meter: 8 vertical segments in a 10 × 24 frame. Segments 0–3 green, 4–5 yellow, 6 orange, 7 red
/// (all muted grey while muted). Lit segments and the held peak come from <see cref="Meter"/>
/// (<see cref="VUMeterBallistics"/>: log thresholds, 0.5 s hold, ~24 dB / 2.8 s decay), which the popup feeds at 30 fps
/// only while visible.
/// </summary>
public sealed partial class VUMeter : UserControl
{
    public static readonly DependencyProperty MeterProperty = DependencyProperty.Register(
        nameof(Meter), typeof(VUMeterBallistics), typeof(VUMeter), new PropertyMetadata(null, OnMeterChanged));

    public static readonly DependencyProperty IsMutedProperty = DependencyProperty.Register(
        nameof(IsMuted), typeof(bool), typeof(VUMeter), new PropertyMetadata(false, OnVisualInputChanged));

    private readonly Rectangle[] _segments = new Rectangle[DesignTokens.VUSegmentCount];
    private VUMeterBallistics? _subscribed;
    private bool _isLoaded;
    private int _renderedLit = -1;
    private int _renderedPeak = -2;
    private bool _renderedMuted;
    private ElementTheme _renderedTheme = ElementTheme.Default;
    private readonly Brush?[] _bandBrushes = new Brush?[4];
    private Brush? _unlitBrush;
    private Brush? _mutedBrush;

    public VUMeter()
    {
        InitializeComponent();
        Width = DesignTokens.VUMeterWidth;
        Height = DesignTokens.VUMeterHeight;
        SegmentsHost.RowSpacing = DesignTokens.VUSegmentGap;
        for (int i = 0; i < DesignTokens.VUSegmentCount; i++)
        {
            SegmentsHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        }
        for (int i = 0; i < DesignTokens.VUSegmentCount; i++)
        {
            var rect = new Rectangle { RadiusX = 1, RadiusY = 1, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
            // Segment 0 is the bottom row.
            Grid.SetRow(rect, DesignTokens.VUSegmentCount - 1 - i);
            SegmentsHost.Children.Add(rect);
            _segments[i] = rect;
        }

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        ActualThemeChanged += (_, _) => Render(force: true);
    }

    /// <summary>Ballistics source (usually the row view-model's <c>Meter</c>).</summary>
    public VUMeterBallistics? Meter
    {
        get => (VUMeterBallistics?)GetValue(MeterProperty);
        set => SetValue(MeterProperty, value);
    }

    /// <summary>Draws lit segments in muted grey.</summary>
    public bool IsMuted
    {
        get => (bool)GetValue(IsMutedProperty);
        set => SetValue(IsMutedProperty, value);
    }

    private static void OnMeterChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var meter = (VUMeter)d;
        meter.Resubscribe();
        meter.Render(force: true);
    }

    private static void OnVisualInputChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((VUMeter)d).Render(force: false);

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = true;
        Resubscribe();
        Render(force: true);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = false;
        Resubscribe();
    }

    /// <summary>Subscribes only while loaded so recycled / removed rows never leak through the view-model.</summary>
    private void Resubscribe()
    {
        VUMeterBallistics? target = _isLoaded ? Meter : null;
        if (ReferenceEquals(target, _subscribed)) return;
        if (_subscribed is not null) _subscribed.PropertyChanged -= OnMeterPropertyChanged;
        _subscribed = target;
        if (_subscribed is not null) _subscribed.PropertyChanged += OnMeterPropertyChanged;
    }

    private void OnMeterPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(VUMeterBallistics.LitSegments) or nameof(VUMeterBallistics.PeakSegment) or null or "")
        {
            Render(force: false);
        }
    }

    private void Render(bool force)
    {
        var meter = Meter;
        int lit = meter?.LitSegments ?? 0;
        int peak = meter?.PeakSegment ?? -1;
        bool muted = IsMuted;
        ElementTheme theme = ActualTheme;
        if (!force && lit == _renderedLit && peak == _renderedPeak && muted == _renderedMuted && theme == _renderedTheme) return;
        if (force || theme != _renderedTheme || _unlitBrush is null) ResolveBrushes();
        _renderedLit = lit;
        _renderedPeak = peak;
        _renderedMuted = muted;
        _renderedTheme = theme;

        Brush unlit = _unlitBrush!;
        for (int i = 0; i < _segments.Length; i++)
        {
            bool on = i < lit || i == peak;
            _segments[i].Fill = on ? SegmentBrush(i, muted) : unlit;
        }
    }

    private Brush SegmentBrush(int segment, bool muted)
        => muted ? _mutedBrush! : _bandBrushes[(int)DesignTokens.VUSegmentBand(segment)]!;

    /// <summary>Caches the theme brushes (re-resolved on theme change) so 30 fps updates do no resource lookups.</summary>
    private void ResolveBrushes()
    {
        _unlitBrush = ThemeBrushes.Get(this, "FineTuneVUUnlitBrush");
        _mutedBrush = ThemeBrushes.Get(this, "FineTuneVUMutedBrush");
        _bandBrushes[(int)VUSegmentColor.Green] = ThemeBrushes.Get(this, "FineTuneVUGreenBrush");
        _bandBrushes[(int)VUSegmentColor.Yellow] = ThemeBrushes.Get(this, "FineTuneVUYellowBrush");
        _bandBrushes[(int)VUSegmentColor.Orange] = ThemeBrushes.Get(this, "FineTuneVUOrangeBrush");
        _bandBrushes[(int)VUSegmentColor.Red] = ThemeBrushes.Get(this, "FineTuneVURedBrush");
    }
}
