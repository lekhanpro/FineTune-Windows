// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FineTune.Components;

/// <summary>
/// App routing picker (spec §6 <c>DevicePicker</c> popover): a row icon button showing the routed device glyph (or the
/// multi-device glyph + count badge) that opens a popover with a segmented <c>Single</c> / <c>Multi</c> control.
/// Single lists "System Audio (Follows Windows default)" + output devices (click selects and closes); Multi shows
/// device check boxes (max 8) and the Tier B callout while the engine is driverless.
/// </summary>
public sealed partial class DevicePicker : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(DevicePickerViewModel), typeof(DevicePicker), new PropertyMetadata(null, OnViewModelChanged));

    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.Register(
        nameof(IsOpen), typeof(bool), typeof(DevicePicker), new PropertyMetadata(false));

    public DevicePicker()
    {
        InitializeComponent();
        PickerFlyout.Opening += (_, _) => ViewModel?.Refresh();
        PickerFlyout.Opened += (_, _) => IsOpen = true;
        PickerFlyout.Closed += (_, _) => IsOpen = false;
        UpdateEnabled();
    }

    /// <summary>The app's picker view model (<c>AppRowViewModel.DevicePicker</c>).</summary>
    public DevicePickerViewModel? ViewModel
    {
        get => (DevicePickerViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    /// <summary>True while the popover is open.</summary>
    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        private set => SetValue(IsOpenProperty, value);
    }

    /// <summary>Opens the popover below the button.</summary>
    public void Open()
    {
        if (ViewModel is null) return;
        PickerFlyout.ShowAt(PickerButton);
    }

    /// <summary>Closes the popover.</summary>
    public void Close() => PickerFlyout.Hide();

    /// <summary>x:Bind helper: check mark opacity of a Single entry.</summary>
    public static double SelectedOpacity(bool isSelected) => isSelected ? 1.0 : 0.0;

    private static void OnViewModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var picker = (DevicePicker)d;
        if (picker.PickerFlyout.IsOpen) picker.PickerFlyout.Hide();
        picker.UpdateEnabled();
    }

    private void UpdateEnabled() => PickerButton.IsEnabled = ViewModel is not null;

    private void OnSingleChoiceClick(object sender, RoutedEventArgs e) => PickerFlyout.Hide();

    private void OnInstallClick(object sender, RoutedEventArgs e) => PickerFlyout.Hide();
}
