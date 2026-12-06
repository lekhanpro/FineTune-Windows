// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Runtime.InteropServices;
using System.Windows.Input;
using FineTune.Components.Jam;
using FineTune.Material;
using FineTune.Material.ColorScience;
using FineTune.ViewModels.JamRoom;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;
using Windows.System;
using Color = Windows.UI.Color;
using JamRoomViewModel = FineTune.ViewModels.JamRoom.JamRoomViewModel;

namespace FineTune.Views;

/// <summary>
/// Pop-out Jam Room window (spec: 720 × 520). Hosts <see cref="JamTabView"/> — the same content as the popup's Jam
/// tab, sharing one <see cref="JamRoomViewModel"/> — under a slim Material 3 title bar that extends into the caption
/// area. Created by the composition root through <c>ServiceResolver.TryCreate("FineTune.Views.JamRoomWindow")</c>
/// (constructor-injected view model); the constructor never activates the window.
/// <para>Status polling: the tab view attaches to the room while it is loaded and <see cref="JamTabView.IsViewActive"/>;
/// the window clears that flag while hidden or minimized. Accelerators: Ctrl+Space start / stop the room, Ctrl+R
/// record / stop, Ctrl+T tap tempo, Ctrl+Up / Ctrl+Down tempo ±1 BPM, Ctrl+W close.</para>
/// </summary>
public sealed partial class JamRoomWindow : Window, ICaptureTarget
{
    public const double DefaultWidth = 720;
    public const double DefaultHeight = 520;

    private readonly JamRoomViewModel _vm;
    private readonly JamTabView _tab;
    private readonly MaterialIcon _titleIcon;
    private bool _closed;
    private bool _captureMode;

    public JamRoomWindow(JamRoomViewModel viewModel)
    {
        _vm = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        InitializeComponent();

        _titleIcon = new MaterialIcon { Glyph = MaterialSymbols.Piano, Size = 20, Fill = true };
        TitleIconHost.Child = _titleIcon;
        AutomationProperties.SetName(WindowRoot, "Jam Room");

        _tab = new JamTabView
        {
            ViewModel = _vm,
            ShowPopOutButton = false,
            IsViewActive = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        ContentHost.Children.Add(_tab);

        ConfigureChrome();
        AddAccelerators();
        ApplyThemeColors();

        WindowRoot.ActualThemeChanged += (_, _) => ApplyThemeColors();
        ThemeService.Current.ThemeChanged += OnThemeChanged;
        Activated += OnActivated;
        AppWindow.Changed += OnAppWindowChanged;
        Closed += OnClosed;
    }

    /// <summary>The shared room view model.</summary>
    public JamRoomViewModel ViewModel => _vm;

    /// <summary>The hosted Jam Room content.</summary>
    public JamTabView TabView => _tab;

    /// <summary>The window has been closed (the shell creates a new instance next time).</summary>
    public bool IsClosed => _closed;

    /// <inheritdoc />
    public FrameworkElement CaptureRoot => WindowRoot;

    /// <inheritdoc />
    public void ShowForCapture(ElementTheme theme)
    {
        _captureMode = true;
        WindowRoot.RequestedTheme = theme;
        CaptureSupport.ShowOffscreen(this, DefaultWidth, DefaultHeight);
        UpdateViewActive();
        ApplyThemeColors();
    }

    // ------------------------------------------------------------------ chrome

    private void ConfigureChrome()
    {
        try
        {
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(TitleBarRoot);
            AppWindow.Title = "Jam Room · FineTune";
            string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "FineTune.ico");
            if (File.Exists(icon)) AppWindow.SetIcon(icon);
            if (AppWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.IsResizable = true;
                presenter.IsMaximizable = true;
                presenter.IsMinimizable = true;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or COMException)
        {
            Program.Log("JamRoomWindow: title bar customisation unavailable: " + ex.Message);
        }
        SizeAndCenter();
    }

    /// <summary>720 × 520 DIPs at the window's DPI, centred in the work area of its display.</summary>
    private void SizeAndCenter()
    {
        try
        {
            IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            double scale = CaptureSupport.WindowScale(hwnd);
            int width = (int)Math.Ceiling(DefaultWidth * scale);
            int height = (int)Math.Ceiling(DefaultHeight * scale);
            RectInt32 work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            width = Math.Min(width, work.Width);
            height = Math.Min(height, work.Height);
            int x = work.X + Math.Max(0, (work.Width - width) / 2);
            int y = work.Y + Math.Max(0, (work.Height - height) / 2);
            AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or COMException)
        {
            AppWindow.Resize(new SizeInt32((int)DefaultWidth, (int)DefaultHeight));
        }
    }

    /// <summary>Keeps the drag region clear of the system caption buttons.</summary>
    private void UpdateCaptionInset()
    {
        try
        {
            double scale = CaptureSupport.WindowScale(WinRT.Interop.WindowNative.GetWindowHandle(this));
            int inset = AppWindow.TitleBar.RightInset;
            if (inset > 0) CaptionInsetColumn.Width = new GridLength(inset / scale);
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            // Keep the XAML default inset (138 DIPs).
        }
    }

    private void ApplyThemeColors()
    {
        bool dark = WindowRoot.ActualTheme == ElementTheme.Dark;
        ThemeService theme = ThemeService.Current;
        _titleIcon.Foreground = theme.GetBrush(MaterialColorRole.Primary, WindowRoot);
        try
        {
            AppWindowTitleBar bar = AppWindow.TitleBar;
            Color onSurface = theme.GetColor(MaterialColorRole.OnSurface, dark);
            Color variant = theme.GetColor(MaterialColorRole.OnSurfaceVariant, dark);
            bar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
            bar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
            bar.ButtonForegroundColor = onSurface;
            bar.ButtonInactiveForegroundColor = variant;
            bar.ButtonHoverForegroundColor = onSurface;
            bar.ButtonHoverBackgroundColor = WithAlpha(onSurface, M3StateLayer.Hover);
            bar.ButtonPressedForegroundColor = onSurface;
            bar.ButtonPressedBackgroundColor = WithAlpha(onSurface, M3StateLayer.Pressed + 0.02);
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            // Caption button colours are cosmetic.
        }
        UpdateCaptionInset();
    }

    private static Color WithAlpha(Color c, double opacity) =>
        Color.FromArgb((byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255), c.R, c.G, c.B);

    // ------------------------------------------------------------------ keyboard

    private void AddAccelerators()
    {
        AddAccelerator(VirtualKey.Space, () => Execute(_vm.ToggleRunCommand));
        AddAccelerator(VirtualKey.R, () => Execute(RecordBarViewModel.For(_vm).ToggleRecordCommand));
        AddAccelerator(VirtualKey.T, () => Execute(MetronomeViewModel.For(_vm).TapTempoCommand));
        AddAccelerator(VirtualKey.Up, () => Execute(MetronomeViewModel.For(_vm).IncreaseBpmCommand));
        AddAccelerator(VirtualKey.Down, () => Execute(MetronomeViewModel.For(_vm).DecreaseBpmCommand));
        AddAccelerator(VirtualKey.W, Close);
        WindowRoot.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        AutomationProperties.SetHelpText(WindowRoot,
            "Ctrl+Space starts or stops the room, Ctrl+R records, Ctrl+T taps the tempo, Ctrl+Up and Ctrl+Down change the tempo, Ctrl+W closes the window.");
    }

    private void AddAccelerator(VirtualKey key, Action action)
    {
        var accelerator = new KeyboardAccelerator { Key = key, Modifiers = VirtualKeyModifiers.Control };
        accelerator.Invoked += (_, e) =>
        {
            if (_closed) return;
            try
            {
                action();
            }
            catch (ObjectDisposedException)
            {
                // The room was disposed during shutdown.
            }
            e.Handled = true;
        };
        WindowRoot.KeyboardAccelerators.Add(accelerator);
    }

    private static void Execute(ICommand command)
    {
        if (command.CanExecute(null)) command.Execute(null);
    }

    // ------------------------------------------------------------------ lifecycle

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated) UpdateViewActive();
    }

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (args.DidVisibilityChange || args.DidPresenterChange || args.DidSizeChange) UpdateViewActive();
        if (args.DidSizeChange) UpdateCaptionInset();
    }

    /// <summary>The room is polled while the window is visible and not minimized (always while captured off-screen).</summary>
    private void UpdateViewActive()
    {
        if (_closed) return;
        bool minimized = AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized };
        _tab.IsViewActive = _captureMode || (AppWindow.IsVisible && !minimized);
    }

    private void OnThemeChanged(object? sender, ThemeChangedEventArgs e) => ApplyThemeColors();

    private void OnClosed(object sender, WindowEventArgs args)
    {
        if (_closed) return;
        _closed = true;
        _tab.IsViewActive = false;
        ThemeService.Current.ThemeChanged -= OnThemeChanged;
        Activated -= OnActivated;
        AppWindow.Changed -= OnAppWindowChanged;
        ThemeService.Current.Detach(WindowRoot);
        // Unload the content so the tab view and its cards release the shared room (polling, subscriptions).
        ContentHost.Children.Clear();
    }
}
