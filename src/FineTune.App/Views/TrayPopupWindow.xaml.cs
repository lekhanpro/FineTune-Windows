// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using FineTune.Components;
using FineTune.DesignSystem;
using FineTune.Interop;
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
/// The tray popup window (spec §6 "Main Tray Popup"). Created hidden by the shell; <see cref="ShowAt"/> /
/// <see cref="Toggle"/> position it next to the tray icon (taskbar edge via <c>SHAppBarMessage</c>, per-monitor DPI)
/// and activate it. Owns: borderless topmost tool-window chrome, desktop acrylic + 12 px DWM corners, theme
/// (<see cref="AppearanceMode"/>), content-driven height (up to the popup size's max height), light dismiss
/// (suppressed around the AutoEQ file dialog), 30 fps VU polling while visible, window-level keyboard routing into
/// <see cref="PopupKeyboardNavModel"/>, Edit Mode drag-reorder of device rows, Donate / bring-app-to-front.
/// </summary>
public sealed partial class TrayPopupWindow : Window
{
    /// <summary>Gap between rows in the device list (matches the ItemsPanel spacing in XAML).</summary>
    private const double DeviceRowSpacing = 2.0;

    private readonly DispatcherQueueTimer _meterTimer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly bool _acrylic;

    private RECT? _lastIconBounds;
    private POINT _lastAnchor;
    private TimeSpan? _lastLightDismiss;
    private bool _isOpen;
    private bool _isClosed;
    private bool _resizePending;
    private double _appliedWidth;
    private double _appliedHeight;
    private bool _lastInputWasKeyboard;
    private ReorderState? _reorder;

    public TrayPopupWindow(TrayPopupViewModel viewModel, AppIconService icons)
    {
        ViewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        // App rows load their icons through the shared cache.
        RowSupport.Icons = icons ?? throw new ArgumentNullException(nameof(icons));

        InitializeComponent();
        Title = "FineTune";

        Hwnd = AcrylicWindowHelper.GetHwnd(this);
        AcrylicWindowHelper.ApplyBorderlessToolWindow(this, topmost: true);
        _acrylic = AcrylicWindowHelper.ApplyAcrylic(this, alwaysActive: true);
        FallbackSurface.Visibility = _acrylic ? Visibility.Collapsed : Visibility.Visible;
        AcrylicWindowHelper.ApplyRoundedCorners(Hwnd, DesignTokens.PopupCornerRadius);

        SettingsButton.Content = Glyphs.Settings;
        HeartGlyph.Text = Glyphs.HeartFill;
        BluetoothGlyph.Text = Glyphs.Bluetooth;
        TabPill.Items = new ObservableCollection<SegmentedPillItem>
        {
            new() { Glyph = Glyphs.Speaker, ToolTip = "Output", AutomationName = "Output devices" },
            new() { Glyph = Glyphs.Microphone, ToolTip = "Input", AutomationName = "Input devices" },
        };

        _meterTimer = DispatcherQueue.CreateTimer();
        _meterTimer.Interval = DesignTokens.VUPollInterval;
        _meterTimer.IsRepeating = true;
        _meterTimer.Tick += OnMeterTick;

        Activated += OnWindowActivated;
        base.Closed += OnWindowClosed;
        AppWindow.Closing += OnAppWindowClosing;
        RootGrid.ActualThemeChanged += (_, _) => ApplyFrameTheme();
        RootGrid.LayoutUpdated += OnRootLayoutUpdated;
        RootGrid.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnRootPointerPressed), handledEventsToo: true);

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ViewModel.CloseRequested += OnCloseRequested;
        ViewModel.OpenUriRequested += OnOpenUriRequested;
        ViewModel.ActivateAppRequested += OnActivateAppRequested;
        ViewModel.ScrollIntoViewRequested += OnScrollIntoViewRequested;
        ViewModel.ExternalDialogClosed += OnExternalDialogClosed;

        ApplyMetrics();
        ApplyTheme();
    }

    // ------------------------------------------------------------------ public API (docs/UI_POPUP_API.md §3)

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
        Closed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Closes flyouts / tooltips of the popup. Windowed flyouts (<c>ShouldConstrainToRootBounds=False</c>) are separate
    /// owned HWNDs that would otherwise stay on screen after the popup window is hidden.
    /// </summary>
    private void CloseOpenPopups()
    {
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

    /// <summary>Content height (header + body + footer + padding), clamped to the popup size's max height (DIPs).</summary>
    private (double Width, double Height) ComputeContentSize()
    {
        double padding = ViewModel.ContentPadding;
        double content = Header.DesiredSize.Height + BodyPanel.DesiredSize.Height + Footer.DesiredSize.Height
            + ChromeGrid.RowSpacing * 2 + padding * 2;
        double height = Math.Min(Math.Ceiling(content), ViewModel.MaxPopupHeight);
        if (height <= padding * 2) height = Math.Min(ViewModel.MaxPopupHeight, DesignTokens.RowMinHeight * 4);
        return (ViewModel.PopupWidth, height);
    }

    private void OnRootLayoutUpdated(object? sender, object e)
    {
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
        // Checked after the activation change settles: windowed flyouts / popups owned by this window keep it open.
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
        Activated -= OnWindowActivated;
        AppWindow.Closing -= OnAppWindowClosing;
        RootGrid.LayoutUpdated -= OnRootLayoutUpdated;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.CloseRequested -= OnCloseRequested;
        ViewModel.OpenUriRequested -= OnOpenUriRequested;
        ViewModel.ActivateAppRequested -= OnActivateAppRequested;
        ViewModel.ScrollIntoViewRequested -= OnScrollIntoViewRequested;
        ViewModel.ExternalDialogClosed -= OnExternalDialogClosed;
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
            case nameof(TrayPopupViewModel.IsEditMode):
            case nameof(TrayPopupViewModel.SelectedTabIndex):
                CancelReorder();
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

        // Enter / Space on a control the user tabbed to activates that control, not the focused row.
        if (key is PopupNavKey.Enter or PopupNavKey.Space
            && focused is Control { FocusState: FocusState.Keyboard } focusedControl
            && !ReferenceEquals(focusedControl, KeyboardSink)
            && focusedControl is ButtonBase or ToggleSwitch or ComboBox)
        {
            return;
        }

        if (key == PopupNavKey.Tab && control) return;

        _lastInputWasKeyboard = true;
        if (ViewModel.HandleKey(key, shift, control))
        {
            e.Handled = true;
            if (_isOpen && key is PopupNavKey.Tab or PopupNavKey.Up or PopupNavKey.Down) FocusKeyboardSink();
        }
    }

    private static bool IsKeyDown(VirtualKey key)
        => (InputKeyboardSource.GetKeyStateForCurrentThread(key) & CoreVirtualKeyStates.Down) == CoreVirtualKeyStates.Down;

    /// <summary>VirtualKey → <see cref="PopupNavKey"/> (docs/UI_POPUP_API.md §5.9).</summary>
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
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => ScrollRowIntoView(row, center));
    }

    private void ScrollRowIntoView(INavigableRow row, bool center)
    {
        if (!_isOpen || _isClosed) return;
        FrameworkElement? element = row switch
        {
            DeviceRowViewModel device => DevicesList.ContainerFromItem(device) as FrameworkElement,
            AppRowViewModel app => (ViewModel.IsEditMode ? AppsGrid : AppsList).ContainerFromItem(app) as FrameworkElement,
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
        if (center)
        {
            // Spec: autoscroll the keyboard-focused row to the centre of the viewport.
            target = top + height / 2 - viewport / 2;
        }
        else if (top < offset)
        {
            target = top;
        }
        else if (top + height > offset + viewport)
        {
            target = height > viewport ? top : top + height - viewport;
        }
        else
        {
            return;
        }
        target = Math.Clamp(target, 0, Math.Max(0, BodyScroll.ScrollableHeight));
        if (Math.Abs(target - offset) < 0.5) return;
        BodyScroll.ChangeView(null, target, null, disableAnimation: false);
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
            Target = from,
        };
        var dragged = containers[from];
        Canvas.SetZIndex(dragged, 1);
        dragged.Opacity = 0.85;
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

        // Open a gap at the target: rows between the origin and the target slide by the dragged row's height.
        double shift = state.Heights[state.From] + DeviceRowSpacing;
        for (int i = 0; i <= last; i++)
        {
            if (i == state.From) continue;
            double y = 0;
            if (state.From < i && i <= target) y = -shift;
            else if (target <= i && i < state.From) y = shift;
            var container = state.Containers[i];
            if (y == 0)
            {
                container.RenderTransform = null;
            }
            else if (container.RenderTransform is TranslateTransform t)
            {
                t.Y = y;
            }
            else
            {
                container.RenderTransform = new TranslateTransform { Y = y };
            }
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
            container.RenderTransform = null;
            container.Opacity = 1.0;
            Canvas.SetZIndex(container, 0);
        }
    }
}
