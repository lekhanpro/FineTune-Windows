// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using FineTune.Components;
using FineTune.Interop;
using FineTune.Material;
using FineTune.Material.ColorScience;
using FineTune.Models;
using FineTune.ViewModels;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Graphics;
using Windows.Storage.Pickers;

namespace FineTune.Views;

/// <summary>
/// Settings window (spec §6, Material 3 redesign): 720 × 560 DIPs, <see cref="M3NavigationRail"/> with General
/// (incl. Appearance) / Audio (incl. Sleep Timer) / Shortcuts / Scenes / Jam Room (incl. Recordings) / Updates / About.
/// Usage (UI thread): <c>var w = new SettingsWindow(settingsVm); w.ShowAndActivate("audio");</c> — tags and aliases are
/// resolved by <see cref="SettingsViewModel.ResolveTabTag"/> ("appearance", "sleep", "recordings" scroll to their section).
/// Closing the window destroys it (<see cref="IsClosed"/> becomes true); create a new one next time.
/// The view model is not disposed by the window. Implements <see cref="ICaptureTarget"/> for <c>--screenshots</c>.
/// </summary>
public sealed partial class SettingsWindow : Window, ICaptureTarget
{
    public const double WidthDip = 720;
    public const double HeightDip = 560;

    private const double TitleBarHeight = 40;
    private const double RailWidth = 80;
    private const double PagePaddingHorizontal = 48;
    private const double PagePaddingVertical = 44;
    private const double MaxCaptureHeight = 3200;

    private readonly IntPtr _hwnd;
    private readonly DispatcherQueueTimer _relativeTimeTimer;
    private readonly DispatcherQueueTimer _alertVolumeTimer;
    private readonly List<(HotkeyRecorder Recorder, ShortcutAction Action)> _recorders = new();
    private readonly Dictionary<HotkeyRowViewModel, TextBlock> _rowStatusLabels = new();
    private readonly Dictionary<GridView, List<TileParts>> _tiles = new();
    private readonly Dictionary<string, FrameworkElement> _pages;
    private string _currentTag = SettingsViewModel.TabTags[0];
    private bool _closed;
    private bool _dialogOpen;
    private bool _syncingSelection;
    private bool _themeSubscribed;

    public SettingsWindow(SettingsViewModel viewModel)
    {
        ViewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        InitializeComponent();
        // Window x:Bind only initializes on Activated: the screenshot mode never activates the window, which left
        // every {x:Bind} on the pages unset (empty About/version text, all update buttons visible, no Jam values).
        Bindings.Initialize();
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);

        _pages = new Dictionary<string, FrameworkElement>(StringComparer.OrdinalIgnoreCase)
        {
            ["general"] = GeneralPage,
            ["audio"] = AudioPage,
            ["shortcuts"] = ShortcutsPage,
            ["scenes"] = ScenesPage,
            ["jam"] = JamPage,
            ["updates"] = UpdatesPage,
            ["about"] = AboutPage,
        };

        ConfigureWindowChrome();
        LoadIcons();
        BuildRail();
        CopyrightLabel.Text = SettingsViewModel.CopyrightText;

        ThemePicker.SelectionChanged += OnTilePickerSelectionChanged;
        SeedPicker.SelectionChanged += OnTilePickerSelectionChanged;
        PopupSizePicker.SelectionChanged += OnTilePickerSelectionChanged;
        HudStylePicker.SelectionChanged += OnTilePickerSelectionChanged;
        BuildDynamicContent();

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
        ViewModel.SceneRows.CollectionChanged += OnSceneRowsChanged;
        RootGrid.ActualThemeChanged += OnRootThemeChanged;

        ThemeService.Current.Attach(RootGrid);
        ThemeService.Current.ThemeChanged += OnThemeServiceChanged;
        _themeSubscribed = true;

        ApplyCaptionButtonColors();
        UpdateMediaKeyIndicator();
        UpdateSinkIcon();
        NavigateTo(SettingsViewModel.TabTags[0]);

        _relativeTimeTimer = DispatcherQueue.CreateTimer();
        _relativeTimeTimer.Interval = TimeSpan.FromMinutes(1);
        _relativeTimeTimer.IsRepeating = true;
        _relativeTimeTimer.Tick += (_, _) => ViewModel.RefreshRelativeTime();
        _relativeTimeTimer.Start();

        // Upstream polls the alert volume every 2 s while the Audio tab is visible (the Volume Mixer can change it).
        _alertVolumeTimer = DispatcherQueue.CreateTimer();
        _alertVolumeTimer.Interval = TimeSpan.FromSeconds(2);
        _alertVolumeTimer.IsRepeating = true;
        _alertVolumeTimer.Tick += (_, _) => ViewModel.PollAlertVolume();

        Activated += OnActivated;
        Closed += OnClosed;
        ViewModel.RefreshAll();
        SyncAllTilePickers();
    }

    public SettingsViewModel ViewModel { get; }

    /// <summary>True after the window was closed (it cannot be shown again).</summary>
    public bool IsClosed => _closed;

    public IntPtr Hwnd => _hwnd;

    /// <summary>Tag of the visible page (one of <see cref="SettingsViewModel.TabTags"/>).</summary>
    public string CurrentTag => _currentTag;

    /// <inheritdoc />
    public FrameworkElement CaptureRoot => RootGrid;

    /// <summary>
    /// Selects a page: "general", "audio", "shortcuts", "scenes", "jam", "updates" or "about" (case-insensitive), or an
    /// alias ("appearance", "sleep", "recordings", …) that also scrolls to its section.
    /// </summary>
    public void NavigateTo(string? tag)
    {
        if (_closed) return;
        string target = SettingsViewModel.ResolveTabTag(tag);
        int index = IndexOfTag(target);
        if (Rail.SelectedIndex != index) Rail.SelectedIndex = index; // raises SelectionChanged → ShowPage
        else ShowPage(target);
        ScrollToAlias(tag);
    }

    /// <summary>Shows (restoring when minimized), brings to the foreground and optionally selects a page.</summary>
    public void ShowAndActivate(string? tag = null)
    {
        if (_closed) return;
        if (tag is not null) NavigateTo(tag);
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        AppWindow.Show();
        Activate();
        Win32.SetForegroundWindow(_hwnd);
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (!_closed) Rail.FocusSelected();
        });
    }

    /// <inheritdoc />
    public void ShowForCapture(ElementTheme theme)
    {
        if (_closed) return;
        RootGrid.RequestedTheme = theme;
        CaptureSupport.ShowOffscreen(this, WidthDip, MeasureCaptureHeight());
    }

    private double MeasureCaptureHeight()
    {
        if (!_pages.TryGetValue(_currentTag, out var page) || page is not ScrollViewer { Content: FrameworkElement content })
            return HeightDip;
        double width = WidthDip - RailWidth - PagePaddingHorizontal;
        content.Measure(new Windows.Foundation.Size(width, double.PositiveInfinity));
        double h = content.DesiredSize.Height;
        if (double.IsNaN(h) || double.IsInfinity(h) || h <= 0) return HeightDip;
        double banner = ErrorBanner.Visibility == Visibility.Visible ? ErrorBanner.ActualHeight + 16 : 0;
        return Math.Clamp(Math.Ceiling(TitleBarHeight + PagePaddingVertical + banner + h), HeightDip, MaxCaptureHeight);
    }

    // ------------------------------------------------------------------ window setup

    private void ConfigureWindowChrome()
    {
        Title = "FineTune Settings";
        AppWindow.Title = "FineTune Settings";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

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

    private void BuildRail()
    {
        (string Label, string Glyph)[] destinations =
        {
            ("General", MaterialSymbols.Settings),
            ("Audio", MaterialSymbols.VolumeUp),
            ("Shortcuts", MaterialSymbols.Keyboard),
            ("Scenes", MaterialSymbols.LibraryMusic),
            ("Jam Room", MaterialSymbols.Piano),
            ("Updates", MaterialSymbols.Sync),
            ("About", MaterialSymbols.Info),
        };
        for (int i = 0; i < destinations.Length && i < SettingsViewModel.TabTags.Count; i++)
        {
            Rail.Items.Add(new M3NavigationRailItem(destinations[i].Label, destinations[i].Glyph, SettingsViewModel.TabTags[i]));
        }
    }

    private void ApplyCaptionButtonColors()
    {
        if (!AppWindowTitleBar.IsCustomizationSupported()) return;
        var bar = AppWindow.TitleBar;
        bool dark = RootGrid.ActualTheme == ElementTheme.Dark;
        var theme = ThemeService.Current;
        var onSurface = theme.GetColor(MaterialColorRole.OnSurface, dark);
        var onSurfaceVariant = theme.GetColor(MaterialColorRole.OnSurfaceVariant, dark);
        bar.ButtonBackgroundColor = Colors.Transparent;
        bar.ButtonInactiveBackgroundColor = Colors.Transparent;
        bar.ButtonForegroundColor = onSurface;
        bar.ButtonInactiveForegroundColor = onSurfaceVariant;
        bar.ButtonHoverForegroundColor = onSurface;
        bar.ButtonPressedForegroundColor = onSurface;
        bar.ButtonHoverBackgroundColor = WithAlpha(onSurface, 0x14);   // 8 % state layer
        bar.ButtonPressedBackgroundColor = WithAlpha(onSurface, 0x1A); // 10 % state layer
    }

    private static Windows.UI.Color WithAlpha(Windows.UI.Color c, byte a) => Windows.UI.Color.FromArgb(a, c.R, c.G, c.B);

    // ------------------------------------------------------------------ navigation

    private void OnRailSelectionChanged(object? sender, M3NavigationSelectionChangedEventArgs e)
    {
        if (e.Item?.Tag is string tag) ShowPage(tag);
    }

    private void ShowPage(string tag)
    {
        _currentTag = _pages.ContainsKey(tag) ? tag.ToLowerInvariant() : SettingsViewModel.TabTags[0];
        foreach (var (key, page) in _pages)
        {
            page.Visibility = string.Equals(key, _currentTag, StringComparison.OrdinalIgnoreCase) ? Visibility.Visible : Visibility.Collapsed;
        }
        if (_currentTag != "shortcuts") StopAllRecorders();
        if (_currentTag == "updates") ViewModel.RefreshRelativeTime();
        if (_currentTag == "scenes") ViewModel.RefreshRelativeTime();
        if (_currentTag == "audio")
        {
            ViewModel.RefreshAll();
            ViewModel.PollAlertVolume();
        }
        UpdateAlertVolumePolling();
    }

    private void UpdateAlertVolumePolling()
    {
        if (_alertVolumeTimer is null) return; // called from the constructor before the timer exists
        bool poll = !_closed && _currentTag == "audio" && AppWindow.IsVisible;
        if (poll && !_alertVolumeTimer.IsRunning) _alertVolumeTimer.Start();
        else if (!poll && _alertVolumeTimer.IsRunning) _alertVolumeTimer.Stop();
    }

    private static int IndexOfTag(string tag)
    {
        for (int i = 0; i < SettingsViewModel.TabTags.Count; i++)
        {
            if (string.Equals(SettingsViewModel.TabTags[i], tag, StringComparison.OrdinalIgnoreCase)) return i;
        }
        return 0;
    }

    private void ScrollToAlias(string? tag)
    {
        FrameworkElement? anchor = (tag ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "appearance" or "theme" or "color" or "colour" => AppearanceHeader,
            "sleep" or "sleeptimer" or "sleep-timer" => SleepTimerHeader,
            "recordings" or "recorder" or "recording" => RecordingsHeader,
            _ => null,
        };
        if (anchor is null) return;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (!_closed) anchor.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = false });
        });
    }

    // ------------------------------------------------------------------ tile pickers (theme, colour, popup size, HUD)

    /// <summary>One selectable tile: the outlined preview frame and its label (null for colour swatches).</summary>
    private sealed record TileParts(Border Frame, TextBlock? Label, MaterialIcon? Check);

    /// <summary>(Re)builds everything whose colours come from the live M3 schemes (tiles, swatches, scene rows).</summary>
    private void BuildDynamicContent()
    {
        BuildThemeTiles();
        BuildSeedSwatches();
        BuildPopupSizeTiles();
        BuildHudTiles();
        RebuildSceneList();
        SyncAllTilePickers();
    }

    private SolidColorBrush Role(MaterialColorRole role) => ThemeService.Current.GetBrush(role, RootGrid);

    private static SolidColorBrush Fixed(MaterialColorRole role, bool dark) => new(ThemeService.Current.GetColor(role, dark));

    private void ResetPicker(GridView picker)
    {
        _syncingSelection = true;
        try
        {
            picker.Items.Clear();
        }
        finally
        {
            _syncingSelection = false;
        }
        _tiles[picker] = new List<TileParts>();
    }

    private GridViewItem AddTile(GridView picker, string name, UIElement preview, double frameWidth, double frameHeight, bool showLabel = true)
    {
        var frame = new Border
        {
            Width = frameWidth,
            Height = frameHeight,
            CornerRadius = M3Shapes.Medium,
            BorderThickness = new Thickness(1),
            BorderBrush = Role(MaterialColorRole.OutlineVariant),
            Child = preview,
        };
        TextBlock? label = null;
        var stack = new StackPanel { Spacing = 6 };
        stack.Children.Add(frame);
        if (showLabel)
        {
            label = M3Typography.Create(M3TypeRole.LabelLarge, name);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.Foreground = Role(MaterialColorRole.OnSurfaceVariant);
            AutomationProperties.SetAccessibilityView(label, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            stack.Children.Add(label);
        }
        var item = new GridViewItem { Content = stack };
        AutomationProperties.SetName(item, name);
        _tiles[picker].Add(new TileParts(frame, label, null));
        picker.Items.Add(item);
        return item;
    }

    private void BuildThemeTiles()
    {
        ResetPicker(ThemePicker);
        foreach (var mode in AppearanceModeExtensions.All)
        {
            UIElement preview = mode switch
            {
                AppearanceMode.Light => MockWindow(dark: false, CornerRadiusFor(all: true)),
                AppearanceMode.Dark => MockWindow(dark: true, CornerRadiusFor(all: true)),
                _ => SplitPreview(),
            };
            AddTile(ThemePicker, ModeName(mode), preview, 112, 76);
        }

        static string ModeName(AppearanceMode m) => m switch
        {
            AppearanceMode.Light => "Light",
            AppearanceMode.Dark => "Dark",
            _ => "System",
        };
    }

    private static CornerRadius CornerRadiusFor(bool all, bool left = false) =>
        all ? new CornerRadius(11) : left ? new CornerRadius(11, 0, 0, 11) : new CornerRadius(0, 11, 11, 0);

    private UIElement SplitPreview()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var light = MockWindow(dark: false, CornerRadiusFor(all: false, left: true));
        var dark = MockWindow(dark: true, CornerRadiusFor(all: false, left: false));
        Grid.SetColumn(dark, 1);
        grid.Children.Add(light);
        grid.Children.Add(dark);
        return grid;
    }

    /// <summary>A tiny window in the given scheme: caption buttons at the top right and three stripes (18/26/14 ratio).</summary>
    private static FrameworkElement MockWindow(bool dark, CornerRadius corners)
    {
        var root = new Grid { Background = Fixed(MaterialColorRole.SurfaceContainer, dark), CornerRadius = corners, Padding = new Thickness(8, 6, 8, 8) };
        var stack = new StackPanel { Spacing = 5 };
        var caption = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, 3) };
        for (int i = 0; i < 3; i++)
            caption.Children.Add(new Rectangle { Width = 5, Height = 3, RadiusX = 1, RadiusY = 1, Fill = Fixed(MaterialColorRole.OnSurfaceVariant, dark) });
        stack.Children.Add(caption);
        stack.Children.Add(Stripe(0.45, Fixed(MaterialColorRole.Primary, dark)));
        stack.Children.Add(Stripe(0.65, Fixed(MaterialColorRole.OutlineVariant, dark)));
        stack.Children.Add(Stripe(0.35, Fixed(MaterialColorRole.OutlineVariant, dark)));
        root.Children.Add(stack);
        return root;

        static FrameworkElement Stripe(double fraction, Brush fill)
        {
            var g = new Grid { Height = 6 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(fraction, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - fraction, GridUnitType.Star) });
            g.Children.Add(new Rectangle { RadiusX = 3, RadiusY = 3, Fill = fill });
            return g;
        }
    }

    private void BuildSeedSwatches()
    {
        ResetPicker(SeedPicker);
        bool dark = RootGrid.ActualTheme == ElementTheme.Dark;
        foreach (var option in SettingsViewModel.SeedColorOptions)
        {
            Windows.UI.Color color = option.Rgb is { } rgb
                ? Windows.UI.Color.FromArgb(0xFF, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)
                : ThemeService.ToColor(ThemeService.Current.WindowsAccentArgb | 0xFF000000u);
            // Swatches show the scheme's primary for that seed's hue family: the seed itself reads best as a chip.
            var swatch = new Grid { Width = 40, Height = 40 };
            swatch.Children.Add(new Ellipse { Fill = new SolidColorBrush(color) });
            if (option.IsWindowsAccent)
            {
                // Quarter overlay marks "follows Windows" (desktop glyph on a surface wedge).
                var badge = new Border
                {
                    Width = 18,
                    Height = 18,
                    CornerRadius = new CornerRadius(9),
                    Background = Fixed(MaterialColorRole.SurfaceContainerHighest, dark),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Child = new MaterialIcon { Glyph = MaterialSymbols.DesktopWindows, Size = 12, Foreground = Fixed(MaterialColorRole.OnSurface, dark) },
                };
                swatch.Children.Add(badge);
            }
            var check = new MaterialIcon
            {
                Glyph = MaterialSymbols.Check,
                Size = 20,
                Fill = true,
                Foreground = new SolidColorBrush(IsLight(color) ? Colors.Black : Colors.White),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
            };
            swatch.Children.Add(check);

            var frame = new Border
            {
                Width = 52,
                Height = 52,
                CornerRadius = new CornerRadius(26),
                BorderThickness = new Thickness(3),
                BorderBrush = new SolidColorBrush(Colors.Transparent),
                Padding = new Thickness(3),
                Child = swatch,
            };
            var item = new GridViewItem { Content = frame, CornerRadius = new CornerRadius(26) };
            AutomationProperties.SetName(item, option.Name);
            M3Tooltip.Set(item, option.Name);
            _tiles[SeedPicker].Add(new TileParts(frame, null, check));
            SeedPicker.Items.Add(item);
        }

        static bool IsLight(Windows.UI.Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) > 160;
    }

    private void BuildPopupSizeTiles()
    {
        ResetPicker(PopupSizePicker);
        // Upstream PopupSizeTilePicker: three mock rows; only popup width (52/62/70), padding (3/4.5/6) and row spacing
        // (2.5/4/5.5) change. Drawn at 1.25×.
        (string Name, double Width, double Padding, double Spacing)[] sizes =
        {
            ("Compact", 52, 3, 2.5),
            ("Comfortable", 62, 4.5, 4),
            ("Spacious", 70, 6, 5.5),
        };
        int count = Math.Min(sizes.Length, PopupSizeExtensions.All.Count);
        for (int i = 0; i < count; i++)
        {
            var (name, width, padding, spacing) = sizes[i];
            const double k = 1.25;
            var rows = new StackPanel { Spacing = spacing * k };
            for (int r = 0; r < 3; r++)
            {
                rows.Children.Add(new Rectangle
                {
                    Height = 6,
                    RadiusX = 3,
                    RadiusY = 3,
                    Fill = r == 0 ? Role(MaterialColorRole.Primary) : Role(MaterialColorRole.OutlineVariant),
                });
            }
            var popup = new Border
            {
                Width = width * k,
                Padding = new Thickness(padding * k),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                CornerRadius = new CornerRadius(8),
                Background = Role(MaterialColorRole.SurfaceContainerHighest),
                BorderBrush = Role(MaterialColorRole.OutlineVariant),
                BorderThickness = new Thickness(1),
                Child = rows,
            };
            var host = new Grid { Background = Role(MaterialColorRole.SurfaceContainerLow), CornerRadius = new CornerRadius(11), Children = { popup } };
            AddTile(PopupSizePicker, name, host, 112, 76);
        }
    }

    private void BuildHudTiles()
    {
        ResetPicker(HudStylePicker);

        // Tahoe → M3 expressive volume pill (300 × 72, radius 36), drawn at 0.4×.
        var pillContent = new Grid { ColumnSpacing = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 10, 0) };
        pillContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        pillContent.ColumnDefinitions.Add(new ColumnDefinition());
        pillContent.Children.Add(new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(9),
            Background = Role(MaterialColorRole.PrimaryContainer),
            Child = new MaterialIcon { Glyph = MaterialSymbols.VolumeUp, Size = 11, Fill = true, Foreground = Role(MaterialColorRole.OnPrimaryContainer) },
        });
        var track = new Grid { Height = 6, VerticalAlignment = VerticalAlignment.Center };
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.62, GridUnitType.Star) });
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.38, GridUnitType.Star) });
        track.Children.Add(new Rectangle { RadiusX = 3, RadiusY = 3, Fill = Role(MaterialColorRole.Primary), Margin = new Thickness(0, 0, 2, 0) });
        var inactive = new Rectangle { RadiusX = 3, RadiusY = 3, Fill = Role(MaterialColorRole.SecondaryContainer), Margin = new Thickness(2, 0, 0, 0) };
        Grid.SetColumn(inactive, 1);
        track.Children.Add(inactive);
        Grid.SetColumn(track, 1);
        pillContent.Children.Add(track);
        var pill = new Border
        {
            Width = 120,
            Height = 29,
            CornerRadius = new CornerRadius(14.5),
            Background = Role(MaterialColorRole.SurfaceContainerHighest),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = pillContent,
        };
        AddTile(HudStylePicker, "Tahoe", new Grid { Background = Role(MaterialColorRole.SurfaceContainerLow), CornerRadius = new CornerRadius(11), Children = { pill } }, 160, 88);

        // Classic → 200 × 200, radius 48, 16 rounded tiles, drawn at 0.36×.
        const double scale = 0.36;
        var segments = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Math.Max(0.5, HudStyleExtensions.ClassicSegmentSpacing * scale), HorizontalAlignment = HorizontalAlignment.Center };
        for (int i = 0; i < HudStyleExtensions.ClassicSegmentCount; i++)
        {
            // Same rounded pills as the real Classic HUD (7.5 × ClassicHudWindow.TileHeight), scaled.
            double size = Math.Max(2, HudStyleExtensions.ClassicSegmentSize * scale);
            double height = Math.Max(size, ClassicHudWindow.TileHeight * scale);
            segments.Children.Add(new Rectangle
            {
                Width = size,
                Height = height,
                RadiusX = size / 2,
                RadiusY = size / 2,
                Fill = i < 10 ? Role(MaterialColorRole.Primary) : Role(MaterialColorRole.SecondaryContainer),
            });
        }
        var square = new Border
        {
            Width = 72,
            Height = 72,
            CornerRadius = new CornerRadius(48 * scale),
            Background = Role(MaterialColorRole.SurfaceContainerHighest),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Spacing = 8,
                Children =
                {
                    new MaterialIcon { Glyph = MaterialSymbols.VolumeUp, Size = 26, Fill = true, Foreground = Role(MaterialColorRole.OnSurface), HorizontalAlignment = HorizontalAlignment.Center },
                    segments,
                },
            },
        };
        AddTile(HudStylePicker, "Classic", new Grid { Background = Role(MaterialColorRole.SurfaceContainerLow), CornerRadius = new CornerRadius(11), Children = { square } }, 160, 88);
    }

    private void SyncAllTilePickers()
    {
        SyncPicker(ThemePicker, ViewModel.AppearanceIndex);
        SyncPicker(SeedPicker, ViewModel.SeedColorIndex);
        SyncPicker(PopupSizePicker, ViewModel.PopupSizeIndex);
        SyncPicker(HudStylePicker, ViewModel.HudStyleIndex);
    }

    private void SyncPicker(GridView picker, int index)
    {
        _syncingSelection = true;
        try
        {
            int target = index >= 0 && index < picker.Items.Count ? index : -1;
            if (picker.SelectedIndex != target) picker.SelectedIndex = target;
        }
        finally
        {
            _syncingSelection = false;
        }
        UpdateTileVisuals(picker);
    }

    private void OnTilePickerSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not GridView picker) return;
        if (!_syncingSelection)
        {
            int index = picker.SelectedIndex;
            if (ReferenceEquals(picker, ThemePicker)) ViewModel.AppearanceIndex = index;
            else if (ReferenceEquals(picker, SeedPicker)) ViewModel.SeedColorIndex = index;
            else if (ReferenceEquals(picker, PopupSizePicker)) ViewModel.PopupSizeIndex = index;
            else if (ReferenceEquals(picker, HudStylePicker)) ViewModel.HudStyleIndex = index;
        }
        UpdateTileVisuals(picker);
    }

    /// <summary>Selected tile: 3 dp primary outline + emphasized primary label; others: 1 dp outline-variant.</summary>
    private void UpdateTileVisuals(GridView picker)
    {
        if (!_tiles.TryGetValue(picker, out var parts)) return;
        bool swatches = ReferenceEquals(picker, SeedPicker);
        for (int i = 0; i < parts.Count; i++)
        {
            bool selected = i == picker.SelectedIndex;
            var p = parts[i];
            if (swatches)
            {
                p.Frame.BorderBrush = selected ? Role(MaterialColorRole.Primary) : new SolidColorBrush(Colors.Transparent);
                if (p.Check is not null) p.Check.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
            }
            else
            {
                p.Frame.BorderThickness = new Thickness(selected ? 3 : 1);
                p.Frame.BorderBrush = selected ? Role(MaterialColorRole.Primary) : Role(MaterialColorRole.OutlineVariant);
                if (p.Label is not null)
                {
                    M3Typography.Apply(p.Label, M3TypeRole.LabelLarge, emphasized: selected);
                    p.Label.Foreground = selected ? Role(MaterialColorRole.Primary) : Role(MaterialColorRole.OnSurfaceVariant);
                }
            }
        }
    }

    // ------------------------------------------------------------------ menus (volume step, Jam Room devices)

    private void OnVolumeStepClick(object sender, RoutedEventArgs e)
    {
        var menu = M3Menu.Create();
        for (int i = 0; i < ViewModel.VolumeSteps.Count; i++)
        {
            int index = i;
            M3Menu.AddRadio(menu, ViewModel.VolumeSteps[i], "volumeStep", i == ViewModel.VolumeStepIndex, () => ViewModel.VolumeStepIndex = index);
        }
        menu.ShowAt((FrameworkElement)sender);
    }

    private void OnJamInputDeviceClick(object sender, RoutedEventArgs e)
        => ShowDeviceMenu((FrameworkElement)sender, ViewModel.GetJamInputDeviceChoices(), ViewModel.JamInputDeviceUid, "jamInput", ViewModel.SetJamInputDevice);

    private void OnJamMonitorDeviceClick(object sender, RoutedEventArgs e)
        => ShowDeviceMenu((FrameworkElement)sender, ViewModel.GetJamMonitorDeviceChoices(), ViewModel.JamMonitorDeviceUid, "jamMonitor", ViewModel.SetJamMonitorDevice);

    private static void ShowDeviceMenu(FrameworkElement anchor, IReadOnlyList<DeviceChoice> choices, string? currentUid, string group, Action<string?> select)
    {
        var menu = M3Menu.Create();
        FillDeviceChoices(choices, currentUid, group, select, (text, isChecked, onSelected) => M3Menu.AddRadio(menu, text, group, isChecked, onSelected));
        menu.ShowAt(anchor);
    }

    private static void FillDeviceChoices(IReadOnlyList<DeviceChoice> choices, string? currentUid, string group, Action<string?> select,
        Func<string, bool, Action, RadioMenuFlyoutItem> add)
    {
        foreach (var choice in choices)
        {
            string? uid = choice.Uid;
            bool isChecked = string.Equals(uid, currentUid, StringComparison.OrdinalIgnoreCase);
            var item = add(choice.Name, isChecked, () => select(uid));
            if (!choice.IsAvailable) item.Opacity = 0.7;
        }
    }

    // ------------------------------------------------------------------ scenes

    private void OnSceneRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!_closed) RebuildSceneList();
    }

    private void RebuildSceneList()
    {
        SceneList.Children.Clear();
        foreach (var row in ViewModel.SceneRows) SceneList.Children.Add(CreateSceneRow(row));
    }

    private FrameworkElement CreateSceneRow(SceneRowViewModel row)
    {
        var iconTile = new Border
        {
            Width = 44,
            Height = 44,
            CornerRadius = M3Shapes.Medium,
            Background = row.IsActive ? Role(MaterialColorRole.PrimaryContainer) : Role(MaterialColorRole.SecondaryContainer),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new MaterialIcon
            {
                Glyph = row.Glyph,
                Size = 24,
                Fill = row.IsActive,
                Foreground = row.IsActive ? Role(MaterialColorRole.OnPrimaryContainer) : Role(MaterialColorRole.OnSecondaryContainer),
            },
        };

        var name = M3Typography.Create(M3TypeRole.TitleMedium, row.Name);
        name.Foreground = Role(MaterialColorRole.OnSurface);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        var detail = M3Typography.Create(M3TypeRole.BodySmall, row.Detail);
        detail.Foreground = Role(MaterialColorRole.OnSurfaceVariant);
        detail.TextWrapping = TextWrapping.Wrap;
        var auto = M3Typography.Create(M3TypeRole.BodySmall, row.AutoApplyText);
        auto.Foreground = row.HasAutoApplyDevice ? Role(MaterialColorRole.Primary) : Role(MaterialColorRole.OnSurfaceVariant);
        auto.TextWrapping = TextWrapping.Wrap;
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2, Children = { name, detail, auto } };

        var apply = new M3IconButton
        {
            Variant = M3IconButtonVariant.Tonal,
            Glyph = MaterialSymbols.PlayArrow,
            Label = $"Apply {row.Name}",
            VerticalAlignment = VerticalAlignment.Center,
        };
        apply.Click += (_, _) => ViewModel.ApplyScene(row.Id);

        var more = new M3IconButton
        {
            Variant = M3IconButtonVariant.Standard,
            Glyph = MaterialSymbols.MoreVert,
            Label = $"More options for {row.Name}",
            VerticalAlignment = VerticalAlignment.Center,
        };
        more.Click += (_, _) => ShowSceneMenu(more, row);

        var grid = new Grid { ColumnSpacing = 16, MinHeight = 64, Padding = new Thickness(0, 8, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(iconTile);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        Grid.SetColumn(apply, 2);
        grid.Children.Add(apply);
        Grid.SetColumn(more, 3);
        grid.Children.Add(more);

        // Active scene: primary-container icon tile (filled glyph) + "Active ·" in the detail line.
        var card = new M3Card { Variant = M3CardVariant.Filled, Padding = new Thickness(16, 4, 8, 4), Child = grid };
        AutomationProperties.SetName(card, row.AccessibleName);
        AutomationProperties.SetHelpText(card, row.Detail + ". " + row.AutoApplyText);
        return card;
    }

    private void ShowSceneMenu(FrameworkElement anchor, SceneRowViewModel row)
    {
        var menu = M3Menu.Create();
        M3Menu.AddItem(menu, "Apply now", MaterialSymbols.PlayArrow, () => ViewModel.ApplyScene(row.Id));
        M3Menu.AddItem(menu, "Update with current mix", MaterialSymbols.Save, () => ViewModel.UpdateSceneWithCurrentMix(row.Id));
        M3Menu.AddSeparator(menu);
        M3Menu.AddItem(menu, "Rename…", MaterialSymbols.Edit, () => _ = RenameSceneAsync(row));

        var icons = M3Menu.AddSubMenu(menu, "Icon", row.Glyph);
        foreach (var option in ViewModel.SceneIconOptions)
        {
            string iconName = option.Name;
            var item = M3Menu.AddRadio(icons, option.Label, "sceneIcon", string.Equals(option.Name, row.IconName, StringComparison.OrdinalIgnoreCase),
                () => ViewModel.SetSceneIcon(row.Id, iconName));
            item.Icon = M3Menu.Icon(option.Glyph);
        }

        var devices = M3Menu.AddSubMenu(menu, "Apply automatically when…", MaterialSymbols.Headphones);
        FillDeviceChoices(ViewModel.GetSceneAutoApplyChoices(row.AutoApplyDeviceUid), row.AutoApplyDeviceUid, "sceneDevice",
            uid => ViewModel.SetSceneAutoApplyDevice(row.Id, uid),
            (text, isChecked, onSelected) => M3Menu.AddRadio(devices, text, "sceneDevice", isChecked, onSelected));

        M3Menu.AddSeparator(menu);
        var up = M3Menu.AddItem(menu, "Move up", MaterialSymbols.KeyboardArrowUp, () => ViewModel.MoveScene(row.Id, -1));
        up.IsEnabled = row.CanMoveUp;
        var down = M3Menu.AddItem(menu, "Move down", MaterialSymbols.KeyboardArrowDown, () => ViewModel.MoveScene(row.Id, +1));
        down.IsEnabled = row.CanMoveDown;
        M3Menu.AddSeparator(menu);
        M3Menu.AddItem(menu, "Delete…", MaterialSymbols.Delete, () => _ = DeleteSceneAsync(row), destructive: true);
        menu.ShowAt(anchor);
    }

    private async void OnSaveSceneClick(object sender, RoutedEventArgs e)
    {
        string? name = await PromptSceneNameAsync("Save current mix", ViewModel.SuggestSceneName(), "Save", excludingId: null);
        if (name is not null) ViewModel.SaveCurrentMixAsScene(name);
    }

    private async Task RenameSceneAsync(SceneRowViewModel row)
    {
        string? name = await PromptSceneNameAsync("Rename scene", row.Name, "Rename", row.Id);
        if (name is not null && !string.Equals(name.Trim(), row.Name, StringComparison.Ordinal)) ViewModel.RenameScene(row.Id, name);
    }

    private async Task DeleteSceneAsync(SceneRowViewModel row)
    {
        if (_dialogOpen || _closed) return;
        _dialogOpen = true;
        try
        {
            bool ok = await M3Dialog.ConfirmAsync(RootGrid.XamlRoot, $"Delete “{row.Name}”?", "This cannot be undone.", "Delete", "Cancel", destructive: true);
            if (ok && !_closed) ViewModel.DeleteScene(row.Id);
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    /// <summary>M3 dialog with a name field. Returns the entered name, or null when cancelled.</summary>
    private async Task<string?> PromptSceneNameAsync(string title, string initial, string confirmText, string? excludingId)
    {
        if (_dialogOpen || _closed) return null;
        _dialogOpen = true;
        try
        {
            var box = new TextBox
            {
                Text = initial,
                Header = "Name",
                MaxLength = SettingsViewModel.MaxSceneNameLength,
                MinWidth = 320,
                CornerRadius = M3Shapes.Small,
                FontFamily = M3Typography.TextFont,
            };
            AutomationProperties.SetName(box, "Scene name");
            var hint = M3Typography.Create(M3TypeRole.BodySmall);
            hint.TextWrapping = TextWrapping.Wrap;
            hint.Margin = new Thickness(4, 6, 0, 0);
            AutomationProperties.SetLiveSetting(hint, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
            var content = new StackPanel { Children = { box, hint } };

            var dialog = M3Dialog.Create(RootGrid.XamlRoot, title, content, confirmText, "Cancel");
            void Validate()
            {
                string? error = ViewModel.ValidateSceneName(box.Text, excludingId);
                bool replaces = error is null && excludingId is null && ViewModel.SceneNameExists(box.Text);
                hint.Text = error ?? (replaces ? "A scene with this name exists and will be replaced." : string.Empty);
                hint.Foreground = error is not null ? Role(MaterialColorRole.Error) : Role(MaterialColorRole.OnSurfaceVariant);
                hint.Visibility = string.IsNullOrEmpty(hint.Text) ? Visibility.Collapsed : Visibility.Visible;
                dialog.IsPrimaryButtonEnabled = error is null;
            }
            box.TextChanged += (_, _) => Validate();
            box.Loaded += (_, _) =>
            {
                box.Focus(FocusState.Programmatic);
                box.SelectAll();
            };
            Validate();

            var result = await M3Dialog.ShowAsync(dialog);
            return result == ContentDialogResult.Primary && ViewModel.ValidateSceneName(box.Text, excludingId) is null ? box.Text.Trim() : null;
        }
        finally
        {
            _dialogOpen = false;
        }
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

    private void UpdateRowStatusColor(HotkeyRowViewModel row, TextBlock label)
        => label.Foreground = row.IsStatusWarning ? Role(MaterialColorRole.Error) : Role(MaterialColorRole.OnSurfaceVariant);

    private void RefreshRowStatusColors()
    {
        foreach (var (row, label) in _rowStatusLabels) UpdateRowStatusColor(row, label);
    }

    // ------------------------------------------------------------------ view model / theme changes

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_closed) return;
        switch (e.PropertyName)
        {
            case nameof(SettingsViewModel.AppearanceIndex):
                SyncPicker(ThemePicker, ViewModel.AppearanceIndex);
                break;
            case nameof(SettingsViewModel.SeedColorIndex):
                SyncPicker(SeedPicker, ViewModel.SeedColorIndex);
                break;
            case nameof(SettingsViewModel.PopupSizeIndex):
                SyncPicker(PopupSizePicker, ViewModel.PopupSizeIndex);
                break;
            case nameof(SettingsViewModel.HudStyleIndex):
                SyncPicker(HudStylePicker, ViewModel.HudStyleIndex);
                break;
            case nameof(SettingsViewModel.MediaKeyStatusLevel):
                UpdateMediaKeyIndicator();
                break;
            case nameof(SettingsViewModel.SinkStatusLevel):
                UpdateSinkIcon();
                break;
            case null:
            case "":
                SyncAllTilePickers();
                UpdateMediaKeyIndicator();
                UpdateSinkIcon();
                break;
        }
    }

    private void OnRootThemeChanged(FrameworkElement sender, object args) => OnThemeVisualsChanged();

    private void OnThemeServiceChanged(object? sender, ThemeChangedEventArgs e)
    {
        if (!_closed) DispatcherQueue.TryEnqueue(OnThemeVisualsChanged);
    }

    /// <summary>Light/dark, seed or accent changed: rebuild code-built visuals with the new scheme colours.</summary>
    private void OnThemeVisualsChanged()
    {
        if (_closed) return;
        ApplyCaptionButtonColors();
        BuildDynamicContent();
        RefreshRowStatusColors();
        UpdateMediaKeyIndicator();
        UpdateSinkIcon();
    }

    private void OnViewModelError(object? sender, string message)
    {
        if (_closed) return;
        ErrorBannerText.Text = message;
        ErrorBanner.Visibility = Visibility.Visible;
        if (Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.FromElement(ErrorBanner) is { } peer)
        {
            peer.RaiseNotificationEvent(
                Microsoft.UI.Xaml.Automation.Peers.AutomationNotificationKind.Other,
                Microsoft.UI.Xaml.Automation.Peers.AutomationNotificationProcessing.ImportantMostRecent,
                message,
                "FineTuneSettingsError");
        }
    }

    private void OnDismissErrorClick(object sender, RoutedEventArgs e) => ErrorBanner.Visibility = Visibility.Collapsed;

    private void UpdateMediaKeyIndicator()
    {
        MediaKeyStatusDot.Fill = ViewModel.MediaKeyStatusLevel switch
        {
            1 => ThemeService.Current.GetBrush("M3Success", RootGrid),
            2 => Role(MaterialColorRole.Error),
            _ => Role(MaterialColorRole.Outline),
        };
    }

    private void UpdateSinkIcon()
    {
        switch (ViewModel.SinkStatusLevel)
        {
            case 0:
                SinkStatusIcon.Glyph = MaterialSymbols.CheckCircle;
                SinkStatusIcon.Foreground = ThemeService.Current.GetBrush("M3Success", RootGrid);
                break;
            case 1:
                SinkStatusIcon.Glyph = MaterialSymbols.Warning;
                SinkStatusIcon.Foreground = ThemeService.Current.GetBrush("M3Warning", RootGrid);
                break;
            default:
                SinkStatusIcon.Glyph = MaterialSymbols.Info;
                SinkStatusIcon.Foreground = Role(MaterialColorRole.Primary);
                break;
        }
    }

    // ------------------------------------------------------------------ actions

    private void OnDefaultVolumeCommitted(object? sender, int percent) => ViewModel.DefaultNewAppVolumePercent = percent;

    private void OnAlertVolumeCommitted(object? sender, int percent) => ViewModel.AlertVolumePercent = percent;

    private void OnReleaseNotesToggled(object sender, RoutedEventArgs e)
    {
        bool open = ReleaseNotesToggle.IsChecked;
        ReleaseNotesPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        ReleaseNotesToggle.Glyph = open ? MaterialSymbols.ExpandLess : MaterialSymbols.ExpandMore;
    }

    private async void OnResetClick(object sender, RoutedEventArgs e)
    {
        if (_dialogOpen || _closed) return;
        _dialogOpen = true;
        try
        {
            // Upstream confirmationDialog: "Reset all settings?" / "This cannot be undone." / Reset (destructive) + Cancel (default).
            var message = M3Typography.Create(M3TypeRole.BodyMedium, "This cannot be undone.");
            message.Foreground = Role(MaterialColorRole.OnSurfaceVariant);
            message.TextWrapping = TextWrapping.Wrap;
            var scope = M3Typography.Create(M3TypeRole.BodySmall,
                "Volumes, mutes, boost, EQ, routing, device priorities, AutoEQ, shortcuts, scenes, Jam Room and preferences go back to their defaults.");
            scope.Foreground = Role(MaterialColorRole.OnSurfaceVariant);
            scope.TextWrapping = TextWrapping.Wrap;
            scope.Margin = new Thickness(0, 8, 0, 0);
            scope.MaxWidth = 440;
            var content = new StackPanel { Children = { message, scope } };

            var dialog = M3Dialog.Create(RootGrid.XamlRoot, "Reset all settings?", content, "Reset", "Cancel", destructive: true);
            if (await M3Dialog.ShowAsync(dialog) == ContentDialogResult.Primary && !_closed)
            {
                StopAllRecorders();
                ViewModel.ResetAllSettings();
                SyncAllTilePickers();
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

    private async void OnChangeRecordingsFolderClick(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker
        {
            SuggestedStartLocation = PickerLocationId.MusicLibrary,
            ViewMode = PickerViewMode.List,
        };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, _hwnd);
        var folder = await picker.PickSingleFolderAsync();
        if (folder is null || _closed) return;
        ViewModel.SetRecordingsFolder(folder.Path);
    }

    private void OnOpenReleasesClick(object sender, RoutedEventArgs e) => OpenUrl(SettingsViewModel.ReleasesUrl);

    private void OnDonateClick(object sender, RoutedEventArgs e) => OpenUrl(SettingsViewModel.DonateUrl);

    private void OnStarOriginalClick(object sender, RoutedEventArgs e) => OpenUrl(SettingsViewModel.OriginalRepositoryUrl);

    private void OnStarPortClick(object sender, RoutedEventArgs e) => OpenUrl(SettingsViewModel.WindowsPortRepositoryUrl);

    private void OnLicenseClick(object sender, RoutedEventArgs e) => OpenUrl(SettingsViewModel.LicenseUrl);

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
        UpdateAlertVolumePolling();
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        if (_closed) return;
        _closed = true;
        _relativeTimeTimer.Stop();
        _alertVolumeTimer.Stop();
        StopAllRecorders();
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.ErrorOccurred -= OnViewModelError;
        ViewModel.SceneRows.CollectionChanged -= OnSceneRowsChanged;
        RootGrid.ActualThemeChanged -= OnRootThemeChanged;
        if (_themeSubscribed)
        {
            ThemeService.Current.ThemeChanged -= OnThemeServiceChanged;
            ThemeService.Current.Detach(RootGrid);
            _themeSubscribed = false;
        }
        foreach (var row in _rowStatusLabels.Keys) row.PropertyChanged -= OnHotkeyRowPropertyChanged;
        _rowStatusLabels.Clear();
        ViewModel.OnViewClosed();
        Bindings.StopTracking();
    }
}
