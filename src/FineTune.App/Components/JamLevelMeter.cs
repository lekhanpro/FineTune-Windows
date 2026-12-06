// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using FineTune.DesignSystem;
using FineTune.Material;
using FineTune.Material.ColorScience;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace FineTune.Components;

/// <summary>
/// Horizontal Material VU meter for the Jam Room: 8 rounded pills on the spec thresholds
/// (−40 −30 −20 −14 −10 −6 −3 0 dBFS) fed by a <see cref="VUMeterBallistics"/>; green ×4, yellow ×2, orange, red
/// (semantic colours harmonized to the seed), held-peak pill lit, the rest OutlineVariant (visible on the Filled card). Decorative for
/// Narrator except for its <see cref="AutomationProperties.NameProperty"/> (the level text lives next to it).
/// </summary>
public sealed partial class JamLevelMeter : UserControl
{
    public static readonly DependencyProperty MeterProperty = DependencyProperty.Register(
        nameof(Meter), typeof(VUMeterBallistics), typeof(JamLevelMeter), new PropertyMetadata(null, OnMeterChanged));

    public static readonly DependencyProperty IsMutedProperty = DependencyProperty.Register(
        nameof(IsMuted), typeof(bool), typeof(JamLevelMeter), new PropertyMetadata(false, (d, _) => ((JamLevelMeter)d).Repaint()));

    public static readonly DependencyProperty SegmentHeightProperty = DependencyProperty.Register(
        nameof(SegmentHeight), typeof(double), typeof(JamLevelMeter), new PropertyMetadata(10.0, (d, _) => ((JamLevelMeter)d).Relayout()));

    private readonly Grid _grid = new() { ColumnSpacing = 3 };
    private readonly Border[] _pills = new Border[DesignTokens.VUSegmentCount];
    private VUMeterBallistics? _subscribed;
    private bool _themeHooked;

    public JamLevelMeter()
    {
        IsTabStop = false;
        for (int i = 0; i < _pills.Length; i++)
        {
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var pill = new Border { VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(pill, i);
            _pills[i] = pill;
            _grid.Children.Add(pill);
        }
        Content = _grid;
        Relayout();
        Loaded += (_, _) =>
        {
            Subscribe(Meter);
            if (!_themeHooked)
            {
                ThemeService.Current.ThemeChanged += OnThemeChanged;
                _themeHooked = true;
            }
            Repaint();
        };
        Unloaded += (_, _) =>
        {
            // Reparenting (Jam Room one/two-column switch) can raise a late Unloaded after the new Loaded: keep the
            // ballistics and theme subscriptions while still in the live tree.
            if (IsLoaded) return;
            Subscribe(null);
            if (_themeHooked)
            {
                ThemeService.Current.ThemeChanged -= OnThemeChanged;
                _themeHooked = false;
            }
        };
        ActualThemeChanged += (_, _) => Repaint();
    }

    public VUMeterBallistics? Meter
    {
        get => (VUMeterBallistics?)GetValue(MeterProperty);
        set => SetValue(MeterProperty, value);
    }

    /// <summary>Dims the lit pills (muted backing / monitor off).</summary>
    public bool IsMuted
    {
        get => (bool)GetValue(IsMutedProperty);
        set => SetValue(IsMutedProperty, value);
    }

    public double SegmentHeight
    {
        get => (double)GetValue(SegmentHeightProperty);
        set => SetValue(SegmentHeightProperty, value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    private static void OnMeterChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var m = (JamLevelMeter)d;
        if (m.IsLoaded) m.Subscribe(e.NewValue as VUMeterBallistics);
        m.Repaint();
    }

    private void Subscribe(VUMeterBallistics? meter)
    {
        if (ReferenceEquals(_subscribed, meter)) return;
        if (_subscribed is not null) _subscribed.PropertyChanged -= OnMeterPropertyChanged;
        _subscribed = meter;
        if (_subscribed is not null) _subscribed.PropertyChanged += OnMeterPropertyChanged;
    }

    private void OnMeterPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(VUMeterBallistics.LitSegments) or nameof(VUMeterBallistics.PeakSegment)) Repaint();
    }

    private void OnThemeChanged(object? sender, ThemeChangedEventArgs e) => Repaint();

    private void Relayout()
    {
        double h = Math.Max(2, SegmentHeight);
        foreach (var pill in _pills)
        {
            pill.Height = h;
            pill.CornerRadius = new CornerRadius(h / 2);
        }
        MinHeight = h;
    }

    private void Repaint()
    {
        var meter = Meter;
        int lit = meter?.LitSegments ?? 0;
        int peak = meter?.PeakSegment ?? -1;
        var theme = ThemeService.Current;
        // M3VuUnlit is SurfaceContainerHighest, the Filled Jam card's own colour: unlit pills vanished (an idle meter
        // looked like an empty row). OutlineVariant stays visible on the card in light and dark.
        var unlit = theme.GetBrush(MaterialColorRole.OutlineVariant, this);
        for (int i = 0; i < _pills.Length; i++)
        {
            bool on = i < lit || i == peak;
            _pills[i].Background = on ? theme.GetBrush(SegmentKey(i), this) : unlit;
            _pills[i].Opacity = on && IsMuted ? 0.38 : 1.0;
        }
    }

    private static string SegmentKey(int index) => index switch
    {
        <= 3 => "M3VuGreen",
        <= 5 => "M3VuYellow",
        6 => "M3VuOrange",
        _ => "M3VuRed",
    };
}
