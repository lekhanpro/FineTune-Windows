// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FineTune.DesignSystem;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.ViewModels;

/// <summary>
/// Root view model of the tray popup (spec §6 "Main Tray Popup"): header (Output/Input pill, default device names or
/// the Edit Mode hint, Edit + Settings buttons), device rows of the current tab, app rows, Edit Mode (priority,
/// hide, inspector, paired Bluetooth devices, pin / ignore grid), footer (Donate / Quit), keyboard navigation and
/// 30 fps VU metering. WinUI-free: the window (<c>TrayPopupWindow</c>) owns timers, Win32 and launching URIs.
/// </summary>
public sealed partial class TrayPopupViewModel : ObservableObject, IPopupNavHost, IDisposable
{
    public const string NoAppsMessage = "No apps are playing audio";

    private readonly Dictionary<string, DeviceRowViewModel> _deviceRows = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AppRowViewModel> _appRows = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<PairedBluetoothDevice, PairedDeviceRowViewModel> _pairedRows = new();
    private readonly HashSet<AudioDevice> _watchedDevices = new();
    private readonly HashSet<AudioApp> _watchedApps = new();
    private readonly Stopwatch _meterClock = Stopwatch.StartNew();
    private readonly List<INavigableRow> _navRows = new();

    private int _selectedTabIndex;
    private bool _isEditMode;
    private bool _isOpen;
    private bool _isBluetoothAvailable;
    private int _externalDialogCount;
    private bool _rebuildPending;
    private bool _reordering;
    private bool _disposed;
    private PopupSize _popupSize;
    private AppearanceMode _appearance;
    private bool _isFullDspAvailable;

    public TrayPopupViewModel(AudioEngineCoordinator coordinator, AutoEQProfileManager autoEq, IBluetoothDeviceMonitor bluetooth, IClock clock, IDispatcher dispatcher)
    {
        Coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        AutoEQ = autoEq ?? throw new ArgumentNullException(nameof(autoEq));
        Bluetooth = bluetooth ?? throw new ArgumentNullException(nameof(bluetooth));
        Clock = clock ?? throw new ArgumentNullException(nameof(clock));
        Dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));

        Nav = new PopupKeyboardNavModel(this);
        Nav.ScrollIntoViewRequested += OnNavScrollIntoViewRequested;

        _popupSize = Coordinator.Settings.AppSettings.PopupSize;
        _appearance = Coordinator.Settings.AppSettings.Appearance;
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

    /// <summary>The window must hide (Esc at the last layer, keyboard device activation).</summary>
    public event EventHandler? CloseRequested;

    /// <summary>Open a URI in the browser (Donate).</summary>
    public event EventHandler<Uri>? OpenUriRequested;

    /// <summary>Bring an app's window to the foreground (app icon click).</summary>
    public event EventHandler<AudioApp>? ActivateAppRequested;

    /// <summary>Scroll the row to the centre of the viewport (keyboard navigation).</summary>
    public event EventHandler<INavigableRow>? ScrollIntoViewRequested;

    /// <summary>The last external dialog (file picker) closed: re-show / re-anchor the popup.</summary>
    public event EventHandler? ExternalDialogClosed;

    // ------------------------------------------------------------------ header / tabs

    /// <summary>0 = Output, 1 = Input.</summary>
    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set
        {
            int index = Math.Clamp(value, 0, 1);
            if (!SetProperty(ref _selectedTabIndex, index)) return;
            OnPropertyChanged(nameof(IsOutputTab));
            OnPropertyChanged(nameof(IsInputTab));
            OnPropertyChanged(nameof(CurrentFlow));
            OnPropertyChanged(nameof(DevicesSectionTitle));
            OnPropertyChanged(nameof(NoDevicesText));
            Nav.ClearFocus();
            CollapseDeviceInspector();
            RebuildDeviceRows();
            RebuildNavRows();
            OnPropertyChanged(nameof(ShowPairedSection));
            OnPropertyChanged(nameof(ShowBluetoothOffHint));
        }
    }

    public bool IsOutputTab => _selectedTabIndex == 0;

    public bool IsInputTab => _selectedTabIndex == 1;

    public DataFlow CurrentFlow => _selectedTabIndex == 0 ? DataFlow.Render : DataFlow.Capture;

    public string DevicesSectionTitle => IsOutputTab ? "OUTPUT" : "INPUT";

    public string AppsSectionTitle => "APPS";

    public bool IsEditMode
    {
        get => _isEditMode;
        set
        {
            if (!SetProperty(ref _isEditMode, value)) return;
            if (!value) CollapseDeviceInspector();
            OnPropertyChanged(nameof(IsNormalMode));
            OnPropertyChanged(nameof(EditModeGlyph));
            OnPropertyChanged(nameof(EditModeToolTip));
            OnPropertyChanged(nameof(HeaderTitle));
            OnPropertyChanged(nameof(ShowPairedSection));
            OnPropertyChanged(nameof(ShowBluetoothOffHint));
            if (value) CollapseAppEQ();
            RebuildDeviceRows();
            RebuildAppRows();
            RebuildNavRows();
            if (value) _ = RefreshBluetoothAsync();
        }
    }

    public bool IsNormalMode => !_isEditMode;

    public string EditModeGlyph => _isEditMode ? Glyphs.CheckMark : Glyphs.Edit;

    public string EditModeToolTip => _isEditMode ? "Done" : "Edit";

    public string? DefaultOutputName => Coordinator.DefaultOutputDevice?.Name;

    public string? DefaultInputName => Coordinator.DefaultInputDevice?.Name;

    /// <summary>"Output · Input" names, or the Edit Mode hint.</summary>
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

    public string NoDevicesText => IsOutputTab ? "No output devices" : "No input devices";

    public ObservableCollection<AppRowViewModel> AppRows { get; } = new();

    public bool HasApps => AppRows.Count > 0;

    public string NoAppsText => NoAppsMessage;

    public ObservableCollection<PairedDeviceRowViewModel> PairedDevices { get; } = new();

    public string PairedSectionTitle => "PAIRED";

    public bool IsBluetoothAvailable => _isBluetoothAvailable;

    public bool ShowPairedSection => _isEditMode && IsOutputTab && (PairedDevices.Count > 0 || !_isBluetoothAvailable);

    public bool ShowBluetoothOffHint => _isEditMode && IsOutputTab && !_isBluetoothAvailable;

    public string BluetoothOffHint => DesignTokens.BluetoothOffHint;

    // ------------------------------------------------------------------ tier / size / theme

    public bool IsFullDspAvailable => _isFullDspAvailable;

    public bool IsDriverless => !_isFullDspAvailable;

    public string TierBCalloutText => DesignTokens.TierBCalloutText;

    public string TierBCalloutDetail => DesignTokens.TierBCalloutDetail;

    public PopupSize PopupSize => _popupSize;

    public PopupSizeMetrics Metrics => _popupSize.Metrics();

    public double PopupWidth => Metrics.Width;

    public double ContentPadding => Metrics.Padding;

    public double MaxPopupHeight => Metrics.MaxHeight;

    public AppearanceMode Appearance => _appearance;

    public Uri DonateUri { get; } = new(DesignTokens.DonateUrl);

    public bool IsOpen
    {
        get => _isOpen;
        private set => SetProperty(ref _isOpen, value);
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
    private void SelectOutputTab() => SelectedTabIndex = 0;

    [RelayCommand]
    private void SelectInputTab() => SelectedTabIndex = 1;

    // ------------------------------------------------------------------ window lifecycle

    /// <summary>Window-level key handling. Returns true when handled.</summary>
    public bool HandleKey(PopupNavKey key, bool shift, bool control) => Nav.HandleKey(key, shift, control);

    public void OnOpened()
    {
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
        if (_disposed) return;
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

    public INavigableRow? DefaultDeviceRow => DeviceRows.FirstOrDefault(r => r.IsDefault);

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

    public void ToggleTab() => SelectedTabIndex = _selectedTabIndex == 0 ? 1 : 0;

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
    }

    internal AutoEQPickerViewModel CreateAutoEQPicker(AudioDevice device) => new(device, Coordinator, AutoEQ, this);

    internal void RequestInstallFullDsp() => InstallFullDspRequested?.Invoke(this, EventArgs.Empty);

    internal void RequestActivateApp(AudioApp app) => ActivateAppRequested?.Invoke(this, app);

    // ------------------------------------------------------------------ rebuild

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
            RebuildNavRows();
            RaiseHeaderChanged();
        });
    }

    private void RebuildDeviceRows()
    {
        if (_reordering) return;
        var flow = CurrentFlow;
        IEnumerable<AudioDevice> source = _isEditMode ? Coordinator.Devices(flow) : Coordinator.GetVisibleDevices(flow);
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
        var desired = new List<AppRowViewModel>();
        foreach (var app in Coordinator.Apps)
        {
            bool visible = _isEditMode || (!app.IsIgnored && (app.IsActive || app.IsPinned));
            if (!visible) continue;
            if (!_appRows.TryGetValue(app.AppId, out var row) || !ReferenceEquals(row.App, app))
            {
                row?.Detach();
                row = new AppRowViewModel(app, Coordinator, this);
                _appRows[app.AppId] = row;
            }
            row.IsEditMode = _isEditMode;
            desired.Add(row);
        }
        SyncCollection(AppRows, desired);

        var alive = new HashSet<AudioApp>(Coordinator.Apps);
        foreach (var key in _appRows.Where(kv => !alive.Contains(kv.Value.App)).Select(kv => kv.Key).ToList())
        {
            _appRows[key].Detach();
            _appRows.Remove(key);
        }
        // Rows hidden in Normal Mode (ignored apps) must not keep an expanded EQ.
        foreach (var row in _appRows.Values)
        {
            if (!desired.Contains(row) && row.IsEQExpanded) row.IsEQExpanded = false;
        }
        foreach (var row in desired) row.NotifyDevicesChanged();
        OnPropertyChanged(nameof(HasApps));
        OnPropertyChanged(nameof(IsAnyAppEQExpanded));
    }

    private void RebuildPairedRows()
    {
        var desired = new List<PairedDeviceRowViewModel>();
        foreach (var device in Bluetooth.PairedDevices)
        {
            if (device.IsConnected) continue;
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
        OnPropertyChanged(nameof(ShowPairedSection));
    }

    private void RebuildNavRows()
    {
        _navRows.Clear();
        _navRows.AddRange(DeviceRows);
        _navRows.AddRange(AppRows);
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
        OnPropertyChanged(nameof(ShowPairedSection));
        OnPropertyChanged(nameof(ShowBluetoothOffHint));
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
    });

    private void RaiseHeaderChanged()
    {
        OnPropertyChanged(nameof(DefaultOutputName));
        OnPropertyChanged(nameof(DefaultInputName));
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
        PairedDevices.Clear();
        _navRows.Clear();
    }
}
