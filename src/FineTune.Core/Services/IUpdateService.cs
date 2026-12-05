// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;

namespace FineTune.Services;

/// <summary>
/// Update backend (implemented in the App by VelopackUpdateService: Velopack UpdateManager +
/// GithubSource("https://github.com/lekhanpro/FineTune-Windows")). Fakeable for tests.
/// </summary>
public interface IUpdateService
{
    /// <summary>Version of the running app ("1.0.0").</summary>
    string CurrentVersion { get; }

    /// <summary>False for portable / development builds that were not installed by Velopack.</summary>
    bool IsUpdateSupported { get; }

    /// <summary>Queries the release feed. Never throws for network errors (returns Failed).</summary>
    Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default);

    /// <summary>Downloads the update package; <paramref name="progress"/> receives 0..100.</summary>
    Task DownloadUpdateAsync(UpdateInfo update, IProgress<int>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>Applies a downloaded update and restarts the app (does not return on success).</summary>
    void ApplyUpdateAndRestart(UpdateInfo update);

    /// <summary>Applies a downloaded update when the app exits normally.</summary>
    void ApplyUpdateOnExit(UpdateInfo update);
}

/// <summary>Settings → General "Launch at Login" (HKCU\Software\Microsoft\Windows\CurrentVersion\Run).</summary>
public interface ILaunchAtLoginService
{
    bool IsEnabled { get; }

    /// <summary>Returns false when the registry could not be written.</summary>
    bool SetEnabled(bool enabled);
}

/// <summary>Windows toast notifications (AppNotificationManager in the App).</summary>
public interface INotificationService
{
    /// <summary>"Headphones disconnected — switched to Speakers · 3 apps moved".</summary>
    void ShowDeviceDisconnected(DeviceDisconnectedEventArgs args);

    void Show(string title, string message);
}

/// <summary>Paired Bluetooth audio devices for the Edit Mode "PAIRED" section.</summary>
public interface IBluetoothDeviceMonitor : IDisposable
{
    /// <summary>Paired audio devices that are currently NOT connected (mutated on the UI thread).</summary>
    System.Collections.ObjectModel.ObservableCollection<PairedBluetoothDevice> PairedDevices { get; }

    /// <summary>False when the Bluetooth radio is off or absent ("Turn on Bluetooth to connect devices").</summary>
    bool IsBluetoothAvailable { get; }

    event EventHandler? AvailabilityChanged;

    /// <summary>Starts watching (idempotent).</summary>
    void Start();

    Task RefreshAsync();

    /// <summary>Connects with a 12 s timeout; sets IsConnecting / ErrorMessage on the device. Returns success.</summary>
    Task<bool> ConnectAsync(PairedBluetoothDevice device, CancellationToken cancellationToken = default);
}

public static class BluetoothDefaults
{
    /// <summary>Connect button timeout before the inline error state is shown.</summary>
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(12);

    /// <summary>Inline error text shown on a paired row after a failed / timed-out connect.</summary>
    public const string ConnectFailedMessage = "Couldn't connect";
}
