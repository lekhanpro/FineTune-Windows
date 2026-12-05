// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;
using FineTune.Services;

namespace FineTune;

/// <summary>
/// Routes volume key input to the HUD and the tray icon (spec §5 "Media Keys &amp; On-Screen Volume HUD" and
/// "Global Shortcuts"):
/// <list type="bullet">
/// <item>Swallowed VK_VOLUME_* keys arrive from the engine's WH_KEYBOARD_LL hook; <see cref="AudioEngineCoordinator"/>
///   steps the default output device and raises <see cref="AudioEngineCoordinator.VolumeHudRequested"/>
///   (<see cref="VolumeHudKind.DeviceVolume"/>) → <see cref="HudController.ShowDeviceVolume"/> + 1.5 s tray device flash.</item>
/// <item>Global hotkeys (<see cref="ShortcutsRegistry.ActionInvoked"/>, raised on the UI thread by
///   <see cref="GlobalHotkeyService"/> incl. 450 / 60 ms key-repeat) are executed here through
///   <see cref="AudioEngineCoordinator.ExecuteShortcut"/>; the resulting HUD request is shown as app volume,
///   app mute (for <see cref="ShortcutAction.FrontmostAppMuteToggle"/>) or "No controllable app".</item>
/// </list>
/// The HUD controller itself suppresses the HUD while the tray popup is open or a fullscreen app is active.
/// Create, use and dispose on the UI thread.
/// </summary>
public sealed class MediaKeyRouter : IDisposable
{
    private readonly AudioEngineCoordinator _coordinator;
    private readonly ShortcutsRegistry _shortcuts;
    private readonly HudController _hud;
    private readonly TrayIconCoordinator? _tray;
    private ShortcutAction? _executingAction;
    private bool _started;
    private bool _disposed;

    public MediaKeyRouter(AudioEngineCoordinator coordinator, ShortcutsRegistry shortcuts, HudController hud, TrayIconCoordinator? tray)
    {
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _shortcuts = shortcuts ?? throw new ArgumentNullException(nameof(shortcuts));
        _hud = hud ?? throw new ArgumentNullException(nameof(hud));
        _tray = tray;
    }

    /// <summary>Raised for a HUD request that was routed (diagnostics / tests).</summary>
    public event EventHandler<VolumeHudEventArgs>? Routed;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started) return;
        _started = true;
        _coordinator.VolumeHudRequested += OnVolumeHudRequested;
        _shortcuts.ActionInvoked += OnShortcutInvoked;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (!_started) return;
        _coordinator.VolumeHudRequested -= OnVolumeHudRequested;
        _shortcuts.ActionInvoked -= OnShortcutInvoked;
    }

    private void OnShortcutInvoked(object? sender, ShortcutInvokedEventArgs e)
    {
        if (_disposed) return;
        var previous = _executingAction;
        _executingAction = e.Action;
        try
        {
            // togglePopup raises coord.TogglePopupRequested (handled by the App); app actions raise VolumeHudRequested
            // synchronously, which OnVolumeHudRequested classifies with _executingAction.
            _coordinator.ExecuteShortcut(e.Action, e.IsRepeat);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or ObjectDisposedException)
        {
            Program.Log("Shortcut " + e.Action + " failed: " + ex.Message);
        }
        finally
        {
            _executingAction = previous;
        }
    }

    private void OnVolumeHudRequested(object? sender, VolumeHudEventArgs e)
    {
        if (_disposed) return;
        switch (e.Kind)
        {
            case VolumeHudKind.DeviceVolume:
                _tray?.FlashDevice();
                _hud.ShowDeviceVolume(e);
                break;
            case VolumeHudKind.AppVolume when _executingAction == ShortcutAction.FrontmostAppMuteToggle:
                _hud.ShowAppMute(e);
                break;
            case VolumeHudKind.AppVolume:
                _hud.ShowAppVolume(e);
                break;
            case VolumeHudKind.NoControllableApp:
                _hud.ShowNoControllableApp(e);
                break;
        }
        Routed?.Invoke(this, e);
    }
}
