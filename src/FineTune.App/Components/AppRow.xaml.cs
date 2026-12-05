// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using FineTune.Models;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace FineTune.Components;

/// <summary>
/// App row of the tray popup (spec §6 Apps Section). Normal Mode shows the full control strip of an active app
/// (VU meter, bring-to-front icon, name + routing subtitle, mute, volume, percentage, boost, device picker, EQ toggle
/// with the inline <see cref="EQPanel"/>); Edit Mode shows the compact 2-column grid cell with pin / ignore toggles.
/// Clicking the row moves keyboard focus onto it. In the driverless tier, cycling Boost (still stored for later)
/// opens the "Enable Full DSP Engine (Install Virtual Audio Sink)" callout.
/// </summary>
public sealed partial class AppRow : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(AppRowViewModel), typeof(AppRow), new PropertyMetadata(null, OnViewModelChanged));

    private AppRowViewModel? _observed;
    private Flyout? _tierBFlyout;
    private TrayPopupViewModel? _tierBOwner;

    public AppRow()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Observe(ViewModel);
            LoadIcon();
        };
        Unloaded += (_, _) => Observe(null);
    }

    public AppRowViewModel? ViewModel
    {
        get => (AppRowViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    private static void OnViewModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var row = (AppRow)d;
        row._tierBFlyout?.Hide();
        if (row.IsLoaded)
        {
            row.Observe(e.NewValue as AppRowViewModel);
            row.LoadIcon();
        }
        row.Bindings.Update();
    }

    private void Observe(AppRowViewModel? viewModel)
    {
        if (ReferenceEquals(_observed, viewModel)) return;
        if (_observed is not null) _observed.PropertyChanged -= OnViewModelPropertyChanged;
        _observed = viewModel;
        if (_observed is not null) _observed.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppRowViewModel.IsEditMode) && ViewModel?.IsEditMode == true) _tierBFlyout?.Hide();
    }

    private void LoadIcon()
    {
        var vm = ViewModel;
        RowSupport.LoadAppIcon(vm, IconImage, IconFallback, current => ReferenceEquals(ViewModel, current));
        RowSupport.LoadAppIcon(vm, EditIconImage, EditIconFallback, current => ReferenceEquals(ViewModel, current));
    }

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

    /// <summary>The chevrons cycled 1x → 2x → 3x → 4x → 1x (applied through the TwoWay <c>Boost</c> binding).</summary>
    private void OnBoostChanged(object? sender, BoostLevel level)
    {
        var vm = ViewModel;
        if (vm is null) return;
        vm.Owner.Nav.Focus(vm);
        if (vm.IsBoostAvailable) return;
        ShowTierBCallout(vm.Owner);
    }

    private void ShowTierBCallout(TrayPopupViewModel owner)
    {
        if (_tierBFlyout is null || !ReferenceEquals(_tierBOwner, owner))
        {
            _tierBFlyout = RowSupport.CreateTierBCalloutFlyout(owner);
            _tierBOwner = owner;
        }
        _tierBFlyout.ShowAt(BoostControl, new FlyoutShowOptions { Placement = FlyoutPlacementMode.Bottom });
    }
}
