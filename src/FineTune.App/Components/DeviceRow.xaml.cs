// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using System.Numerics;
using FineTune.DesignSystem;
using FineTune.Material;
using FineTune.Material.ColorScience;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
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
/// One device row of the tray popup (spec §6, Material 3 Expressive). Normal Mode: badge, name + AutoEQ subtitle,
/// AutoEQ popover, mute, M3 volume slider and editable percentage; clicking the row sets the system default device
/// (input: default + lock). Edit Mode: drag handle (reorder is executed by the hosting <c>TrayPopupWindow</c> through
/// <see cref="ReorderDrag"/>), editable priority, icon picker, name (tooltip = device UID; tapping it toggles the
/// inspector) + DEFAULT chip, hide toggle and the Device Inspector toggle; the inspector opens inside the row card with
/// a fade + 0.98 → 1 scale (default-spatial spring). Surfaces: default device <c>secondaryContainer</c>,
/// hover / keyboard focus / inspector open <c>surfaceContainerHigh</c>, keyboard focus also draws a 2 dp
/// <c>secondary</c> outline.
/// </summary>
public sealed partial class DeviceRow : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(DeviceRowViewModel), typeof(DeviceRow), new PropertyMetadata(null, OnViewModelChanged));

    private readonly RowSurfaceController _surface;
    private DeviceRowViewModel? _observed;
    private uint? _dragPointerId;
    private bool _dragMoved;
    private Point _dragOrigin;
    private long _autoEQClosedAt = long.MinValue / 2;

    /// <summary>Minimum pointer travel (DIPs) before a press on the drag handle becomes a drag.</summary>
    private const double DragThreshold = 3.0;

    public DeviceRow()
    {
        InitializeComponent();
        AutoEQButton.Glyph = M3Glyphs.AutoFix;
        AutoEQButton.Label = DeviceRowViewModel.AutoEQToolTip(isOpen: false);
        DragHandleIcon.Glyph = M3Glyphs.DragHandle;
        M3Tooltip.Set(DragHandle, "Drag to reorder");
        VolumeSlider.ValueLabelConverter = DeviceRowViewModel.FormatPercent;
        _surface = new RowSurfaceController(RowSurface, this);
        _surface.Changed += (_, _) => ApplyForegrounds();

        // Any keyboard focus inside the row makes it the popup's keyboard row, so ←/→, M and digits act on it.
        GotFocus += OnInnerGotFocus;
        Loaded += (_, _) =>
        {
            Observe(ViewModel);
            SyncFromViewModel();
        };
        Unloaded += (_, _) =>
        {
            Observe(null);
            CancelDrag();
        };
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
        row.SyncFromViewModel();
    }

    // ------------------------------------------------------------------ view-model observation

    private void Observe(DeviceRowViewModel? viewModel)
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
            case nameof(DeviceRowViewModel.IsAutoEQActive):
                UpdateAutoEQAccent();
                break;
            case nameof(DeviceRowViewModel.IsEditMode):
                if (ViewModel?.IsEditMode == true && AutoEQFlyout.IsOpen) AutoEQFlyout.Hide();
                if (ViewModel?.IsEditMode != true) CancelDrag();
                SyncSurface();
                break;
            case nameof(DeviceRowViewModel.IsKeyboardFocused):
            case nameof(DeviceRowViewModel.IsSelectedSurface):
                SyncSurface();
                break;
            case nameof(DeviceRowViewModel.IsInspectorExpanded):
                SyncSurface();
                SpinInspectorButton();
                break;
            case nameof(DeviceRowViewModel.NameToolTip):
                UpdateToolTips();
                break;
        }
    }

    private void SyncFromViewModel()
    {
        UpdateAutoEQAccent();
        UpdateToolTips();
        SyncSurface();
    }

    private void SyncSurface()
    {
        var vm = ViewModel;
        _surface.Update(
            selected: vm?.IsSelectedSurface == true,
            highlighted: vm?.IsKeyboardFocused == true,
            expanded: vm?.IsInspectorExpanded == true);
    }

    /// <summary>Text colours follow the surface (onSecondaryContainer on the selected default-device row).</summary>
    private void ApplyForegrounds()
    {
        var theme = ThemeService.Current;
        bool selected = _surface.IsSelected;
        NameText.Foreground = theme.GetBrush(selected ? MaterialColorRole.OnSecondaryContainer : MaterialColorRole.OnSurface, this);
        SubtitleText.Foreground = theme.GetBrush(selected ? MaterialColorRole.OnSecondaryContainer : MaterialColorRole.OnSurfaceVariant, this);
        // The M3 inactive track is secondaryContainer: keep it visible on the selected (secondaryContainer) surface.
        // surfaceContainerLowest read as a white (light) / black (dark) hole in the tonal card: use a tonal step instead
        // (outlineVariant on the light card, the recessed surfaceContainerHighest on the dark one).
        VolumeSlider.InactiveRole = !selected
            ? MaterialColorRole.SecondaryContainer
            : ActualTheme == ElementTheme.Dark ? MaterialColorRole.SurfaceContainerHighest : MaterialColorRole.OutlineVariant;
    }

    private void UpdateToolTips()
    {
        string tip = ViewModel?.NameToolTip ?? string.Empty;
        M3Tooltip.Set(NameText, tip);
        M3Tooltip.Set(EditNameText, tip);
    }

    /// <summary>The wand uses the tonal (secondaryContainer) variant while an AutoEQ profile is applied.</summary>
    private void UpdateAutoEQAccent()
        => AutoEQButton.Variant = ViewModel?.IsAutoEQActive == true ? M3IconButtonVariant.Tonal : M3IconButtonVariant.Standard;

    /// <summary>info ↔ close: the new glyph turns in from −90° (fast-spatial spring), like upstream.</summary>
    private void SpinInspectorButton()
    {
        if (!M3Motion.AnimationsEnabled || !InspectorButton.IsLoaded) return;
        InspectorButton.CenterPoint = new Vector3((float)(InspectorButton.ActualWidth / 2), (float)(InspectorButton.ActualHeight / 2), 0);
        InspectorButton.Rotation = -90f;
        M3Motion.AnimateRotation(InspectorButton, 0f, M3Motion.FastSpatial);
    }

    private void OnExpandedContentLoaded(object sender, RoutedEventArgs e)
        => RowSurfaceController.AnimateExpand((UIElement)sender);

    private void OnInnerGotFocus(object sender, RoutedEventArgs e)
    {
        var vm = ViewModel;
        if (vm is null || vm.IsEditMode || e.OriginalSource is not UIElement source || source.FocusState != FocusState.Keyboard) return;
        if (!vm.IsKeyboardFocused) vm.Owner.Nav.FocusFromKeyboard(vm);
    }

    // ------------------------------------------------------------------ row click

    private void OnRowTapped(object sender, TappedRoutedEventArgs e)
    {
        var vm = ViewModel;
        if (vm is null || e.Handled || RowSupport.IsFromInteractiveChild(e.OriginalSource, this)) return;
        if (IsInside(e.OriginalSource, DragHandle)) return;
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

    /// <summary>Edit Mode: tapping the name area toggles the inspector (upstream DeviceEditRow).</summary>
    private void OnEditNameTapped(object sender, TappedRoutedEventArgs e)
    {
        var vm = ViewModel;
        if (vm is null || !vm.IsEditMode) return;
        e.Handled = true;
        vm.Owner.Nav.Focus(vm);
        if (vm.ToggleInspectorCommand.CanExecute(null)) vm.ToggleInspectorCommand.Execute(null);
    }

    private static bool IsInside(object? source, DependencyObject ancestor)
    {
        var node = source as DependencyObject;
        while (node is not null)
        {
            if (ReferenceEquals(node, ancestor)) return true;
            node = node is FrameworkElement fe && fe.Parent is DependencyObject logical ? logical : SafeVisualParent(node);
        }
        return false;
    }

    private static DependencyObject? SafeVisualParent(DependencyObject node)
    {
        try
        {
            return VisualTreeHelper.GetParent(node);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // ------------------------------------------------------------------ volume

    private void OnVolumeDragStarted(object? sender, EventArgs e) => ViewModel?.BeginVolumeDrag();

    private void OnVolumeDragCompleted(object? sender, EventArgs e) => ViewModel?.EndVolumeDrag();

    private void OnPercentCommitted(object? sender, int percent) => ViewModel?.SetVolumePercent(percent);

    private void OnPriorityCommitted(object? sender, int number) => ViewModel?.SetPriorityNumber(number);

    // ------------------------------------------------------------------ AutoEQ popover

    private void OnAutoEQButtonClick(object? sender, RoutedEventArgs e)
    {
        if (AutoEQFlyout.IsOpen)
        {
            AutoEQFlyout.Hide();
            return;
        }
        // The press that light-dismissed the popover also clicks the button: treat it as "close", not "reopen".
        if (Environment.TickCount64 - _autoEQClosedAt < (long)DesignTokens.ReopenDebounce.TotalMilliseconds) return;
        FlyoutBase.ShowAttachedFlyout(AutoEQButton);
    }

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

    private void OnAutoEQFlyoutOpened(object? sender, object e) => AutoEQButton.Label = DeviceRowViewModel.AutoEQToolTip(isOpen: true);

    private void OnAutoEQFlyoutClosed(object? sender, object e)
    {
        _autoEQClosedAt = Environment.TickCount64;
        AutoEQButton.Label = DeviceRowViewModel.AutoEQToolTip(isOpen: false);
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

/// <summary>
/// Tonal M3 surface of a popup row card (shared by <see cref="DeviceRow"/>, <see cref="AppRow"/> and
/// <see cref="InactiveAppRow"/>): transparent at rest, <c>surfaceContainerHigh</c> while hovered, keyboard-focused or
/// expanded, <c>secondaryContainer</c> when selected (default device). Keyboard focus also draws a 2 dp
/// <c>secondary</c> outline. Background changes cross-fade over 120 ms unless animation effects are off.
/// </summary>
internal sealed class RowSurfaceController
{
    private static readonly TimeSpan FadeDuration = DesignTokens.HoverFadeDuration;
    private readonly Border _border;
    private readonly FrameworkElement _owner;
    private bool _pointerOver;
    private bool _themeSubscribed;

    public RowSurfaceController(Border border, FrameworkElement owner)
    {
        _border = border;
        _owner = owner;
        _border.CornerRadius = M3Shapes.Corner(M3Shape.LargeIncreased);
        _border.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        _border.BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        _border.PointerEntered += (_, _) => SetPointerOver(true);
        _border.PointerExited += (_, _) => SetPointerOver(false);
        _border.PointerCanceled += (_, _) => SetPointerOver(false);
        _border.PointerCaptureLost += (_, _) => SetPointerOver(false);
        _owner.ActualThemeChanged += (_, _) => Apply();
        _owner.Loaded += (_, _) =>
        {
            if (!_themeSubscribed)
            {
                ThemeService.Current.ThemeChanged += OnThemeChanged;
                _themeSubscribed = true;
            }
            Apply();
        };
        _owner.Unloaded += (_, _) =>
        {
            if (_themeSubscribed)
            {
                ThemeService.Current.ThemeChanged -= OnThemeChanged;
                _themeSubscribed = false;
            }
            _pointerOver = false;
        };
    }

    /// <summary>Raised after the surface was repainted (hosts recolour their text for the selected surface).</summary>
    public event EventHandler? Changed;

    public bool IsSelected { get; private set; }

    public bool IsHighlighted { get; private set; }

    public bool IsExpanded { get; private set; }

    /// <summary>True while the surface is lit (hover, keyboard focus, expanded or selected).</summary>
    public bool IsLit => IsSelected || IsHighlighted || IsExpanded || _pointerOver;

    public void Update(bool selected, bool highlighted, bool expanded)
    {
        IsSelected = selected;
        IsHighlighted = highlighted;
        IsExpanded = expanded;
        Apply();
    }

    /// <summary>Fade + 0.98 → 1 scale from the top for content expanded inside the card (default-spatial spring).</summary>
    public static void AnimateExpand(UIElement content)
    {
        if (!M3Motion.AnimationsEnabled) return;
        float width = content is FrameworkElement fe ? (float)fe.ActualWidth : 0f;
        content.CenterPoint = new Vector3(width / 2, 0, 0);
        content.Opacity = 0;
        content.Scale = new Vector3(0.98f, 0.98f, 1f);
        M3Motion.AnimateOpacity(content, 1f, M3Motion.DefaultEffects);
        var compositor = M3Motion.Compositor;
        var spring = M3Motion.CreateVector3Spring(compositor, M3Motion.DefaultSpatial);
        spring.Target = "Scale";
        spring.FinalValue = Vector3.One;
        content.StartAnimation(spring);
    }

    private void OnThemeChanged(object? sender, ThemeChangedEventArgs e) => Apply();

    private void SetPointerOver(bool value)
    {
        if (_pointerOver == value) return;
        _pointerOver = value;
        Apply();
    }

    private void Apply()
    {
        var theme = ThemeService.Current;
        _border.BackgroundTransition = M3Motion.AnimationsEnabled ? new BrushTransition { Duration = FadeDuration } : null;
        MaterialColorRole? role = IsSelected
            ? MaterialColorRole.SecondaryContainer
            : (_pointerOver || IsHighlighted || IsExpanded) ? MaterialColorRole.SurfaceContainerHigh : null;
        _border.Background = role is { } r ? theme.GetBrush(r, _owner) : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        _border.BorderBrush = IsHighlighted
            ? theme.GetBrush(MaterialColorRole.Secondary, _owner)
            : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
