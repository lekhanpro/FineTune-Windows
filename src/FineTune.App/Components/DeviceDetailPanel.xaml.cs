// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using FineTune.DesignSystem;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Windows.ApplicationModel.DataTransfer;

namespace FineTune.Components;

/// <summary>
/// Inline Device Inspector (spec §6 <c>DeviceDetailSheet</c>) shown under a device row in Edit Mode: Hog/Exclusive
/// Mode warning banner, Transport, Sample rate picker, Format, Device ID with one-click copy, the
/// "Auto: Hardware/DDC/Software" volume tier badge and the "Use FineTune's software volume" toggle.
/// </summary>
public sealed partial class DeviceDetailPanel : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(DeviceInspectorViewModel), typeof(DeviceDetailPanel), new PropertyMetadata(null, OnViewModelChanged));

    private DeviceInspectorViewModel? _subscribed;
    private long _visibilityToken;

    public DeviceDetailPanel()
    {
        InitializeComponent();
        WarningGlyph.Text = Glyphs.Warning;
        CopyButton.Content = Glyphs.Copy;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>The device's inspector view model (<c>DeviceRowViewModel.Inspector</c>).</summary>
    public DeviceInspectorViewModel? ViewModel
    {
        get => (DeviceInspectorViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    private static void OnViewModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var panel = (DeviceDetailPanel)d;
        if (!panel.IsLoaded) return;
        panel.Subscribe(e.NewValue as DeviceInspectorViewModel);
        if (panel.Visibility == Visibility.Visible) panel.ViewModel?.Refresh();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _visibilityToken = RegisterPropertyChangedCallback(VisibilityProperty, OnVisibilityChanged);
        Subscribe(ViewModel);
        if (Visibility == Visibility.Visible) ViewModel?.Refresh();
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
        // Re-read the supported rates / current format every time the inspector is expanded.
        if (Visibility == Visibility.Visible) ViewModel?.Refresh();
    }

    private void Subscribe(DeviceInspectorViewModel? vm)
    {
        if (ReferenceEquals(_subscribed, vm)) return;
        if (_subscribed is not null) _subscribed.PropertyChanged -= OnViewModelPropertyChanged;
        _subscribed = vm;
        if (vm is not null) vm.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(DeviceInspectorViewModel.SelectedSampleRate) || sender is not DeviceInspectorViewModel vm) return;
        // A refused change is reverted by the view model while the ComboBox is still writing back; re-sync the
        // visible selection once the current binding pass has completed.
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!ReferenceEquals(ViewModel, vm)) return;
            if (!Equals(SampleRateBox.SelectedItem, vm.SelectedSampleRate)) SampleRateBox.SelectedItem = vm.SelectedSampleRate;
        });
    }

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        var vm = ViewModel;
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
            // Clipboard temporarily locked by another process: select the text so the user can copy it manually.
            DeviceIdText.SelectAll();
        }
    }
}

/// <summary>
/// Pass-through converter for the TwoWay <c>ComboBox.SelectedItem</c> ↔ <see cref="SampleRateOption"/> binding
/// (x:Bind needs an explicit object → typed conversion for the write-back).
/// </summary>
public sealed partial class SampleRateItemConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) => value;

    public object ConvertBack(object value, Type targetType, object parameter, string language) => (value as SampleRateOption)!;
}
