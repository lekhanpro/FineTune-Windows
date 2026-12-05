// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Interop;
using FineTune.Models;
using FineTune.Services;
using FineTune.ViewModels;
using FineTune.Views;
using Microsoft.UI.Dispatching;

namespace FineTune;

/// <summary>
/// Volume HUD controller (spec §5 <c>HUDWindowController</c>). Shows the Tahoe or Classic HUD
/// (<c>appSettings.hudStyle</c>) as a non-activating topmost tool window, auto-hides it after 1100 ms (paused while
/// the pointer hovers the interactive Tahoe HUD), and never shows it while the tray popup is open or a fullscreen
/// game / video / presentation is in the foreground. All public members may be called from any thread.
/// </summary>
public sealed class HudController : IDisposable
{
    private readonly AudioEngineCoordinator _coordinator;
    private readonly DispatcherQueue _queue;
    private readonly HudViewModel _viewModel;
    private readonly DispatcherQueueTimer _hideTimer;

    private TahoeHudWindow? _tahoe;
    private ClassicHudWindow? _classic;
    private IHudWindow? _current;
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

    /// <summary>True while a HUD is on screen.</summary>
    public bool IsVisible => _current is { IsShown: true, IsClosed: false };

    /// <summary>Style used for the next show (read from settings each time).</summary>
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
        Run(() => _viewModel.ShowDevice(uid, title, volume, muted));
    }

    /// <summary>Volume HUD for a device model.</summary>
    public void ShowDeviceVolume(AudioDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        string uid = device.Uid;
        string name = device.Name;
        double volume = device.Volume;
        bool muted = device.IsMuted;
        Run(() => _viewModel.ShowDevice(uid, name, volume, muted));
    }

    /// <summary>Per-app volume HUD (frontmostAppVolumeUp / Down).</summary>
    public void ShowAppVolume(VolumeHudEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        string? appId = e.AppId;
        string title = e.Title;
        double volume = e.Volume;
        bool muted = e.IsMuted;
        Run(() => _viewModel.ShowApp(appId, title, volume, muted, muteVariant: false));
    }

    /// <summary>Per-app volume HUD for an app model.</summary>
    public void ShowAppVolume(AudioApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        string appId = app.AppId;
        string title = app.DisplayName;
        double volume = app.Volume;
        bool muted = app.IsMuted;
        Run(() => _viewModel.ShowApp(appId, title, volume, muted, muteVariant: false));
    }

    /// <summary>Per-app mute HUD (frontmostAppMuteToggle).</summary>
    public void ShowAppMute(VolumeHudEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        string? appId = e.AppId;
        string title = e.Title;
        double volume = e.Volume;
        bool muted = e.IsMuted;
        Run(() => _viewModel.ShowApp(appId, title, volume, muted, muteVariant: true));
    }

    /// <summary>Per-app mute HUD for an app model.</summary>
    public void ShowAppMute(AudioApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        string appId = app.AppId;
        string title = app.DisplayName;
        double volume = app.Volume;
        bool muted = app.IsMuted;
        Run(() => _viewModel.ShowApp(appId, title, volume, muted, muteVariant: true));
    }

    /// <summary>"Not controlled / not playing audio" feedback for the frontmost app.</summary>
    public void ShowNoControllableApp(string appName)
    {
        string title = appName ?? string.Empty;
        Run(() => _viewModel.ShowNoControllableApp(null, title));
    }

    /// <summary>"Not controlled / not playing audio" feedback from a coordinator request.</summary>
    public void ShowNoControllableApp(VolumeHudEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        string? appId = e.AppId;
        string title = e.Title;
        Run(() => _viewModel.ShowNoControllableApp(appId, title));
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
            _tahoe.CloseHud();
            _tahoe = null;
        }
        if (_classic is not null)
        {
            _classic.CloseHud();
            _classic = null;
        }
        _current = null;
    }

    // ------------------------------------------------------------------ core

    /// <summary>Loads the view model (UI thread) and shows the HUD unless suppressed.</summary>
    private void Run(Action load)
    {
        if (_disposed) return;
        if (_queue.HasThreadAccess)
        {
            ShowCore(load);
        }
        else
        {
            _queue.TryEnqueue(() => ShowCore(load));
        }
    }

    private void ShowCore(Action load)
    {
        if (_disposed) return;
        if (IsSuppressed())
        {
            // The popup (or a fullscreen app) owns the screen: drop the HUD, including one that is still up.
            HideCore(animate: false);
            return;
        }

        load();

        var settings = _coordinator.Settings.AppSettings;
        IHudWindow window = GetWindow(settings.HudStyle);
        if (_current is not null && !ReferenceEquals(_current, window))
        {
            _current.HideHud(animate: false); // style switched while visible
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

    private bool IsSuppressed()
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
        return Win32.IsFullscreenAppActive(popupHwnd);
    }

    private IHudWindow GetWindow(HudStyle style)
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
            _tahoe = new TahoeHudWindow(_viewModel);
            _tahoe.HoverChanged += OnHoverChanged;
        }
        return _tahoe;
    }

    private void DropWindow(IHudWindow window)
    {
        if (_tahoe is not null && ReferenceEquals(window, _tahoe))
        {
            _tahoe.HoverChanged -= OnHoverChanged;
            _tahoe = null;
        }
        else if (ReferenceEquals(window, _classic))
        {
            _classic = null;
        }
        if (ReferenceEquals(window, _current)) _current = null;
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
