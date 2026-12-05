// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FineTune.Components;

/// <summary>
/// A paired but disconnected Bluetooth audio device in the Edit Mode "PAIRED" section (spec §4/§6): device badge,
/// name, inline error and a <c>Connect</c> button that turns into a spinner while connecting (12 s timeout handled by
/// <c>IBluetoothDeviceMonitor.ConnectAsync</c>).
/// </summary>
public sealed partial class PairedDeviceRow : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(PairedDeviceRowViewModel), typeof(PairedDeviceRow), new PropertyMetadata(null));

    public PairedDeviceRow()
    {
        InitializeComponent();
    }

    /// <summary>The paired device row view model.</summary>
    public PairedDeviceRowViewModel? ViewModel
    {
        get => (PairedDeviceRowViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    /// <summary>x:Bind helper: accessible name of the Connect button.</summary>
    public static string ConnectAutomationName(string? deviceName) =>
        string.IsNullOrEmpty(deviceName) ? "Connect" : "Connect " + deviceName;
}
