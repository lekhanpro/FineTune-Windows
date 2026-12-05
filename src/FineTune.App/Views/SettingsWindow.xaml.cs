// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using System.Diagnostics;
using FineTune.Components;
using FineTune.Interop;
using FineTune.Models;
using FineTune.ViewModels;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Graphics;
using Windows.Storage.Pickers;

namespace FineTune.Views;

/// <summary>
/// Settings window (spec §6): 720 × 560 DIPs, NavigationView with General / Audio / Shortcuts / Updates / About.
/// Usage (UI thread): <c>var w = new SettingsWindow(settingsVm); w.ShowAndActivate("audio");</c>.
/// Closing the window destroys it (<see cref="IsClosed"/> becomes true); create a new one next time.
/// The view model is not disposed by the window.
/// </summary>
public sealed partial class SettingsWindow : Window
{
    public const double WidthDip = 720;
    public const double HeightDip = 560;

    private readonly IntPtr _hwnd;
    private readonly DispatcherQueueTimer _relativeTimeTimer;
    private readonly List<(HotkeyRecorder Recorder, ShortcutAction Action)> _recorders = new();
    private readonly Dictionary<HotkeyRowViewModel, TextBlock> _rowStatusLabels = new();
    private bool _closed;
    private bool _dialogOpen;

    public SettingsWindow(SettingsViewModel viewModel)
    {
        ViewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        InitializeComponent();
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);

        ConfigureWindowChrome();
        LoadIcons();
        BuildClassicPreviewSegments();

        WireRecorder(TogglePopupRecorder, ShortcutAction.TogglePopup);
        WireRecorder(AppVolumeUpRecorder, ShortcutAction.FrontmostAppVolumeUp);
        WireRecorder(AppVolumeDownRecorder, ShortcutAction.FrontmostAppVolumeDown);
        WireRecorder(AppMuteToggleRecorder, ShortcutAction.FrontmostAppMuteToggle);
        WireRowStatus(ViewModel.TogglePopupHotkey, TogglePopupStatus);
        WireRowStatus(ViewModel.AppVolumeUpHotkey, AppVolumeUpStatus);
        WireRowStatus(ViewModel.AppVolumeDownHotkey, AppVolumeDownStatus);
        WireRowStatus(ViewModel.AppMuteToggleHotkey, AppMuteToggleStatus);

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ViewModel.ErrorOccurred += OnViewModelError;
        RootGrid.ActualThemeChanged += (_, _) => ApplyCaptionButtonColors();

        ApplyTheme();
        UpdateMediaKeyIndicator();
        UpdateSinkIcon();
        NavigateTo(SettingsViewModel.TabTags[0]);

        _relativeTimeTimer = DispatcherQueue.CreateTimer();
        _relativeTimeTimer.Interval = TimeSpan.FromMinutes(1);
        _relativeTimeTimer.IsRepeating = true;
        _relativeTimeTimer.Tick += (_, _) => ViewModel.RefreshRelativeTime();
        _relativeTimeTimer.Start();

        Activated += OnActivated;
        Closed += OnClosed;
        ViewModel.RefreshAll();
    }

    public SettingsViewModel ViewModel { get; }

    /// <summary>True after the window was closed (it cannot be shown again).</summary>
    public bool IsClosed => _closed;

    public IntPtr Hwnd => _hwnd;

    /// <summary>Selects a tab: "general", "audio", "shortcuts", "updates" or "about" (case-insensitive).</summary>
    public void NavigateTo(string? tag)
    {
        if (_closed) return;
        string target = string.IsNullOrWhiteSpace(tag) ? SettingsViewModel.TabTags[0] : tag.Trim();
        foreach (var item in Nav.MenuItems.OfType<NavigationViewItem>())
        {
            if (string.Equals(item.Tag as string, target, StringComparison.OrdinalIgnoreCase))
            {
                Nav.SelectedItem = item;
                ShowPage(item.Tag as string);
                return;
            }
        }
    }

    /// <summary>Shows (restoring when minimized), brings to the foreground and optionally selects a tab.</summary>
    public void ShowAndActivate(string? tag = null)
    {
        if (_closed) return;
        if (tag is not null) NavigateTo(tag);
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        AppWindow.Show();
        Activate();
        Win32.SetForegroundWindow(_hwnd);
    }

    // ------------------------------------------------------------------ window setup

    private void ConfigureWindowChrome()
    {
        Title = "FineTune Settings";
        AppWindow.Title = "FineTune Settings";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        if (MicaController.IsSupported()) SystemBackdrop = new MicaBackdrop();
        else if (DesktopAcrylicController.IsSupported()) SystemBackdrop = new DesktopAcrylicBackdrop();

        string icon = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "FineTune.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = true;
        }

        // Size 720 × 560 DIPs on the monitor under the cursor, centred in its work area.
        Win32.GetCursorPos(out POINT cursor);
        double scale = Win32.GetScaleForPoint(cursor);
        int width = (int)Math.Round(WidthDip * scale);
        int height = (int)Math.Round(HeightDip * scale);
        var area = DisplayArea.GetFromPoint(new PointInt32(cursor.X, cursor.Y), DisplayAreaFallback.Primary);
        if (area is not null)
        {
            var work = area.WorkArea;
            int x = work.X + Math.Max(0, (work.Width - width) / 2);
            int y = work.Y + Math.Max(0, (work.Height - height) / 2);
            AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
        }
        else
        {
            AppWindow.Resize(new SizeInt32(width, height));
        }
    }

    private void LoadIcons()
    {
        string png = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "FineTune.png");
        if (!File.Exists(png)) return;
        var uri = new Uri(png);
        AboutIcon.Source = new BitmapImage(uri) { DecodePixelWidth = 192 };
        TitleBarIcon.Source = new BitmapImage(uri) { DecodePixelWidth = 32 };
    }

    /// <summary>Classic HUD preview: 16 tiles in the same 7.5 : 2 proportion as the real HUD.</summary>
    private void BuildClassicPreviewSegments()
    {
        const double scale = 0.36;
        ClassicPreviewSegments.Spacing = HudStyleExtensions.ClassicSegmentSpacing * scale;
        Brush lit = LookupBrush("TextFillColorPrimaryBrush", Colors.Gray);
        Brush unlit = LookupBrush("ControlStrongFillColorDisabledBrush", Colors.LightGray);
        for (int i = 0; i < HudStyleExtensions.ClassicSegmentCount; i++)
        {
            ClassicPreviewSegments.Children.Add(new Rectangle
            {
                Width = HudStyleExtensions.ClassicSegmentSize * scale,
                Height = HudStyleExtensions.ClassicSegmentSize * scale,
                Fill = i < 10 ? lit : unlit,
            });
        }
    }

    private void ApplyTheme()
    {
        RootGrid.RequestedTheme = ViewModel.Appearance switch
        {
            AppearanceMode.Light => ElementTheme.Light,
            AppearanceMode.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        ApplyCaptionButtonColors();
    }

    private void ApplyCaptionButtonColors()
    {
        if (!AppWindowTitleBar.IsCustomizationSupported()) return;
        var bar = AppWindow.TitleBar;
        bool dark = RootGrid.ActualTheme == ElementTheme.Dark;
        bar.ButtonBackgroundColor = Colors.Transparent;
        bar.ButtonInactiveBackgroundColor = Colors.Transparent;
        bar.ButtonForegroundColor = dark ? Colors.White : Colors.Black;
        bar.ButtonInactiveForegroundColor = dark ? Windows.UI.Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF) : Windows.UI.Color.FromArgb(0x80, 0x00, 0x00, 0x00);
        bar.ButtonHoverBackgroundColor = dark ? Windows.UI.Color.FromArgb(0x15, 0xFF, 0xFF, 0xFF) : Windows.UI.Color.FromArgb(0x10, 0x00, 0x00, 0x00);
        bar.ButtonHoverForegroundColor = dark ? Colors.White : Colors.Black;
        bar.ButtonPressedBackgroundColor = dark ? Windows.UI.Color.FromArgb(0x0B, 0xFF, 0xFF, 0xFF) : Windows.UI.Color.FromArgb(0x08, 0x00, 0x00, 0x00);
        bar.ButtonPressedForegroundColor = dark ? Colors.White : Colors.Black;
    }

    // ------------------------------------------------------------------ navigation

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is NavigationViewItem item) ShowPage(item.Tag as string);
    }

    private void ShowPage(string? tag)
    {
        GeneralPage.Visibility = Vis(tag == "general");
        AudioPage.Visibility = Vis(tag == "audio");
        ShortcutsPage.Visibility = Vis(tag == "shortcuts");
        UpdatesPage.Visibility = Vis(tag == "updates");
        AboutPage.Visibility = Vis(tag == "about");
        if (tag != "shortcuts") StopAllRecorders();
        if (tag == "updates") ViewModel.RefreshRelativeTime();
        if (tag == "audio") ViewModel.RefreshAll();

        static Visibility Vis(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
    }

    // ------------------------------------------------------------------ hotkeys

    private void WireRecorder(HotkeyRecorder recorder, ShortcutAction action)
    {
        _recorders.Add((recorder, action));
        recorder.RecordingStarted += (_, _) =>
        {
            foreach (var (other, _) in _recorders)
            {
                if (!ReferenceEquals(other, recorder)) other.StopRecording();
            }
            ViewModel.BeginHotkeyRecording();
        };
        recorder.RecordingStopped += (_, _) => ViewModel.EndHotkeyRecording();
        recorder.ShortcutRecorded += (_, binding) => ViewModel.RecordHotkey(action, binding);
        recorder.ShortcutCleared += (_, _) => ViewModel.ClearHotkey(action);
    }

    private void StopAllRecorders()
    {
        foreach (var (recorder, _) in _recorders) recorder.StopRecording();
    }

    private void WireRowStatus(HotkeyRowViewModel row, TextBlock label)
    {
        _rowStatusLabels[row] = label;
        row.PropertyChanged += OnHotkeyRowPropertyChanged;
        UpdateRowStatusColor(row, label);
    }

    private void OnHotkeyRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is HotkeyRowViewModel row && _rowStatusLabels.TryGetValue(row, out var label)
            && (e.PropertyName is nameof(HotkeyRowViewModel.IsStatusWarning) or nameof(HotkeyRowViewModel.StatusText) or null or ""))
        {
            UpdateRowStatusColor(row, label);
        }
    }

    private static void UpdateRowStatusColor(HotkeyRowViewModel row, TextBlock label)
    {
        label.Foreground = row.IsStatusWarning
            ? LookupBrush("SystemFillColorCriticalBrush", Windows.UI.Color.FromArgb(0xFF, 0xC4, 0x2B, 0x1C))
            : LookupBrush("TextFillColorSecondaryBrush", Colors.Gray);
    }

    // ------------------------------------------------------------------ view model changes

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_closed) return;
        switch (e.PropertyName)
        {
            case nameof(SettingsViewModel.Appearance):
                ApplyTheme();
                break;
            case nameof(SettingsViewModel.MediaKeyStatusLevel):
                UpdateMediaKeyIndicator();
                break;
            case nameof(SettingsViewModel.SinkStatusTitle):
                UpdateSinkIcon();
                break;
            case null:
            case "":
                ApplyTheme();
                UpdateMediaKeyIndicator();
                UpdateSinkIcon();
                break;
        }
    }

    private void OnViewModelError(object? sender, string message)
    {
        if (_closed) return;
        ErrorInfoBar.Message = message;
        ErrorInfoBar.IsOpen = true;
    }

    private void UpdateMediaKeyIndicator()
    {
        MediaKeyStatusDot.Fill = ViewModel.MediaKeyStatusLevel switch
        {
            1 => LookupBrush("SystemFillColorSuccessBrush", Windows.UI.Color.FromArgb(0xFF, 0x0F, 0x7B, 0x0F)),
            2 => LookupBrush("SystemFillColorCautionBrush", Windows.UI.Color.FromArgb(0xFF, 0x9D, 0x5D, 0x00)),
            _ => LookupBrush("ControlStrongFillColorDisabledBrush", Colors.Gray),
        };
    }

    private void UpdateSinkIcon()
    {
        if (ViewModel.IsFullDspAvailable)
        {
            SinkStatusIcon.Glyph = ""; // Completed
            SinkStatusIcon.Foreground = LookupBrush("SystemFillColorSuccessBrush", Windows.UI.Color.FromArgb(0xFF, 0x0F, 0x7B, 0x0F));
        }
        else if (ViewModel.IsVirtualSinkInstalled)
        {
            SinkStatusIcon.Glyph = ""; // Warning
            SinkStatusIcon.Foreground = LookupBrush("SystemFillColorCautionBrush", Windows.UI.Color.FromArgb(0xFF, 0x9D, 0x5D, 0x00));
        }
        else
        {
            SinkStatusIcon.Glyph = ""; // Info
            SinkStatusIcon.Foreground = LookupBrush("AccentTextFillColorPrimaryBrush", Windows.UI.Color.FromArgb(0xFF, 0x00, 0x5F, 0xB8));
        }
    }

    // ------------------------------------------------------------------ actions

    private async void OnResetClick(object sender, RoutedEventArgs e)
    {
        if (_dialogOpen || _closed) return;
        _dialogOpen = true;
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = RootGrid.XamlRoot,
                RequestedTheme = RootGrid.ActualTheme,
                Title = "Reset All Settings?",
                Content = new TextBlock
                {
                    Text = "This restores every FineTune setting to its default: app volumes, mutes, boost, EQ and routing, " +
                           "pinned and ignored apps, device priorities and hidden devices, AutoEQ selections, shortcuts and preferences. " +
                           "This cannot be undone.",
                    TextWrapping = TextWrapping.Wrap,
                },
                PrimaryButtonText = "Reset",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
            };
            if (Application.Current.Resources.TryGetValue("DefaultContentDialogStyle", out var style) && style is Style dialogStyle)
                dialog.Style = dialogStyle;

            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                StopAllRecorders();
                ViewModel.ResetAllSettings();
                ApplyTheme();
            }
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    private async void OnLocateSinkSetupClick(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker
        {
            SuggestedStartLocation = PickerLocationId.Downloads,
            ViewMode = PickerViewMode.List,
        };
        picker.FileTypeFilter.Add(".exe");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, _hwnd);
        var file = await picker.PickSingleFileAsync();
        if (file is null || _closed) return;
        if (!ViewModel.SetSinkSetupPath(file.Path))
            OnViewModelError(this, $"Choose {SettingsViewModel.SinkSetupExecutableName} from the extracted FineTune Virtual Sink package.");
    }

    private void OnOpenReleasesClick(object sender, RoutedEventArgs e) => OpenUrl(SettingsViewModel.ReleasesUrl);

    private void OnDonateClick(object sender, RoutedEventArgs e) => OpenUrl(SettingsViewModel.DonateUrl);

    private void OnStarOriginalClick(object sender, RoutedEventArgs e) => OpenUrl(SettingsViewModel.OriginalRepositoryUrl);

    private void OnStarPortClick(object sender, RoutedEventArgs e) => OpenUrl(SettingsViewModel.WindowsPortRepositoryUrl);

    private void OpenUrl(string url)
    {
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            OnViewModelError(this, "Could not open " + url + ": " + ex.Message);
        }
    }

    // ------------------------------------------------------------------ lifecycle

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated) ViewModel.RefreshRelativeTime();
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        if (_closed) return;
        _closed = true;
        _relativeTimeTimer.Stop();
        StopAllRecorders();
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.ErrorOccurred -= OnViewModelError;
        foreach (var row in _rowStatusLabels.Keys) row.PropertyChanged -= OnHotkeyRowPropertyChanged;
        _rowStatusLabels.Clear();
        ViewModel.OnViewClosed();
        Bindings.StopTracking();
    }

    private static Brush LookupBrush(string key, Windows.UI.Color fallback)
    {
        if (Application.Current?.Resources is { } resources && resources.TryGetValue(key, out var value) && value is Brush brush)
            return brush;
        return new SolidColorBrush(fallback);
    }
}
