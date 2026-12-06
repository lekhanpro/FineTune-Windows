// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.Specialized;
using System.ComponentModel;
using FineTune.DesignSystem;
using FineTune.Material;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Windows.ApplicationModel.DataTransfer;

namespace FineTune.Components;

/// <summary>
/// Inline Device Inspector (upstream <c>DeviceDetailSheet</c> / <c>DeviceInspectorInfoGrid</c>), Material 3: a filled
/// card with Transport, Sample rate (an M3 tonal menu button listing the supported rates when the rate is settable and
/// more than one exists, plain text otherwise), Format ("24-bit PCM", hidden when unknown), Channels, the
/// middle-truncated Device ID with a copy icon button (content_copy → check for 1.5 s, "Copied" / "Device ID copied"),
/// the "Couldn't change sample rate. The device refused." line (auto-clears after 3 s), the exclusive-use row and —
/// for outputs whose auto tier is not Software — the "Auto: …" badge, the "Use FineTune's software volume" switch and
/// its callout. Refreshes whenever it becomes visible; springs open on load (<see cref="CollapseAsync"/> for close).
/// </summary>
public sealed partial class DeviceDetailPanel : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(DeviceInspectorViewModel), typeof(DeviceDetailPanel), new PropertyMetadata(null, OnViewModelChanged));

    private DeviceInspectorViewModel? _subscribed;
    private long _visibilityToken;
    private bool _syncingSwitch;
    private bool _expanded;

    public DeviceDetailPanel()
    {
        InitializeComponent();
        ErrorIcon.Glyph = M3Glyphs.Warning;
        LockIcon.Glyph = M3Glyphs.Lock;
        SampleRateButton.Glyph = M3Glyphs.ExpandMore;
        CopyButton.Click += (_, _) => CopyDeviceId();
        SampleRateButton.Click += (_, _) => ShowSampleRateMenu();
        SoftwareVolumeSwitch.Toggled += (_, _) =>
        {
            if (!_syncingSwitch && _subscribed is not null) _subscribed.UseSoftwareVolume = SoftwareVolumeSwitch.IsOn;
        };
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>The device's inspector view model (<c>DeviceRowViewModel.Inspector</c>).</summary>
    public DeviceInspectorViewModel? ViewModel
    {
        get => (DeviceInspectorViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    /// <summary>Springy collapse; await it before unloading the panel for an animated close.</summary>
    public Task CollapseAsync() => PanelChrome.PlayCollapseAsync(RootPanel);

    private static void OnViewModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var panel = (DeviceDetailPanel)d;
        if (!panel.IsLoaded) return;
        panel.Subscribe(e.NewValue as DeviceInspectorViewModel);
        if (panel.Visibility == Visibility.Visible) panel.ViewModel?.Refresh();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_visibilityToken == 0) _visibilityToken = RegisterPropertyChangedCallback(VisibilityProperty, OnVisibilityChanged);
        Subscribe(ViewModel);
        if (Visibility == Visibility.Visible) ViewModel?.Refresh();
        if (_expanded) return;
        _expanded = true;
        if (!M3Motion.AnimationsEnabled) return;
        RootPanel.Opacity = 0;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => PanelChrome.PlayExpand(RootPanel));
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_visibilityToken != 0)
        {
            UnregisterPropertyChangedCallback(VisibilityProperty, _visibilityToken);
            _visibilityToken = 0;
        }
        Subscribe(null);
    }

    private void OnVisibilityChanged(DependencyObject sender, DependencyProperty dp)
    {
        // Re-read the supported rates / current format every time the inspector is shown.
        if (Visibility == Visibility.Visible) ViewModel?.Refresh();
    }

    private void Subscribe(DeviceInspectorViewModel? vm)
    {
        if (!ReferenceEquals(_subscribed, vm))
        {
            if (_subscribed is not null)
            {
                _subscribed.PropertyChanged -= OnViewModelPropertyChanged;
                _subscribed.SampleRates.CollectionChanged -= OnSampleRatesChanged;
            }
            _subscribed = vm;
            if (vm is not null)
            {
                vm.PropertyChanged += OnViewModelPropertyChanged;
                vm.SampleRates.CollectionChanged += OnSampleRatesChanged;
            }
        }
        SyncAll();
    }

    private void OnSampleRatesChanged(object? sender, NotifyCollectionChangedEventArgs e) => SyncSampleRate();

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!ReferenceEquals(sender, _subscribed)) return;
        switch (e.PropertyName)
        {
            case nameof(DeviceInspectorViewModel.TransportDisplayName):
                SyncInfo();
                break;
            case nameof(DeviceInspectorViewModel.SampleRateText):
            case nameof(DeviceInspectorViewModel.CanChangeSampleRate):
            case nameof(DeviceInspectorViewModel.ShowSampleRateText):
            case nameof(DeviceInspectorViewModel.SelectedSampleRate):
            case nameof(DeviceInspectorViewModel.SampleRateAutomationName):
                SyncSampleRate();
                break;
            case nameof(DeviceInspectorViewModel.FormatText):
            case nameof(DeviceInspectorViewModel.HasFormat):
            case nameof(DeviceInspectorViewModel.ChannelsText):
            case nameof(DeviceInspectorViewModel.HasChannels):
                SyncInfo();
                break;
            case nameof(DeviceInspectorViewModel.ShowCopied):
            case nameof(DeviceInspectorViewModel.CopyGlyph):
                SyncCopy();
                break;
            case nameof(DeviceInspectorViewModel.ErrorMessage):
            case nameof(DeviceInspectorViewModel.HasError):
                SyncError();
                break;
            case nameof(DeviceInspectorViewModel.ExclusiveInUse):
                SyncExclusive();
                SyncSampleRate();
                break;
            case nameof(DeviceInspectorViewModel.AutoVolumeTierBadge):
            case nameof(DeviceInspectorViewModel.ShowSoftwareVolumeSection):
            case nameof(DeviceInspectorViewModel.UseSoftwareVolume):
                SyncSoftwareVolume();
                break;
        }
    }

    private void SyncAll()
    {
        SyncInfo();
        SyncSampleRate();
        SyncCopy();
        SyncError();
        SyncExclusive();
        SyncSoftwareVolume();
    }

    private void SyncInfo()
    {
        var vm = _subscribed;
        TransportText.Text = vm?.TransportDisplayName ?? string.Empty;
        bool hasFormat = vm?.HasFormat == true;
        FormatLabel.Visibility = FormatText.Visibility = hasFormat ? Visibility.Visible : Visibility.Collapsed;
        FormatText.Text = vm?.FormatText ?? string.Empty;
        bool hasChannels = vm?.HasChannels == true;
        ChannelsLabel.Visibility = ChannelsText.Visibility = hasChannels ? Visibility.Visible : Visibility.Collapsed;
        ChannelsText.Text = vm?.ChannelsText ?? string.Empty;
        DeviceIdText.Text = vm?.UidDisplay ?? string.Empty;
        M3Tooltip.Set(DeviceIdText, vm?.Uid);
        AutomationProperties.SetName(DeviceIdText, vm is null ? "Device ID" : "Device ID: " + vm.Uid);
        CopyButton.IsEnabled = vm is not null && !string.IsNullOrEmpty(vm.Uid);
    }

    private void SyncSampleRate()
    {
        var vm = _subscribed;
        bool picker = vm?.CanChangeSampleRate == true;
        SampleRateButton.Visibility = picker ? Visibility.Visible : Visibility.Collapsed;
        SampleRateText.Visibility = picker ? Visibility.Collapsed : Visibility.Visible;
        string text = vm?.SampleRateText ?? DeviceInspectorViewModel.FormatRate(0);
        SampleRateText.Text = text;
        SampleRateButton.Text = vm?.SelectedSampleRate?.Label ?? text;
        AutomationProperties.SetName(SampleRateButton, vm?.SampleRateAutomationName ?? "Sample rate");
        AutomationProperties.SetName(SampleRateText, "Sample rate: " + text);
    }

    private void ShowSampleRateMenu()
    {
        var vm = _subscribed;
        if (vm is null || !vm.CanChangeSampleRate) return;
        var menu = M3Menu.Create(Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight);
        uint current = vm.SelectedSampleRate?.Rate ?? vm.Device.SampleRate;
        foreach (var option in vm.SampleRates.ToList())
        {
            uint rate = option.Rate;
            M3Menu.AddRadio(menu, option.Label, "finetune-sample-rate", rate == current, () => vm.SelectSampleRate(rate));
        }
        menu.ShowAt(SampleRateButton);
    }

    private void SyncCopy()
    {
        var vm = _subscribed;
        CopyButton.Glyph = vm?.CopyGlyph ?? M3Glyphs.ContentCopy;
        CopyButton.Label = vm?.CopyToolTip ?? "Copy device ID";
        AutomationProperties.SetName(CopyButton, vm?.CopyAutomationName ?? "Copy device ID");
        // Copied: tonal container behind the check glyph for the 1.5 s confirmation.
        CopyButton.Variant = vm?.ShowCopied == true ? M3IconButtonVariant.Tonal : M3IconButtonVariant.Standard;
    }

    private void SyncError()
    {
        var vm = _subscribed;
        bool show = vm?.HasError == true;
        ErrorText.Text = vm?.ErrorMessage ?? string.Empty;
        if (show && ErrorRow.Visibility != Visibility.Visible)
        {
            ErrorRow.Opacity = 0;
            ErrorRow.Visibility = Visibility.Visible;
            M3Motion.AnimateOpacity(ErrorRow, 1f, M3Motion.DefaultEffects);
        }
        else if (!show)
        {
            ErrorRow.Visibility = Visibility.Collapsed;
        }
    }

    private void SyncExclusive()
    {
        var vm = _subscribed;
        bool exclusive = vm?.ExclusiveInUse == true;
        ExclusiveSection.Visibility = exclusive ? Visibility.Visible : Visibility.Collapsed;
        ExclusiveText.Text = vm?.ExclusiveText ?? string.Empty;
        M3Tooltip.Set(ExclusiveRow, exclusive ? vm!.ExclusiveWarning : null);
        AutomationProperties.SetHelpText(ExclusiveText, exclusive ? vm!.ExclusiveWarning : string.Empty);
    }

    private void SyncSoftwareVolume()
    {
        var vm = _subscribed;
        bool show = vm?.ShowSoftwareVolumeSection == true;
        SoftwareVolumeSection.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (vm is null) return;
        TierBadgeText.Text = vm.AutoVolumeTierBadge;
        SoftwareVolumeCallout.Text = vm.SoftwareVolumeCallout;
        _syncingSwitch = true;
        try { SoftwareVolumeSwitch.IsOn = vm.UseSoftwareVolume; }
        finally { _syncingSwitch = false; }
    }

    private void CopyDeviceId()
    {
        var vm = _subscribed;
        if (vm is null || string.IsNullOrEmpty(vm.Uid)) return;
        try
        {
            var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            package.SetText(vm.Uid);
            Clipboard.SetContent(package);
            Clipboard.Flush();
            vm.NotifyCopied();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            // Clipboard temporarily locked by another process: show the full ID selected so it can be copied manually.
            DeviceIdText.Text = vm.Uid;
            DeviceIdText.SelectAll();
        }
    }
}

/// <summary>
/// Pass-through converter for a TwoWay <c>SelectedItem</c> ↔ <see cref="SampleRateOption"/> binding (kept for hosts that
/// bind a rate selector themselves; x:Bind needs an explicit object → typed conversion for the write-back).
/// </summary>
public sealed partial class SampleRateItemConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) => value;

    public object ConvertBack(object value, Type targetType, object parameter, string language) => (value as SampleRateOption)!;
}
