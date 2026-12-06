// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using System.Numerics;
using FineTune.DesignSystem;
using FineTune.Material;
using FineTune.Models;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace FineTune.Components;

/// <summary>
/// Normal Mode row of a pinned app that is not running (spec §6, upstream <c>InactiveAppRow</c>), Material 3
/// Expressive: the whole header is at 0.6 opacity (the inline EQ panel inside the card is not), the VU meter stays
/// at level 0 but shows the muted colour when silent, the icon is plain (no "Open" action) and a "Not running" chip
/// sits under the name. Volume, mute (0 % → 100 % rule), boost, routing (<see cref="DevicePicker"/>) and EQ stay
/// configurable before launch; the coordinator stores them and applies them when the app starts playing.
/// Clicking the row moves keyboard focus onto it.
/// </summary>
public sealed partial class InactiveAppRow : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(AppRowViewModel), typeof(InactiveAppRow), new PropertyMetadata(null, OnViewModelChanged));

    private readonly RowSurfaceController _surface;
    private AppRowViewModel? _observed;
    private Flyout? _tierBFlyout;
    private TrayPopupViewModel? _tierBOwner;

    public InactiveAppRow()
    {
        InitializeComponent();
        VolumeSlider.Width = AppRow.SliderWidth;
        VolumeSlider.ValueLabelConverter = DeviceRowViewModel.FormatPercent;
        IconFallback.Glyph = M3Glyphs.MusicNote;
        _surface = new RowSurfaceController(RowSurface, this);
        GotFocus += OnInnerGotFocus;
        Loaded += (_, _) =>
        {
            Observe(ViewModel);
            LoadIcon();
            SyncFromViewModel();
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
        var row = (InactiveAppRow)d;
        row._tierBFlyout?.Hide();
        if (row.IsLoaded)
        {
            row.Observe(e.NewValue as AppRowViewModel);
            row.LoadIcon();
        }
        row.Bindings.Update();
        row.SyncFromViewModel();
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
        switch (e.PropertyName)
        {
            case nameof(AppRowViewModel.IsKeyboardFocused):
                SyncSurface();
                break;
            case nameof(AppRowViewModel.IsEQExpanded):
                SyncSurface();
                SpinEQButton();
                break;
            case nameof(AppRowViewModel.DisplayName):
            case nameof(AppRowViewModel.RoutingSubtitle):
                UpdateToolTips();
                break;
        }
    }

    private void SyncFromViewModel()
    {
        UpdateToolTips();
        SyncSurface();
    }

    private void SyncSurface()
    {
        var vm = ViewModel;
        _surface.Update(selected: false, highlighted: vm?.IsKeyboardFocused == true, expanded: vm?.IsEQExpanded == true);
    }

    private void UpdateToolTips()
    {
        M3Tooltip.Set(NameText, ViewModel?.DisplayName);
        M3Tooltip.Set(SubtitleText, ViewModel?.RoutingSubtitle);
    }

    private void LoadIcon()
        => RowIcons.LoadAppIcon(ViewModel, source =>
        {
            IconImage.Source = source;
            IconImage.Visibility = source is null ? Visibility.Collapsed : Visibility.Visible;
            IconFallback.Visibility = source is null ? Visibility.Visible : Visibility.Collapsed;
        }, current => ReferenceEquals(ViewModel, current));

    private void SpinEQButton()
    {
        if (!M3Motion.AnimationsEnabled || !EQButton.IsLoaded) return;
        EQButton.CenterPoint = new Vector3((float)(EQButton.ActualWidth / 2), (float)(EQButton.ActualHeight / 2), 0);
        EQButton.Rotation = -90f;
        M3Motion.AnimateRotation(EQButton, 0f, M3Motion.FastSpatial);
    }

    private void OnExpandedContentLoaded(object sender, RoutedEventArgs e)
        => RowSurfaceController.AnimateExpand((UIElement)sender);

    private void OnInnerGotFocus(object sender, RoutedEventArgs e)
    {
        var vm = ViewModel;
        if (vm is null || vm.IsEditMode || e.OriginalSource is not UIElement source || source.FocusState != FocusState.Keyboard) return;
        if (!vm.IsKeyboardFocused) vm.Owner.Nav.FocusFromKeyboard(vm);
    }

    private void OnRowTapped(object sender, TappedRoutedEventArgs e)
    {
        var vm = ViewModel;
        if (vm is null || e.Handled || RowSupport.IsFromInteractiveChild(e.OriginalSource, this)) return;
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
