// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FineTune.DesignSystem;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.ViewModels;

/// <summary>One entry of the app DevicePicker (Single list item or Multi check box).</summary>
public sealed partial class DeviceChoiceViewModel : ObservableObject
{
    private readonly DevicePickerViewModel _owner;
    private string _name;
    private string? _subtitle;
    private string _glyph;
    private bool _isDefault;
    private bool _isSelected;
    private bool _isChecked;
    private bool _isEnabled = true;

    internal DeviceChoiceViewModel(DevicePickerViewModel owner, string? uid, string name, string glyph, bool isMulti)
    {
        _owner = owner;
        Uid = uid;
        _name = name;
        _glyph = glyph;
        IsMultiChoice = isMulti;
    }

    /// <summary>Device uid; null = "System Audio (Follows Windows default)".</summary>
    public string? Uid { get; }

    public bool IsFollowDefault => Uid is null;

    public bool IsMultiChoice { get; }

    public string Name
    {
        get => _name;
        internal set => SetProperty(ref _name, value);
    }

    public string? Subtitle
    {
        get => _subtitle;
        internal set
        {
            if (SetProperty(ref _subtitle, value)) OnPropertyChanged(nameof(HasSubtitle));
        }
    }

    public bool HasSubtitle => !string.IsNullOrEmpty(_subtitle);

    public string Glyph
    {
        get => _glyph;
        internal set => SetProperty(ref _glyph, value);
    }

    public bool IsDefault
    {
        get => _isDefault;
        internal set => SetProperty(ref _isDefault, value);
    }

    /// <summary>Single mode: the app's current route.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        internal set => SetProperty(ref _isSelected, value);
    }

    /// <summary>Multi mode check box (TwoWay).</summary>
    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value) return;
            if (!_owner.OnChoiceChecked(this, value))
            {
                // Refused (8-device limit): bounce the check box back.
                OnPropertyChanged();
                return;
            }
            SetProperty(ref _isChecked, value);
        }
    }

    /// <summary>False for unchecked Multi entries once 8 devices are selected.</summary>
    public bool IsEnabled
    {
        get => _isEnabled;
        internal set => SetProperty(ref _isEnabled, value);
    }

    [RelayCommand]
    private void Select() => _owner.Select(this);

    internal void SetCheckedFromModel(bool value) => SetProperty(ref _isChecked, value, nameof(IsChecked));
}

/// <summary>
/// App routing popover (spec §6 <c>DevicePicker</c>): segmented <c>Single</c> vs <c>Multi</c> mode; Single lists
/// "System Audio (Follows Windows default)" + output devices; Multi shows device check boxes + a count badge
/// (max 8 devices). Multi-device output needs the Full DSP engine (Tier B callout otherwise).
/// </summary>
public sealed partial class DevicePickerViewModel : ObservableObject
{
    private readonly AudioApp _app;
    private readonly AudioEngineCoordinator _coordinator;
    private readonly TrayPopupViewModel _owner;
    private readonly DeviceChoiceViewModel _followDefault;
    private int _selectedModeIndex;
    private bool _attached;
    private bool _syncing;

    public DevicePickerViewModel(AudioApp app, AudioEngineCoordinator coordinator, TrayPopupViewModel owner)
    {
        _app = app ?? throw new ArgumentNullException(nameof(app));
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _followDefault = new DeviceChoiceViewModel(this, null, DesignTokens.FollowsDefaultLabel, Glyphs.Speaker, false);
        _app.PropertyChanged += OnAppPropertyChanged;
        _attached = true;
        Refresh();
    }

    public AudioApp App => _app;

    public ObservableCollection<DeviceChoiceViewModel> SingleOptions { get; } = new();

    public ObservableCollection<DeviceChoiceViewModel> MultiOptions { get; } = new();

    /// <summary>0 = Single, 1 = Multi (SegmentedPill, TwoWay).</summary>
    public int SelectedModeIndex
    {
        get => _selectedModeIndex;
        set
        {
            int index = Math.Clamp(value, 0, 1);
            if (!SetProperty(ref _selectedModeIndex, index)) return;
            RaiseModeChanged();
            if (_syncing) return;
            var mode = index == 1 ? DeviceSelectionMode.Multi : DeviceSelectionMode.Single;
            if (_app.SelectionMode != mode) _coordinator.SetAppDeviceSelectionMode(_app.AppId, mode);
            Refresh();
        }
    }

    public bool IsSingleMode => _selectedModeIndex == 0;

    public bool IsMultiMode => _selectedModeIndex == 1;

    public int MultiCount => _app.MultiDeviceCount;

    public string CountBadgeText => _app.MultiDeviceCount.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public bool ShowCountBadge => _app.SelectionMode == DeviceSelectionMode.Multi && _app.MultiDeviceCount > 0;

    public int MaxMultiDevices => AppAudioState.MaxMultiDevices;

    /// <summary>Picker button glyph: multi stack, routed device glyph, or speaker (follows default).</summary>
    public string ButtonGlyph
    {
        get
        {
            if (_app.SelectionMode == DeviceSelectionMode.Multi) return Glyphs.Multi;
            var device = _coordinator.FindDevice(DataFlow.Render, _app.RoutedDeviceUid);
            return device is null ? Glyphs.Speaker : Glyphs.ForDevice(device);
        }
    }

    public string ButtonToolTip
    {
        get
        {
            if (_app.SelectionMode == DeviceSelectionMode.Multi)
            {
                return _app.MultiDeviceCount == 1 ? "Output: 1 device" : $"Output: {_app.MultiDeviceCount} devices";
            }
            var device = _coordinator.FindDevice(DataFlow.Render, _app.RoutedDeviceUid);
            return device is null ? "Output: " + DesignTokens.FollowsDefaultLabel : "Output: " + device.Name;
        }
    }

    public bool IsMultiAvailable => _owner.IsFullDspAvailable;

    public bool ShowTierBCallout => IsMultiMode && !_owner.IsFullDspAvailable;

    public string TierBCalloutText => DesignTokens.TierBCalloutText;

    public string TierBCalloutDetail => DesignTokens.TierBCalloutDetail;

    [RelayCommand]
    private void InstallFullDsp() => _owner.RequestInstallFullDsp();

    [RelayCommand]
    private void SelectChoice(DeviceChoiceViewModel? choice)
    {
        if (choice is not null) Select(choice);
    }

    /// <summary>Alias with the documented name (<c>SelectCommand</c>).</summary>
    public IRelayCommand<DeviceChoiceViewModel?> SelectCommand => SelectChoiceCommand;

    /// <summary>Single-mode selection (null uid = follow the Windows default).</summary>
    public void Select(DeviceChoiceViewModel choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        if (choice.IsMultiChoice)
        {
            choice.IsChecked = !choice.IsChecked;
            return;
        }
        _coordinator.SetAppOutputDevice(_app.AppId, choice.Uid);
        Refresh();
    }

    /// <summary>Re-reads devices and the app's routing (call when the popover opens).</summary>
    public void Refresh()
    {
        _syncing = true;
        try
        {
            SelectedModeIndex = _app.SelectionMode == DeviceSelectionMode.Multi ? 1 : 0;
        }
        finally
        {
            _syncing = false;
        }

        var devices = _coordinator.OutputDevices
            .Where(d => !d.IsHidden || d.IsDefault || Same(d.Uid, _app.RoutedDeviceUid) || _app.SelectedDeviceUids.Any(u => Same(u, d.Uid)))
            .ToList();

        // Single options: follow-default entry + devices.
        var defaultDevice = _coordinator.DefaultOutputDevice;
        _followDefault.Subtitle = defaultDevice?.Name;
        _followDefault.IsSelected = _app.SelectionMode == DeviceSelectionMode.Single && _app.RoutedDeviceUid is null;
        var single = new List<DeviceChoiceViewModel> { _followDefault };
        foreach (var d in devices)
        {
            var choice = FindOrCreate(SingleOptions, d, false);
            choice.IsSelected = _app.SelectionMode == DeviceSelectionMode.Single && Same(d.Uid, _app.RoutedDeviceUid);
            single.Add(choice);
        }
        Sync(SingleOptions, single);

        // Multi options.
        int count = _app.SelectedDeviceUids.Count;
        var multi = new List<DeviceChoiceViewModel>();
        foreach (var d in devices)
        {
            var choice = FindOrCreate(MultiOptions, d, true);
            bool isChecked = _app.SelectedDeviceUids.Any(u => Same(u, d.Uid));
            choice.SetCheckedFromModel(isChecked);
            choice.IsEnabled = isChecked || count < AppAudioState.MaxMultiDevices;
            multi.Add(choice);
        }
        Sync(MultiOptions, multi);

        RaiseRoutingChanged();
    }

    internal bool OnChoiceChecked(DeviceChoiceViewModel choice, bool isChecked)
    {
        if (choice.Uid is null) return false;
        bool ok = _coordinator.SetAppMultiDeviceSelected(_app.AppId, choice.Uid, isChecked);
        _owner.Dispatcher.Post(Refresh);
        return ok;
    }

    internal void NotifyTierChanged()
    {
        OnPropertyChanged(nameof(IsMultiAvailable));
        OnPropertyChanged(nameof(ShowTierBCallout));
    }

    public void Detach()
    {
        if (!_attached) return;
        _attached = false;
        _app.PropertyChanged -= OnAppPropertyChanged;
    }

    private DeviceChoiceViewModel FindOrCreate(ObservableCollection<DeviceChoiceViewModel> list, AudioDevice device, bool multi)
    {
        var choice = list.FirstOrDefault(c => c.Uid is not null && Same(c.Uid, device.Uid))
            ?? new DeviceChoiceViewModel(this, device.Uid, device.Name, Glyphs.ForDevice(device), multi);
        choice.Name = device.Name;
        choice.Glyph = Glyphs.ForDevice(device);
        choice.IsDefault = device.IsDefault;
        choice.Subtitle = device.IsDefault ? "Default" : null;
        return choice;
    }

    private static void Sync(ObservableCollection<DeviceChoiceViewModel> target, IReadOnlyList<DeviceChoiceViewModel> desired)
    {
        for (int i = 0; i < desired.Count; i++)
        {
            int existing = target.IndexOf(desired[i]);
            if (existing < 0) target.Insert(i, desired[i]);
            else if (existing != i) target.Move(existing, i);
        }
        while (target.Count > desired.Count) target.RemoveAt(target.Count - 1);
    }

    private static bool Same(string? a, string? b) => a is not null && b is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private void RaiseModeChanged()
    {
        OnPropertyChanged(nameof(IsSingleMode));
        OnPropertyChanged(nameof(IsMultiMode));
        OnPropertyChanged(nameof(ShowTierBCallout));
    }

    private void RaiseRoutingChanged()
    {
        OnPropertyChanged(nameof(MultiCount));
        OnPropertyChanged(nameof(CountBadgeText));
        OnPropertyChanged(nameof(ShowCountBadge));
        OnPropertyChanged(nameof(ButtonGlyph));
        OnPropertyChanged(nameof(ButtonToolTip));
    }

    private void OnAppPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AudioApp.SelectionMode):
            case nameof(AudioApp.RoutedDeviceUid):
            case nameof(AudioApp.SelectedDeviceUids):
            case nameof(AudioApp.MultiDeviceCount):
                Refresh();
                break;
        }
    }
}
