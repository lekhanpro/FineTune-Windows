// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using FineTune.Models;
using FineTune.Services;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace FineTune.Views;

/// <summary>
/// Tahoe-style volume HUD in the Material 3 Expressive look: a 300 × 72 DIP pill (radius 36). The device HUD is
/// interactive (48 DIP tonal mute button, <c>M3Slider</c> drag, mouse-wheel step, hover pauses the auto-hide); a window
/// created with <c>interactive: false</c> is click-through (<c>WS_EX_TRANSPARENT | WS_EX_LAYERED</c>) and is used for
/// the read-only per-app HUDs. Never activated: <c>WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE</c>, shown with
/// <c>SW_SHOWNA</c>. Show / hide use M3 springs (<see cref="HudTransition"/>), instant when "Animation effects" are off.
/// Every show raises a Narrator notification with <see cref="HudViewModel.AnnouncementText"/>.
/// </summary>
public sealed partial class TahoeHudWindow : Window, IHudWindow, ICaptureTarget
{
    /// <summary>Material pill radius (full shape for a 72 DIP tall window).</summary>
    public const double PillCornerRadius = 36;

    private const int WheelDeltaPerNotch = 120;

    private readonly HudMetrics _metrics;
    private readonly bool _interactive;
    private readonly HudTransition _transition;
    private int _wheelAccumulator;
    private bool _isPointerInside;
    private string? _iconAppId;
    private int _iconRequest;

    /// <summary>Interactive device HUD (also used by the screenshot mode).</summary>
    public TahoeHudWindow(HudViewModel viewModel)
        : this(viewModel, interactive: true)
    {
    }

    /// <param name="viewModel">Shared HUD state.</param>
    /// <param name="interactive">False = read-only, click-through window (per-app HUDs).</param>
    public TahoeHudWindow(HudViewModel viewModel, bool interactive)
    {
        ViewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _interactive = interactive;
        _metrics = HudStyle.Tahoe.Metrics() with { CornerRadius = PillCornerRadius, ClickThrough = !interactive };
        InitializeComponent();
        // Generated x:Bind code for a Window initializes on Window.Activated, which never happens for this
        // non-activating HUD: start the bindings (and their change tracking) explicitly.
        Bindings.Initialize();
        Hwnd = HudWindowChrome.Configure(this, _metrics, "FineTune Volume");
        _transition = new HudTransition(RootGrid, ContentGrid, HideNow);

        if (interactive)
        {
            SpeakerButton.Click += OnSpeakerClick;
            RootGrid.PointerEntered += OnPointerEntered;
            RootGrid.PointerExited += OnPointerExited;
            RootGrid.PointerCanceled += OnPointerExited;
            // handledEventsToo: wheel notches over the slider are handled (and stepped) by the slider itself; the
            // rest of the pill steps through the view model.
            RootGrid.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(OnPointerWheelChanged), true);
        }
        else
        {
            RootGrid.IsHitTestVisible = false;
        }
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        Closed += OnClosed;
        UpdateAppIcon();
    }

    public HudViewModel ViewModel { get; }

    /// <summary>Icon cache for the per-app variants (optional; a generic app glyph is shown without it).</summary>
    public AppIconService? Icons { get; set; }

    /// <summary>False for the read-only, click-through per-app window.</summary>
    public bool IsInteractive => _interactive;

    public IntPtr Hwnd { get; }

    public bool IsShown { get; private set; }

    public bool IsClosed { get; private set; }

    public bool IsPointerInside => _isPointerInside;

    public event EventHandler? HoverChanged;

    /// <inheritdoc />
    public FrameworkElement CaptureRoot => RootGrid;

    public void ShowHud(AppearanceMode appearance)
    {
        if (IsClosed) return;
        RootGrid.RequestedTheme = HudWindowChrome.ThemeFor(appearance);
        UpdateAppIcon();
        HudWindowChrome.Place(Hwnd, AppWindow, _metrics, HudPlacement.BottomCenter);
        bool wasShown = IsShown;
        _transition.Show(fromHidden: !wasShown); // a visible (or fading-out) HUD just updates
        HudWindowChrome.ShowNoActivate(Hwnd, AppWindow);
        IsShown = true;
        HudAnnouncer.Announce(RootGrid, TitleText, ViewModel.AnnouncementText);
    }

    /// <inheritdoc />
    public void ShowForCapture(ElementTheme theme)
    {
        if (IsClosed) return;
        RootGrid.RequestedTheme = theme;
        _transition.SnapVisible();
        UpdateAppIcon();
        CaptureSupport.ShowOffscreen(this, _metrics.Width, _metrics.Height);
        IsShown = true;
    }

    public void HideHud(bool animate)
    {
        if (IsClosed || !IsShown) return;
        if (!animate)
        {
            _transition.SnapHidden();
            HideNow();
            return;
        }
        _transition.Hide(); // calls HideNow when the exit spring settles (immediately without animations)
    }

    public void CloseHud()
    {
        if (IsClosed) return;
        _transition.SnapHidden();
        Close();
    }

    private void HideNow()
    {
        if (!IsClosed) AppWindow.Hide();
        IsShown = false;
        _wheelAccumulator = 0;
        SetPointerInside(false);
    }

    private void OnSpeakerClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.IsInteractive) ViewModel.ToggleMute();
    }

    private void OnPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (!IsShown) return;
        if (_transition.IsHiding) _transition.Show(fromHidden: false); // hovering during the fade-out keeps the HUD
        SetPointerInside(true);
    }

    private void OnPointerExited(object sender, PointerRoutedEventArgs e) => SetPointerInside(false);

    private void OnPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (!ViewModel.IsInteractive) return;
        if (e.Handled) return; // the slider stepped (its SmallChange is the volume step) and reported the interaction
        var point = e.GetCurrentPoint(RootGrid);
        if (point.Properties.IsHorizontalMouseWheel) return;
        _wheelAccumulator += point.Properties.MouseWheelDelta;
        bool largeStep = (e.KeyModifiers & VirtualKeyModifiers.Shift) != 0;
        while (Math.Abs(_wheelAccumulator) >= WheelDeltaPerNotch)
        {
            int direction = Math.Sign(_wheelAccumulator);
            _wheelAccumulator -= direction * WheelDeltaPerNotch;
            ViewModel.Step(direction, largeStep);
        }
        e.Handled = true;
    }

    private void SetPointerInside(bool inside)
    {
        if (_isPointerInside == inside) return;
        _isPointerInside = inside;
        HoverChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (IsClosed) return;
        if (e.PropertyName is nameof(HudViewModel.Variant) or nameof(HudViewModel.Title) or nameof(HudViewModel.IsAppVariant) or null or "")
        {
            UpdateAppIcon();
        }
    }

    /// <summary>Per-app variants show the app's icon (upstream PerAppHUD), with a generic app glyph as fallback.</summary>
    private async void UpdateAppIcon()
    {
        if (!ViewModel.IsAppVariant)
        {
            _iconAppId = null;
            _iconRequest++;
            AppIcon.Source = null;
            AppIcon.Visibility = Visibility.Collapsed;
            AppFallbackIcon.Visibility = Visibility.Visible;
            return;
        }

        string? appId = ViewModel.AppId;
        if (appId is not null && string.Equals(appId, _iconAppId, StringComparison.OrdinalIgnoreCase) && AppIcon.Source is not null) return;
        _iconAppId = appId;
        int request = ++_iconRequest;
        AppIcon.Source = null;
        AppIcon.Visibility = Visibility.Collapsed;
        AppFallbackIcon.Visibility = Visibility.Visible;
        if (appId is null || Icons is null) return;

        try
        {
            var source = await Icons.GetIconAsync(appId, null);
            if (request != _iconRequest || IsClosed || source is null) return;
            AppIcon.Source = source;
            AppIcon.Visibility = Visibility.Visible;
            AppFallbackIcon.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            // Keep the fallback glyph.
        }
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        IsClosed = true;
        IsShown = false;
        _isPointerInside = false;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
    }
}
