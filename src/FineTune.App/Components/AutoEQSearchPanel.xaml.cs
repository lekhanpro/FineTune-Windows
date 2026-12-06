// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using FineTune.DesignSystem;
using FineTune.Material;
using FineTune.Material.ColorScience;
using FineTune.Models;
using FineTune.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.Storage.Pickers;
using Windows.System;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace FineTune.Components;

/// <summary>
/// Content of the AutoEQ popover of an output device (upstream <c>AutoEQSearchPanel</c>), Material 3:
/// <list type="number">
/// <item>Status zone: an M3 card with the current profile (name, source, favourite star, remove button and compact
/// "Correction" / "Preamp" switches), a loading card while a profile resolves, or a dashed empty state.</item>
/// <item>An M3 search bar ("Search headphones...", 150 ms debounce; first Esc clears, second Esc closes).</item>
/// <item>A fixed-height list: "Loading headphone catalog...", "Type to search headphones", the FAVORITES (A–Z, without
/// the selected profile), "No profiles found", or the results with favorites first, a divider and a result count.
/// Rows show the source, a hover / highlight-revealed star, a per-row loading indicator while fetching and a check on
/// the selected profile. ↑ / ↓ move the highlight (no wrap), Enter applies, pointer-over clears the highlight.</item>
/// <item>"Import ParametricEQ.txt..." (FileOpenPicker owned by the popup HWND; light dismiss is suspended around the
/// OS dialog and the popover re-opens afterwards).</item>
/// <item>An error line that clears itself after 3 s, and the Tier B callout while the engine is driverless.</item>
/// </list>
/// A profile that resolves successfully closes the popover (<see cref="HostFlyout"/>).
/// </summary>
public sealed partial class AutoEQSearchPanel : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(AutoEQPickerViewModel), typeof(AutoEQSearchPanel), new PropertyMetadata(null, OnViewModelChanged));

    public static readonly DependencyProperty HostFlyoutProperty = DependencyProperty.Register(
        nameof(HostFlyout), typeof(FlyoutBase), typeof(AutoEQSearchPanel), new PropertyMetadata(null));

    public static readonly DependencyProperty FlyoutAnchorProperty = DependencyProperty.Register(
        nameof(FlyoutAnchor), typeof(FrameworkElement), typeof(AutoEQSearchPanel), new PropertyMetadata(null));

    /// <summary>Search debounce (upstream 150 ms).</summary>
    public static readonly TimeSpan SearchDebounce = TimeSpan.FromMilliseconds(150);

    /// <summary>Lifetime of the error line (upstream 3 s).</summary>
    public static readonly TimeSpan ErrorLifetime = TimeSpan.FromSeconds(3);

    /// <summary>Import failure text (upstream wording, used for parse and read failures alike).</summary>
    public const string ImportFailedText = "Could not read profile — check file format";

    private readonly List<(PanelListItem Row, AutoEQEntryViewModel Entry)> _navigable = new();
    private AutoEQPickerViewModel? _subscribed;
    private AudioDevice? _device;
    private DispatcherQueueTimer? _debounceTimer;
    private DispatcherQueueTimer? _errorTimer;
    private PanelListItem? _importItem;
    private string? _loadingId;
    private string? _localError;
    private int _highlight = -1;
    private bool _importing;
    private bool _reopenPending;
    private bool _syncingSearch;
    private bool _syncingSwitches;
    private bool _rebuildQueued;

    public AutoEQSearchPanel()
    {
        InitializeComponent();
        SearchIcon.Glyph = M3Glyphs.Search;
        EmptyIcon.Glyph = M3Glyphs.AutoFix;
        ErrorIcon.Glyph = M3Glyphs.Warning;
        RemoveProfileButton.Glyph = M3Glyphs.Close;
        ProfileStarButton.Glyph = M3Glyphs.Star;
        ProfileStarButton.CheckedGlyph = M3Glyphs.Star;
        PanelChrome.StyleTextField(SearchBox, pill: true);
        SearchBox.Padding = new Thickness(44, 9, 12, 8);

        _importItem = new PanelListItem { LeadingGlyph = M3Glyphs.FileDownload, Headline = "Import ParametricEQ.txt..." };
        AutomationProperties.SetName(_importItem, "Import custom profile");
        AutomationProperties.SetHelpText(_importItem, "Opens file picker for ParametricEQ.txt files");
        _importItem.Click += OnImportClick;
        ImportHost.Children.Add(_importItem);

        SearchBox.TextChanged += OnSearchTextChanged;
        SearchBox.PreviewKeyDown += OnSearchBoxPreviewKeyDown;
        RemoveProfileButton.Click += async (_, _) => await RemoveProfileAsync();
        ProfileStarButton.Click += (_, _) => ToggleCurrentFavorite();
        CorrectionSwitch.Toggled += (_, _) =>
        {
            if (!_syncingSwitches && _subscribed is not null) _subscribed.IsCorrectionEnabled = CorrectionSwitch.IsOn;
        };
        PreampSwitch.Toggled += (_, _) =>
        {
            if (!_syncingSwitches && _subscribed is not null) _subscribed.IsPreampEnabled = PreampSwitch.IsOn;
        };
        TierBButton.Click += (_, _) =>
        {
            HostFlyout?.Hide();
            _subscribed?.InstallFullDspCommand.Execute(null);
        };
        M3Tooltip.Set(PreampSwitch, "Prevents clipping (applies to every device)");
        PanelChrome.EnableArrowNavigation(ListHost);

        // Flyout content is (re)loaded every time the popover opens.
        Loaded += (_, _) =>
        {
            Subscribe(ViewModel);
            DispatcherQueue.TryEnqueue(FocusSearchBox);
        };
        Unloaded += (_, _) =>
        {
            _debounceTimer?.Stop();
            Subscribe(null);
        };
        UpdateEnabled();
    }

    /// <summary>Raised after the import file dialog returned (picked, cancelled or failed) and the import finished.</summary>
    public event EventHandler? ImportDialogClosed;

    /// <summary>The device's AutoEQ picker view model (<c>DeviceRowViewModel.AutoEQPicker</c>).</summary>
    public AutoEQPickerViewModel? ViewModel
    {
        get => (AutoEQPickerViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    /// <summary>The flyout hosting this panel (closed after a profile resolves; re-opened after the OS file dialog).</summary>
    public FlyoutBase? HostFlyout
    {
        get => (FlyoutBase?)GetValue(HostFlyoutProperty);
        set => SetValue(HostFlyoutProperty, value);
    }

    /// <summary>The element <see cref="HostFlyout"/> is re-opened at (the row's wand button).</summary>
    public FrameworkElement? FlyoutAnchor
    {
        get => (FrameworkElement?)GetValue(FlyoutAnchorProperty);
        set => SetValue(FlyoutAnchorProperty, value);
    }

    /// <summary>
    /// Optional explicit owner window for the file picker. When zero the panel resolves the HWND of the window hosting
    /// it (<c>XamlRoot.ContentIslandEnvironment.AppWindowId</c>).
    /// </summary>
    public IntPtr OwnerWindowHandle { get; set; }

    // x:Bind helpers kept for templates elsewhere ------------------------------------------------------------------

    public static string CheckGlyph => M3Glyphs.Check;

    public static string OpenFileGlyph => M3Glyphs.FileDownload;

    public static Visibility VisibleIfAny(bool a, bool b) => a || b ? Visibility.Visible : Visibility.Collapsed;

    public static string StatusLine(string? status, bool busy) =>
        !string.IsNullOrEmpty(status) ? status : busy ? "Applying…" : string.Empty;

    public static string Upper(string? text) => (text ?? string.Empty).ToUpperInvariant();

    /// <summary>"Showing 50 of 312 results" / "312 results" / "" (0).</summary>
    public static string ResultCountText(int shown, int total)
    {
        if (total <= 0) return string.Empty;
        string t = total.ToString("N0", CultureInfo.CurrentCulture);
        if (total > shown) return $"Showing {shown.ToString("N0", CultureInfo.CurrentCulture)} of {t} results";
        return total == 1 ? "1 result" : t + " results";
    }

    // public API ---------------------------------------------------------------------------------------------------

    /// <summary>Moves keyboard focus into the search box.</summary>
    public void FocusSearchBox()
    {
        if (SearchBox.XamlRoot is null) return;
        SearchBox.Focus(FocusState.Programmatic);
        SearchBox.SelectAll();
    }

    /// <summary>Runs the "Import ParametricEQ.txt..." flow (FileOpenPicker → import → select + enable).</summary>
    public async Task ImportAsync()
    {
        var vm = ViewModel;
        if (vm is null || _importing) return;
        _importing = true;
        ClearLocalError();

        // Resolve the owner window while the panel is still in the popup's visual tree.
        IntPtr hwnd = ResolveOwnerWindow();
        string? path = null;
        string? pickerError = null;

        vm.BeginImportDialog();
        try
        {
            if (hwnd == IntPtr.Zero)
            {
                pickerError = "Couldn't open the file picker (no owner window).";
            }
            else
            {
                var picker = new FileOpenPicker
                {
                    ViewMode = PickerViewMode.List,
                    SuggestedStartLocation = PickerLocationId.Downloads,
                    CommitButtonText = "Import",
                };
                foreach (string type in vm.ImportFileTypes) picker.FileTypeFilter.Add(type);
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
                var file = await picker.PickSingleFileAsync();
                path = file?.Path;
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            pickerError = "Couldn't open the file picker: " + ex.Message;
        }
        finally
        {
            // Restores light dismiss; the popup re-shows / re-anchors itself on ExternalDialogClosed.
            vm.EndImportDialog();
        }

        bool imported = true;
        try
        {
            if (!string.IsNullOrEmpty(path) && ReferenceEquals(ViewModel, vm))
            {
                imported = await vm.ImportFileAsync(path);
            }
        }
        finally
        {
            _importing = false;
        }

        if (pickerError is not null) ShowLocalError(pickerError);
        else if (!imported) ShowLocalError(ImportFailedText);

        ScheduleReopen();
        ImportDialogClosed?.Invoke(this, EventArgs.Empty);
    }

    // view model plumbing ------------------------------------------------------------------------------------------

    private static void OnViewModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var panel = (AutoEQSearchPanel)d;
        panel.ClearLocalError();
        panel.UpdateEnabled();
        if (panel.IsLoaded) panel.Subscribe(e.NewValue as AutoEQPickerViewModel);
    }

    private void UpdateEnabled()
    {
        bool hasVm = ViewModel is not null;
        SearchBox.IsEnabled = hasVm;
        if (_importItem is not null) _importItem.IsEnabled = hasVm;
    }

    private void Subscribe(AutoEQPickerViewModel? vm)
    {
        if (!ReferenceEquals(_subscribed, vm))
        {
            if (_subscribed is not null)
            {
                _subscribed.PropertyChanged -= OnViewModelPropertyChanged;
                _subscribed.Results.CollectionChanged -= OnListChanged;
                _subscribed.Favorites.CollectionChanged -= OnListChanged;
            }
            if (_device is not null) _device.PropertyChanged -= OnDevicePropertyChanged;
            _subscribed = vm;
            _device = vm?.Device;
            if (vm is not null)
            {
                vm.PropertyChanged += OnViewModelPropertyChanged;
                vm.Results.CollectionChanged += OnListChanged;
                vm.Favorites.CollectionChanged += OnListChanged;
            }
            if (_device is not null) _device.PropertyChanged += OnDevicePropertyChanged;
            _loadingId = null;
        }
        if (vm is null) return;

        _syncingSearch = true;
        try { SearchBox.Text = vm.SearchText; }
        finally { _syncingSearch = false; }
        TierBDetail.Text = vm.TierBCalloutDetail;
        TierBButton.Text = vm.TierBCalloutText;
        SyncStatusZone();
        SyncTierB();
        SyncVmError();
        RebuildList();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!ReferenceEquals(sender, _subscribed)) return;
        switch (e.PropertyName)
        {
            case nameof(AutoEQPickerViewModel.HasProfile):
            case nameof(AutoEQPickerViewModel.CurrentProfileName):
            case nameof(AutoEQPickerViewModel.IsCorrectionEnabled):
            case nameof(AutoEQPickerViewModel.IsPreampEnabled):
            case nameof(AutoEQPickerViewModel.CanToggleCorrection):
            case nameof(AutoEQPickerViewModel.IsBusy):
                SyncStatusZone();
                break;
            case nameof(AutoEQPickerViewModel.ShowTierBCallout):
                SyncTierB();
                break;
            case nameof(AutoEQPickerViewModel.ErrorMessage):
            case nameof(AutoEQPickerViewModel.HasError):
                SyncVmError();
                break;
            case nameof(AutoEQPickerViewModel.IsCatalogLoaded):
            case nameof(AutoEQPickerViewModel.ShowFavorites):
            case nameof(AutoEQPickerViewModel.ShowResults):
            case nameof(AutoEQPickerViewModel.ShowNoResults):
                QueueRebuild();
                break;
        }
    }

    private void OnDevicePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AudioDevice.AutoEQProfileId):
                SyncStatusZone();
                QueueRebuild();
                break;
            case nameof(AudioDevice.AutoEQSource):
            case nameof(AudioDevice.AutoEQProfileName):
            case nameof(AudioDevice.AutoEQEnabled):
                SyncStatusZone();
                break;
        }
    }

    private void OnListChanged(object? sender, NotifyCollectionChangedEventArgs e) => QueueRebuild();

    private void QueueRebuild()
    {
        if (_rebuildQueued) return;
        _rebuildQueued = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            _rebuildQueued = false;
            if (IsLoaded) RebuildList();
        });
    }

    // status zone --------------------------------------------------------------------------------------------------

    private void SyncStatusZone()
    {
        var vm = _subscribed;
        bool hasProfile = vm?.HasProfile == true;
        bool loading = _loadingId is not null && !hasProfile;
        ProfileCard.Visibility = hasProfile ? Visibility.Visible : Visibility.Collapsed;
        LoadingCard.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        LoadingCardIndicator.IsActive = loading;
        EmptyState.Visibility = !hasProfile && !loading ? Visibility.Visible : Visibility.Collapsed;
        if (vm is null || !hasProfile) return;

        bool on = vm.IsCorrectionEnabled;
        ProfileNameText.Text = vm.CurrentProfileName ?? string.Empty;
        ProfileNameText.Foreground = ThemeService.Current.GetBrush(on ? MaterialColorRole.OnSurface : MaterialColorRole.OnSurfaceVariant, ProfileNameText);
        string? source = CurrentProfileSource(vm);
        ProfileSourceText.Text = source ?? string.Empty;
        ProfileSourceText.Visibility = string.IsNullOrEmpty(source) ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(ProfileCard, "Current profile: " + ProfileNameText.Text + (on ? string.Empty : " (off)"));

        bool favorite = IsCurrentFavorite(vm);
        ProfileStarButton.IsChecked = favorite;
        ProfileStarButton.Label = favorite ? "Remove from favorites" : "Add to favorites";

        _syncingSwitches = true;
        try
        {
            CorrectionSwitch.IsOn = on;
            CorrectionSwitch.IsEnabled = vm.CanToggleCorrection;
            PreampSwitch.IsOn = vm.IsPreampEnabled;
        }
        finally
        {
            _syncingSwitches = false;
        }
    }

    private static string? CurrentProfileSource(AutoEQPickerViewModel vm)
    {
        string? id = vm.Device.AutoEQProfileId;
        if (!string.IsNullOrEmpty(id) && id.StartsWith(AutoEQCatalogEntry.ImportedPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return AutoEQCatalogEntry.ImportedSource;
        }
        return vm.Device.AutoEQSource;
    }

    private static bool IsCurrentFavorite(AutoEQPickerViewModel vm)
    {
        string? id = vm.Device.AutoEQProfileId;
        return !string.IsNullOrEmpty(id) && vm.Favorites.Any(f => SameId(f.Id, id));
    }

    private void ToggleCurrentFavorite()
    {
        var vm = _subscribed;
        string? id = vm?.Device.AutoEQProfileId;
        if (vm is null || string.IsNullOrEmpty(id)) return;
        var known = vm.Favorites.FirstOrDefault(f => SameId(f.Id, id)) ?? vm.Results.FirstOrDefault(r => SameId(r.Id, id));
        if (known is not null)
        {
            known.ToggleFavoriteCommand.Execute(null);
        }
        else
        {
            // Not listed right now: favourites are keyed by the profile id (= catalog relative path).
            string name = vm.CurrentProfileName ?? id;
            vm.ToggleFavorite(new AutoEQCatalogEntry(name, CurrentProfileSource(vm) ?? string.Empty, id));
        }
        SyncStatusZone();
        QueueRebuild();
    }

    private async Task RemoveProfileAsync()
    {
        var vm = _subscribed;
        if (vm is null) return;
        await vm.SelectNoCorrectionCommand.ExecuteAsync(null);
        SyncStatusZone();
        QueueRebuild();
        FocusSearchBox();
    }

    private void SyncTierB()
    {
        TierBCallout.Visibility = _subscribed?.ShowTierBCallout == true ? Visibility.Visible : Visibility.Collapsed;
    }

    // search -------------------------------------------------------------------------------------------------------

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingSearch) return;
        if (_debounceTimer is null)
        {
            _debounceTimer = DispatcherQueue.CreateTimer();
            _debounceTimer.IsRepeating = false;
            _debounceTimer.Interval = SearchDebounce;
            _debounceTimer.Tick += (_, _) => CommitSearch();
        }
        _debounceTimer.Stop();
        _debounceTimer.Start();
    }

    private void CommitSearch()
    {
        _debounceTimer?.Stop();
        var vm = _subscribed;
        if (vm is null) return;
        _highlight = -1;
        if (vm.SearchText != SearchBox.Text) vm.SearchText = SearchBox.Text;
        else QueueRebuild();
    }

    private void OnSearchBoxPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Down:
                FlushPendingSearch();
                MoveHighlight(+1);
                e.Handled = true;
                break;
            case VirtualKey.Up:
                FlushPendingSearch();
                MoveHighlight(-1);
                e.Handled = true;
                break;
            case VirtualKey.Enter:
                FlushPendingSearch();
                if (_highlight >= 0 && _highlight < _navigable.Count)
                {
                    _ = SelectEntryAsync(_navigable[_highlight].Entry);
                }
                e.Handled = true;
                break;
            case VirtualKey.Escape:
                if (!string.IsNullOrEmpty(SearchBox.Text))
                {
                    // First Esc clears the query; a second Esc lets the flyout close.
                    SearchBox.Text = string.Empty;
                    CommitSearch();
                    e.Handled = true;
                }
                break;
        }
    }

    private void FlushPendingSearch()
    {
        if (_debounceTimer?.IsRunning == true) CommitSearch();
    }

    private void MoveHighlight(int delta)
    {
        if (_navigable.Count == 0)
        {
            SetHighlight(-1);
            return;
        }
        int next = _highlight < 0
            ? (delta > 0 ? 0 : _navigable.Count - 1)
            : Math.Clamp(_highlight + delta, 0, _navigable.Count - 1);
        SetHighlight(next);
    }

    private void SetHighlight(int index)
    {
        _highlight = index;
        for (int i = 0; i < _navigable.Count; i++) _navigable[i].Row.IsHighlighted = i == index;
        if (index < 0 || index >= _navigable.Count) return;
        var row = _navigable[index].Row;
        row.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.5, AnimationDesired = true });
        // Narrator: announce the highlighted row while focus stays in the search box.
        if (FrameworkElementAutomationPeer.FromElement(row) is { } peer)
        {
            peer.RaiseAutomationEvent(AutomationEvents.AutomationFocusChanged);
        }
        AutomationProperties.SetName(SearchBox, "Search headphones, " + row.Headline);
    }

    // browse list --------------------------------------------------------------------------------------------------

    private void RebuildList()
    {
        ListHost.Children.Clear();
        _navigable.Clear();
        int previousHighlight = _highlight;
        _highlight = -1;
        AutomationProperties.SetName(SearchBox, "Search headphones");
        var vm = _subscribed;
        if (vm is null) return;

        string? selectedId = vm.Device.AutoEQProfileId;
        bool hasQuery = !string.IsNullOrWhiteSpace(vm.SearchText);

        if (!vm.IsCatalogLoaded && vm.Results.Count == 0 && vm.Favorites.Count == 0)
        {
            ListHost.Children.Add(CreateMessage("Loading headphone catalog...", loading: true));
            return;
        }

        if (!hasQuery)
        {
            var favorites = vm.Favorites
                .Where(f => !SameId(f.Id, selectedId))
                .OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            if (favorites.Count == 0)
            {
                ListHost.Children.Add(CreateMessage("Type to search headphones", loading: false));
                return;
            }
            ListHost.Children.Add(PanelChrome.CreateSectionHeader("FAVORITES", first: true));
            foreach (var f in favorites) AddEntryRow(f, navigable: true);
        }
        else
        {
            if (vm.Results.Count == 0)
            {
                ListHost.Children.Add(CreateMessage(vm.IsCatalogLoaded ? "No profiles found" : "Loading headphone catalog...", loading: !vm.IsCatalogLoaded));
                return;
            }
            var favoriteHits = vm.Results.Where(r => r.IsFavorite).ToList();
            var otherHits = vm.Results.Where(r => !r.IsFavorite).ToList();
            foreach (var r in favoriteHits) AddEntryRow(r, navigable: !SameId(r.Id, selectedId));
            if (favoriteHits.Count > 0 && otherHits.Count > 0) ListHost.Children.Add(PanelChrome.CreateDivider());
            foreach (var r in otherHits) AddEntryRow(r, navigable: !SameId(r.Id, selectedId));

            int shown = vm.Results.Count;
            int total = shown >= AutoEQPickerViewModel.ResultLimit ? shown + 1 : shown;
            var count = M3Typography.Create(M3TypeRole.LabelSmall,
                total > shown ? $"Showing first {shown.ToString(CultureInfo.CurrentCulture)} results" : ResultCountText(shown, shown),
                tabular: true);
            count.HorizontalAlignment = HorizontalAlignment.Center;
            count.Margin = new Thickness(0, 6, 0, 4);
            count.Foreground = ThemeService.Current.GetBrush(MaterialColorRole.OnSurfaceVariant, count);
            AutomationProperties.SetLiveSetting(count, AutomationLiveSetting.Polite);
            ListHost.Children.Add(count);
        }

        if (previousHighlight >= 0 && _navigable.Count > 0) SetHighlight(Math.Min(previousHighlight, _navigable.Count - 1));
    }

    private void AddEntryRow(AutoEQEntryViewModel entry, bool navigable)
    {
        var row = new PanelListItem
        {
            Headline = entry.Name,
            Supporting = entry.MeasuredBy,
            IsSelected = entry.IsSelected,
            ShowSelectionCheck = true,
        };
        AutomationProperties.SetName(row, string.IsNullOrEmpty(entry.MeasuredBy) ? entry.Name : entry.Name + ", " + entry.MeasuredBy);
        AutomationProperties.SetHelpText(row, "Apply this correction profile");

        bool loading = SameId(_loadingId, entry.Id);
        if (loading)
        {
            var spinner = new M3LoadingIndicator { IndicatorSize = 20 };
            AutomationProperties.SetName(spinner, "Loading profile");
            row.Trailing = spinner;
        }
        else
        {
            var star = new M3IconButton
            {
                Glyph = M3Glyphs.Star,
                CheckedGlyph = M3Glyphs.Star,
                IsToggleButton = true,
                IsChecked = entry.IsFavorite,
                ButtonSize = 28,
                IconSize = 16,
                Label = entry.FavoriteToolTip,
                IsTabStop = false,
            };
            star.Click += (_, _) =>
            {
                entry.ToggleFavoriteCommand.Execute(null);
                star.IsChecked = entry.IsFavorite;
                star.Label = entry.FavoriteToolTip;
                SyncStatusZone();
                QueueRebuild();
            };
            UpdateStarVisibility(row, star, entry);
            row.InteractionChanged += (_, _) =>
            {
                if (row.IsHoveredOrFocused && _highlight >= 0) SetHighlight(-1); // pointer-over clears the highlight
                UpdateStarVisibility(row, star, entry);
            };
            row.RegisterPropertyChangedCallback(PanelListItem.IsHighlightedProperty, (_, _) => UpdateStarVisibility(row, star, entry));
            row.Trailing = star;
        }

        row.Click += (_, _) => _ = SelectEntryAsync(entry);
        PropertyChangedEventHandler handler = (_, e) =>
        {
            if (e.PropertyName == nameof(AutoEQEntryViewModel.IsSelected)) row.IsSelected = entry.IsSelected;
        };
        PanelChrome.TieToLifetime(row, entry, handler);
        ListHost.Children.Add(row);
        if (navigable) _navigable.Add((row, entry));
    }

    private static void UpdateStarVisibility(PanelListItem row, M3IconButton star, AutoEQEntryViewModel entry)
    {
        bool show = entry.IsFavorite || row.IsHoveredOrFocused || row.IsHighlighted;
        star.Opacity = show ? 1 : 0;
        star.IsHitTestVisible = show;
    }

    private static FrameworkElement CreateMessage(string text, bool loading)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = 10,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 64, 12, 12),
        };
        if (loading) panel.Children.Add(new M3LoadingIndicator { IndicatorSize = 32 });
        var label = M3Typography.Create(M3TypeRole.BodyMedium, text);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.TextAlignment = TextAlignment.Center;
        label.TextWrapping = TextWrapping.WrapWholeWords;
        label.Foreground = ThemeService.Current.GetBrush(MaterialColorRole.OnSurfaceVariant, label);
        label.ActualThemeChanged += (_, _) => label.Foreground = ThemeService.Current.GetBrush(MaterialColorRole.OnSurfaceVariant, label);
        AutomationProperties.SetLiveSetting(label, AutomationLiveSetting.Polite);
        panel.Children.Add(label);
        return panel;
    }

    private async Task SelectEntryAsync(AutoEQEntryViewModel entry)
    {
        var vm = _subscribed;
        if (vm is null || _loadingId is not null) return; // ignore further selects while a profile is fetched
        ClearLocalError();
        _loadingId = entry.Id;
        SyncStatusZone();
        RebuildList();
        try
        {
            await entry.SelectCommand.ExecuteAsync(null);
        }
        finally
        {
            _loadingId = null;
        }
        if (!ReferenceEquals(_subscribed, vm)) return;

        bool ok = !vm.HasError && SameId(vm.Device.AutoEQProfileId, entry.Id);
        SyncStatusZone();
        if (ok)
        {
            // Upstream closes the popover once the profile resolved.
            HostFlyout?.Hide();
            return;
        }
        RebuildList();
        ShowLocalError("Failed to load " + entry.Name);
    }

    // errors -------------------------------------------------------------------------------------------------------

    private void SyncVmError()
    {
        var vm = _subscribed;
        // Selection / import paths show their own upstream wording; other failures (switch writes) show the VM text.
        if (vm?.HasError == true && _loadingId is null && !_importing && _localError is null)
        {
            ShowLocalError(vm.ErrorMessage ?? string.Empty);
        }
    }

    private void ShowLocalError(string message)
    {
        if (string.IsNullOrEmpty(message)) return;
        _localError = message;
        ErrorText.Text = message;
        ErrorLine.Visibility = Visibility.Visible;
        ErrorLine.Opacity = 0;
        M3Motion.AnimateOpacity(ErrorLine, 1f, M3Motion.DefaultEffects);
        if (_errorTimer is null)
        {
            _errorTimer = DispatcherQueue.CreateTimer();
            _errorTimer.IsRepeating = false;
            _errorTimer.Interval = ErrorLifetime;
            _errorTimer.Tick += (_, _) => ClearLocalError();
        }
        _errorTimer.Stop();
        _errorTimer.Start();
    }

    private void ClearLocalError()
    {
        _errorTimer?.Stop();
        _localError = null;
        ErrorText.Text = string.Empty;
        ErrorLine.Visibility = Visibility.Collapsed;
    }

    // import -------------------------------------------------------------------------------------------------------

    private async void OnImportClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            await ImportAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _importing = false;
            ShowLocalError("Import failed: " + ex.Message);
        }
    }

    private IntPtr ResolveOwnerWindow()
    {
        if (OwnerWindowHandle != IntPtr.Zero) return OwnerWindowHandle;
        var root = XamlRoot ?? FlyoutAnchor?.XamlRoot;
        try
        {
            var environment = root?.ContentIslandEnvironment;
            if (environment is not null)
            {
                IntPtr hwnd = Microsoft.UI.Win32Interop.GetWindowFromWindowId(environment.AppWindowId);
                if (hwnd != IntPtr.Zero) return hwnd;
            }
        }
        catch (COMException)
        {
            // Fall through: island environment not available for this root.
        }
        return IntPtr.Zero;
    }

    private void ScheduleReopen()
    {
        if (_reopenPending) return;
        var flyout = HostFlyout;
        var anchor = FlyoutAnchor;
        if (flyout is null || anchor is null) return;
        _reopenPending = true;
        // Give the popup window a moment to re-show and re-activate after the OS dialog before re-opening.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _reopenPending = false;
            if (flyout.IsOpen || anchor.XamlRoot is null || !anchor.IsLoaded) return;
            if (anchor.XamlRoot.IsHostVisible) flyout.ShowAt(anchor);
        });
    }

    private static bool SameId(string? a, string? b) =>
        a is not null && b is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
