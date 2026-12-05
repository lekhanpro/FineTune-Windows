// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using FineTune.DesignSystem;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;

namespace FineTune.Components;

/// <summary>Phase of an Edit Mode drag-reorder gesture started on a device row's drag handle.</summary>
public enum ReorderDragPhase
{
    Started,
    Moved,
    Completed,
    Canceled,
}

/// <summary>Drag-reorder progress reported by <see cref="DeviceRow.ReorderDrag"/>.</summary>
public sealed class ReorderDragEventArgs : EventArgs
{
    public ReorderDragEventArgs(DeviceRowViewModel row, ReorderDragPhase phase, Point position)
    {
        Row = row;
        Phase = phase;
        Position = position;
    }

    /// <summary>The row being dragged.</summary>
    public DeviceRowViewModel Row { get; }

    public ReorderDragPhase Phase { get; }

    /// <summary>Pointer position relative to the window content (XamlRoot) in DIPs.</summary>
    public Point Position { get; }
}

/// <summary>
/// One device row of the tray popup (spec §6). Normal Mode: badge, name + AutoEQ subtitle, AutoEQ wand popover,
/// mute, volume slider and editable percentage; clicking the row sets the system default device (input: default +
/// lock). Edit Mode: drag handle (reorder is executed by the hosting <c>TrayPopupWindow</c> through
/// <see cref="ReorderDrag"/>), editable priority, icon picker, name + DEFAULT capsule, hide toggle and the inline
/// Device Inspector toggle.
/// </summary>
public sealed partial class DeviceRow : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(DeviceRowViewModel), typeof(DeviceRow), new PropertyMetadata(null, OnViewModelChanged));

    private DeviceRowViewModel? _observed;
    private uint? _dragPointerId;
    private bool _dragMoved;
    private Point _dragOrigin;

    /// <summary>Minimum pointer travel (DIPs) before a press on the drag handle becomes a drag.</summary>
    private const double DragThreshold = 3.0;

    public DeviceRow()
    {
        InitializeComponent();
        AutoEQButton.Content = Glyphs.AutoEQ;
        DragHandleGlyph.Text = Glyphs.DragHandle;
        Loaded += (_, _) => Observe(ViewModel);
        Unloaded += (_, _) =>
        {
            Observe(null);
            CancelDrag();
        };
        ActualThemeChanged += (_, _) => UpdateAutoEQAccent();
    }

    /// <summary>Edit Mode drag-reorder gesture on the drag handle (handled by the popup window).</summary>
    public event EventHandler<ReorderDragEventArgs>? ReorderDrag;

    public DeviceRowViewModel? ViewModel
    {
        get => (DeviceRowViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    private static void OnViewModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var row = (DeviceRow)d;
        row.CancelDrag();
        if (row.AutoEQFlyout.IsOpen) row.AutoEQFlyout.Hide();
        row.AutoEQFlyout.Content = null;
        if (row.IsLoaded) row.Observe(e.NewValue as DeviceRowViewModel);
        row.Bindings.Update();
        row.UpdateAutoEQAccent();
    }

    // ------------------------------------------------------------------ view-model observation

    private void Observe(DeviceRowViewModel? viewModel)
    {
        if (ReferenceEquals(_observed, viewModel)) return;
        if (_observed is not null) _observed.PropertyChanged -= OnViewModelPropertyChanged;
        _observed = viewModel;
        if (_observed is not null) _observed.PropertyChanged += OnViewModelPropertyChanged;
        UpdateAutoEQAccent();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(DeviceRowViewModel.IsAutoEQActive):
                UpdateAutoEQAccent();
                break;
            case nameof(DeviceRowViewModel.IsEditMode):
                if (ViewModel?.IsEditMode == true && AutoEQFlyout.IsOpen) AutoEQFlyout.Hide();
                if (ViewModel?.IsEditMode != true) CancelDrag();
                break;
        }
    }

    /// <summary>The wand glyph is accent-coloured while an AutoEQ profile is applied.</summary>
    private void UpdateAutoEQAccent()
    {
        bool active = ViewModel?.IsAutoEQActive == true;
        AutoEQButton.Foreground = ThemeBrushes.Get(this, active ? "FineTuneAccentBrush" : "FineTuneTextSecondaryBrush");
    }

    // ------------------------------------------------------------------ row click

    private void OnRowTapped(object sender, TappedRoutedEventArgs e)
    {
        var vm = ViewModel;
        if (vm is null || RowSupport.IsFromInteractiveChild(e.OriginalSource, this)) return;
        if (ReferenceEquals(e.OriginalSource, DragHandle) || ReferenceEquals(e.OriginalSource, DragHandleGlyph)) return;
        e.Handled = true;
        if (vm.IsNormalMode)
        {
            // Spec: clicking a row sets the system default device (input: default + input lock). Also moves keyboard focus.
            if (vm.SetDefaultCommand.CanExecute(null)) vm.SetDefaultCommand.Execute(null);
        }
        else
        {
            vm.Owner.Nav.Focus(vm);
        }
    }

    // ------------------------------------------------------------------ volume

    private void OnVolumeDragStarted(object? sender, EventArgs e) => ViewModel?.BeginVolumeDrag();

    private void OnVolumeDragCompleted(object? sender, EventArgs e) => ViewModel?.EndVolumeDrag();

    private void OnPercentCommitted(object? sender, int percent) => ViewModel?.SetVolumePercent(percent);

    private void OnPriorityCommitted(object? sender, int number) => ViewModel?.SetPriorityNumber(number);

    // ------------------------------------------------------------------ AutoEQ popover

    private void OnAutoEQFlyoutOpening(object? sender, object e)
    {
        var vm = ViewModel;
        if (vm is null || !vm.ShowAutoEQButton)
        {
            AutoEQFlyout.Hide();
            return;
        }
        vm.Owner.Nav.Focus(vm);
        // Created lazily: AutoEQPicker is only materialised for devices whose popover was actually opened.
        if (AutoEQFlyout.Content is not AutoEQSearchPanel panel || !ReferenceEquals(panel.ViewModel, vm.AutoEQPicker))
        {
            // HostFlyout / FlyoutAnchor: the panel re-opens this popover after the "Import ParametricEQ.txt..." dialog.
            AutoEQFlyout.Content = new AutoEQSearchPanel
            {
                ViewModel = vm.AutoEQPicker,
                HostFlyout = AutoEQFlyout,
                FlyoutAnchor = AutoEQButton,
            };
        }
    }

    // ------------------------------------------------------------------ Edit Mode drag handle

    private void OnDragHandlePointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var vm = ViewModel;
        if (vm is null || !vm.IsEditMode || _dragPointerId is not null) return;
        var point = e.GetCurrentPoint(null);
        if (!point.Properties.IsLeftButtonPressed && point.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse) return;
        if (!DragHandle.CapturePointer(e.Pointer)) return;
        _dragPointerId = e.Pointer.PointerId;
        _dragMoved = false;
        _dragOrigin = point.Position;
        vm.Owner.Nav.Focus(vm);
        e.Handled = true;
    }

    private void OnDragHandlePointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var vm = ViewModel;
        if (vm is null || _dragPointerId != e.Pointer.PointerId) return;
        Point position = e.GetCurrentPoint(null).Position;
        if (!_dragMoved)
        {
            if (Math.Abs(position.Y - _dragOrigin.Y) < DragThreshold && Math.Abs(position.X - _dragOrigin.X) < DragThreshold) return;
            _dragMoved = true;
            ReorderDrag?.Invoke(this, new ReorderDragEventArgs(vm, ReorderDragPhase.Started, _dragOrigin));
        }
        ReorderDrag?.Invoke(this, new ReorderDragEventArgs(vm, ReorderDragPhase.Moved, position));
        e.Handled = true;
    }

    private void OnDragHandlePointerReleased(object sender, PointerRoutedEventArgs e)
    {
        var vm = ViewModel;
        if (_dragPointerId != e.Pointer.PointerId) return;
        bool moved = _dragMoved;
        _dragPointerId = null;
        _dragMoved = false;
        DragHandle.ReleasePointerCapture(e.Pointer);
        if (vm is not null && moved)
        {
            ReorderDrag?.Invoke(this, new ReorderDragEventArgs(vm, ReorderDragPhase.Completed, e.GetCurrentPoint(null).Position));
        }
        e.Handled = true;
    }

    private void OnDragHandlePointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (_dragPointerId == e.Pointer.PointerId) CancelDrag();
    }

    private void OnDragHandlePointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (_dragPointerId == e.Pointer.PointerId) CancelDrag();
    }

    private void CancelDrag()
    {
        if (_dragPointerId is null) return;
        bool moved = _dragMoved;
        _dragPointerId = null;
        _dragMoved = false;
        DragHandle.ReleasePointerCaptures();
        // _observed still holds the row that started the gesture when the view model is being replaced.
        var vm = _observed ?? ViewModel;
        if (vm is not null && moved)
        {
            ReorderDrag?.Invoke(this, new ReorderDragEventArgs(vm, ReorderDragPhase.Canceled, _dragOrigin));
        }
    }
}
