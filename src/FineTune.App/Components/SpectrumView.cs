// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Material;
using FineTune.Material.ColorScience;
using FineTune.Services;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace FineTune.Components;

/// <summary>
/// Live spectrum analyser drawn behind the EQ band sliders: <see cref="BarCount"/> (48) rounded pills on a
/// <see cref="Canvas"/> of <see cref="Rectangle"/>s, updated at the 30 fps of <see cref="SpectrumService"/> (no Win2D;
/// captured by RenderTargetBitmap for the screenshot mode). Colours run along the tonal palette from
/// <c>M3Primary</c> (bass) to <c>M3Tertiary</c> (treble) at <see cref="BarOpacity"/> so the sliders stay legible.
/// The feed is subscribed only while the control is loaded, effectively visible (its own and every ancestor's
/// <c>Visibility</c>, and the hosting window shown — <see cref="XamlRoot.IsHostVisible"/>), <see cref="IsLive"/> and
/// has an <see cref="AppId"/>, so the engine analyser runs at 30 fps only while the EQ panel is on screen.
/// Purely decorative for assistive technology (the EQ sliders carry the semantics).
/// Placement: the EQ panel's <c>SpectrumHost</c> layer (behind the band sliders) — declare it in XAML or call
/// <see cref="AttachTo(FrameworkElement, EQPanelViewModel?)"/>.
/// </summary>
/// <example>
/// <code>
/// &lt;Grid&gt;
///   &lt;c:SpectrumView x:Name="SpectrumHost" EQViewModel="{x:Bind ViewModel, Mode=OneWay}" /&gt;
///   &lt;ItemsRepeater x:Name="BandsRepeater" … /&gt;   &lt;!-- sliders on top --&gt;
/// &lt;/Grid&gt;
/// </code>
/// </example>
public sealed partial class SpectrumView : UserControl
{
    public static readonly DependencyProperty AppIdProperty = DependencyProperty.Register(
        nameof(AppId), typeof(string), typeof(SpectrumView), new PropertyMetadata(null, (d, e) => ((SpectrumView)d).OnAppIdChanged()));

    public static readonly DependencyProperty EQViewModelProperty = DependencyProperty.Register(
        nameof(EQViewModel), typeof(EQPanelViewModel), typeof(SpectrumView), new PropertyMetadata(null, (d, _) => ((SpectrumView)d).OnEQViewModelChanged()));

    public static readonly DependencyProperty ServiceProperty = DependencyProperty.Register(
        nameof(Service), typeof(SpectrumService), typeof(SpectrumView), new PropertyMetadata(null, (d, _) => ((SpectrumView)d).RecreateFeed()));

    public static readonly DependencyProperty BarCountProperty = DependencyProperty.Register(
        nameof(BarCount), typeof(int), typeof(SpectrumView), new PropertyMetadata(SpectrumService.DefaultBinCount, (d, _) => ((SpectrumView)d).RecreateFeed()));

    public static readonly DependencyProperty IsLiveProperty = DependencyProperty.Register(
        nameof(IsLive), typeof(bool), typeof(SpectrumView), new PropertyMetadata(true, (d, _) => ((SpectrumView)d).UpdateActive()));

    public static readonly DependencyProperty BarOpacityProperty = DependencyProperty.Register(
        nameof(BarOpacity), typeof(double), typeof(SpectrumView), new PropertyMetadata(0.32, (d, _) => ((SpectrumView)d).ApplyColors()));

    public static readonly DependencyProperty BarGapProperty = DependencyProperty.Register(
        nameof(BarGap), typeof(double), typeof(SpectrumView), new PropertyMetadata(2.0, (d, _) => ((SpectrumView)d).Layout()));

    public static readonly DependencyProperty MinBarHeightProperty = DependencyProperty.Register(
        nameof(MinBarHeight), typeof(double), typeof(SpectrumView), new PropertyMetadata(3.0, (d, _) => ((SpectrumView)d).Render()));

    public static readonly DependencyProperty LowRoleProperty = DependencyProperty.Register(
        nameof(LowRole), typeof(MaterialColorRole), typeof(SpectrumView), new PropertyMetadata(MaterialColorRole.Primary, (d, _) => ((SpectrumView)d).ApplyColors()));

    public static readonly DependencyProperty HighRoleProperty = DependencyProperty.Register(
        nameof(HighRole), typeof(MaterialColorRole), typeof(SpectrumView), new PropertyMetadata(MaterialColorRole.Tertiary, (d, _) => ((SpectrumView)d).ApplyColors()));

    private readonly Canvas _canvas = new() { IsHitTestVisible = false };
    private readonly List<Rectangle> _bars = new();
    private SpectrumViewModel? _feed;
    private float[]? _staticFrame;
    private bool _loaded;
    private bool _themeSubscribed;
    private long _visibilityToken;
    private XamlRoot? _xamlRoot;
    private bool _watchingLayout;

    public SpectrumView()
    {
        IsTabStop = false;
        IsHitTestVisible = false;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        Content = _canvas;
        SizeChanged += (_, _) => Layout();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        ActualThemeChanged += (_, _) => ApplyColors();
        RecreateFeed();
    }

    /// <summary>App whose spectrum is shown (null = idle bars).</summary>
    public string? AppId
    {
        get => (string?)GetValue(AppIdProperty);
        set => SetValue(AppIdProperty, value);
    }

    /// <summary>
    /// EQ panel the view sits in: <see cref="AppId"/> follows <c>EQPanelViewModel.App.AppId</c> (null for device EQ
    /// panels, which have no per-app tap — the bars then stay idle). Overwrites a locally set <see cref="AppId"/>.
    /// </summary>
    public EQPanelViewModel? EQViewModel
    {
        get => (EQPanelViewModel?)GetValue(EQViewModelProperty);
        set => SetValue(EQViewModelProperty, value);
    }

    /// <summary>Feed; null = <see cref="SpectrumViewModel.SharedService"/>.</summary>
    public SpectrumService? Service
    {
        get => (SpectrumService?)GetValue(ServiceProperty);
        set => SetValue(ServiceProperty, value);
    }

    public int BarCount
    {
        get => (int)GetValue(BarCountProperty);
        set => SetValue(BarCountProperty, value);
    }

    /// <summary>False pauses the feed (e.g. EQ disabled) and lets the bars fall to <see cref="MinBarHeight"/>.</summary>
    public bool IsLive
    {
        get => (bool)GetValue(IsLiveProperty);
        set => SetValue(IsLiveProperty, value);
    }

    /// <summary>Bar opacity (default 0.32: sits behind the sliders).</summary>
    public double BarOpacity
    {
        get => (double)GetValue(BarOpacityProperty);
        set => SetValue(BarOpacityProperty, value);
    }

    public double BarGap
    {
        get => (double)GetValue(BarGapProperty);
        set => SetValue(BarGapProperty, value);
    }

    public double MinBarHeight
    {
        get => (double)GetValue(MinBarHeightProperty);
        set => SetValue(MinBarHeightProperty, value);
    }

    /// <summary>Colour role of the lowest band (default Primary).</summary>
    public MaterialColorRole LowRole
    {
        get => (MaterialColorRole)GetValue(LowRoleProperty);
        set => SetValue(LowRoleProperty, value);
    }

    /// <summary>Colour role of the highest band (default Tertiary).</summary>
    public MaterialColorRole HighRole
    {
        get => (MaterialColorRole)GetValue(HighRoleProperty);
        set => SetValue(HighRoleProperty, value);
    }

    /// <summary>The underlying feed (exposed for tests / the screenshot mode).</summary>
    public SpectrumViewModel? Feed => _feed;

    /// <summary>True while frames are being received (loaded, effectively visible, live, app set, service present).</summary>
    public bool IsReceiving => _feed?.IsSubscribed ?? false;

    /// <summary>
    /// Places a <see cref="SpectrumView"/> into the EQ panel's <c>SpectrumHost</c> slot and binds it to
    /// <paramref name="eq"/>. Accepted hosts: a <see cref="SpectrumView"/> itself, a <see cref="Panel"/> (an existing
    /// SpectrumView child is reused, otherwise one is inserted at index 0 = behind its siblings), a
    /// <see cref="ContentControl"/>, <see cref="ContentPresenter"/>, <see cref="Border"/> or <see cref="Viewbox"/>.
    /// Idempotent; returns the view.
    /// </summary>
    public static SpectrumView AttachTo(FrameworkElement host, EQPanelViewModel? eq)
    {
        ArgumentNullException.ThrowIfNull(host);
        SpectrumView view;
        switch (host)
        {
            case SpectrumView self:
                view = self;
                break;
            case Panel panel:
                view = panel.Children.OfType<SpectrumView>().FirstOrDefault() ?? new SpectrumView();
                if (view.Parent is null) panel.Children.Insert(0, view);
                break;
            case ContentControl cc:
                view = cc.Content as SpectrumView ?? new SpectrumView();
                cc.Content = view;
                break;
            case ContentPresenter cp:
                view = cp.Content as SpectrumView ?? new SpectrumView();
                cp.Content = view;
                break;
            case Border border:
                view = border.Child as SpectrumView ?? new SpectrumView();
                border.Child = view;
                break;
            case Viewbox box:
                view = box.Child as SpectrumView ?? new SpectrumView();
                box.Child = view;
                break;
            default:
                throw new ArgumentException($"Unsupported spectrum host type {host.GetType().Name}.", nameof(host));
        }
        view.EQViewModel = eq;
        if (eq is null) view.AppId = null;
        return view;
    }

    /// <summary>Shows a fixed frame without a feed (screenshot mode / gallery). Values 0..1.</summary>
    public void ShowStaticFrame(IReadOnlyList<float> bars)
    {
        ArgumentNullException.ThrowIfNull(bars);
        _staticFrame = bars.ToArray();
        EnsureBars();
        Render();
    }

    /// <summary>Drops a frame set by <see cref="ShowStaticFrame"/>.</summary>
    public void ClearStaticFrame()
    {
        _staticFrame = null;
        Render();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loaded = true;
        if (!_themeSubscribed)
        {
            ThemeService.Current.ThemeChanged += OnThemeChanged;
            _themeSubscribed = true;
        }
        if (_visibilityToken == 0) _visibilityToken = RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => UpdateActive());
        AttachXamlRoot(XamlRoot);
        EnsureBars();
        ApplyColors();
        Layout();
        UpdateActive();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _loaded = false;
        if (_themeSubscribed)
        {
            ThemeService.Current.ThemeChanged -= OnThemeChanged;
            _themeSubscribed = false;
        }
        if (_visibilityToken != 0)
        {
            UnregisterPropertyChangedCallback(VisibilityProperty, _visibilityToken);
            _visibilityToken = 0;
        }
        AttachXamlRoot(null);
        WatchLayout(false);
        UpdateActive();
    }

    private void OnThemeChanged(object? sender, ThemeChangedEventArgs e) => ApplyColors();

    private void AttachXamlRoot(XamlRoot? root)
    {
        if (ReferenceEquals(_xamlRoot, root)) return;
        if (_xamlRoot is not null) _xamlRoot.Changed -= OnXamlRootChanged;
        _xamlRoot = root;
        if (_xamlRoot is not null) _xamlRoot.Changed += OnXamlRootChanged;
    }

    // Window shown / hidden (popup closed), DPI or size change.
    private void OnXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => UpdateActive();

    private void OnAppIdChanged()
    {
        if (_feed is not null) _feed.AppId = AppId;
    }

    private void OnEQViewModelChanged()
    {
        if (EQViewModel is { } eq) AppId = eq.App?.AppId;
    }

    private void RecreateFeed()
    {
        if (_feed is not null)
        {
            _feed.FrameUpdated -= OnFrameUpdated;
            _feed.Dispose();
        }
        _feed = new SpectrumViewModel(Service, Math.Clamp(BarCount, 1, 256));
        _feed.FrameUpdated += OnFrameUpdated;
        _feed.AppId = AppId;
        _bars.Clear();
        _canvas.Children.Clear();
        if (_loaded)
        {
            EnsureBars();
            ApplyColors();
            Layout();
        }
        UpdateActive();
    }

    /// <summary>
    /// Own visibility, the hosting window's visibility and every ancestor's <c>Visibility</c> (a collapsed EQ panel
    /// keeps its children loaded, so <c>Unloaded</c> alone would not stop the feed).
    /// </summary>
    private bool IsEffectivelyVisible()
    {
        if (!_loaded || Visibility != Visibility.Visible) return false;
        if (XamlRoot is { IsHostVisible: false }) return false;
        for (var p = VisualTreeHelper.GetParent(this); p is not null; p = VisualTreeHelper.GetParent(p))
        {
            if (p is UIElement { Visibility: Visibility.Collapsed }) return false;
        }
        return true;
    }

    /// <summary>
    /// While loaded but hidden by an ancestor, re-checks after each layout pass (an ancestor becoming visible causes
    /// one); unhooked as soon as the view is visible again or unloaded.
    /// </summary>
    private void WatchLayout(bool watch)
    {
        if (watch == _watchingLayout) return;
        _watchingLayout = watch;
        if (watch) LayoutUpdated += OnLayoutUpdated;
        else LayoutUpdated -= OnLayoutUpdated;
    }

    private void OnLayoutUpdated(object? sender, object e)
    {
        if (IsEffectivelyVisible()) UpdateActive();
    }

    private void UpdateActive()
    {
        if (_feed is null) return;
        bool visible = IsEffectivelyVisible();
        // Hidden only by an ancestor or the window: wait for the layout pass / XamlRoot change that shows it again.
        WatchLayout(_loaded && !visible && Visibility == Visibility.Visible);
        _feed.IsActive = visible && IsLive;
    }

    private void OnFrameUpdated(object? sender, EventArgs e)
    {
        // An ancestor collapsed (EQ panel closed) while frames were flowing: stop polling the engine.
        if (_feed is { IsSubscribed: true } && !IsEffectivelyVisible())
        {
            UpdateActive();
            return;
        }
        Render();
    }

    private void EnsureBars()
    {
        int count = _feed?.BinCount ?? Math.Clamp(BarCount, 1, 256);
        if (_bars.Count == count) return;
        _bars.Clear();
        _canvas.Children.Clear();
        for (int i = 0; i < count; i++)
        {
            var r = new Rectangle { IsHitTestVisible = false };
            _bars.Add(r);
            _canvas.Children.Add(r);
        }
    }

    private void Layout()
    {
        if (_bars.Count == 0) return;
        double width = ActualWidth, gap = Math.Max(0, BarGap);
        if (width <= 0) return;
        double barWidth = Math.Max(1, (width - gap * (_bars.Count - 1)) / _bars.Count);
        for (int i = 0; i < _bars.Count; i++)
        {
            var r = _bars[i];
            r.Width = barWidth;
            r.RadiusX = r.RadiusY = barWidth / 2;
            Canvas.SetLeft(r, i * (barWidth + gap));
        }
        Render();
    }

    private void Render()
    {
        if (_bars.Count == 0) return;
        float[]? values = _feed is { IsSubscribed: true } ? _feed.Bars : _staticFrame ?? _feed?.Bars;
        for (int i = 0; i < _bars.Count; i++) SetBar(i, values is not null && i < values.Length ? values[i] : 0f);
    }

    private void SetBar(int index, float value)
    {
        double height = ActualHeight;
        if (height <= 0) return;
        var r = _bars[index];
        double min = Math.Clamp(MinBarHeight, 0, height);
        // Pills never get shorter than their width so the rounded ends stay round.
        double barWidth = double.IsNaN(r.Width) ? 0 : r.Width;
        double floor = Math.Max(min, Math.Min(barWidth, height));
        double v = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0;
        double h = floor + (height - floor) * v;
        r.Height = h;
        Canvas.SetTop(r, height - h);
    }

    private void ApplyColors()
    {
        if (_bars.Count == 0) return;
        var theme = ThemeService.Current;
        bool dark = ActualTheme == ElementTheme.Dark;
        Color lo, hi;
        if (theme.IsHighContrast)
        {
            lo = theme.GetBrush(LowRole, this).Color;
            hi = theme.GetBrush(HighRole, this).Color;
        }
        else
        {
            lo = theme.GetColor(LowRole, dark);
            hi = theme.GetColor(HighRole, dark);
        }
        double opacity = Math.Clamp(BarOpacity, 0, 1);
        for (int i = 0; i < _bars.Count; i++)
        {
            double t = _bars.Count == 1 ? 0 : (double)i / (_bars.Count - 1);
            var c = Lerp(lo, hi, t);
            _bars[i].Fill = new SolidColorBrush(Color.FromArgb((byte)Math.Round(opacity * 255), c.R, c.G, c.B));
        }
    }

    private static Color Lerp(Color a, Color b, double t) => Color.FromArgb(
        255,
        (byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t),
        (byte)Math.Round(a.B + (b.B - a.B) * t));
}
