// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using FineTune.Interop;
using FineTune.Models;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

namespace FineTune.Services;

/// <summary>
/// Paired Bluetooth audio devices (A2DP / HFP — Class-of-Device major "Audio/Video" or the Audio service bit) via
/// WinRT Windows.Devices.Enumeration association-endpoint watcher. <see cref="PairedDevices"/> lists the paired
/// devices that are currently disconnected (Edit Mode "PAIRED" section). <see cref="ConnectAsync"/> asks the
/// Bluetooth audio driver to reconnect (KSPROPERTY_ONESHOT_RECONNECT, same as Windows Settings → Connect) and
/// waits up to 12 s for the connection, otherwise sets the inline error state.
/// Collection / model mutations happen on the UI thread through <see cref="IDispatcher"/>.
/// </summary>
public sealed class BluetoothDeviceMonitor : IBluetoothDeviceMonitor
{
    private const string IsConnectedProperty = "System.Devices.Aep.IsConnected";
    private const string ContainerIdProperty = "System.Devices.Aep.ContainerId";
    private const string CodMajorProperty = "System.Devices.Aep.Bluetooth.Cod.Major";
    private const string CodMinorProperty = "System.Devices.Aep.Bluetooth.Cod.Minor";
    private const string CodAudioServiceProperty = "System.Devices.Aep.Bluetooth.Cod.Services.Audio";
    private const int CodMajorComputer = 1;
    private const int CodMajorPhone = 2;
    private const int CodMajorAudioVideo = 4;

    private static readonly string[] RequestedProperties =
    {
        IsConnectedProperty, ContainerIdProperty, CodMajorProperty, CodMinorProperty, CodAudioServiceProperty,
    };

    private readonly IDispatcher _dispatcher;
    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TaskCompletionSource<bool>> _connectWaiters = new(StringComparer.OrdinalIgnoreCase);
    private DeviceWatcher? _watcher;
    private Radio? _radio;
    private bool _isBluetoothAvailable;
    private bool _disposed;

    public BluetoothDeviceMonitor(IDispatcher dispatcher)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
    }

    public ObservableCollection<PairedBluetoothDevice> PairedDevices { get; } = new();

    public bool IsBluetoothAvailable => _isBluetoothAvailable;

    public event EventHandler? AvailabilityChanged;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_watcher is not null) return;
        string selector = BluetoothDevice.GetDeviceSelectorFromPairingState(true);
        _watcher = DeviceInformation.CreateWatcher(selector, RequestedProperties, DeviceInformationKind.AssociationEndpoint);
        _watcher.Added += OnAdded;
        _watcher.Updated += OnUpdated;
        _watcher.Removed += OnRemoved;
        _watcher.Start();
        _ = InitializeRadioAsync();
    }

    public async Task RefreshAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await UpdateRadioStateAsync().ConfigureAwait(false);
        DeviceInformationCollection all;
        try
        {
            all = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true), RequestedProperties, DeviceInformationKind.AssociationEndpoint);
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException)
        {
            return;
        }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var info in all)
        {
            seen.Add(info.Id);
            Upsert(info.Id, info.Name, info.Properties);
        }
        List<string> gone;
        lock (_gate) gone = _entries.Keys.Where(k => !seen.Contains(k)).ToList();
        foreach (var id in gone) Remove(id);
    }

    public async Task<bool> ConnectAsync(PairedBluetoothDevice device, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        ObjectDisposedException.ThrowIf(_disposed, this);
        Entry? entry;
        lock (_gate) _entries.TryGetValue(device.Id, out entry);
        if (entry is null) return false;

        device.ErrorMessage = null;
        device.IsConnecting = true;
        var waiter = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate) _connectWaiters[device.Id] = waiter;
        try
        {
            if (!_isBluetoothAvailable)
            {
                device.ErrorMessage = "Turn on Bluetooth to connect devices";
                return false;
            }
            Guid container = entry.ContainerId;
            int requested = container == Guid.Empty ? 0 : await Task.Run(() => SafeReconnect(container), cancellationToken).ConfigureAwait(false);
            if (requested == 0)
            {
                // No audio endpoint known for the container yet: opening the device forces a baseband connection.
                await TouchDeviceAsync(device.Id).ConfigureAwait(false);
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(BluetoothDefaults.ConnectTimeout);
            var completed = await Task.WhenAny(waiter.Task, Task.Delay(Timeout.InfiniteTimeSpan, timeout.Token)).ConfigureAwait(false);
            bool ok = completed == waiter.Task && waiter.Task.Result;
            if (!ok) _dispatcher.Post(() => device.ErrorMessage = BluetoothDefaults.ConnectFailedMessage);
            return ok;
        }
        catch (OperationCanceledException)
        {
            _dispatcher.Post(() => device.ErrorMessage = BluetoothDefaults.ConnectFailedMessage);
            return false;
        }
        finally
        {
            lock (_gate) _connectWaiters.Remove(device.Id);
            _dispatcher.Post(() => device.IsConnecting = false);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_watcher is not null)
        {
            _watcher.Added -= OnAdded;
            _watcher.Updated -= OnUpdated;
            _watcher.Removed -= OnRemoved;
            if (_watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
            {
                try { _watcher.Stop(); }
                catch (Exception ex) when (ex is COMException or InvalidOperationException) { /* already stopping */ }
            }
            _watcher = null;
        }
        if (_radio is not null)
        {
            _radio.StateChanged -= OnRadioStateChanged;
            _radio = null;
        }
        lock (_gate)
        {
            foreach (var w in _connectWaiters.Values) w.TrySetResult(false);
            _connectWaiters.Clear();
        }
    }

    // ------------------------------------------------------------------ watcher

    private void OnAdded(DeviceWatcher sender, DeviceInformation info) => Upsert(info.Id, info.Name, info.Properties);

    private void OnUpdated(DeviceWatcher sender, DeviceInformationUpdate update)
    {
        Entry? entry;
        lock (_gate) _entries.TryGetValue(update.Id, out entry);
        if (entry is null) return;
        var props = new Dictionary<string, object?>(entry.Properties, StringComparer.OrdinalIgnoreCase);
        foreach (var kv in update.Properties) props[kv.Key] = kv.Value;
        Upsert(update.Id, entry.Name, props);
    }

    private void OnRemoved(DeviceWatcher sender, DeviceInformationUpdate update) => Remove(update.Id);

    private void Upsert(string id, string name, IReadOnlyDictionary<string, object?> properties)
    {
        var props = new Dictionary<string, object?>(properties, StringComparer.OrdinalIgnoreCase);
        bool isAudio = IsAudioDevice(props);
        bool connected = props.TryGetValue(IsConnectedProperty, out var c) && c is bool b && b;
        Guid container = props.TryGetValue(ContainerIdProperty, out var g) && g is Guid guid ? guid : Guid.Empty;
        string kind = KindFromMinor(props.TryGetValue(CodMinorProperty, out var minor) ? minor : null);
        string displayName = string.IsNullOrWhiteSpace(name) ? "Bluetooth device" : name;

        var entry = new Entry(id, displayName, container, connected, isAudio, kind, props);
        TaskCompletionSource<bool>? waiter = null;
        lock (_gate)
        {
            _entries[id] = entry;
            if (connected) _connectWaiters.TryGetValue(id, out waiter);
        }
        waiter?.TrySetResult(true);

        _dispatcher.Post(() =>
        {
            if (_disposed) return;
            var existing = PairedDevices.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));
            bool show = isAudio && !connected;
            if (show)
            {
                if (existing is null)
                {
                    var model = new PairedBluetoothDevice(id, displayName) { Kind = kind };
                    InsertSorted(model);
                }
                else
                {
                    existing.Name = displayName;
                    existing.IsConnected = false;
                }
            }
            else if (existing is not null)
            {
                existing.IsConnected = connected;
                if (!existing.IsConnecting) PairedDevices.Remove(existing);
                else if (connected) PairedDevices.Remove(existing);
            }
        });
    }

    private void Remove(string id)
    {
        lock (_gate) _entries.Remove(id);
        _dispatcher.Post(() =>
        {
            var existing = PairedDevices.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));
            if (existing is not null) PairedDevices.Remove(existing);
        });
    }

    private void InsertSorted(PairedBluetoothDevice model)
    {
        int i = 0;
        while (i < PairedDevices.Count && string.Compare(PairedDevices[i].Name, model.Name, StringComparison.CurrentCultureIgnoreCase) <= 0) i++;
        PairedDevices.Insert(i, model);
    }

    private static bool IsAudioDevice(IReadOnlyDictionary<string, object?> props)
    {
        int major = -1;
        if (props.TryGetValue(CodMajorProperty, out var m))
        {
            major = m switch
            {
                byte by => by,
                ushort us => us,
                uint ui => (int)ui,
                int i => i,
                _ => -1,
            };
        }
        if (major == CodMajorAudioVideo) return true;
        // Phones and computers advertise the Audio service bit too; they are not output devices.
        if (major is CodMajorComputer or CodMajorPhone) return false;
        return props.TryGetValue(CodAudioServiceProperty, out var a) && a is bool audio && audio;
    }

    /// <summary>Bluetooth Audio/Video minor device class → row label.</summary>
    private static string KindFromMinor(object? minor)
    {
        int value = minor switch
        {
            byte by => by,
            ushort us => us,
            uint ui => (int)ui,
            int i => i,
            _ => -1,
        };
        return value switch
        {
            1 or 2 => "Headset",
            5 => "Speaker",
            6 => "Headphones",
            7 => "Portable Audio",
            8 => "Car Audio",
            10 => "HiFi Audio",
            _ => "Audio",
        };
    }

    // ------------------------------------------------------------------ radio state

    private async Task InitializeRadioAsync()
    {
        try
        {
            var access = await Radio.RequestAccessAsync();
            if (access != RadioAccessStatus.Allowed)
            {
                SetAvailability(true); // cannot observe the radio: assume available, connect attempts will report errors
                return;
            }
            var radios = await Radio.GetRadiosAsync();
            var bt = radios.FirstOrDefault(r => r.Kind == RadioKind.Bluetooth);
            if (bt is null)
            {
                SetAvailability(false);
                return;
            }
            _radio = bt;
            bt.StateChanged += OnRadioStateChanged;
            SetAvailability(bt.State == RadioState.On);
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            SetAvailability(true);
        }
    }

    private async Task UpdateRadioStateAsync()
    {
        if (_radio is null)
        {
            await InitializeRadioAsync().ConfigureAwait(false);
            return;
        }
        SetAvailability(_radio.State == RadioState.On);
    }

    private void OnRadioStateChanged(Radio sender, object args) => SetAvailability(sender.State == RadioState.On);

    private void SetAvailability(bool available)
    {
        _dispatcher.Post(() =>
        {
            if (_isBluetoothAvailable == available) return;
            _isBluetoothAvailable = available;
            AvailabilityChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    // ------------------------------------------------------------------ connect helpers

    private static int SafeReconnect(Guid container)
    {
        try
        {
            return CoreAudioInterop.RequestBluetoothReconnect(container);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static async Task TouchDeviceAsync(string associationEndpointId)
    {
        try
        {
            using var device = await BluetoothDevice.FromIdAsync(associationEndpointId);
            if (device is null) return;
            await device.GetRfcommServicesAsync(BluetoothCacheMode.Uncached);
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or ArgumentException)
        {
            // The timeout path reports the failure to the user.
        }
    }

    private sealed record Entry(string Id, string Name, Guid ContainerId, bool IsConnected, bool IsAudio, string Kind,
        IReadOnlyDictionary<string, object?> Properties);
}
