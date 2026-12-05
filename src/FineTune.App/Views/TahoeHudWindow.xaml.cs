// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.System;

namespace FineTune.Views;

/// <summary>
/// Tahoe-style volume HUD: 300 × 72 DIP, radius 22, Acrylic, interactive (slider, wheel step, mute button).
/// Never activated: <c>WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE</c>, shown with <c>SW_SHOWNA</c>.
/// </summary>
public sealed partial class TahoeHudWindow : Window, IHudWindow
{
    private const int WheelDeltaPerNotch = 120;

    private static readonly HudMetrics Metrics = HudStyle.Tahoe.Metrics();

    private Storyboard? _fade;
    private int _wheelAccumulator;
    private bool _isPointerInside;

    public TahoeHudWindow(HudViewModel viewModel)
    {
        ViewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        InitializeComponent();
        // Generated x:Bind code for a Window initializes on Window.Activated, which never happens for this
        // non-activating HUD: start the bindings (and their change tracking) explicitly.
        Bindings.Initialize();
        Hwnd = HudWindowChrome.Configure(this, Metrics, "FineTune Volume");

        RootGrid.PointerEntered += OnPointerEntered;
        RootGrid.PointerExited += OnPointerExited;
        RootGrid.PointerCanceled += OnPointerExited;
        // handledEventsToo: the slider must not swallow wheel steps.
        RootGrid.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(OnPointerWheelChanged), true);
        Closed += OnClosed;
    }

    public HudViewModel ViewModel { get; }

    public IntPtr Hwnd { get; }

    public bool IsShown { get; private set; }

    public bool IsClosed { get; private set; }

    public bool IsPointerInside => _isPointerInside;

    public event EventHandler? HoverChanged;

    public void ShowHud(AppearanceMode appearance)
    {
        if (IsClosed) return;
        StopFade();
        RootGrid.RequestedTheme = HudWindowChrome.ThemeFor(appearance);
        RootGrid.Opacity = 1.0;
        HudWindowChrome.Place(Hwnd, AppWindow, Metrics, HudPlacement.BottomCenter);
        HudWindowChrome.ShowNoActivate(Hwnd, AppWindow);
        IsShown = true;
    }

    public void HideHud(bool animate)
    {
        if (IsClosed || !IsShown) return;
        StopFade();
        if (!animate)
        {
            HideNow();
            return;
        }

        var fade = HudWindowChrome.CreateFade(RootGrid, 0.0, HudWindowChrome.FadeOutDuration);
        fade.Completed += (sender, _) =>
        {
            if (!ReferenceEquals(sender, _fade)) return; // superseded by a new show
            HideNow();
        };
        _fade = fade;
        fade.Begin();
    }

    public void CloseHud()
    {
        if (IsClosed) return;
        StopFade();
        Close();
    }

    private void HideNow()
    {
        StopFade();
        if (!IsClosed) AppWindow.Hide();
        IsShown = false;
        _wheelAccumulator = 0;
        SetPointerInside(false);
    }

    private void StopFade()
    {
        if (_fade is null) return;
        var fade = _fade;
        _fade = null;
        fade.Stop(); // reverts Opacity to its base value
    }

    private void OnSpeakerClick(object sender, RoutedEventArgs e) => ViewModel.ToggleMute();

    private void OnPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (!IsShown) return;
        StopFade(); // hovering during the fade-out keeps the HUD
        RootGrid.Opacity = 1.0;
        SetPointerInside(true);
    }

    private void OnPointerExited(object sender, PointerRoutedEventArgs e) => SetPointerInside(false);

    private void OnPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (!ViewModel.IsControllable) return;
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

    private void OnClosed(object sender, WindowEventArgs args)
    {
        IsClosed = true;
        IsShown = false;
        _fade = null;
        _isPointerInside = false;
    }
}
