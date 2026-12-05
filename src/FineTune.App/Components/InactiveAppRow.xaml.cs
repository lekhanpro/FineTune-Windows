// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace FineTune.Components;

/// <summary>
/// Normal Mode row of a pinned app that is not running (spec §6): dimmed icon + name with a "Not running" badge;
/// volume, mute, boost, routing (<see cref="DevicePicker"/>) and EQ stay configurable before launch. The settings are
/// stored by the coordinator and applied when the app starts playing. Clicking the row moves keyboard focus onto it.
/// </summary>
public sealed partial class InactiveAppRow : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(AppRowViewModel), typeof(InactiveAppRow), new PropertyMetadata(null, OnViewModelChanged));

    private Flyout? _tierBFlyout;
    private TrayPopupViewModel? _tierBOwner;

    public InactiveAppRow()
    {
        InitializeComponent();
        Loaded += (_, _) => LoadIcon();
    }

    public AppRowViewModel? ViewModel
    {
        get => (AppRowViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    private static void OnViewModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var row = (InactiveAppRow)d;
        row._tierBFlyout?.Hide();
        if (row.IsLoaded) row.LoadIcon();
        row.Bindings.Update();
    }

    private void LoadIcon()
        => RowSupport.LoadAppIcon(ViewModel, IconImage, IconFallback, current => ReferenceEquals(ViewModel, current));

    private void OnRowTapped(object sender, TappedRoutedEventArgs e)
    {
        var vm = ViewModel;
        if (vm is null || RowSupport.IsFromInteractiveChild(e.OriginalSource, this)) return;
        e.Handled = true;
        vm.Owner.Nav.Focus(vm);
    }

    private void OnVolumeDragStarted(object? sender, EventArgs e) => ViewModel?.BeginVolumeDrag();

    private void OnVolumeDragCompleted(object? sender, EventArgs e) => ViewModel?.EndVolumeDrag();

    private void OnPercentCommitted(object? sender, int percent) => ViewModel?.SetVolumePercent(percent);

    private void OnBoostChanged(object? sender, BoostLevel level)
    {
        var vm = ViewModel;
        if (vm is null) return;
        vm.Owner.Nav.Focus(vm);
        if (vm.IsBoostAvailable) return;
        if (_tierBFlyout is null || !ReferenceEquals(_tierBOwner, vm.Owner))
        {
            _tierBFlyout = RowSupport.CreateTierBCalloutFlyout(vm.Owner);
            _tierBOwner = vm.Owner;
        }
        _tierBFlyout.ShowAt(BoostControl, new FlyoutShowOptions { Placement = FlyoutPlacementMode.Bottom });
    }
}
