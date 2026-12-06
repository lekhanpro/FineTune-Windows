// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using System.Numerics;
using FineTune.DesignSystem;
using FineTune.Material;
using FineTune.Material.ColorScience;
using FineTune.Models;
using FineTune.Services;
using FineTune.ViewModels;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace FineTune.Components;

/// <summary>
/// Arguments of <see cref="AppRow.OverflowMenuOpening"/>: the row's overflow <see cref="Menu"/> is being (re)built
/// for <see cref="Row"/>. Handlers append their own items (use <see cref="M3Menu"/> helpers so they look M3).
/// </summary>
public sealed class AppRowMenuOpeningEventArgs : EventArgs
{
    public AppRowMenuOpeningEventArgs(MenuFlyout menu, AppRowViewModel row)
    {
        Menu = menu;
        Row = row;
    }

    /// <summary>The overflow menu (already holds the built-in items).</summary>
    public MenuFlyout Menu { get; }

    /// <summary>The app row the menu belongs to.</summary>
    public AppRowViewModel Row { get; }
}

/// <summary>
/// App row of the tray popup (spec §6 Apps Section, Material 3 Expressive). Normal Mode shows the control strip of an
/// active app (8-pill VU meter, "Open <i>App</i>" icon button, name + routing subtitle, mute, M3 volume slider,
/// percentage, boost, device picker, EQ toggle and the overflow menu) in one 20 dp card that also hosts the inline
/// <see cref="EQPanel"/> (fade + 0.98 scale on expand; the card stays lit while expanded). Edit Mode shows the compact
/// 2-column grid cell with pin / ignore toggles. Clicking the row moves keyboard focus onto it. In the driverless tier,
/// cycling Boost (still stored for later) opens the "Enable Full DSP Engine (Install Virtual Audio Sink)" callout.
/// <para>
/// <b>Feature hooks</b> (overflow menu, also the row's context menu / Shift+F10): "Record this app" ↔ "Stop recording"
/// (<see cref="RecorderAppMenuItem"/>, needs <see cref="RecorderViewModel.Shared"/>), "Open <i>App</i>", "Pin app" /
/// "Unpin app", then items added by <see cref="OverflowMenuOpening"/> subscribers. A small error-coloured dot after the
/// name shows while the app is being recorded.
/// </para>
/// </summary>
public sealed partial class AppRow : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(AppRowViewModel), typeof(AppRow), new PropertyMetadata(null, OnViewModelChanged));

    /// <summary>Volume slider width of app rows (narrower than device rows: app rows carry four more controls).</summary>
    public const double SliderWidth = 104;

    /// <summary>Overflow button tooltip / Narrator name.</summary>
    public const string OverflowLabel = "More options";

    private readonly RowSurfaceController _surface;
    private readonly RowSurfaceController _editSurface;
    private AppRowViewModel? _observed;
    private Flyout? _tierBFlyout;
    private TrayPopupViewModel? _tierBOwner;
    private MenuFlyout? _menu;
    private RecorderViewModel? _recorder;

    public AppRow()
    {
        InitializeComponent();
        VolumeSlider.Width = SliderWidth;
        VolumeSlider.ValueLabelConverter = DeviceRowViewModel.FormatPercent;
        OverflowButton.Glyph = M3Glyphs.MoreVert;
        OverflowButton.Label = OverflowLabel;
        RecordingDot.Glyph = MaterialSymbols.FiberManualRecord;
        EditIconFallback.Glyph = M3Glyphs.MusicNote;
        _surface = new RowSurfaceController(RowSurface, this);
        _editSurface = new RowSurfaceController(EditSurface, this);
        RowSurface.ContextFlyout = Menu;

        GotFocus += OnInnerGotFocus;
        Loaded += (_, _) =>
        {
            Observe(ViewModel);
            LoadIcon();
            AttachRecorder();
            SyncFromViewModel();
        };
        Unloaded += (_, _) =>
        {
            Observe(null);
            DetachRecorder();
            _menu?.Hide();
        };
    }

    /// <summary>
    /// Raised every time an app row's overflow menu opens, after the built-in items were added. Subscribe once from
    /// the composition root (static event: never subscribe from short-lived objects without unsubscribing).
    /// </summary>
    public static event EventHandler<AppRowMenuOpeningEventArgs>? OverflowMenuOpening;

    public AppRowViewModel? ViewModel
    {
        get => (AppRowViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    /// <summary>The overflow menu (created lazily; rebuilt on every opening).</summary>
    public MenuFlyout Menu
    {
        get
        {
            if (_menu is null)
            {
                _menu = M3Menu.Create(FlyoutPlacementMode.BottomEdgeAlignedRight);
                _menu.Opening += OnMenuOpening;
            }
            return _menu;
        }
    }

    /// <summary>Opens the overflow menu under the overflow button (same as clicking it).</summary>
    public void ShowOverflowMenu() => Menu.ShowAt(OverflowButton);

    private static void OnViewModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var row = (AppRow)d;
        row._tierBFlyout?.Hide();
        row._menu?.Hide();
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
            case nameof(AppRowViewModel.IsEditMode):
                if (ViewModel?.IsEditMode == true)
                {
                    _tierBFlyout?.Hide();
                    _menu?.Hide();
                }
                SyncSurface();
                break;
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
            case nameof(AppRowViewModel.IsNameDimmed):
                UpdateEditName();
                break;
            case nameof(AppRowViewModel.AppId):
                UpdateRecordingDot();
                break;
        }
    }

    private void SyncFromViewModel()
    {
        UpdateToolTips();
        UpdateEditName();
        UpdateRecordingDot();
        SyncSurface();
    }

    private void SyncSurface()
    {
        var vm = ViewModel;
        bool focused = vm?.IsKeyboardFocused == true;
        _surface.Update(selected: false, highlighted: focused, expanded: vm?.IsEQExpanded == true);
        _editSurface.Update(selected: false, highlighted: focused, expanded: false);
    }

    private void UpdateToolTips()
    {
        var vm = ViewModel;
        M3Tooltip.Set(NameText, vm?.DisplayName);
        M3Tooltip.Set(EditNameText, vm?.DisplayName);
        M3Tooltip.Set(SubtitleText, vm?.RoutingSubtitle);
    }

    /// <summary>Edit grid: ignored apps show their name in onSurfaceVariant (upstream "secondary").</summary>
    private void UpdateEditName()
        => EditNameText.Foreground = ThemeService.Current.GetBrush(
            ViewModel?.IsNameDimmed == true ? MaterialColorRole.OnSurfaceVariant : MaterialColorRole.OnSurface, this);

    private void LoadIcon()
    {
        var vm = ViewModel;
        RowIcons.LoadAppIcon(vm, IconButton.SetIcon, current => ReferenceEquals(ViewModel, current));
        RowIcons.LoadAppIcon(vm, source =>
        {
            EditIconImage.Source = source;
            EditIconImage.Visibility = source is null ? Visibility.Collapsed : Visibility.Visible;
            EditIconFallback.Visibility = source is null ? Visibility.Visible : Visibility.Collapsed;
        }, current => ReferenceEquals(ViewModel, current));
    }

    /// <summary>EQ toggle: the new glyph turns in from −90° (fast-spatial spring), like upstream's crossfade + rotation.</summary>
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

    /// <summary>The chevrons cycled 1x → 2x → 3x → 4x → 1x (applied through the TwoWay <c>Boost</c> binding).</summary>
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

    // ------------------------------------------------------------------ overflow menu (feature hooks)

    private void OnOverflowClick(object? sender, RoutedEventArgs e)
    {
        var vm = ViewModel;
        if (vm is null) return;
        vm.Owner.Nav.Focus(vm);
        ShowOverflowMenu();
    }

    private void OnMenuOpening(object? sender, object e)
    {
        var menu = (MenuFlyout)sender!;
        menu.Items.Clear();
        var vm = ViewModel;
        if (vm is null || vm.IsEditMode)
        {
            menu.Hide();
            return;
        }
        BuildMenu(menu, vm);
        OverflowMenuOpening?.Invoke(this, new AppRowMenuOpeningEventArgs(menu, vm));
        if (menu.Items.Count == 0 || menu.Items.All(i => i.Visibility == Visibility.Collapsed)) menu.Hide();
    }

    private void BuildMenu(MenuFlyout menu, AppRowViewModel vm)
    {
        AttachRecorder();
        bool hasRecorder = false;
        if (vm.IsActive)
        {
            var record = new RecorderAppMenuItem { App = vm };
            record.Refresh();
            menu.Items.Add(record);
            hasRecorder = record.Visibility == Visibility.Visible;
        }
        if (hasRecorder) M3Menu.AddSeparator(menu);
        if (vm.CanBringToFront)
        {
            M3Menu.AddItem(menu, vm.OpenAppText, MaterialSymbols.OpenInNew, () =>
            {
                if (vm.BringToFrontCommand.CanExecute(null)) vm.BringToFrontCommand.Execute(null);
            });
        }
        var pin = M3Menu.AddItem(menu, vm.PinToolTip, MaterialSymbols.PushPin, () =>
        {
            if (vm.TogglePinnedCommand.CanExecute(null)) vm.TogglePinnedCommand.Execute(null);
        });
        AutomationProperties.SetHelpText(pin, vm.PinHelpText);
        if (vm.IsPinned) pin.Icon = M3Menu.Icon(MaterialSymbols.PushPin, filled: true);
    }

    // ------------------------------------------------------------------ recording indicator

    private void AttachRecorder()
    {
        RecorderViewModel? shared = RecorderViewModel.Shared;
        if (ReferenceEquals(shared, _recorder)) return;
        DetachRecorder();
        _recorder = shared;
        if (_recorder is not null) _recorder.AppRecordingChanged += OnAppRecordingChanged;
        UpdateRecordingDot();
    }

    private void DetachRecorder()
    {
        if (_recorder is not null) _recorder.AppRecordingChanged -= OnAppRecordingChanged;
        _recorder = null;
    }

    private void OnAppRecordingChanged(object? sender, string appId) => UpdateRecordingDot();

    private void UpdateRecordingDot()
    {
        var vm = ViewModel;
        bool recording = vm is not null && _recorder?.IsRecordingApp(vm.AppId) == true;
        RecordingDot.Visibility = recording ? Visibility.Visible : Visibility.Collapsed;
        string name = recording ? "Recording" : string.Empty;
        AutomationProperties.SetName(RecordingDot, name);
        M3Tooltip.Set(RecordingDot, recording ? "Recording this app" : null);
    }
}

/// <summary>
/// The app icon of an <see cref="AppRow"/> as an M3 pressable (upstream: a button "Open <i>App</i>" that activates the
/// app and restores minimised windows). 32 dp target with a 24 dp icon; hover dims the icon to 0.7 and shows a hand
/// cursor; keyboard focus ring and Invoke automation come from <see cref="M3ButtonBase"/>. Missing icons fall back to
/// the Material <c>music_note</c> glyph.
/// </summary>
public sealed partial class AppIconButton : M3ButtonBase
{
    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(AppIconButton), new PropertyMetadata(string.Empty, OnLabelChanged));

    /// <summary>Target size and icon size (upstream icon = row height − 4).</summary>
    public const double TargetSize = 32;
    public const double IconSize = 24;

    private const double HoverIconOpacity = 0.7;

    private readonly Image _image;
    private readonly MaterialIcon _fallback;
    private readonly Grid _iconHost;

    public AppIconButton()
    {
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        _image = new Image { Width = IconSize, Height = IconSize, Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed };
        _fallback = new MaterialIcon { Glyph = M3Glyphs.MusicNote, Size = 20 };
        _iconHost = new Grid
        {
            Width = TargetSize,
            Height = TargetSize,
            CornerRadius = new CornerRadius(TargetSize / 2),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
        };
        _iconHost.Children.Add(_image);
        _iconHost.Children.Add(_fallback);
        Root.Children.Add(_iconHost);
        AddFocusRing();
        SetFocusRingShape(_iconHost.CornerRadius);
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
    }

    /// <summary>Tooltip + Narrator name ("Open <i>App</i>").</summary>
    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    /// <summary>Shows <paramref name="source"/> (null = fallback glyph).</summary>
    public void SetIcon(ImageSource? source)
    {
        _image.Source = source;
        _image.Visibility = source is null ? Visibility.Collapsed : Visibility.Visible;
        _fallback.Visibility = source is null ? Visibility.Visible : Visibility.Collapsed;
    }

    protected override string? FallbackAutomationName => Label;

    protected override void OnShapeStateChanged() => RefreshVisuals();

    private static void OnLabelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var button = (AppIconButton)d;
        string label = e.NewValue as string ?? string.Empty;
        M3Tooltip.Set(button, label);
        if (AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged) &&
            FrameworkElementAutomationPeer.FromElement(button) is { } peer)
        {
            peer.RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, e.OldValue as string ?? string.Empty, label);
        }
    }

    protected override void RefreshVisuals()
    {
        if (_iconHost is null) return;
        bool hover = IsEnabled && (IsPointerOver || IsPressed);
        double opacity = hover ? HoverIconOpacity : 1.0;
        _image.Opacity = opacity;
        _fallback.Opacity = opacity;
        _fallback.Foreground = BrushOf(MaterialColorRole.OnSurfaceVariant);
        _iconHost.Background = IsKeyboardFocused
            ? StateLayerBrush(MaterialColorRole.OnSurfaceVariant, M3StateLayer.Focus)
            : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        RefreshFocusRingBrush();
    }
}

/// <summary>App icon loading for the popup rows (icon cache injected through <see cref="RowSupport.Icons"/>).</summary>
internal static class RowIcons
{
    /// <summary>
    /// Loads the app icon and hands it to <paramref name="apply"/> (null = not available → fallback glyph).
    /// <paramref name="isCurrent"/> returns false when the row was re-bound while the icon was loading.
    /// </summary>
    public static async void LoadAppIcon(AppRowViewModel? viewModel, Action<ImageSource?> apply, Func<AppRowViewModel, bool> isCurrent)
    {
        ArgumentNullException.ThrowIfNull(apply);
        ArgumentNullException.ThrowIfNull(isCurrent);
        if (viewModel is null)
        {
            apply(null);
            return;
        }

        ImageSource? source = null;
        AppIconService? icons = RowSupport.Icons;
        if (icons is not null)
        {
            try
            {
                source = await icons.GetIconAsync(viewModel.App).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.IO.IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
            {
                source = null;
            }
        }

        if (!isCurrent(viewModel)) return;
        apply(source);
    }
}
