// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;

namespace FineTune.Services;

/// <summary>Media keys (default output device volume) and global shortcut actions (target app volume).</summary>
public sealed partial class AudioEngineCoordinator
{
    /// <summary>
    /// Handles a swallowed VK_VOLUME_* key: steps the default output device by the configured
    /// VolumeHotkeyStep (auto-unmute on Up, auto-mute at ≤ 0.001) and raises <see cref="VolumeHudRequested"/>.
    /// Hardware / DDC scalars are stepped linearly (no x² — Windows already tapers them).
    /// </summary>
    public VolumeHudEventArgs? HandleMediaKey(MediaKey key, bool isRepeat = false)
    {
        var device = DefaultOutputDevice;
        if (device is null) return null;
        var before = new VolumeState(device.Volume, device.IsMuted);
        var after = key switch
        {
            MediaKey.VolumeUp => before.Stepped(+1, VolumeStep),
            MediaKey.VolumeDown => before.Stepped(-1, VolumeStep),
            _ => before.WithMuteToggled(),
        };
        if (key == MediaKey.VolumeMute && isRepeat) after = before; // holding mute must not flicker
        ApplyDeviceVolumeState(device, before, after);

        if (PlayVolumeFeedbackSound && key != MediaKey.VolumeMute && !after.Muted)
        {
            _engine.PlayVolumeFeedback((float)device.Volume);
        }

        var hud = new VolumeHudEventArgs(VolumeHudKind.DeviceVolume, device.Name, device.Volume, device.IsMuted)
        {
            DeviceUid = device.Uid,
            Tier = device.EffectiveVolumeTier,
            Transport = device.Transport,
        };
        VolumeHudRequested?.Invoke(this, hud);
        return hud;
    }

    /// <summary>
    /// Executes a global shortcut. togglePopup raises <see cref="TogglePopupRequested"/>; the app actions resolve
    /// the target via <see cref="TargetAppResolver"/> and raise <see cref="VolumeHudRequested"/>
    /// (NoControllableApp when nothing audible). Key-repeat calls for non-repeatable actions are ignored.
    /// </summary>
    public VolumeHudEventArgs? ExecuteShortcut(ShortcutAction action, bool isRepeat = false)
    {
        if (isRepeat && !action.SupportsKeyRepeat()) return null;
        if (action == ShortcutAction.TogglePopup)
        {
            TogglePopupRequested?.Invoke(this, EventArgs.Empty);
            return null;
        }

        var resolution = _targetResolver.Resolve(Apps);
        VolumeHudEventArgs hud;
        if (resolution.App is null)
        {
            string title = resolution.Foreground?.DisplayName
                ?? (resolution.Foreground?.AppId is string fid ? AppIdentity.DisplayNameFromId(fid) : "No app");
            hud = new VolumeHudEventArgs(VolumeHudKind.NoControllableApp, title, 0, false)
            {
                AppId = resolution.Foreground?.AppId,
            };
            VolumeHudRequested?.Invoke(this, hud);
            return hud;
        }

        var app = resolution.App;
        var before = app.VolumeState;
        var after = action switch
        {
            ShortcutAction.FrontmostAppVolumeUp => before.Stepped(+1, VolumeStep),
            ShortcutAction.FrontmostAppVolumeDown => before.Stepped(-1, VolumeStep),
            _ => before.WithMuteToggled(),
        };
        ApplyAppVolumeState(app.AppId, before, after);

        hud = new VolumeHudEventArgs(VolumeHudKind.AppVolume, app.DisplayName, app.Volume, app.IsMuted)
        {
            AppId = app.AppId,
        };
        VolumeHudRequested?.Invoke(this, hud);
        return hud;
    }
}
