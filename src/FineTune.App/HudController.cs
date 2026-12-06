// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Numerics;
using FineTune.Interop;
using FineTune.Material;
using FineTune.Models;
using FineTune.Services;
using FineTune.ViewModels;
using FineTune.Views;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace FineTune;

/// <summary>
/// Volume HUD controller (spec §5 <c>HUDWindowController</c>). Shows the Material 3 Expressive Tahoe pill or the
/// Classic square (<c>appSettings.hudStyle</c>) as a non-activating topmost tool window, auto-hides it after 1100 ms
/// (paused while the pointer hovers the interactive Tahoe HUD), and never shows it while the tray popup is open.
/// The device HUD (media keys) is also skipped while a fullscreen game / video / presentation is in the foreground;
/// per-app HUDs (hotkeys the user pressed on purpose) bypass that check and always use the read-only, click-through
/// Tahoe pill, whatever the style setting (upstream <c>presentPerApp</c>). All public members may be called from any
/// thread.
/// </summary>
public sealed class HudController : IDisposable
{
    private readonly AudioEngineCoordinator _coordinator;
    private readonly DispatcherQueue _queue;
    private readonly HudViewModel _viewModel;
    private readonly DispatcherQueueTimer _hideTimer;

    private TahoeHudWindow? _tahoe;      // interactive device pill
    private TahoeHudWindow? _tahoeApp;   // read-only, click-through per-app pill
    private ClassicHudWindow? _classic;
    private IHudWindow? _current;
    private AppIconService? _icons;
    private bool _disposed;

    public HudController(AudioEngineCoordinator coordinator, DispatcherQueue dispatcherQueue)
    {
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _queue = dispatcherQueue ?? throw new ArgumentNullException(nameof(dispatcherQueue));
        _viewModel = new HudViewModel(coordinator);
        _viewModel.UserInteracted += OnUserInteracted;

        _hideTimer = _queue.CreateTimer();
        _hideTimer.Interval = HudStyleExtensions.AutoHideDelay;
        _hideTimer.IsRepeating = false;
        _hideTimer.Tick += OnHideTimerTick;
    }

    /// <summary>Returns true while the tray popup is open (HUD suppressed, spec §5).</summary>
    public Func<bool>? IsPopupOpen { get; set; }

    /// <summary>Popup HWND, excluded from the fullscreen-window check.</summary>
    public Func<IntPtr>? PopupHwnd { get; set; }

    /// <summary>App icon cache used by the per-app HUDs (optional; a generic app glyph is shown without it).</summary>
    public AppIconService? Icons
    {
        get => _icons;
        set
        {
            _icons = value;
            if (_tahoe is not null) _tahoe.Icons = value;
            if (_tahoeApp is not null) _tahoeApp.Icons = value;
        }
    }

    /// <summary>True while a HUD is on screen.</summary>
    public bool IsVisible => _current is { IsShown: true, IsClosed: false };

    /// <summary>Style used for the next device HUD (read from settings each time).</summary>
    public HudStyle CurrentStyle => _coordinator.Settings.AppSettings.HudStyle;

    /// <summary>HWND of the HUD window currently in use (Zero before the first show; diagnostics / tests).</summary>
    public IntPtr CurrentHwnd => _current is { IsClosed: false } window ? window.Hwnd : IntPtr.Zero;

    /// <summary>The shared view model (exposed for diagnostics / tests).</summary>
    public HudViewModel ViewModel => _viewModel;

    // ------------------------------------------------------------------ public API

    /// <summary>Routes a coordinator HUD request by kind.</summary>
    public void Show(VolumeHudEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        switch (e.Kind)
        {
            case VolumeHudKind.DeviceVolume:
                ShowDeviceVolume(e);
                break;
            case VolumeHudKind.AppVolume:
                ShowAppVolume(e);
                break;
            case VolumeHudKind.NoControllableApp:
                ShowNoControllableApp(e);
                break;
        }
    }

    /// <summary>Default output device volume HUD (media keys).</summary>
    public void ShowDeviceVolume(VolumeHudEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        string? uid = e.DeviceUid;
        string title = e.Title;
        double volume = e.Volume;
        bool muted = e.IsMuted;
        Run(() => _viewModel.ShowDevice(uid, title, volume, muted), perApp: false);
    }

    /// <summary>Volume HUD for a device model.</summary>
    public void ShowDeviceVolume(AudioDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        string uid = device.Uid;
        string name = device.Name;
        double volume = device.Volume;
        bool muted = device.IsMuted;
        Run(() => _viewModel.ShowDevice(uid, name, volume, muted), perApp: false);
    }

    /// <summary>Per-app volume HUD (frontmostAppVolumeUp / Down).</summary>
    public void ShowAppVolume(VolumeHudEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        string? appId = e.AppId;
        string title = e.Title;
        double volume = e.Volume;
        bool muted = e.IsMuted;
        Run(() => _viewModel.ShowApp(appId, title, volume, muted, muteVariant: false), perApp: true);
    }

    /// <summary>Per-app volume HUD for an app model.</summary>
    public void ShowAppVolume(AudioApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        string appId = app.AppId;
        string title = app.DisplayName;
        double volume = app.Volume;
        bool muted = app.IsMuted;
        Run(() => _viewModel.ShowApp(appId, title, volume, muted, muteVariant: false), perApp: true);
    }

    /// <summary>Per-app mute HUD (frontmostAppMuteToggle).</summary>
    public void ShowAppMute(VolumeHudEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        string? appId = e.AppId;
        string title = e.Title;
        double volume = e.Volume;
        bool muted = e.IsMuted;
        Run(() => _viewModel.ShowApp(appId, title, volume, muted, muteVariant: true), perApp: true);
    }

    /// <summary>Per-app mute HUD for an app model.</summary>
    public void ShowAppMute(AudioApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        string appId = app.AppId;
        string title = app.DisplayName;
        double volume = app.Volume;
        bool muted = app.IsMuted;
        Run(() => _viewModel.ShowApp(appId, title, volume, muted, muteVariant: true), perApp: true);
    }

    /// <summary>"Not controlled by FineTune" feedback for the frontmost app (empty name = no app resolved).</summary>
    public void ShowNoControllableApp(string appName)
    {
        string title = appName ?? string.Empty;
        Run(() => _viewModel.ShowNoControllableApp(null, title), perApp: true);
    }

    /// <summary>"Not controlled by FineTune" feedback from a coordinator request.</summary>
    public void ShowNoControllableApp(VolumeHudEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        string? appId = e.AppId;
        string title = e.Title;
        Run(() => _viewModel.ShowNoControllableApp(appId, title), perApp: true);
    }

    /// <summary>Hides the HUD immediately.</summary>
    public void Hide()
    {
        if (_queue.HasThreadAccess) HideCore(animate: false);
        else _queue.TryEnqueue(() => HideCore(animate: false));
    }

    public void Dispose()
    {
        if (_disposed) return;
        if (!_queue.HasThreadAccess)
        {
            // Window teardown must happen on the UI thread; if the queue is gone the process is exiting anyway.
            if (_queue.TryEnqueue(Dispose)) return;
            _disposed = true;
            return;
        }

        _disposed = true;
        _hideTimer.Stop();
        _hideTimer.Tick -= OnHideTimerTick;
        _viewModel.UserInteracted -= OnUserInteracted;
        _viewModel.Dispose();
        if (_tahoe is not null)
        {
            _tahoe.HoverChanged -= OnHoverChanged;
            CloseQuietly(_tahoe);
            _tahoe = null;
        }
        if (_tahoeApp is not null)
        {
            CloseQuietly(_tahoeApp);
            _tahoeApp = null;
        }
        if (_classic is not null)
        {
            CloseQuietly(_classic);
            _classic = null;
        }
        _current = null;
    }

    // ------------------------------------------------------------------ core

    /// <summary>Loads the view model (UI thread) and shows the HUD unless suppressed.</summary>
    private void Run(Action load, bool perApp)
    {
        if (_disposed) return;
        if (_queue.HasThreadAccess)
        {
            ShowCore(load, perApp);
        }
        else
        {
            _queue.TryEnqueue(() => ShowCore(load, perApp));
        }
    }

    private void ShowCore(Action load, bool perApp)
    {
        if (_disposed) return;
        if (IsSuppressed(perApp))
        {
            // The popup (or, for the device HUD, a fullscreen app) owns the screen: drop the HUD, including one
            // that is still up.
            HideCore(animate: false);
            return;
        }

        load();

        var settings = _coordinator.Settings.AppSettings;
        IHudWindow window = perApp ? GetAppWindow() : GetDeviceWindow(settings.HudStyle);
        if (_current is not null && !ReferenceEquals(_current, window))
        {
            _current.HideHud(animate: false); // style / variant switched while visible
        }
        _current = window;

        try
        {
            window.ShowHud(settings.Appearance);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            // The window was torn down underneath us (e.g. display reset) — recreate on the next request.
            DropWindow(window);
            return;
        }
        RestartHideTimer();
    }

    /// <summary>
    /// Popup open → every HUD is skipped. Fullscreen foreground app → only the device HUD is skipped (upstream:
    /// per-app HUDs answer an explicit hotkey and bypass the fullscreen guard).
    /// </summary>
    private bool IsSuppressed(bool perApp)
    {
        bool popupOpen = false;
        IntPtr popupHwnd = IntPtr.Zero;
        try
        {
            popupOpen = IsPopupOpen?.Invoke() ?? false;
            popupHwnd = PopupHwnd?.Invoke() ?? IntPtr.Zero;
        }
        catch (InvalidOperationException)
        {
            // Popup not constructed yet / already closed: treat as closed.
        }
        if (popupOpen) return true;
        if (perApp) return false;
        return Win32.IsFullscreenAppActive(popupHwnd);
    }

    private IHudWindow GetDeviceWindow(HudStyle style)
    {
        if (style == HudStyle.Classic)
        {
            if (_classic is null || _classic.IsClosed)
            {
                _classic = new ClassicHudWindow(_viewModel);
            }
            return _classic;
        }

        if (_tahoe is null || _tahoe.IsClosed)
        {
            if (_tahoe is not null) _tahoe.HoverChanged -= OnHoverChanged;
            _tahoe = new TahoeHudWindow(_viewModel, interactive: true) { Icons = _icons };
            _tahoe.HoverChanged += OnHoverChanged;
        }
        return _tahoe;
    }

    /// <summary>Per-app HUDs: always the Tahoe-size pill, read-only and click-through.</summary>
    private IHudWindow GetAppWindow()
    {
        if (_tahoeApp is null || _tahoeApp.IsClosed)
        {
            _tahoeApp = new TahoeHudWindow(_viewModel, interactive: false) { Icons = _icons };
        }
        return _tahoeApp;
    }

    private void DropWindow(IHudWindow window)
    {
        if (_tahoe is not null && ReferenceEquals(window, _tahoe))
        {
            _tahoe.HoverChanged -= OnHoverChanged;
            _tahoe = null;
        }
        else if (ReferenceEquals(window, _tahoeApp))
        {
            _tahoeApp = null;
        }
        else if (ReferenceEquals(window, _classic))
        {
            _classic = null;
        }
        if (ReferenceEquals(window, _current)) _current = null;
        CloseQuietly(window);
    }

    private static void CloseQuietly(IHudWindow window)
    {
        try
        {
            window.CloseHud();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            // Already gone.
        }
    }

    private void HideCore(bool animate)
    {
        _hideTimer.Stop();
        var window = _current;
        if (window is null) return;
        if (!window.IsClosed) window.HideHud(animate);
        if (!animate)
        {
            _viewModel.Detach();
        }
    }

    private void RestartHideTimer()
    {
        _hideTimer.Stop();
        if (_current is { IsPointerInside: true }) return; // paused while hovered
        _hideTimer.Start();
    }

    private void OnHideTimerTick(DispatcherQueueTimer sender, object args)
    {
        sender.Stop();
        if (_disposed || _current is null) return;
        if (_current.IsPointerInside) return; // resumes on pointer exit
        _current.HideHud(animate: true);
    }

    private void OnHoverChanged(object? sender, EventArgs e)
    {
        if (_disposed || !ReferenceEquals(sender, _current) || _current is null) return;
        if (_current.IsPointerInside)
        {
            _hideTimer.Stop();
        }
        else if (_current.IsShown)
        {
            _hideTimer.Stop();
            _hideTimer.Start();
        }
    }

    private void OnUserInteracted(object? sender, EventArgs e)
    {
        if (_disposed || _current is not { IsShown: true }) return;
        RestartHideTimer();
    }
}

/// <summary>
/// Narrator announcement raised on every HUD show (upstream <c>postAccessibilityAnnouncement</c>, medium priority):
/// a UIA notification event, so screen readers speak the volume although the HUD never takes focus.
/// </summary>
internal static class HudAnnouncer
{
    /// <summary>UIA activity id of HUD announcements (later ones replace pending ones).</summary>
    public const string ActivityId = "FineTuneHud";

    /// <summary>
    /// Raises <paramref name="text"/> from <paramref name="primary"/>'s automation peer, or from
    /// <paramref name="fallback"/> (an element that always has a peer, e.g. a TextBlock) when the primary has none.
    /// </summary>
    public static void Announce(UIElement primary, UIElement fallback, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            Microsoft.UI.Xaml.Automation.Peers.AutomationPeer? peer =
                Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.FromElement(primary)
                ?? Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(primary)
                ?? Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(fallback);
            peer?.RaiseNotificationEvent(
                Microsoft.UI.Xaml.Automation.Peers.AutomationNotificationKind.Other,
                Microsoft.UI.Xaml.Automation.Peers.AutomationNotificationProcessing.MostRecent,
                text,
                ActivityId);
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // No UIA client / peer torn down: announcements are best effort.
        }
    }
}

/// <summary>
/// Material 3 Expressive show / hide motion shared by the HUD windows: the surface fades with an effects spring
/// (fast-effects in, default-effects out) while the content springs in from 92 % scale (default-spatial, slight
/// overshoot) and settles back to 96 % on the way out. The surface itself never scales, so the rounded window region
/// is always fully covered. Instant when Windows "Animation effects" are off.
/// </summary>
internal sealed class HudTransition
{
    private const double EnterScale = 0.92;
    private const double ExitScale = 0.96;

    /// <summary>Upper bound of a hide animation; the window is hidden then even if no frame was rendered.</summary>
    private static readonly TimeSpan HideFallback = TimeSpan.FromMilliseconds(400);

    private readonly UIElement _surface;
    private readonly FrameworkElement _content;
    private readonly Action _hidden;
    private readonly M3SpringValue _opacity;
    private readonly M3SpringValue _scale;
    private readonly DispatcherQueueTimer? _fallback;

    /// <param name="surface">Element whose opacity fades (the HUD root).</param>
    /// <param name="content">Element that scales (the HUD content inside the surface).</param>
    /// <param name="hidden">Called on the UI thread once a hide animation finished (not after <see cref="SnapHidden"/>).</param>
    public HudTransition(UIElement surface, FrameworkElement content, Action hidden)
    {
        _surface = surface ?? throw new ArgumentNullException(nameof(surface));
        _content = content ?? throw new ArgumentNullException(nameof(content));
        _hidden = hidden ?? throw new ArgumentNullException(nameof(hidden));
        _opacity = new M3SpringValue(1, M3Motion.FastEffects, v => _surface.Opacity = Math.Clamp(v, 0, 1));
        _scale = new M3SpringValue(1, M3Motion.DefaultSpatial, ApplyScale);
        _opacity.Completed += OnOpacityCompleted;

        DispatcherQueue? queue = DispatcherQueue.GetForCurrentThread();
        if (queue is not null)
        {
            _fallback = queue.CreateTimer();
            _fallback.Interval = HideFallback;
            _fallback.IsRepeating = false;
            _fallback.Tick += (t, _) =>
            {
                t.Stop();
                if (IsHiding) FinishHide();
            };
        }
    }

    /// <summary>True while a hide animation runs (the window is still visible).</summary>
    public bool IsHiding { get; private set; }

    /// <summary>
    /// Enter: from transparent / 92 % when <paramref name="fromHidden"/>; otherwise cancels a running hide and springs
    /// back to fully visible (a visible HUD just updates its content).
    /// </summary>
    public void Show(bool fromHidden)
    {
        IsHiding = false;
        _fallback?.Stop();
        _opacity.Spec = M3Motion.FastEffects;
        _scale.Spec = M3Motion.DefaultSpatial;
        if (fromHidden && M3Motion.AnimationsEnabled)
        {
            _opacity.Snap(0);
            _scale.Snap(EnterScale);
        }
        _opacity.Target = 1;
        _scale.Target = 1;
    }

    /// <summary>Exit: fades out and calls the hidden callback when done (immediately when animations are off).</summary>
    public void Hide()
    {
        if (!M3Motion.AnimationsEnabled)
        {
            SnapHidden();
            IsHiding = true;
            FinishHide();
            return;
        }
        IsHiding = true;
        _opacity.Spec = M3Motion.DefaultEffects;
        _scale.Spec = M3Motion.DefaultEffects;
        _opacity.Target = 0;
        _scale.Target = ExitScale;
        if (!_opacity.IsAnimating)
        {
            FinishHide();
            return;
        }
        _fallback?.Start();
    }

    /// <summary>Fully visible, no animation (screenshots, hover rescue).</summary>
    public void SnapVisible()
    {
        IsHiding = false;
        _fallback?.Stop();
        _opacity.Snap(1);
        _scale.Snap(1);
    }

    /// <summary>Transparent, no animation and no hidden callback (immediate hide).</summary>
    public void SnapHidden()
    {
        IsHiding = false;
        _fallback?.Stop();
        _opacity.Snap(0);
        _scale.Snap(1);
    }

    private void OnOpacityCompleted(object? sender, EventArgs e)
    {
        if (IsHiding && _opacity.Target <= 0) FinishHide();
    }

    private void FinishHide()
    {
        if (!IsHiding) return;
        IsHiding = false;
        _fallback?.Stop();
        _hidden();
    }

    private void ApplyScale(double value)
    {
        float s = (float)value;
        _content.CenterPoint = new Vector3((float)(_content.ActualWidth / 2), (float)(_content.ActualHeight / 2), 0);
        _content.Scale = new Vector3(s, s, 1);
    }
}
