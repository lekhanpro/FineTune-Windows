// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FineTune.DesignSystem;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.ViewModels;

/// <summary>
/// A paired but disconnected Bluetooth audio device in the Edit Mode "PAIRED" section (spec §4/§6): Connect button,
/// spinner while connecting (12 s timeout in <see cref="IBluetoothDeviceMonitor.ConnectAsync"/>), inline error.
/// </summary>
public sealed partial class PairedDeviceRowViewModel : ObservableObject
{
    private readonly IBluetoothDeviceMonitor _monitor;
    private bool _attached;

    public PairedDeviceRowViewModel(PairedBluetoothDevice device, IBluetoothDeviceMonitor monitor)
    {
        Device = device ?? throw new ArgumentNullException(nameof(device));
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        Device.PropertyChanged += OnDevicePropertyChanged;
        _attached = true;
    }

    public PairedBluetoothDevice Device { get; }

    public string Id => Device.Id;

    public string Name => Device.Name;

    /// <summary>Headphone / headset glyph from the device kind, Bluetooth otherwise.</summary>
    public string Glyph
    {
        get
        {
            string kind = Device.Kind ?? string.Empty;
            if (kind.Contains("headset", StringComparison.OrdinalIgnoreCase) || kind.Contains("hands", StringComparison.OrdinalIgnoreCase)) return Glyphs.Headset;
            if (kind.Contains("headphone", StringComparison.OrdinalIgnoreCase) || kind.Contains("a2dp", StringComparison.OrdinalIgnoreCase)) return Glyphs.Headphone;
            if (kind.Contains("speaker", StringComparison.OrdinalIgnoreCase)) return Glyphs.Speakers;
            return Glyphs.Bluetooth;
        }
    }

    public bool IsConnecting => Device.IsConnecting;

    public string? ErrorMessage => Device.ErrorMessage;

    public bool HasError => !string.IsNullOrEmpty(Device.ErrorMessage);

    public bool CanConnect => !Device.IsConnecting && !Device.IsConnected;

    public string ConnectText => "Connect";

    [RelayCommand(CanExecute = nameof(CanConnect))]
    private async Task ConnectAsync()
    {
        try
        {
            await _monitor.ConnectAsync(Device).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Popup closed / shutdown: the monitor resets IsConnecting.
        }
    }

    public void Detach()
    {
        if (!_attached) return;
        _attached = false;
        Device.PropertyChanged -= OnDevicePropertyChanged;
    }

    private void OnDevicePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PairedBluetoothDevice.Name):
                OnPropertyChanged(nameof(Name));
                break;
            case nameof(PairedBluetoothDevice.Kind):
                OnPropertyChanged(nameof(Glyph));
                break;
            case nameof(PairedBluetoothDevice.IsConnecting):
            case nameof(PairedBluetoothDevice.IsConnected):
                OnPropertyChanged(nameof(IsConnecting));
                OnPropertyChanged(nameof(CanConnect));
                ConnectCommand.NotifyCanExecuteChanged();
                break;
            case nameof(PairedBluetoothDevice.ErrorMessage):
                OnPropertyChanged(nameof(ErrorMessage));
                OnPropertyChanged(nameof(HasError));
                break;
        }
    }
}
