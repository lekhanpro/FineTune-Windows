// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;

namespace FineTune.Services;

/// <summary>
/// A lower-priority device just connected. If Windows / the driver switches the default to it before
/// <see cref="Deadline"/> (2.0 s wired, 5.0 s Bluetooth) FineTune overrides back to the confirmed default.
/// </summary>
public sealed record PendingAutoSwitch(DataFlow Flow, string DeviceUid, DateTimeOffset StartedAt, DateTimeOffset Deadline)
{
    public bool IsActive(DateTimeOffset now) => now <= Deadline;
}

/// <summary>Token for a default-device change FineTune itself requested.</summary>
public sealed record EchoToken(DataFlow Flow, string DeviceUid, DateTimeOffset RecordedAt, DateTimeOffset ExpiresAt, bool IsAutomatic);

/// <summary>
/// Remembers default-device changes FineTune requested so the resulting OS notifications (one per role:
/// console / multimedia / communications) are recognised as echoes rather than user or driver changes.
/// Tokens are not consumed on match; they expire after the window.
/// </summary>
public sealed class EchoTracker
{
    private readonly TimeSpan _window;
    private readonly List<EchoToken> _tokens = new();

    public EchoTracker(TimeSpan window) => _window = window;

    public TimeSpan Window => _window;

    public void Record(DataFlow flow, string uid, DateTimeOffset now, bool isAutomatic)
    {
        Prune(now);
        _tokens.RemoveAll(t => t.Flow == flow && string.Equals(t.DeviceUid, uid, StringComparison.OrdinalIgnoreCase));
        _tokens.Add(new EchoToken(flow, uid, now, now + _window, isAutomatic));
    }

    public bool TryMatch(DataFlow flow, string uid, DateTimeOffset now, out EchoToken? token)
    {
        Prune(now);
        token = _tokens.LastOrDefault(t => t.Flow == flow && string.Equals(t.DeviceUid, uid, StringComparison.OrdinalIgnoreCase));
        return token is not null;
    }

    public bool IsEcho(DataFlow flow, string uid, DateTimeOffset now) => TryMatch(flow, uid, now, out _);

    public void Clear(DataFlow? flow = null)
    {
        if (flow is null) _tokens.Clear();
        else _tokens.RemoveAll(t => t.Flow == flow.Value);
    }

    public int ActiveCount(DateTimeOffset now)
    {
        Prune(now);
        return _tokens.Count;
    }

    private void Prune(DateTimeOffset now) => _tokens.RemoveAll(t => t.ExpiresAt < now);
}

/// <summary>Raised when an output device disconnects (only when settings.appSettings.showDeviceDisconnectAlerts).</summary>
public sealed class DeviceDisconnectedEventArgs : EventArgs
{
    public DeviceDisconnectedEventArgs(DataFlow flow, string deviceUid, string deviceName, string? fallbackDeviceUid, string? fallbackDeviceName, int affectedAppCount)
    {
        Flow = flow;
        DeviceUid = deviceUid;
        DeviceName = deviceName;
        FallbackDeviceUid = fallbackDeviceUid;
        FallbackDeviceName = fallbackDeviceName;
        AffectedAppCount = affectedAppCount;
    }

    public DataFlow Flow { get; }
    public string DeviceUid { get; }
    public string DeviceName { get; }
    public string? FallbackDeviceUid { get; }
    public string? FallbackDeviceName { get; }
    public int AffectedAppCount { get; }
}

/// <summary>Raised whenever the confirmed default device changes (tray icon device flash).</summary>
public sealed class DefaultDeviceChangedEventArgs : EventArgs
{
    public DefaultDeviceChangedEventArgs(DataFlow flow, string deviceUid, bool isAutomatic)
    {
        Flow = flow;
        DeviceUid = deviceUid;
        IsAutomatic = isAutomatic;
    }

    public DataFlow Flow { get; }
    public string DeviceUid { get; }
    /// <summary>True for FineTune-initiated priority / fallback / lock switches; false for user choices.</summary>
    public bool IsAutomatic { get; }
}

public enum VolumeHudKind
{
    /// <summary>Default output device volume (media keys).</summary>
    DeviceVolume,
    /// <summary>Per-app volume / mute (global hotkeys).</summary>
    AppVolume,
    /// <summary>"Not controlled / not playing audio" feedback.</summary>
    NoControllableApp,
}

/// <summary>Request to show the Tahoe / Classic HUD.</summary>
public sealed class VolumeHudEventArgs : EventArgs
{
    public VolumeHudEventArgs(VolumeHudKind kind, string title, double volume, bool isMuted)
    {
        Kind = kind;
        Title = title;
        Volume = volume;
        IsMuted = isMuted;
    }

    public VolumeHudKind Kind { get; }
    /// <summary>Device or app display name.</summary>
    public string Title { get; }
    /// <summary>0..1 (device scalar or app slider).</summary>
    public double Volume { get; }
    public bool IsMuted { get; }
    public string? DeviceUid { get; init; }
    public string? AppId { get; init; }
    public VolumeTier? Tier { get; init; }
    public DeviceTransport? Transport { get; init; }
    public int Percent => VolumeMapping.ToPercent(Volume);
    /// <summary>0 = muted/zero, 1..3 = wave count (0 / 1..33 / 34..66 / 67..100).</summary>
    public int SpeakerLevel => HudStyleExtensions.SpeakerLevel(Volume, IsMuted);
}

/// <summary>App-volume operations used by <see cref="UrlHandler"/> (implemented by AudioEngineCoordinator).</summary>
public interface IAppVolumeController
{
    /// <summary>Canonical id for a user-supplied id (case-insensitive; "spotify" → "spotify.exe" when known;
    /// display names accepted). Unknown ids are normalized so inactive apps can be pre-configured.</summary>
    string ResolveAppId(string requested);

    IReadOnlyCollection<string> KnownAppIds { get; }

    VolumeState GetAppVolumeState(string appId);

    void SetAppVolume(string appId, double sliderVolume);

    void SetAppMuted(string appId, bool muted);

    /// <summary>deviceUidOrName: endpoint id or name (case-insensitive); "default"/"system" = follow default.
    /// Returns false when no such output device exists.</summary>
    bool TrySetAppOutputDevice(string appId, string deviceUidOrName);
}
