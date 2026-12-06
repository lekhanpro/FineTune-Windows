// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using FineTune.Components;
using FineTune.DesignSystem;
using FineTune.Interop;
using FineTune.Material;
using FineTune.Models;
using FineTune.Services;
using FineTune.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;
using CoreVirtualKeyStates = Windows.UI.Core.CoreVirtualKeyStates;
using DispatcherQueuePriority = Microsoft.UI.Dispatching.DispatcherQueuePriority;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using WindowActivatedEventArgs = Microsoft.UI.Xaml.WindowActivatedEventArgs;

namespace FineTune.Views;

/// <summary>
/// The tray popup window, Material 3 Expressive (docs/UI_POPUP_API.md). Created hidden by the shell; <see cref="ShowAt"/> /
/// <see cref="Toggle"/> position it next to the tray icon (taskbar edge via <c>SHAppBarMessage</c>, per-monitor DPI)
/// and activate it. Owns: borderless topmost tool-window chrome clipped to the 28 dp M3 popup shape, the solid
/// <c>M3SurfaceContainer</c> surface (Mica tint with "Translucent background"), theme, content-driven height (up to the
/// popup size's max height; the Jam tab uses the max height), light dismiss (suppressed around the AutoEQ file dialog
/// and while popup-owned menus / flyouts are in front), 30 fps VU polling while visible, window-level keyboard routing into
/// <see cref="PopupKeyboardNavModel"/>, springy tab / edit-mode transitions, the header overflow menu, the feature slots
/// (<see cref="JamTabHost"/>, <see cref="HeaderChipsHost"/>, <see cref="OverflowMenuItems"/>), Edit Mode drag-reorder of
/// device rows, Donate / bring-app-to-front and the off-screen capture contract (<see cref="ICaptureTarget"/>).
/// </summary>
public sealed partial class TrayPopupWindow : Window, ICaptureTarget
{
    /// <summary>Gap between rows in the device list (matches the ItemsPanel spacing in XAML).</summary>
    private const double DeviceRowSpacing = 4.0;

    /// <summary>Horizontal travel of the body when switching tabs (dp).</summary>
    private const float TabSlideDistance = 32f;

    /// <summary>Vertical lift of the body when Edit Mode toggles (dp).</summary>
    private const float EditLiftDistance = 12f;

    /// <summary>Fixed width of the status line besides the two names (2 icons, separator, spacing).</summary>
    private const double StatusLineChromeWidth = 16 + 16 + 8 + 6 * 4;

    private readonly DispatcherQueueTimer _meterTimer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly HashSet<UIElement> _trackedChips = new();

    private RECT? _lastIconBounds;
    private POINT _lastAnchor;
    private TimeSpan? _lastLightDismiss;
    private bool _isOpen;
    private bool _isClosed;
    private bool _resizePending;
    private double _appliedWidth;
    private double _appliedHeight;
    private bool _lastInputWasKeyboard;
    private bool _jamFactoryUsed;
    private bool? _lastJamViewActive;
    private ReorderState? _reorder;
    private MenuFlyout? _overflowMenu;

    public TrayPopupWindow(TrayPopupViewModel viewModel, AppIconService icons)
    {
        ViewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        // App rows load their icons through the shared cache.
        RowSupport.Icons = icons ?? throw new ArgumentNullException(nameof(icons));

        InitializeComponent();
        // Window x:Bind only initializes on Activated: the capture mode never activates the window.
        Bindings.Initialize();
        Title = "FineTune";

        Hwnd = AcrylicWindowHelper.GetHwnd(this);
        AcrylicWindowHelper.ApplyBorderlessToolWindow(this, topmost: true);
        ApplySurface();
        ThemeService.Current.Attach(RootGrid);

        InitializeGlyphs();
        InitializeTabs();
        InitializeHeaderChips();

        _meterTimer = DispatcherQueue.CreateTimer();
        _meterTimer.Interval = DesignTokens.VUPollInterval;
        _meterTimer.IsRepeating = true;
        _meterTimer.Tick += OnMeterTick;

        Activated += OnWindowActivated;
        base.Closed += OnWindowClosed;
        AppWindow.Closing += OnAppWindowClosing;
        RootGrid.ActualThemeChanged += OnRootActualThemeChanged;
        RootGrid.LayoutUpdated += OnRootLayoutUpdated;
        RootGrid.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnRootPointerPressed), handledEventsToo: true);
        RootGrid.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnRootKeyDown), handledEventsToo: false);
        JamTabHost.RegisterPropertyChangedCallback(ContentPresenter.ContentProperty, (_, _) => OnJamContentChanged());

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ViewModel.CloseRequested += OnCloseRequested;
        ViewModel.OpenUriRequested += OnOpenUriRequested;
        ViewModel.ActivateAppRequested += OnActivateAppRequested;
        ViewModel.ScrollIntoViewRequested += OnScrollIntoViewRequested;
        ViewModel.ExternalDialogClosed += OnExternalDialogClosed;
        ViewModel.AppEQExpanded += OnAppEQExpanded;
        ViewModel.Nav.TabSelectedByKeyboard += OnTabSelectedByKeyboard;

        ApplyMetrics();
        ApplyTheme();
        OnJamContentChanged();
    }

    // ------------------------------------------------------------------ public API (docs/UI_POPUP_API.md §3, §5)

    public TrayPopupViewModel ViewModel { get; }

    /// <summary>Popup HWND (pass to <c>Win32.IsFullscreenAppActive(ignoreWindow)</c>).</summary>
    public IntPtr Hwnd { get; }

    /// <summary>True while the popup is visible. The HUD must not be shown while this is true.</summary>
    public bool IsOpen => _isOpen;

    /// <summary>The popup became visible.</summary>
    public event EventHandler? Opened;

    /// <summary>The popup was hidden (light dismiss, Esc, toggle, device activation, Settings, Quit).</summary>
    public new event EventHandler? Closed;

    /// <summary>
    /// Items placed at the top of the header overflow menu (before the built-in entries), re-added on every open.
    /// Style hand-built items with <c>M3Menu.Style</c> / <c>M3Menu.Icon</c>.
    /// </summary>
    public ObservableCollection<MenuFlyoutItemBase> OverflowMenuItems { get; } = new();

    /// <summary>Raised while the overflow menu is being built (after <see cref="OverflowMenuItems"/>, before the built-ins).</summary>
    public event EventHandler<MenuFlyout>? OverflowMenuOpening;

    /// <summary>The overflow menu instance currently / last shown (null until first opened).</summary>
    public MenuFlyout? OverflowMenu => _overflowMenu;

    /// <summary>
    /// Lazily creates the Jam tab content the first time the Jam tab is shown (when <see cref="JamTabHost"/> is still
    /// empty). Content exposing a public <c>bool IsViewActive</c> property gets it kept in sync with
    /// <see cref="TrayPopupViewModel.IsJamTabVisible"/>.
    /// </summary>
    public Func<UIElement>? JamTabContentFactory { get; set; }

    /// <summary>Appends a chip to <see cref="HeaderChipsHost"/> (ignored when already present).</summary>
    public void AddHeaderChip(UIElement chip)
    {
        ArgumentNullException.ThrowIfNull(chip);
        if (!HeaderChipsHost.Children.Contains(chip)) HeaderChipsHost.Children.Add(chip);
        TrackChip(chip);
        UpdateHeaderChipsRow();
    }

    /// <summary>
    /// Positions the popup next to the tray icon (or at <paramref name="anchor"/>, physical px, when the icon rectangle
    /// is unknown), shows it topmost, activates it and gives it keyboard focus. Re-anchors when already open.
    /// </summary>
    public void ShowAt(RECT? iconBounds, POINT anchor)
    {
        if (_isClosed) return;
        _lastIconBounds = iconBounds;
        _lastAnchor = anchor;
        _lastLightDismiss = null;
        bool wasOpen = _isOpen;

        if (!wasOpen)
        {
            ViewModel.OnOpened();
            ApplyMetrics();
            ApplyTheme();
            ApplySurface();
            EnsureJamContent();
            TrackUntrackedChips();
            UpdateHeaderChipsRow();
            // Lay the content out at the final width first so the measured height is right before the first frame.
            double provisional = _appliedHeight > 0 ? _appliedHeight : ViewModel.MaxPopupHeight;
            PlaceWindow(ViewModel.PopupWidth, provisional);
            RootGrid.UpdateLayout();
        }

        var (width, height) = ComputeContentSize();
        PlaceWindow(width, height);

        if (!wasOpen)
        {
            _isOpen = true;
            AppWindow.Show(true);
        }
        Activate();
        BringToForeground();
        FocusKeyboardSink();
        SyncJamViewActive();

        if (!wasOpen)
        {
            _meterTimer.Start();
            Opened?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Hides the popup when open, shows it otherwise. A tray click that arrives within
    /// <see cref="DesignTokens.ReopenDebounce"/> after the same click light-dismissed the popup is treated as "close".
    /// </summary>
    public void Toggle(RECT? iconBounds, POINT anchor)
    {
        if (_isClosed) return;
        if (_isOpen)
        {
            HidePopup();
            return;
        }
        if (_lastLightDismiss is TimeSpan dismissed && _clock.Elapsed - dismissed <= DesignTokens.ReopenDebounce)
        {
            _lastLightDismiss = null;
            return;
        }
        ShowAt(iconBounds, anchor);
    }

    /// <summary>Hides the popup (Esc at the last layer, device activation, Settings, Quit...).</summary>
    public void HidePopup() => HideCore(lightDismiss: false);

    // ------------------------------------------------------------------ ICaptureTarget (screenshot mode)

    /// <summary>The element rendered by the screenshot harness.</summary>
    public FrameworkElement CaptureRoot => RootGrid;

    /// <summary>Lays the popup out off-screen (never activated) at its content size with <paramref name="theme"/>.</summary>
    public void ShowForCapture(ElementTheme theme)
    {
        if (_isClosed) return;
        RootGrid.RequestedTheme = theme;
        if (!ViewModel.IsOpen) ViewModel.OnOpened();
        ApplyMetrics();
        ApplySurface();
        EnsureJamContent();
        TrackUntrackedChips();
        UpdateHeaderChipsRow();
        CaptureSupport.ShowOffscreen(this, ViewModel.PopupWidth, ViewModel.MaxPopupHeight);
        RootGrid.UpdateLayout();
        var (width, height) = ComputeContentSize();
        CaptureSupport.ShowOffscreen(this, width, height);
        _appliedWidth = width;
        _appliedHeight = height;
        RootGrid.UpdateLayout();
        SyncJamViewActive(forceActive: ViewModel.IsJamTab);
    }

    // ------------------------------------------------------------------ setup

    private void InitializeGlyphs()
    {
        EditButton.Glyph = MaterialSymbols.Edit;
        EditButton.CheckedGlyph = MaterialSymbols.Check;
        SettingsButton.Glyph = MaterialSymbols.Settings;
        MoreButton.Glyph = MaterialSymbols.MoreVert;
        StatusOutputIcon.Glyph = MaterialSymbols.VolumeUp;
        StatusInputIcon.Glyph = MaterialSymbols.Mic;
        BluetoothIcon.Glyph = MaterialSymbols.Bluetooth;
        NoAppsIcon.Glyph = MaterialSymbols.VolumeOff;
        TierBIcon.Glyph = MaterialSymbols.Info;
        TierBDismissButton.Glyph = MaterialSymbols.Close;
        JamFallbackIcon.Glyph = MaterialSymbols.Piano;
        JamOpenButton.Glyph = MaterialSymbols.OpenInNew;
        HeartIcon.Glyph = MaterialSymbols.Favorite;
        HeartFilledIcon.Glyph = MaterialSymbols.Favorite;
        ToolTipService.SetToolTip(TierBInstallButton, ViewModel.TierBCalloutDetail);
    }

    private void InitializeTabs()
    {
        TabGroup.Items.Add(new M3Segment { Glyph = MaterialSymbols.VolumeUp, Label = "Output Devices" });
        TabGroup.Items.Add(new M3Segment { Glyph = MaterialSymbols.Mic, Label = "Input Devices" });
        TabGroup.Items.Add(new M3Segment { Glyph = MaterialSymbols.Piano, Label = "Jam Room" });
        TabGroup.SelectedIndex = ViewModel.SelectedTabIndex;
    }

    /// <summary>Default chips (scene, recorder, sleep timer); each binds to its shared view model and self-hides when idle.</summary>
    private void InitializeHeaderChips()
    {
        AddHeaderChip(new SceneChip());
        AddHeaderChip(new RecorderChip());
        AddHeaderChip(new SleepTimerChip());
    }

    private void TrackChip(UIElement chip)
    {
        if (!_trackedChips.Add(chip)) return;
        chip.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => UpdateHeaderChipsRow());
    }

    private void TrackUntrackedChips()
    {
        foreach (UIElement child in HeaderChipsHost.Children) TrackChip(child);
    }

    private void UpdateHeaderChipsRow()
    {
        bool any = false;
        foreach (UIElement child in HeaderChipsHost.Children)
        {
            if (child.Visibility == Visibility.Visible) { any = true; break; }
        }
        var wanted = any ? Visibility.Visible : Visibility.Collapsed;
        if (HeaderChipsRow.Visibility != wanted) HeaderChipsRow.Visibility = wanted;
    }

    // ------------------------------------------------------------------ show / hide internals

    private void HideCore(bool lightDismiss)
    {
        if (!_isOpen) return;
        _isOpen = false;
        if (lightDismiss) _lastLightDismiss = _clock.Elapsed;
        _meterTimer.Stop();
        CancelReorder();
        CloseOpenPopups();
        AppWindow.Hide();
        ViewModel.OnClosed();
        SyncJamViewActive();
        Closed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Closes flyouts / menus / tooltips of the popup. Windowed flyouts (<c>ShouldConstrainToRootBounds=False</c>) are
    /// separate owned HWNDs that would otherwise stay on screen after the popup window is hidden.
    /// </summary>
    private void CloseOpenPopups()
    {
        _overflowMenu?.Hide();
        var root = RootGrid.XamlRoot;
        if (root is null) return;
        foreach (Popup popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(root))
        {
            popup.IsOpen = false;
        }
    }

    private void PlaceWindow(double widthDip, double heightDip)
    {
        AcrylicWindowHelper.PositionNearTray(this, _lastIconBounds, _lastAnchor, widthDip, heightDip);
        AcrylicWindowHelper.ApplyRoundedRegion(Hwnd, DesignTokens.PopupCornerRadius);
        _appliedWidth = widthDip;
        _appliedHeight = heightDip;
    }

    private void BringToForeground()
    {
        if (Win32.GetForegroundWindow() != Hwnd) Win32.RestoreAndActivate(Hwnd);
    }

    private void FocusKeyboardSink()
    {
        var root = RootGrid.XamlRoot;
        var focused = root is null ? null : FocusManager.GetFocusedElement(root) as DependencyObject;
        if (focused is TextBox) return;
        KeyboardSink.Focus(FocusState.Programmatic);
    }

    /// <summary>
    /// Content height (header + status + chips + body + footer + padding), clamped to the popup size's max height
    /// (DIPs). The Jam tab always uses the max height so its hosted view gets a bounded height.
    /// </summary>
    private (double Width, double Height) ComputeContentSize()
    {
        double max = ViewModel.MaxPopupHeight;
        if (ViewModel.IsJamTab) return (ViewModel.PopupWidth, max);
        double padding = ViewModel.ContentPadding;
        double content = Header.DesiredSize.Height + StatusRow.DesiredSize.Height + HeaderChipsRow.DesiredSize.Height
            + BodyPanel.DesiredSize.Height + Footer.DesiredSize.Height
            + ChromeGrid.RowSpacing * (ChromeGrid.RowDefinitions.Count - 1) + padding * 2;
        double height = Math.Min(Math.Ceiling(content), max);
        if (height <= padding * 2) height = Math.Min(max, DesignTokens.RowMinHeight * 4);
        return (ViewModel.PopupWidth, height);
    }

    private void OnRootLayoutUpdated(object? sender, object e)
    {
        UpdateHeaderChipsRow();
        if (!_isOpen || _resizePending || _isClosed) return;
        var (width, height) = ComputeContentSize();
        if (Math.Abs(height - _appliedHeight) < 1.0 && Math.Abs(width - _appliedWidth) < 0.5) return;
        _resizePending = true;
        // Deferred: resizing the window from inside a layout pass would re-enter layout.
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            _resizePending = false;
            if (!_isOpen || _isClosed) return;
            var (w, h) = ComputeContentSize();
            if (Math.Abs(h - _appliedHeight) < 1.0 && Math.Abs(w - _appliedWidth) < 0.5) return;
            PlaceWindow(w, h);
        });
    }

    private void ApplyMetrics()
    {
        ChromeGrid.Padding = new Thickness(ViewModel.ContentPadding);
    }

    private void ApplyTheme()
    {
        RootGrid.RequestedTheme = ViewModel.Appearance switch
        {
            AppearanceMode.Light => ElementTheme.Light,
            AppearanceMode.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        ApplyFrameTheme();
    }

    private void ApplyFrameTheme()
        => AcrylicWindowHelper.ApplyFrameTheme(Hwnd, RootGrid.ActualTheme == ElementTheme.Dark);

    /// <summary>Solid M3 surface, or Mica tint + translucent surface with "Translucent background".</summary>
    private void ApplySurface()
    {
        bool translucent = AcrylicWindowHelper.ApplySurfaceBackdrop(this, ViewModel.TranslucentBackground);
        SurfaceBorder.Opacity = translucent ? DesignTokens.TranslucentSurfaceOpacity : 1.0;
    }

    private void OnRootActualThemeChanged(FrameworkElement sender, object args) => ApplyFrameTheme();

    // ------------------------------------------------------------------ status line

    private void OnStatusRowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Each name gets half of the free width and is elided in the middle (parity §2).
        double perName = Math.Max(48, Math.Floor((e.NewSize.Width - StatusLineChromeWidth) / 2));
        if (Math.Abs(StatusOutputText.MaxWidth - perName) >= 0.5) StatusOutputText.MaxWidth = perName;
        if (Math.Abs(StatusInputText.MaxWidth - perName) >= 0.5) StatusInputText.MaxWidth = perName;
    }

    // ------------------------------------------------------------------ overflow menu (docs/UI_POPUP_API.md §5.3)

    private void OnMoreButtonClick(object? sender, RoutedEventArgs e) => ShowOverflowMenu();

    private void ShowOverflowMenu()
    {
        // Items of OverflowMenuItems may still belong to the previous menu instance.
        _overflowMenu?.Hide();
        _overflowMenu?.Items.Clear();

        var menu = M3Menu.Create(FlyoutPlacementMode.BottomEdgeAlignedRight);
        menu.ShouldConstrainToRootBounds = false;
        foreach (MenuFlyoutItemBase item in OverflowMenuItems) menu.Items.Add(item);
        if (OverflowMenuItems.Count > 0) M3Menu.AddSeparator(menu);
        OverflowMenuOpening?.Invoke(this, menu);

        // Built-ins: feature submenus (each hides itself when its service is unavailable), then app actions.
        SceneMenu.AddTo(menu, RootGrid);
        SleepTimerMenu.AddTo(menu, RootGrid);
        M3Menu.AddSeparator(menu);
        M3Menu.AddItem(menu, "Open Jam Room window", MaterialSymbols.Piano, () => ViewModel.OpenJamRoomCommand.Execute(null));
        M3Menu.AddItem(menu, "Settings", MaterialSymbols.Settings, () => ViewModel.OpenSettingsCommand.Execute(null));
        M3Menu.AddSeparator(menu);
        M3Menu.AddItem(menu, "Quit FineTune", MaterialSymbols.PowerSettingsNew, () => ViewModel.QuitCommand.Execute(null), "Ctrl+Q");

        _overflowMenu = menu;
        menu.ShowAt(MoreButton);
    }

    // ------------------------------------------------------------------ Jam tab slot (docs/UI_POPUP_API.md §5.1)

    private void EnsureJamContent()
    {
        if (!ViewModel.IsJamTab || JamTabHost.Content is not null || _jamFactoryUsed || JamTabContentFactory is null) return;
        _jamFactoryUsed = true;
        try
        {
            JamTabHost.Content = JamTabContentFactory();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NullReferenceException or System.Runtime.InteropServices.COMException)
        {
            // The fallback card stays visible (it opens the pop-out window instead).
            Debug.WriteLine("FineTune: Jam tab content could not be created: " + ex.Message);
        }
    }

    private void OnJamContentChanged()
    {
        JamFallbackCard.Visibility = JamTabHost.Content is null ? Visibility.Visible : Visibility.Collapsed;
        _lastJamViewActive = null;
        SyncJamViewActive();
    }

    /// <summary>Content exposing <c>bool IsViewActive</c> polls only while the popup is open on the Jam tab.</summary>
    private void SyncJamViewActive(bool? forceActive = null)
    {
        object? content = JamTabHost.Content;
        if (content is null) return;
        bool active = forceActive ?? ViewModel.IsJamTabVisible;
        if (_lastJamViewActive == active) return;
        PropertyInfo? property = content.GetType().GetProperty("IsViewActive", BindingFlags.Public | BindingFlags.Instance);
        if (property is null || property.PropertyType != typeof(bool) || !property.CanWrite) return;
        try
        {
            property.SetValue(content, active);
            _lastJamViewActive = active;
        }
        catch (TargetInvocationException ex)
        {
            Debug.WriteLine("FineTune: IsViewActive failed: " + ex.InnerException?.Message);
        }
    }

    // ------------------------------------------------------------------ transitions (M3Motion springs)

    private void AnimateTabChange(int from, int to)
    {
        UIElement target = to == TrayPopupViewModel.JamTab ? JamPanel : BodyScroll;
        float direction = to > from ? 1f : -1f;
        // After the Visibility bindings applied: the incoming element must be in the tree.
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Normal, () =>
            SpringIn(target, new Vector3(direction * TabSlideDistance, 0, 0), 0f, M3Motion.DefaultSpatial, M3Motion.DefaultEffects));
    }

    private void AnimateEditModeChange()
    {
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Normal, () =>
            SpringIn(BodyScroll, new Vector3(0, EditLiftDistance, 0), 0.4f, M3Motion.FastSpatial, M3Motion.FastEffects));
    }

    /// <summary>Springs <paramref name="element"/> from an offset / opacity to rest (instant when animations are off).</summary>
    private static void SpringIn(UIElement element, Vector3 fromOffset, float fromOpacity, SpringSpec spatial, SpringSpec effects)
    {
        if (!M3Motion.AnimationsEnabled)
        {
            element.Translation = Vector3.Zero;
            element.Opacity = 1.0;
            return;
        }
        var compositor = M3Motion.Compositor;
        var translation = M3Motion.CreateVector3Spring(compositor, spatial);
        translation.Target = "Translation";
        translation.InitialValue = fromOffset;
        translation.FinalValue = Vector3.Zero;
        element.StartAnimation(translation);

        var opacity = M3Motion.CreateScalarSpring(compositor, effects);
        opacity.Target = "Opacity";
        opacity.InitialValue = fromOpacity;
        opacity.FinalValue = 1f;
        element.StartAnimation(opacity);
    }

    // ------------------------------------------------------------------ window events

    private void OnMeterTick(DispatcherQueueTimer sender, object args)
    {
        if (!_isOpen) return;
        ViewModel.UpdateMeters();
    }

    private void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated) return;
        if (!_isOpen || ViewModel.IsExternalDialogOpen) return;
        // Checked after the activation change settles: windowed flyouts / menus owned by this window keep it open.
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Normal, CheckLightDismiss);
    }

    private void CheckLightDismiss()
    {
        if (!_isOpen || _isClosed || ViewModel.IsExternalDialogOpen) return;
        IntPtr foreground = Win32.GetForegroundWindow();
        if (foreground != IntPtr.Zero)
        {
            if (foreground == Hwnd) return;
            if (Win32.GetAncestor(foreground, Win32.GA_ROOTOWNER) == Hwnd) return;
        }
        HideCore(lightDismiss: true);
    }

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        // Alt+F4 / system close while visible: the popup is reused for the app lifetime, so hide instead of destroying
        // it. A close of the hidden window (shell shutdown: HidePopup() then Close()) goes through.
        if (_isClosed || !_isOpen) return;
        args.Cancel = true;
        HidePopup();
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        if (_isClosed) return;
        bool wasOpen = _isOpen;
        _isClosed = true;
        _isOpen = false;
        _meterTimer.Stop();
        _meterTimer.Tick -= OnMeterTick;
        CancelReorder();
        _overflowMenu?.Items.Clear();
        _overflowMenu = null;
        Activated -= OnWindowActivated;
        AppWindow.Closing -= OnAppWindowClosing;
        RootGrid.LayoutUpdated -= OnRootLayoutUpdated;
        RootGrid.ActualThemeChanged -= OnRootActualThemeChanged;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.CloseRequested -= OnCloseRequested;
        ViewModel.OpenUriRequested -= OnOpenUriRequested;
        ViewModel.ActivateAppRequested -= OnActivateAppRequested;
        ViewModel.ScrollIntoViewRequested -= OnScrollIntoViewRequested;
        ViewModel.ExternalDialogClosed -= OnExternalDialogClosed;
        ViewModel.AppEQExpanded -= OnAppEQExpanded;
        ViewModel.Nav.TabSelectedByKeyboard -= OnTabSelectedByKeyboard;
        ThemeService.Current.Detach(RootGrid);
        if (wasOpen)
        {
            ViewModel.OnClosed();
            Closed?.Invoke(this, EventArgs.Empty);
        }
    }

    // ------------------------------------------------------------------ view-model events

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(TrayPopupViewModel.PopupSize):
            case nameof(TrayPopupViewModel.Metrics):
            case nameof(TrayPopupViewModel.PopupWidth):
            case nameof(TrayPopupViewModel.ContentPadding):
            case nameof(TrayPopupViewModel.MaxPopupHeight):
                ApplyMetrics();
                if (_isOpen)
                {
                    RootGrid.UpdateLayout();
                    var (w, h) = ComputeContentSize();
                    PlaceWindow(w, h);
                }
                break;
            case nameof(TrayPopupViewModel.Appearance):
                ApplyTheme();
                break;
            case nameof(TrayPopupViewModel.TranslucentBackground):
                ApplySurface();
                break;
            case nameof(TrayPopupViewModel.IsEditMode):
                CancelReorder();
                if (_isOpen) AnimateEditModeChange();
                break;
            case nameof(TrayPopupViewModel.SelectedTabIndex):
                CancelReorder();
                EnsureJamContent();
                if (_isOpen) AnimateTabChange(ViewModel.PreviousTabIndex, ViewModel.SelectedTabIndex);
                break;
            case nameof(TrayPopupViewModel.IsJamTabVisible):
                SyncJamViewActive();
                break;
        }
    }

    private void OnCloseRequested(object? sender, EventArgs e) => HidePopup();

    private void OnOpenUriRequested(object? sender, Uri uri) => _ = LaunchUriAsync(uri);

    private static async Task LaunchUriAsync(Uri uri)
    {
        try
        {
            await Launcher.LaunchUriAsync(uri);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            Debug.WriteLine("FineTune: could not open " + uri + ": " + ex.Message);
        }
    }

    /// <summary>App icon click: restore / bring the app's main window to the foreground.</summary>
    private void OnActivateAppRequested(object? sender, AudioApp app)
    {
        var pids = new List<uint>();
        if (app.PrimaryProcessId != 0) pids.Add(app.PrimaryProcessId);
        foreach (uint pid in app.ProcessIds)
        {
            if (pid != 0 && !pids.Contains(pid)) pids.Add(pid);
        }
        if (pids.Count == 0) return;
        // While the popup is still the foreground window it may hand the foreground to the app; the popup then
        // light-dismisses itself through the deactivation.
        Win32.ActivateProcessWindow(pids);
    }

    private void OnExternalDialogClosed(object? sender, EventArgs e)
    {
        // The AutoEQ file dialog closed: re-show / re-anchor the popup (light dismiss was suppressed meanwhile).
        if (_isClosed) return;
        if (_isOpen) ShowAt(_lastIconBounds, _lastAnchor);
    }

    private void OnTabSelectedByKeyboard(object? sender, int tab)
    {
        _lastInputWasKeyboard = true;
        // Jam tab: move focus into the hosted view (after it is laid out); device tabs: back to the keyboard anchor.
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (!_isOpen || _isClosed) return;
            if (tab == TrayPopupViewModel.JamTab)
            {
                if (FocusManager.FindFirstFocusableElement(JamPanel) is UIElement first
                    && first.Focus(FocusState.Keyboard))
                {
                    return;
                }
            }
            FocusKeyboardSink();
        });
    }

    // ------------------------------------------------------------------ footer

    private void SetDonateHighlight(bool on)
    {
        // Parity: outline heart in onSurfaceVariant → filled heart in the accent (tertiary) colour on hover / focus.
        M3Motion.AnimateOpacity(HeartFilledIcon, on ? 1f : 0f, M3Motion.FastEffects);
        M3Motion.AnimateOpacity(HeartIcon, on ? 0f : 1f, M3Motion.FastEffects);
        M3Motion.AnimateScale(HeartFilledIcon, on ? new Vector3(1.1f, 1.1f, 1f) : Vector3.One, M3Motion.FastSpatial);
    }

    private void OnDonatePointerEntered(object sender, PointerRoutedEventArgs e) => SetDonateHighlight(true);

    private void OnDonatePointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (DonateButton.FocusState != FocusState.Keyboard) SetDonateHighlight(false);
    }

    private void OnDonateGotFocus(object sender, RoutedEventArgs e)
    {
        if (DonateButton.FocusState == FocusState.Keyboard) SetDonateHighlight(true);
    }

    private void OnDonateLostFocus(object sender, RoutedEventArgs e) => SetDonateHighlight(false);

    // ------------------------------------------------------------------ keyboard

    private void OnRootPointerPressed(object sender, PointerRoutedEventArgs e) => _lastInputWasKeyboard = false;

    private void OnRootPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Handled || !_isOpen) return;
        if (!TryMapKey(e.Key, out PopupNavKey key)) return;

        var root = RootGrid.XamlRoot;
        var focused = root is null ? null : FocusManager.GetFocusedElement(root) as DependencyObject;
        // Inline editors (EditablePercentage / EditablePriority / preset names / AutoEQ search) own their keys.
        if (focused is TextBox or PasswordBox or RichEditBox) return;

        bool control = IsKeyDown(VirtualKey.Control);
        bool shift = IsKeyDown(VirtualKey.Shift);
        if (IsKeyDown(VirtualKey.Menu)) return;

        if (ViewModel.IsJamTab)
        {
            // The Jam tab's controls own every key except the popup-level shortcuts. Esc goes through the bubbling
            // KeyDown handler so a hosted control can consume it first.
            bool shortcut = control && key is PopupNavKey.Tab or PopupNavKey.Q or (>= PopupNavKey.Digit1 and <= PopupNavKey.Digit9);
            bool escapeFromSink = key == PopupNavKey.Escape && (focused is null || ReferenceEquals(focused, KeyboardSink));
            if (!shortcut && !escapeFromSink) return;
        }
        else if (!control
            && key is PopupNavKey.Enter or PopupNavKey.Space
            && focused is Control { FocusState: FocusState.Keyboard } focusedControl
            && !ReferenceEquals(focusedControl, KeyboardSink)
            && focusedControl is ButtonBase or ToggleSwitch or ComboBox or M3ControlBase)
        {
            // Enter / Space on a control the user tabbed to activates that control, not the focused row.
            return;
        }

        _lastInputWasKeyboard = true;
        if (ViewModel.HandleKey(key, shift, control))
        {
            e.Handled = true;
            if (_isOpen && !ViewModel.IsJamTab && key is PopupNavKey.Tab or PopupNavKey.Up or PopupNavKey.Down) FocusKeyboardSink();
        }
    }

    /// <summary>Bubbling Esc on the Jam tab (after the hosted controls had their chance).</summary>
    private void OnRootKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Handled || !_isOpen || !ViewModel.IsJamTab || e.Key != VirtualKey.Escape) return;
        _lastInputWasKeyboard = true;
        if (ViewModel.HandleKey(PopupNavKey.Escape, shift: false, control: false)) e.Handled = true;
    }

    private static bool IsKeyDown(VirtualKey key)
        => (InputKeyboardSource.GetKeyStateForCurrentThread(key) & CoreVirtualKeyStates.Down) == CoreVirtualKeyStates.Down;

    /// <summary>VirtualKey → <see cref="PopupNavKey"/> (docs/UI_POPUP_API.md §7).</summary>
    internal static bool TryMapKey(VirtualKey virtualKey, out PopupNavKey key)
    {
        switch (virtualKey)
        {
            case VirtualKey.Up: key = PopupNavKey.Up; return true;
            case VirtualKey.Down: key = PopupNavKey.Down; return true;
            case VirtualKey.Left: key = PopupNavKey.Left; return true;
            case VirtualKey.Right: key = PopupNavKey.Right; return true;
            case VirtualKey.Back: key = PopupNavKey.Backspace; return true;
            case VirtualKey.Enter: key = PopupNavKey.Enter; return true;
            case VirtualKey.Space: key = PopupNavKey.Space; return true;
            case VirtualKey.Escape: key = PopupNavKey.Escape; return true;
            case VirtualKey.Tab: key = PopupNavKey.Tab; return true;
            case VirtualKey.M: key = PopupNavKey.M; return true;
            case VirtualKey.Q: key = PopupNavKey.Q; return true;
        }
        if (virtualKey >= VirtualKey.Number0 && virtualKey <= VirtualKey.Number9)
        {
            key = PopupNavKey.Digit0 + (virtualKey - VirtualKey.Number0);
            return true;
        }
        if (virtualKey >= VirtualKey.NumberPad0 && virtualKey <= VirtualKey.NumberPad9)
        {
            key = PopupNavKey.Digit0 + (virtualKey - VirtualKey.NumberPad0);
            return true;
        }
        key = default;
        return false;
    }

    // ------------------------------------------------------------------ scroll into view

    private void OnScrollIntoViewRequested(object? sender, INavigableRow row)
    {
        bool center = _lastInputWasKeyboard;
        // Low priority: let row expansion (EQ panel, inspector) and list rebuilds lay out first.
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => ScrollRowIntoView(row, center ? ScrollMode.Center : ScrollMode.Minimal));
    }

    private void OnAppEQExpanded(object? sender, AppRowViewModel row)
    {
        // Parity §5: a mouse expand scrolls the row's top to the viewport top (keyboard toggles centre instead).
        if (_lastInputWasKeyboard) return;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => ScrollRowIntoView(row, ScrollMode.Top));
    }

    private enum ScrollMode
    {
        Minimal,
        Center,
        Top,
    }

    private void ScrollRowIntoView(INavigableRow row, ScrollMode mode)
    {
        if (!_isOpen || _isClosed || ViewModel.IsJamTab) return;
        FrameworkElement? element = row switch
        {
            DeviceRowViewModel device => DevicesList.ContainerFromItem(device) as FrameworkElement,
            AppRowViewModel app => (ViewModel.IsEditMode
                ? (AppsGrid.ContainerFromItem(app) ?? IgnoredGrid.ContainerFromItem(app))
                : AppsList.ContainerFromItem(app)) as FrameworkElement,
            _ => null,
        };
        if (element is null || BodyScroll.Content is not UIElement content) return;

        double top;
        try
        {
            top = element.TransformToVisual(content).TransformPoint(new Point(0, 0)).Y;
        }
        catch (ArgumentException)
        {
            return; // the container left the tree (list rebuilt)
        }
        double height = element.ActualHeight;
        double viewport = BodyScroll.ViewportHeight;
        double offset = BodyScroll.VerticalOffset;
        double target;
        switch (mode)
        {
            case ScrollMode.Center:
                // Spec: autoscroll the keyboard-focused row to the centre of the viewport.
                target = top + height / 2 - viewport / 2;
                break;
            case ScrollMode.Top:
                target = top;
                break;
            default:
                if (top < offset) target = top;
                else if (top + height > offset + viewport) target = height > viewport ? top : top + height - viewport;
                else return;
                break;
        }
        target = Math.Clamp(target, 0, Math.Max(0, BodyScroll.ScrollableHeight));
        if (Math.Abs(target - offset) < 0.5) return;
        BodyScroll.ChangeView(null, target, null, disableAnimation: !M3Motion.AnimationsEnabled);
    }

    // ------------------------------------------------------------------ Edit Mode drag reorder

    private sealed class ReorderState
    {
        public required DeviceRowViewModel Row { get; init; }
        public required int From { get; init; }
        public required double StartY { get; init; }
        public required FrameworkElement[] Containers { get; init; }
        public required double[] Tops { get; init; }
        public required double[] Heights { get; init; }
        public required float[] Shifts { get; init; }
        public int Target { get; set; }
    }

    private void OnDeviceReorderDrag(object? sender, ReorderDragEventArgs e)
    {
        switch (e.Phase)
        {
            case ReorderDragPhase.Started:
                BeginReorder(e);
                break;
            case ReorderDragPhase.Moved:
                UpdateReorder(e);
                break;
            case ReorderDragPhase.Completed:
                CompleteReorder(e);
                break;
            case ReorderDragPhase.Canceled:
                CancelReorder();
                break;
        }
    }

    private void BeginReorder(ReorderDragEventArgs e)
    {
        CancelReorder();
        if (!_isOpen || !ViewModel.IsEditMode) return;
        int count = ViewModel.DeviceRows.Count;
        int from = ViewModel.DeviceRows.IndexOf(e.Row);
        if (from < 0 || count < 2) return;

        var containers = new FrameworkElement[count];
        var tops = new double[count];
        var heights = new double[count];
        for (int i = 0; i < count; i++)
        {
            if (DevicesList.ContainerFromIndex(i) is not FrameworkElement container) return;
            containers[i] = container;
            try
            {
                tops[i] = container.TransformToVisual(DevicesList).TransformPoint(new Point(0, 0)).Y;
            }
            catch (ArgumentException)
            {
                return;
            }
            heights[i] = container.ActualHeight;
        }

        _reorder = new ReorderState
        {
            Row = e.Row,
            From = from,
            StartY = e.Position.Y,
            Containers = containers,
            Tops = tops,
            Heights = heights,
            Shifts = new float[count],
            Target = from,
        };
        var dragged = containers[from];
        Canvas.SetZIndex(dragged, 1);
        dragged.Opacity = 0.92;
        M3Motion.AnimateScale(dragged, new Vector3(1.02f, 1.02f, 1f), M3Motion.FastSpatial);
        dragged.RenderTransform = new TranslateTransform();
    }

    private void UpdateReorder(ReorderDragEventArgs e)
    {
        var state = _reorder;
        if (state is null) return;
        if (!ReferenceEquals(state.Row, e.Row) || ViewModel.DeviceRows.Count != state.Containers.Length
            || !ReferenceEquals(ViewModel.DeviceRows[state.From], state.Row))
        {
            CancelReorder(); // the list changed under the gesture (hotplug, rebuild)
            return;
        }

        int last = state.Containers.Length - 1;
        double listBottom = state.Tops[last] + state.Heights[last];
        double dy = e.Position.Y - state.StartY;
        dy = Math.Clamp(dy, -state.Tops[state.From], listBottom - state.Tops[state.From] - state.Heights[state.From]);
        if (state.Containers[state.From].RenderTransform is TranslateTransform translate) translate.Y = dy;

        double center = state.Tops[state.From] + state.Heights[state.From] / 2 + dy;
        int target = state.From;
        for (int i = state.From + 1; i <= last; i++)
        {
            if (center > state.Tops[i] + state.Heights[i] / 2) target = i;
        }
        for (int i = state.From - 1; i >= 0; i--)
        {
            if (center < state.Tops[i] + state.Heights[i] / 2) target = i;
        }
        state.Target = target;

        // Open a gap at the target: rows between the origin and the target spring by the dragged row's height.
        float shift = (float)(state.Heights[state.From] + DeviceRowSpacing);
        for (int i = 0; i <= last; i++)
        {
            if (i == state.From) continue;
            float y = 0;
            if (state.From < i && i <= target) y = -shift;
            else if (target <= i && i < state.From) y = shift;
            if (state.Shifts[i] == y) continue;
            state.Shifts[i] = y;
            M3Motion.AnimateTranslation(state.Containers[i], new Vector3(0, y, 0), M3Motion.FastSpatial);
        }
    }

    private void CompleteReorder(ReorderDragEventArgs e)
    {
        var state = _reorder;
        if (state is null) return;
        UpdateReorder(e);
        state = _reorder;
        if (state is null) return;
        int target = state.Target;
        var row = state.Row;
        bool changed = target != state.From;
        CancelReorder();
        if (changed && ViewModel.IsEditMode) ViewModel.MoveDeviceRow(row, target);
    }

    private void CancelReorder()
    {
        var state = _reorder;
        if (state is null) return;
        _reorder = null;
        foreach (var container in state.Containers)
        {
            StopVectorAnimation(container, "Translation");
            StopVectorAnimation(container, "Scale");
            container.Translation = Vector3.Zero;
            container.Scale = Vector3.One;
            container.RenderTransform = null;
            container.Opacity = 1.0;
            Canvas.SetZIndex(container, 0);
        }
    }

    /// <summary>Stops a running facade spring on <paramref name="property"/> ("Translation" / "Scale").</summary>
    private static void StopVectorAnimation(UIElement element, string property)
    {
        if (!M3Motion.AnimationsEnabled) return;
        var animation = M3Motion.CreateVector3Spring(M3Motion.Compositor, M3Motion.FastSpatial);
        animation.Target = property;
        element.StopAnimation(animation);
    }
}
