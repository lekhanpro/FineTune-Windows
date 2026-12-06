// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FineTune.DesignSystem;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.ViewModels;

/// <summary>
/// Root view model of the tray popup (Material 3 Expressive redesign, docs/UI_POPUP_API.md §6): header (Output /
/// Input / Jam tabs, default-device status line or the Edit Mode hint, Edit + Settings + overflow), device rows of the
/// current tab, app rows (normal: active + pinned; edit: visible grid + "Ignored" grid), paired Bluetooth devices,
/// Tier B banner, footer (Donate / Quit), keyboard navigation and 30 fps VU metering. WinUI-free: the window
/// (<c>TrayPopupWindow</c>) owns timers, Win32, menus, the Jam tab content and launching URIs.
/// </summary>
public sealed partial class TrayPopupViewModel : ObservableObject, IPopupNavHost, IDisposable
{
    public const int OutputTab = 0;
    public const int InputTab = 1;
    public const int JamTab = 2;
    public const int TabCount = 3;

    public const string NoAppsMessage = "No apps playing audio";
    public const string NoOutputText = "No Output";
    public const string NoInputText = "No Input";

    private readonly Dictionary<string, DeviceRowViewModel> _deviceRows = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AppRowViewModel> _appRows = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<PairedBluetoothDevice, PairedDeviceRowViewModel> _pairedRows = new();
    private readonly HashSet<AudioDevice> _watchedDevices = new();
    private readonly HashSet<AudioApp> _watchedApps = new();
    private readonly Stopwatch _meterClock = Stopwatch.StartNew();
    private readonly List<INavigableRow> _navRows = new();

    private int _selectedTabIndex;
    private int _previousTabIndex;
    private bool _isEditMode;
    private bool _isOpen;
    private bool _isBluetoothAvailable;
    private int _externalDialogCount;
    private bool _rebuildPending;
    private bool _reordering;
    private bool _disposed;
    private PopupSize _popupSize;
    private AppearanceMode _appearance;
    private bool _translucentBackground;
    private bool _isFullDspAvailable;
    private bool _tierBBannerDismissed;
    private int _ignoredAppCount;

    public TrayPopupViewModel(AudioEngineCoordinator coordinator, AutoEQProfileManager autoEq, IBluetoothDeviceMonitor bluetooth, IClock clock, IDispatcher dispatcher)
    {
        Coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        AutoEQ = autoEq ?? throw new ArgumentNullException(nameof(autoEq));
        Bluetooth = bluetooth ?? throw new ArgumentNullException(nameof(bluetooth));
        Clock = clock ?? throw new ArgumentNullException(nameof(clock));
        Dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));

        Nav = new PopupKeyboardNavModel(this);
        Nav.ScrollIntoViewRequested += OnNavScrollIntoViewRequested;

        var app = Coordinator.Settings.AppSettings;
        _popupSize = app.PopupSize;
        _appearance = app.Appearance;
        _translucentBackground = app.TranslucentBackground;
        _ignoredAppCount = Coordinator.Settings.Data.IgnoredApps.Count;
        _isFullDspAvailable = Coordinator.IsFullDspAvailable;
        _isBluetoothAvailable = Bluetooth.IsBluetoothAvailable;

        Coordinator.PropertyChanged += OnCoordinatorPropertyChanged;
        Coordinator.OutputDevices.CollectionChanged += OnDevicesCollectionChanged;
        Coordinator.InputDevices.CollectionChanged += OnDevicesCollectionChanged;
        Coordinator.Apps.CollectionChanged += OnAppsCollectionChanged;
        Coordinator.Settings.Changed += OnSettingsChanged;
        Coordinator.Settings.DataReplaced += OnSettingsChanged;
        Bluetooth.PairedDevices.CollectionChanged += OnPairedDevicesChanged;
        Bluetooth.AvailabilityChanged += OnBluetoothAvailabilityChanged;

        RebuildAll();
    }

    // ------------------------------------------------------------------ services

    public AudioEngineCoordinator Coordinator { get; }

    public AutoEQProfileManager AutoEQ { get; }

    public IBluetoothDeviceMonitor Bluetooth { get; }

    public IClock Clock { get; }

    public IDispatcher Dispatcher { get; }

    public PopupKeyboardNavModel Nav { get; }

    // ------------------------------------------------------------------ events

    public event EventHandler? SettingsRequested;

    public event EventHandler? QuitRequested;

    public event EventHandler? InstallFullDspRequested;

    /// <summary>Open / focus the pop-out Jam Room window (overflow menu, Jam tab fallback card).</summary>
    public event EventHandler? JamRoomRequested;

    /// <summary>The window must hide (Esc at the last layer, keyboard device activation).</summary>
    public event EventHandler? CloseRequested;

    /// <summary>Open a URI in the browser (Donate).</summary>
    public event EventHandler<Uri>? OpenUriRequested;

    /// <summary>Bring an app's window to the foreground (app icon click).</summary>
    public event EventHandler<AudioApp>? ActivateAppRequested;

    /// <summary>Scroll the row into view (keyboard navigation: centre).</summary>
    public event EventHandler<INavigableRow>? ScrollIntoViewRequested;

    /// <summary>An app row's EQ panel was expanded (the window scrolls the row's top to the viewport top on mouse expand).</summary>
    public event EventHandler<AppRowViewModel>? AppEQExpanded;

    /// <summary>The last external dialog (file picker) closed: re-show / re-anchor the popup.</summary>
    public event EventHandler? ExternalDialogClosed;

    // ------------------------------------------------------------------ header / tabs

    /// <summary>0 = Output, 1 = Input, 2 = Jam.</summary>
    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set
        {
            int index = Math.Clamp(value, 0, TabCount - 1);
            if (index == _selectedTabIndex) return;
            int previous = _selectedTabIndex;
            bool flowChanged = FlowOf(previous) != FlowOf(index);

            // Parity §16: switching tab while editing saves and exits Edit Mode first.
            if (_isEditMode) IsEditMode = false;
            Nav.ClearFocus();
            CollapseDeviceInspector();

            _previousTabIndex = previous;
            _selectedTabIndex = index;
            OnPropertyChanged(nameof(PreviousTabIndex));
            OnPropertyChanged(nameof(SelectedTabIndex));
            OnPropertyChanged(nameof(IsOutputTab));
            OnPropertyChanged(nameof(IsInputTab));
            OnPropertyChanged(nameof(IsJamTab));
            OnPropertyChanged(nameof(IsDeviceTab));
            OnPropertyChanged(nameof(IsJamTabVisible));
            OnPropertyChanged(nameof(CanEdit));
            OnPropertyChanged(nameof(CurrentFlow));
            OnPropertyChanged(nameof(DevicesSectionTitle));
            OnPropertyChanged(nameof(NoDevicesText));
            OnPropertyChanged(nameof(ShowStatusLine));
            OnPropertyChanged(nameof(ShowTierBBanner));
            if (flowChanged) RebuildDeviceRows();
            RebuildNavRows();
            RaisePairedChanged();
        }
    }

    /// <summary>Tab selected before the last switch (slide direction of the body transition).</summary>
    public int PreviousTabIndex => _previousTabIndex;

    public bool IsOutputTab => _selectedTabIndex == OutputTab;

    public bool IsInputTab => _selectedTabIndex == InputTab;

    public bool IsJamTab => _selectedTabIndex == JamTab;

    /// <summary>Output or Input tab (device + app lists).</summary>
    public bool IsDeviceTab => _selectedTabIndex != JamTab;

    /// <summary>True while the popup is open and the Jam tab is selected (Jam content polling hook).</summary>
    public bool IsJamTabVisible => _isOpen && IsJamTab;

    /// <summary>Device flow of the lists (Jam keeps the output flow so its rows stay warm).</summary>
    public DataFlow CurrentFlow => FlowOf(_selectedTabIndex);

    public string DevicesSectionTitle => IsInputTab ? "INPUT" : "OUTPUT";

    public string AppsSectionTitle => "APPS";

    public bool IsEditMode
    {
        get => _isEditMode;
        set
        {
            if (value && !CanEdit) return;
            if (!SetProperty(ref _isEditMode, value)) return;
            // No keyboard row navigation while editing (parity §15): drop the selection on entry.
            Nav.ClearFocus();
            if (!value) CollapseDeviceInspector();
            OnPropertyChanged(nameof(IsNormalMode));
            OnPropertyChanged(nameof(EditModeGlyph));
            OnPropertyChanged(nameof(EditModeToolTip));
            OnPropertyChanged(nameof(HeaderTitle));
            OnPropertyChanged(nameof(ShowStatusLine));
            OnPropertyChanged(nameof(ShowEditHint));
            OnPropertyChanged(nameof(ShowIgnoredCount));
            OnPropertyChanged(nameof(ShowTierBBanner));
            if (value) CollapseAppEQ();
            RebuildDeviceRows();
            RebuildAppRows();
            RebuildNavRows();
            RaisePairedChanged();
            if (value) _ = RefreshBluetoothAsync();
        }
    }

    public bool IsNormalMode => !_isEditMode;

    /// <summary>Edit Mode exists on the device tabs only.</summary>
    public bool CanEdit => IsDeviceTab;

    public string EditModeGlyph => _isEditMode ? M3Glyphs.Check : M3Glyphs.Edit;

    public string EditModeToolTip => _isEditMode ? "Done reordering" : "Reorder devices";

    public string EditHint => DesignTokens.EditModeHint;

    public string? DefaultOutputName => Coordinator.DefaultOutputDevice?.Name;

    public string? DefaultInputName => Coordinator.DefaultInputDevice?.Name;

    /// <summary>Status line output name ("No Output" when there is no default output).</summary>
    public string OutputStatusText => string.IsNullOrWhiteSpace(DefaultOutputName) ? NoOutputText : DefaultOutputName!;

    /// <summary>Status line input name ("No Input" when there is no default input).</summary>
    public string InputStatusText => string.IsNullOrWhiteSpace(DefaultInputName) ? NoInputText : DefaultInputName!;

    /// <summary>Full names for the status line tooltip / Narrator.</summary>
    public string HeaderStatusToolTip => "Output: " + OutputStatusText + " · Input: " + InputStatusText;

    /// <summary>Row 2 shows the default devices (normal mode, device tabs).</summary>
    public bool ShowStatusLine => !_isEditMode && IsDeviceTab;

    /// <summary>Row 2 shows the Edit Mode hint.</summary>
    public bool ShowEditHint => _isEditMode;

    /// <summary>Legacy one-line header text: "Output · Input" names, or the Edit Mode hint.</summary>
    public string HeaderTitle
    {
        get
        {
            if (_isEditMode) return DesignTokens.EditModeHint;
            string? o = DefaultOutputName;
            string? i = DefaultInputName;
            if (!string.IsNullOrEmpty(o) && !string.IsNullOrEmpty(i)) return o + " · " + i;
            return o ?? i ?? string.Empty;
        }
    }

    // ------------------------------------------------------------------ rows

    public ObservableCollection<DeviceRowViewModel> DeviceRows { get; } = new();

    public bool HasDevices => DeviceRows.Count > 0;

    public string NoDevicesText => IsInputTab ? "No input devices" : "No output devices";

    /// <summary>Normal: active + pinned inactive apps. Edit: visible apps only (ignored ones are in <see cref="IgnoredAppRows"/>).</summary>
    public ObservableCollection<AppRowViewModel> AppRows { get; } = new();

    public bool HasApps => AppRows.Count > 0;

    /// <summary>Edit Mode: ignored apps, A→Z (case-insensitive). Empty in normal mode.</summary>
    public ObservableCollection<AppRowViewModel> IgnoredAppRows { get; } = new();

    public bool HasIgnoredApps => IgnoredAppRows.Count > 0;

    public string IgnoredSectionTitle => "IGNORED";

    /// <summary>Every ignored app in settings (running or not).</summary>
    public int IgnoredAppCount => _ignoredAppCount;

    public string IgnoredCountText => _ignoredAppCount.ToString(CultureInfo.CurrentCulture) + " ignored";

    public bool ShowIgnoredCount => !_isEditMode && _ignoredAppCount > 0;

    public string NoAppsText => NoAppsMessage;

    public string NoAppsIgnoredText => IgnoredCountText + " · edit to manage";

    /// <summary>Empty state (normal mode, no apps).</summary>
    public bool ShowNoApps => !_isEditMode && AppRows.Count == 0;

    public bool ShowNoAppsIgnoredLine => ShowNoApps && _ignoredAppCount > 0;

    public ObservableCollection<PairedDeviceRowViewModel> PairedDevices { get; } = new();

    public string PairedSectionTitle => "PAIRED";

    public bool IsBluetoothAvailable => _isBluetoothAvailable;

    /// <summary>Edit Mode, Output tab: the Bluetooth-off caption or the paired list.</summary>
    public bool ShowPairedSection => _isEditMode && IsOutputTab && (!_isBluetoothAvailable || PairedDevices.Count > 0);

    /// <summary>"PAIRED" header: only when Bluetooth is on and there are paired devices to show.</summary>
    public bool ShowPairedHeader => _isEditMode && IsOutputTab && _isBluetoothAvailable && PairedDevices.Count > 0;

    public bool ShowBluetoothOffHint => _isEditMode && IsOutputTab && !_isBluetoothAvailable;

    public string BluetoothOffHint => DesignTokens.BluetoothOffHint;

    // ------------------------------------------------------------------ tier / size / theme

    public bool IsFullDspAvailable => _isFullDspAvailable;

    public bool IsDriverless => !_isFullDspAvailable;

    public string TierBCalloutText => DesignTokens.TierBCalloutText;

    public string TierBCalloutDetail => DesignTokens.TierBCalloutDetail;

    /// <summary>Dismissible Tier B banner above the apps (normal mode, device tabs, until dismissed this session).</summary>
    public bool ShowTierBBanner => IsDriverless && !_tierBBannerDismissed && IsDeviceTab && !_isEditMode;

    public PopupSize PopupSize => _popupSize;

    public PopupSizeMetrics Metrics => _popupSize.Metrics();

    public double PopupWidth => Metrics.Width;

    public double ContentPadding => Metrics.Padding;

    public double MaxPopupHeight => Metrics.MaxHeight;

    public AppearanceMode Appearance => _appearance;

    /// <summary>Settings → Appearance "Translucent background" (Mica tint behind the popup surface).</summary>
    public bool TranslucentBackground => _translucentBackground;

    public Uri DonateUri { get; } = new(DesignTokens.DonateUrl);

    public bool IsOpen
    {
        get => _isOpen;
        private set
        {
            if (SetProperty(ref _isOpen, value)) OnPropertyChanged(nameof(IsJamTabVisible));
        }
    }

    public bool IsExternalDialogOpen => _externalDialogCount > 0;

    // ------------------------------------------------------------------ commands

    [RelayCommand]
    private void ToggleEditMode() => IsEditMode = !IsEditMode;

    [RelayCommand]
    private void OpenSettings()
    {
        SettingsRequested?.Invoke(this, EventArgs.Empty);
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void Quit() => QuitRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void Donate() => OpenUriRequested?.Invoke(this, DonateUri);

    [RelayCommand]
    private void InstallFullDsp() => RequestInstallFullDsp();

    [RelayCommand]
    private void ClosePopup() => CloseRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void OpenJamRoom()
    {
        JamRoomRequested?.Invoke(this, EventArgs.Empty);
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void DismissTierBBanner()
    {
        if (_tierBBannerDismissed) return;
        _tierBBannerDismissed = true;
        OnPropertyChanged(nameof(ShowTierBBanner));
    }

    [RelayCommand]
    private void SelectOutputTab() => SelectedTabIndex = OutputTab;

    [RelayCommand]
    private void SelectInputTab() => SelectedTabIndex = InputTab;

    [RelayCommand]
    private void SelectJamTab() => SelectedTabIndex = JamTab;

    /// <summary>Selects the Jam tab (screenshot harness, tray menu "Jam Room in popup").</summary>
    public void ShowJamTab() => SelectedTabIndex = JamTab;

    /// <summary>Selects a header tab (clamped).</summary>
    public void SelectTab(int index) => SelectedTabIndex = index;

    /// <summary>Next / previous tab, wrapping (Ctrl+Tab / Ctrl+Shift+Tab).</summary>
    public void CycleTab(int delta) => SelectedTabIndex = (((_selectedTabIndex + delta) % TabCount) + TabCount) % TabCount;

    int IPopupNavHost.TabCount => TabCount;

    // ------------------------------------------------------------------ window lifecycle

    /// <summary>Window-level key handling. Returns true when handled.</summary>
    public bool HandleKey(PopupNavKey key, bool shift, bool control) => Nav.HandleKey(key, shift, control);

    public void OnOpened()
    {
        Nav.ClearFocus();
        IsOpen = true;
        RebuildAll();
        ResetMeters();
        _ = RefreshBluetoothAsync();
    }

    public void OnClosed()
    {
        IsOpen = false;
        Nav.ClearFocus();
        CollapseDeviceInspector();
        CollapseAppEQ();
        if (_isEditMode) IsEditMode = false;
        ResetMeters();
    }

    /// <summary>30 fps while open: polls peaks and advances every visible meter.</summary>
    public void UpdateMeters()
    {
        if (_disposed || IsJamTab) return;
        Coordinator.UpdatePeaks();
        var now = _meterClock.Elapsed;
        foreach (var row in DeviceRows) row.UpdateMeter(now);
        foreach (var row in AppRows) row.UpdateMeter(now);
    }

    public void BeginExternalDialog()
    {
        _externalDialogCount++;
        if (_externalDialogCount == 1) OnPropertyChanged(nameof(IsExternalDialogOpen));
    }

    public void EndExternalDialog()
    {
        if (_externalDialogCount == 0) return;
        _externalDialogCount--;
        if (_externalDialogCount != 0) return;
        OnPropertyChanged(nameof(IsExternalDialogOpen));
        ExternalDialogClosed?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ Edit Mode reorder

    /// <summary>Persists the order of <see cref="DeviceRows"/> after a drag reorder (Edit Mode).</summary>
    public void CommitDeviceOrder()
    {
        var uids = DeviceRows.Select(r => r.Uid).ToList();
        if (uids.Count == 0) return;
        if (!_isEditMode)
        {
            // Normal Mode hides devices: keep hidden devices at their relative positions.
            var all = Coordinator.Devices(CurrentFlow).Select(d => d.Uid).ToList();
            var visible = new HashSet<string>(uids, StringComparer.OrdinalIgnoreCase);
            var queue = new Queue<string>(uids);
            for (int i = 0; i < all.Count; i++)
            {
                if (visible.Contains(all[i]) && queue.Count > 0) all[i] = queue.Dequeue();
            }
            uids = all;
        }
        _reordering = true;
        try
        {
            Coordinator.SetDevicePriorityOrder(CurrentFlow, uids);
        }
        finally
        {
            _reordering = false;
        }
        RebuildDeviceRows();
        RebuildNavRows();
    }

    /// <summary>Moves a row to <paramref name="newIndex"/> (0-based in <see cref="DeviceRows"/>) and persists.</summary>
    public void MoveDeviceRow(DeviceRowViewModel row, int newIndex)
    {
        ArgumentNullException.ThrowIfNull(row);
        int old = DeviceRows.IndexOf(row);
        if (old < 0) return;
        int target = Math.Clamp(newIndex, 0, DeviceRows.Count - 1);
        if (target != old)
        {
            _reordering = true;
            try { DeviceRows.Move(old, target); }
            finally { _reordering = false; }
        }
        CommitDeviceOrder();
    }

    // ------------------------------------------------------------------ IPopupNavHost

    public IReadOnlyList<INavigableRow> NavigableRows => _navRows;

    public INavigableRow? DefaultDeviceRow => _navRows.Count == 0 ? null : DeviceRows.FirstOrDefault(r => r.IsDefault);

    public bool IsDeviceInspectorExpanded => DeviceRows.Any(r => r.IsInspectorExpanded);

    public void CollapseDeviceInspector()
    {
        foreach (var row in _deviceRows.Values)
        {
            if (row.IsInspectorExpanded) row.IsInspectorExpanded = false;
        }
    }

    public void ExitEditMode() => IsEditMode = false;

    public bool IsAnyAppEQExpanded => AppRows.Any(r => r.IsEQExpanded);

    public void CollapseAppEQ()
    {
        foreach (var row in _appRows.Values)
        {
            if (row.IsEQExpanded) row.IsEQExpanded = false;
        }
    }

    /// <summary>Enter/Space on a device row: set as default and close the popup.</summary>
    public void ActivateDevice(INavigableRow row)
    {
        if (row is not DeviceRowViewModel device) return;
        if (!device.IsDefault) Coordinator.SetDefaultDevice(device.Uid, device.Device.Flow);
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Enter/Space on an app row: toggle its EQ panel.</summary>
    public void ToggleAppEQ(INavigableRow row)
    {
        if (row is not AppRowViewModel app || _isEditMode) return;
        app.IsEQExpanded = !app.IsEQExpanded;
        ScrollIntoViewRequested?.Invoke(this, app);
    }

    /// <summary>Tab on a device row: Output ↔ Input.</summary>
    public void ToggleTab() => SelectedTabIndex = _selectedTabIndex == OutputTab ? InputTab : OutputTab;

    void IPopupNavHost.ClosePopup() => CloseRequested?.Invoke(this, EventArgs.Empty);

    void IPopupNavHost.Quit() => QuitRequested?.Invoke(this, EventArgs.Empty);

    // ------------------------------------------------------------------ row callbacks

    internal void OnInspectorExpanded(DeviceRowViewModel expanded)
    {
        foreach (var row in _deviceRows.Values)
        {
            if (!ReferenceEquals(row, expanded) && row.IsInspectorExpanded) row.IsInspectorExpanded = false;
        }
    }

    internal void OnInspectorStateChanged() => OnPropertyChanged(nameof(IsDeviceInspectorExpanded));

    internal void OnAppEQExpanded(AppRowViewModel expanded)
    {
        foreach (var row in _appRows.Values)
        {
            if (!ReferenceEquals(row, expanded) && row.IsEQExpanded) row.IsEQExpanded = false;
        }
        OnPropertyChanged(nameof(IsAnyAppEQExpanded));
        if (expanded.IsEQExpanded) AppEQExpanded?.Invoke(this, expanded);
    }

    internal AutoEQPickerViewModel CreateAutoEQPicker(AudioDevice device) => new(device, Coordinator, AutoEQ, this);

    internal void RequestInstallFullDsp() => InstallFullDspRequested?.Invoke(this, EventArgs.Empty);

    internal void RequestActivateApp(AudioApp app) => ActivateAppRequested?.Invoke(this, app);

    // ------------------------------------------------------------------ rebuild

    private static DataFlow FlowOf(int tab) => tab == InputTab ? DataFlow.Capture : DataFlow.Render;

    private void RebuildAll()
    {
        WatchModels();
        RebuildDeviceRows();
        RebuildAppRows();
        RebuildPairedRows();
        RebuildNavRows();
        RaiseHeaderChanged();
    }

    private void ScheduleRebuild()
    {
        if (_disposed || _rebuildPending) return;
        _rebuildPending = true;
        Dispatcher.Post(() =>
        {
            _rebuildPending = false;
            if (_disposed) return;
            WatchModels();
            RebuildDeviceRows();
            RebuildAppRows();
            RebuildPairedRows();
            RebuildNavRows();
            RaiseHeaderChanged();
        });
    }

    private void RebuildDeviceRows()
    {
        if (_reordering) return;
        var flow = CurrentFlow;
        IEnumerable<AudioDevice> source;
        if (_isEditMode)
        {
            source = Coordinator.Devices(flow);
        }
        else
        {
            var visible = Coordinator.GetVisibleDevices(flow);
            // Parity §3.1: if hiding leaves nothing (e.g. mid default switch), show the unfiltered list.
            source = visible.Count > 0 ? visible : Coordinator.Devices(flow);
        }

        var desired = new List<DeviceRowViewModel>();
        foreach (var device in source)
        {
            if (!_deviceRows.TryGetValue(device.Uid, out var row) || !ReferenceEquals(row.Device, device))
            {
                row?.Detach();
                row = new DeviceRowViewModel(device, Coordinator, this, Clock);
                _deviceRows[device.Uid] = row;
            }
            row.IsEditMode = _isEditMode;
            desired.Add(row);
        }
        SyncCollection(DeviceRows, desired);
        foreach (var row in desired) row.NotifyListChanged();

        // Drop rows of devices that no longer exist in either flow.
        var alive = new HashSet<AudioDevice>(Coordinator.OutputDevices.Concat(Coordinator.InputDevices));
        foreach (var key in _deviceRows.Where(kv => !alive.Contains(kv.Value.Device)).Select(kv => kv.Key).ToList())
        {
            _deviceRows[key].Detach();
            _deviceRows.Remove(key);
        }
        OnPropertyChanged(nameof(HasDevices));
        OnPropertyChanged(nameof(IsDeviceInspectorExpanded));
    }

    private void RebuildAppRows()
    {
        var visibleRows = new List<AppRowViewModel>();
        var ignoredRows = new List<AppRowViewModel>();
        foreach (var app in Coordinator.Apps)
        {
            bool visible = !app.IsIgnored && (app.IsActive || app.IsPinned);
            bool ignored = _isEditMode && app.IsIgnored;
            if (!visible && !ignored) continue;
            var row = GetOrCreateAppRow(app);
            row.IsEditMode = _isEditMode;
            (visible ? visibleRows : ignoredRows).Add(row);
        }
        ignoredRows.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.DisplayName, b.DisplayName));
        SyncCollection(AppRows, visibleRows);
        SyncCollection(IgnoredAppRows, ignoredRows);

        var alive = new HashSet<AudioApp>(Coordinator.Apps);
        foreach (var key in _appRows.Where(kv => !alive.Contains(kv.Value.App)).Select(kv => kv.Key).ToList())
        {
            _appRows[key].Detach();
            _appRows.Remove(key);
        }
        // Rows that are not listed (ignored apps in normal mode) must not keep an expanded EQ.
        foreach (var row in _appRows.Values)
        {
            if (!visibleRows.Contains(row) && row.IsEQExpanded) row.IsEQExpanded = false;
        }
        foreach (var row in visibleRows) row.NotifyDevicesChanged();
        foreach (var row in ignoredRows) row.NotifyDevicesChanged();
        OnPropertyChanged(nameof(HasApps));
        OnPropertyChanged(nameof(HasIgnoredApps));
        OnPropertyChanged(nameof(ShowNoApps));
        OnPropertyChanged(nameof(ShowNoAppsIgnoredLine));
        OnPropertyChanged(nameof(IsAnyAppEQExpanded));
    }

    private AppRowViewModel GetOrCreateAppRow(AudioApp app)
    {
        if (!_appRows.TryGetValue(app.AppId, out var row) || !ReferenceEquals(row.App, app))
        {
            row?.Detach();
            row = new AppRowViewModel(app, Coordinator, this);
            _appRows[app.AppId] = row;
        }
        return row;
    }

    private void RebuildPairedRows()
    {
        // Parity §16: hide paired entries that are connected or whose name is already a connected output.
        var connectedNames = new HashSet<string>(
            Coordinator.OutputDevices.Select(d => d.Name).Where(n => !string.IsNullOrWhiteSpace(n)),
            StringComparer.OrdinalIgnoreCase);
        var desired = new List<PairedDeviceRowViewModel>();
        foreach (var device in Bluetooth.PairedDevices)
        {
            if (device.IsConnected || connectedNames.Contains(device.Name)) continue;
            if (!_pairedRows.TryGetValue(device, out var row))
            {
                row = new PairedDeviceRowViewModel(device, Bluetooth);
                _pairedRows[device] = row;
            }
            desired.Add(row);
        }
        SyncCollection(PairedDevices, desired);
        foreach (var key in _pairedRows.Keys.Where(k => !Bluetooth.PairedDevices.Contains(k)).ToList())
        {
            _pairedRows[key].Detach();
            _pairedRows.Remove(key);
        }
        RaisePairedChanged();
    }

    private void RebuildNavRows()
    {
        _navRows.Clear();
        // Parity §15: no row navigation while editing; the Jam tab hands keys to its own controls.
        if (!_isEditMode && IsDeviceTab)
        {
            _navRows.AddRange(DeviceRows);
            _navRows.AddRange(AppRows);
        }
        Nav.Resync();
    }

    private static void SyncCollection<T>(ObservableCollection<T> target, IReadOnlyList<T> desired) where T : class
    {
        for (int i = 0; i < desired.Count; i++)
        {
            var item = desired[i];
            if (i < target.Count && ReferenceEquals(target[i], item)) continue;
            int existing = -1;
            for (int j = i + 1; j < target.Count; j++)
            {
                if (ReferenceEquals(target[j], item)) { existing = j; break; }
            }
            if (existing >= 0) target.Move(existing, i);
            else target.Insert(i, item);
        }
        while (target.Count > desired.Count) target.RemoveAt(target.Count - 1);
    }

    private void ResetMeters()
    {
        foreach (var row in _deviceRows.Values) row.Meter.Reset();
        foreach (var row in _appRows.Values) row.Meter.Reset();
    }

    private async Task RefreshBluetoothAsync()
    {
        try
        {
            await Bluetooth.RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or OperationCanceledException)
        {
            // Bluetooth stack unavailable: the section shows the "Turn on Bluetooth" hint instead.
        }
        Dispatcher.Run(() =>
        {
            if (_disposed) return;
            UpdateBluetoothAvailability();
            RebuildPairedRows();
        });
    }

    private void RaisePairedChanged()
    {
        OnPropertyChanged(nameof(ShowPairedSection));
        OnPropertyChanged(nameof(ShowPairedHeader));
        OnPropertyChanged(nameof(ShowBluetoothOffHint));
    }

    // ------------------------------------------------------------------ model watching

    private void WatchModels()
    {
        var devices = new HashSet<AudioDevice>(Coordinator.OutputDevices.Concat(Coordinator.InputDevices));
        foreach (var d in _watchedDevices.Where(d => !devices.Contains(d)).ToList())
        {
            d.PropertyChanged -= OnDeviceModelPropertyChanged;
            _watchedDevices.Remove(d);
        }
        foreach (var d in devices)
        {
            if (_watchedDevices.Add(d)) d.PropertyChanged += OnDeviceModelPropertyChanged;
        }

        var apps = new HashSet<AudioApp>(Coordinator.Apps);
        foreach (var a in _watchedApps.Where(a => !apps.Contains(a)).ToList())
        {
            a.PropertyChanged -= OnAppModelPropertyChanged;
            _watchedApps.Remove(a);
        }
        foreach (var a in apps)
        {
            if (_watchedApps.Add(a)) a.PropertyChanged += OnAppModelPropertyChanged;
        }
    }

    private void UnwatchModels()
    {
        foreach (var d in _watchedDevices) d.PropertyChanged -= OnDeviceModelPropertyChanged;
        _watchedDevices.Clear();
        foreach (var a in _watchedApps) a.PropertyChanged -= OnAppModelPropertyChanged;
        _watchedApps.Clear();
    }

    private void OnDeviceModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AudioDevice.IsHidden):
            case nameof(AudioDevice.IsDefault):
                ScheduleRebuild();
                break;
            case nameof(AudioDevice.Name):
                RaiseHeaderChanged();
                ScheduleRebuild();
                break;
        }
    }

    private void OnAppModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AudioApp.IsIgnored):
            case nameof(AudioApp.IsActive):
            case nameof(AudioApp.IsPinned):
            case nameof(AudioApp.DisplayName):
                ScheduleRebuild();
                break;
        }
    }

    private void OnDevicesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => ScheduleRebuild();

    private void OnAppsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => ScheduleRebuild();

    private void OnPairedDevicesChanged(object? sender, NotifyCollectionChangedEventArgs e) => Dispatcher.Run(() =>
    {
        if (!_disposed) RebuildPairedRows();
    });

    private void OnBluetoothAvailabilityChanged(object? sender, EventArgs e) => Dispatcher.Run(() =>
    {
        if (!_disposed) UpdateBluetoothAvailability();
    });

    private void UpdateBluetoothAvailability()
    {
        bool available = Bluetooth.IsBluetoothAvailable;
        if (_isBluetoothAvailable == available) return;
        _isBluetoothAvailable = available;
        OnPropertyChanged(nameof(IsBluetoothAvailable));
        RaisePairedChanged();
    }

    private void OnCoordinatorPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AudioEngineCoordinator.Tier):
            case nameof(AudioEngineCoordinator.IsFullDspAvailable):
                UpdateTier();
                break;
            case nameof(AudioEngineCoordinator.DefaultOutputDevice):
            case nameof(AudioEngineCoordinator.DefaultInputDevice):
            case nameof(AudioEngineCoordinator.DefaultOutputDeviceUid):
            case nameof(AudioEngineCoordinator.DefaultInputDeviceUid):
                RaiseHeaderChanged();
                ScheduleRebuild();
                break;
        }
    }

    private void UpdateTier()
    {
        bool full = Coordinator.IsFullDspAvailable;
        if (full == _isFullDspAvailable) return;
        _isFullDspAvailable = full;
        OnPropertyChanged(nameof(IsFullDspAvailable));
        OnPropertyChanged(nameof(IsDriverless));
        OnPropertyChanged(nameof(ShowTierBBanner));
        foreach (var row in _appRows.Values) row.NotifyTierChanged();
        foreach (var row in _deviceRows.Values) row.NotifyTierChanged();
    }

    private void OnSettingsChanged(object? sender, EventArgs e) => Dispatcher.Run(() =>
    {
        if (_disposed) return;
        var app = Coordinator.Settings.AppSettings;
        if (app.PopupSize != _popupSize)
        {
            _popupSize = app.PopupSize;
            OnPropertyChanged(nameof(PopupSize));
            OnPropertyChanged(nameof(Metrics));
            OnPropertyChanged(nameof(PopupWidth));
            OnPropertyChanged(nameof(ContentPadding));
            OnPropertyChanged(nameof(MaxPopupHeight));
        }
        if (app.Appearance != _appearance)
        {
            _appearance = app.Appearance;
            OnPropertyChanged(nameof(Appearance));
        }
        if (app.TranslucentBackground != _translucentBackground)
        {
            _translucentBackground = app.TranslucentBackground;
            OnPropertyChanged(nameof(TranslucentBackground));
        }
        int ignored = Coordinator.Settings.Data.IgnoredApps.Count;
        if (ignored != _ignoredAppCount)
        {
            _ignoredAppCount = ignored;
            OnPropertyChanged(nameof(IgnoredAppCount));
            OnPropertyChanged(nameof(IgnoredCountText));
            OnPropertyChanged(nameof(ShowIgnoredCount));
            OnPropertyChanged(nameof(NoAppsIgnoredText));
            OnPropertyChanged(nameof(ShowNoAppsIgnoredLine));
        }
    });

    private void RaiseHeaderChanged()
    {
        OnPropertyChanged(nameof(DefaultOutputName));
        OnPropertyChanged(nameof(DefaultInputName));
        OnPropertyChanged(nameof(OutputStatusText));
        OnPropertyChanged(nameof(InputStatusText));
        OnPropertyChanged(nameof(HeaderStatusToolTip));
        OnPropertyChanged(nameof(HeaderTitle));
    }

    private void OnNavScrollIntoViewRequested(object? sender, INavigableRow row) => ScrollIntoViewRequested?.Invoke(this, row);

    // ------------------------------------------------------------------ dispose

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Nav.ScrollIntoViewRequested -= OnNavScrollIntoViewRequested;
        Coordinator.PropertyChanged -= OnCoordinatorPropertyChanged;
        Coordinator.OutputDevices.CollectionChanged -= OnDevicesCollectionChanged;
        Coordinator.InputDevices.CollectionChanged -= OnDevicesCollectionChanged;
        Coordinator.Apps.CollectionChanged -= OnAppsCollectionChanged;
        Coordinator.Settings.Changed -= OnSettingsChanged;
        Coordinator.Settings.DataReplaced -= OnSettingsChanged;
        Bluetooth.PairedDevices.CollectionChanged -= OnPairedDevicesChanged;
        Bluetooth.AvailabilityChanged -= OnBluetoothAvailabilityChanged;
        UnwatchModels();
        foreach (var row in _deviceRows.Values) row.Detach();
        foreach (var row in _appRows.Values) row.Detach();
        foreach (var row in _pairedRows.Values) row.Detach();
        _deviceRows.Clear();
        _appRows.Clear();
        _pairedRows.Clear();
        DeviceRows.Clear();
        AppRows.Clear();
        IgnoredAppRows.Clear();
        PairedDevices.Clear();
        _navRows.Clear();
    }
}
