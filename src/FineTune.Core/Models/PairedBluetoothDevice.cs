// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using CommunityToolkit.Mvvm.ComponentModel;

namespace FineTune.Models;

/// <summary>A paired Bluetooth audio device (shown under "PAIRED" in Edit Mode when disconnected).</summary>
public sealed class PairedBluetoothDevice : ObservableObject
{
    private string _name;
    private bool _isConnected;
    private bool _isConnecting;
    private string? _errorMessage;

    public PairedBluetoothDevice(string id, string name)
    {
        Id = id;
        _name = name;
    }

    /// <summary>Windows.Devices.Enumeration device id.</summary>
    public string Id { get; }

    public string Name { get => _name; set => SetProperty(ref _name, value); }
    public bool IsConnected { get => _isConnected; set => SetProperty(ref _isConnected, value); }
    public bool IsConnecting { get => _isConnecting; set => SetProperty(ref _isConnecting, value); }

    /// <summary>Inline error (e.g. "Couldn't connect"); cleared when a new attempt starts.</summary>
    public string? ErrorMessage { get => _errorMessage; set => SetProperty(ref _errorMessage, value); }

    /// <summary>Bluetooth class-of-device / service hint ("Headphones", "Headset", "Speaker").</summary>
    public string? Kind { get; init; }
}
