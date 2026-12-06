// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using FineTune.DesignSystem;
using FineTune.Material;
using FineTune.Material.ColorScience;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace FineTune.Components;

/// <summary>
/// Material 3 VU meter (spec §6 + M3 redesign): 8 vertical, fully rounded pills. Pills 0–3 use the harmonized
/// <c>M3VuGreen</c>, 4–5 <c>M3VuYellow</c>, 6 <c>M3VuOrange</c>, 7 <c>M3VuRed</c>; unlit pills use <c>M3VuUnlit</c>.
/// While <see cref="IsMuted"/> (rows pass <c>IsSilent</c> = muted or 0 %) the lit pills and the held peak are drawn in
/// <c>M3OnSurfaceVariant</c> at 38 % so the user still sees "playing, but silenced" (upstream <c>VUMeter(isMuted:)</c>).
/// Lit pills and the held peak come from <see cref="Meter"/> (<see cref="VUMeterBallistics"/>: log thresholds,
/// 0.5 s hold, ~24 dB / 2.8 s decay), fed at 30 fps by the popup only while it is visible.
/// </summary>
public sealed partial class VUMeter : UserControl
{
    public static readonly DependencyProperty MeterProperty = DependencyProperty.Register(
        nameof(Meter), typeof(VUMeterBallistics), typeof(VUMeter), new PropertyMetadata(null, OnMeterChanged));

    public static readonly DependencyProperty IsMutedProperty = DependencyProperty.Register(
        nameof(IsMuted), typeof(bool), typeof(VUMeter), new PropertyMetadata(false, OnVisualInputChanged));

    /// <summary>Opacity of the muted colour applied to lit pills (M3 disabled-content level).</summary>
    public const double MutedPillOpacity = 0.38;

    private readonly Border[] _pills = new Border[DesignTokens.VUSegmentCount];
    private readonly Brush?[] _bandBrushes = new Brush?[4];
    private VUMeterBallistics? _subscribed;
    private bool _isLoaded;
    private bool _themeSubscribed;
    private int _renderedLit = -1;
    private int _renderedPeak = -2;
    private bool _renderedMuted;
    private bool _brushesValid;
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
            var pill = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
            };
            // Fully rounded (pill) whatever the rendered size: radius = half the shorter edge.
            pill.SizeChanged += (s, e) =>
                ((Border)s).CornerRadius = new CornerRadius(Math.Min(e.NewSize.Width, e.NewSize.Height) / 2);
            // Pill 0 is the bottom row.
            Grid.SetRow(pill, DesignTokens.VUSegmentCount - 1 - i);
            SegmentsHost.Children.Add(pill);
            _pills[i] = pill;
        }

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        ActualThemeChanged += (_, _) => Invalidate();
    }

    /// <summary>Ballistics source (usually the row view-model's <c>Meter</c>).</summary>
    public VUMeterBallistics? Meter
    {
        get => (VUMeterBallistics?)GetValue(MeterProperty);
        set => SetValue(MeterProperty, value);
    }

    /// <summary>Draws lit pills (and the held peak) in the muted colour. Rows bind their <c>IsSilent</c>.</summary>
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
        if (!_themeSubscribed)
        {
            ThemeService.Current.ThemeChanged += OnThemeChanged;
            _themeSubscribed = true;
        }
        Resubscribe();
        Invalidate();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = false;
        if (_themeSubscribed)
        {
            ThemeService.Current.ThemeChanged -= OnThemeChanged;
            _themeSubscribed = false;
        }
        Resubscribe();
    }

    private void OnThemeChanged(object? sender, ThemeChangedEventArgs e) => Invalidate();

    /// <summary>Re-resolves the brushes (theme / seed / contrast change) and repaints.</summary>
    private void Invalidate()
    {
        _brushesValid = false;
        Render(force: true);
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
        if (!force && lit == _renderedLit && peak == _renderedPeak && muted == _renderedMuted) return;
        if (!_brushesValid) ResolveBrushes();
        _renderedLit = lit;
        _renderedPeak = peak;
        _renderedMuted = muted;

        Brush unlit = _unlitBrush!;
        for (int i = 0; i < _pills.Length; i++)
        {
            // The peak pill is drawn only while the held peak sits above the live level (upstream).
            bool on = i < lit || (i == peak && peak >= lit);
            _pills[i].Background = on ? PillBrush(i, muted) : unlit;
        }
    }

    private Brush PillBrush(int segment, bool muted)
        => muted ? _mutedBrush! : _bandBrushes[(int)DesignTokens.VUSegmentBand(segment)]!;

    /// <summary>
    /// Caches the theme brushes so 30 fps updates do no resource lookups. The semantic brushes are the live shared
    /// ThemeService brushes (they follow seed changes in place); the muted brush is rebuilt on every theme change.
    /// </summary>
    private void ResolveBrushes()
    {
        var theme = ThemeService.Current;
        // M3VuUnlit (surfaceContainerHighest) nearly vanished on the popup surface and on hovered row cards: idle
        // meters read as empty. outlineVariant stays visible in light and dark (same fix as JamLevelMeter).
        _unlitBrush = theme.IsHighContrast
            ? theme.GetBrush("M3VuUnlit", this)
            : theme.GetBrush(MaterialColorRole.OutlineVariant, this);
        _bandBrushes[(int)VUSegmentColor.Green] = theme.GetBrush("M3VuGreen", this);
        _bandBrushes[(int)VUSegmentColor.Yellow] = theme.GetBrush("M3VuYellow", this);
        _bandBrushes[(int)VUSegmentColor.Orange] = theme.GetBrush("M3VuOrange", this);
        _bandBrushes[(int)VUSegmentColor.Red] = theme.GetBrush("M3VuRed", this);
        if (theme.IsHighContrast)
        {
            // Contrast themes: system colours only (GrayText for silenced levels).
            _mutedBrush = theme.GetBrush(MaterialColorRole.OnSurfaceVariant, this);
        }
        else
        {
            Color c = theme.GetColor(MaterialColorRole.OnSurfaceVariant, ActualTheme == ElementTheme.Dark);
            _mutedBrush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(MutedPillOpacity * 255), c.R, c.G, c.B));
        }
        _brushesValid = true;
    }
}
