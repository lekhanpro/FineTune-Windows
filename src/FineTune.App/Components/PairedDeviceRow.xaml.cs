// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using FineTune.DesignSystem;
using FineTune.Material;
using FineTune.Material.ColorScience;
using FineTune.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FineTune.Components;

/// <summary>
/// A paired but disconnected Bluetooth audio device in the Edit Mode "PAIRED" section (upstream <c>PairedDeviceRow</c>),
/// Material 3: icon badge (50 % while connecting), name (<c>OnSurfaceVariant</c> while connecting), an inline one-line
/// warning + error message between the name and the button (full text in the tooltip; hidden again after 4 s), and an
/// outlined "Connect" button that turns into an M3 loading indicator ("Connecting") while the 12 s connect attempt
/// runs (<c>IBluetoothDeviceMonitor.ConnectAsync</c>). Hover / focus-within tint the row with
/// <c>SurfaceContainerHigh</c>.
/// </summary>
public sealed partial class PairedDeviceRow : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(PairedDeviceRowViewModel), typeof(PairedDeviceRow), new PropertyMetadata(null, OnViewModelChanged));

    /// <summary>How long an error stays visible (upstream 4 s).</summary>
    public static readonly TimeSpan ErrorLifetime = TimeSpan.FromSeconds(4);

    private PairedDeviceRowViewModel? _subscribed;
    private DispatcherQueueTimer? _errorTimer;
    private string? _dismissedError;
    private bool _hover;

    public PairedDeviceRow()
    {
        InitializeComponent();
        ErrorIcon.Glyph = M3Glyphs.Warning;
        RowBorder.PointerEntered += (_, _) =>
        {
            _hover = true;
            UpdateRowBackground();
        };
        RowBorder.PointerExited += (_, _) =>
        {
            _hover = false;
            UpdateRowBackground();
        };
        GotFocus += (_, _) => UpdateRowBackground();
        LostFocus += (_, _) => UpdateRowBackground();
        ActualThemeChanged += (_, _) => SyncAll();
        Loaded += (_, _) => Subscribe(ViewModel);
        Unloaded += (_, _) =>
        {
            _errorTimer?.Stop();
            Subscribe(null);
        };
    }

    /// <summary>The paired device row view model.</summary>
    public PairedDeviceRowViewModel? ViewModel
    {
        get => (PairedDeviceRowViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    /// <summary>Accessible name of the Connect button.</summary>
    public static string ConnectAutomationName(string? deviceName) =>
        string.IsNullOrEmpty(deviceName) ? "Connect" : "Connect " + deviceName;

    private static void OnViewModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var row = (PairedDeviceRow)d;
        if (row.IsLoaded) row.Subscribe(e.NewValue as PairedDeviceRowViewModel);
    }

    private void Subscribe(PairedDeviceRowViewModel? vm)
    {
        if (!ReferenceEquals(_subscribed, vm))
        {
            if (_subscribed is not null) _subscribed.PropertyChanged -= OnViewModelPropertyChanged;
            _subscribed = vm;
            _dismissedError = null;
            if (vm is not null) vm.PropertyChanged += OnViewModelPropertyChanged;
        }
        ConnectButton.Command = vm?.ConnectCommand;
        SyncAll();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!ReferenceEquals(sender, _subscribed)) return;
        switch (e.PropertyName)
        {
            case nameof(PairedDeviceRowViewModel.Name):
            case nameof(PairedDeviceRowViewModel.Glyph):
                SyncIdentity();
                break;
            case nameof(PairedDeviceRowViewModel.IsConnecting):
            case nameof(PairedDeviceRowViewModel.CanConnect):
                SyncConnecting();
                break;
            case nameof(PairedDeviceRowViewModel.ErrorMessage):
            case nameof(PairedDeviceRowViewModel.HasError):
                _dismissedError = null;
                SyncError();
                break;
        }
    }

    private void SyncAll()
    {
        SyncIdentity();
        SyncConnecting();
        SyncError();
        UpdateRowBackground();
    }

    private void SyncIdentity()
    {
        var vm = _subscribed;
        NameText.Text = vm?.Name ?? string.Empty;
        BadgeIcon.Glyph = PanelChrome.MaterialGlyphForSegoe(vm?.Glyph ?? Glyphs.Bluetooth);
        ConnectButton.Text = vm?.ConnectText ?? "Connect";
        AutomationProperties.SetName(ConnectButton, ConnectAutomationName(vm?.Name));
        AutomationProperties.SetName(this, vm is null ? "Paired device" : vm.Name + ", paired, not connected");
    }

    private void SyncConnecting()
    {
        var vm = _subscribed;
        bool connecting = vm?.IsConnecting == true;
        ConnectButton.Visibility = connecting ? Visibility.Collapsed : Visibility.Visible;
        ConnectingIndicator.IsActive = connecting;
        ConnectingIndicator.Visibility = connecting ? Visibility.Visible : Visibility.Collapsed;
        M3Motion.AnimateOpacity(Badge, connecting ? 0.5f : 1f, M3Motion.DefaultEffects);
        NameText.Foreground = ThemeService.Current.GetBrush(connecting ? MaterialColorRole.OnSurfaceVariant : MaterialColorRole.OnSurface, NameText);
        if (connecting) AutomationProperties.SetName(this, (vm?.Name ?? "Paired device") + ", connecting");
        else SyncIdentityName();
    }

    private void SyncIdentityName()
    {
        var vm = _subscribed;
        AutomationProperties.SetName(this, vm is null ? "Paired device" : vm.Name + ", paired, not connected");
    }

    private void SyncError()
    {
        var vm = _subscribed;
        string? message = vm?.HasError == true ? vm.ErrorMessage : null;
        bool show = !string.IsNullOrEmpty(message) && !string.Equals(message, _dismissedError, StringComparison.Ordinal);
        ErrorPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ErrorText.Text = show ? message! : string.Empty;
        M3Tooltip.Set(ErrorPanel, show ? message : null);
        if (!show)
        {
            _errorTimer?.Stop();
            return;
        }
        ErrorPanel.Opacity = 0;
        M3Motion.AnimateOpacity(ErrorPanel, 1f, M3Motion.DefaultEffects);
        if (_errorTimer is null)
        {
            _errorTimer = DispatcherQueue.CreateTimer();
            _errorTimer.IsRepeating = false;
            _errorTimer.Interval = ErrorLifetime;
            _errorTimer.Tick += (_, _) =>
            {
                // Auto-clear after 4 s (upstream); a new message shows again.
                _dismissedError = _subscribed?.ErrorMessage;
                SyncError();
            };
        }
        _errorTimer.Stop();
        _errorTimer.Start();
    }

    private void UpdateRowBackground()
    {
        bool focusWithin = ConnectButton.FocusState != FocusState.Unfocused;
        RowBorder.Background = _hover || focusWithin
            ? ThemeService.Current.GetBrush(MaterialColorRole.SurfaceContainerHigh, RowBorder)
            : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
    }
}
