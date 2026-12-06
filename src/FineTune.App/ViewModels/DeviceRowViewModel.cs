// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FineTune.DesignSystem;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.ViewModels;

/// <summary>
/// One device row (Output / Input tab, Normal and Edit Mode). Wraps an <see cref="AudioDevice"/>; every mutation
/// goes through <see cref="AudioEngineCoordinator"/>. Volume semantics follow the device tier (identity for
/// Hardware/DDC, slider for Software) — the coordinator applies the mapping.
/// Glyph properties are Material Symbols Rounded code points (<see cref="M3Glyphs"/>) since the M3 redesign.
/// </summary>
public sealed partial class DeviceRowViewModel : ObservableObject, INavigableRow
{
    /// <summary>Volume restored when unmuting a device that sits at 0 % (upstream DeviceRow / InputDeviceRow).</summary>
    public const double UnmuteFromZeroVolume = 0.5;

    private readonly AudioEngineCoordinator _coordinator;
    private readonly TrayPopupViewModel _owner;
    private readonly IClock _clock;
    private DeviceInspectorViewModel? _inspector;
    private AutoEQPickerViewModel? _autoEQPicker;
    private bool _isDragging;
    private double _dragVolume;
    private bool _isKeyboardFocused;
    private string? _digitBuffer;
    private bool _isInspectorExpanded;
    private bool _isEditMode;
    private bool _attached;

    public DeviceRowViewModel(AudioDevice device, AudioEngineCoordinator coordinator, TrayPopupViewModel owner, IClock clock)
    {
        Device = device ?? throw new ArgumentNullException(nameof(device));
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        Device.PropertyChanged += OnDevicePropertyChanged;
        _attached = true;
    }

    public AudioDevice Device { get; }

    public TrayPopupViewModel Owner => _owner;

    public VUMeterBallistics Meter { get; } = new();

    // ------------------------------------------------------------------ INavigableRow

    public NavRowKind Kind => NavRowKind.Device;

    public string NavKey => Device.Uid;

    public bool IsKeyboardFocused
    {
        get => _isKeyboardFocused;
        set => SetProperty(ref _isKeyboardFocused, value);
    }

    public string? DigitBuffer
    {
        get => _digitBuffer;
        set
        {
            if (!SetProperty(ref _digitBuffer, value)) return;
            OnPropertyChanged(nameof(PercentText));
            OnPropertyChanged(nameof(HasDigitBuffer));
        }
    }

    /// <summary>The popup-owned keyboard digit buffer targets this row (EditablePercentage editing style).</summary>
    public bool HasDigitBuffer => _digitBuffer is not null;

    public void StepVolume(int direction, bool largeStep) => _coordinator.StepDeviceVolume(Device.Uid, direction, largeStep);

    /// <summary>Digit entry / EditablePercentage commit (0..100). Raising the volume of a muted device unmutes it.</summary>
    public void SetVolumePercent(int percent)
    {
        double v = VolumeMapping.FromPercent(Math.Clamp(percent, 0, 100));
        _coordinator.SetDeviceVolume(Device.Uid, v);
        if (Device.IsMuted && v > VolumeMapping.MuteThreshold) _coordinator.SetDeviceMuted(Device.Uid, false);
    }

    /// <summary>Keyboard M: plain mute toggle (upstream keyboard path).</summary>
    void INavigableRow.ToggleMute() => _coordinator.ToggleDeviceMute(Device.Uid);

    // ------------------------------------------------------------------ display

    public string Uid => Device.Uid;

    public string Name => Device.Name;

    public bool IsOutput => Device.IsOutput;

    public bool IsInput => Device.IsInput;

    /// <summary>Custom icon catalog key (null = automatic icon).</summary>
    public string? IconOverride => Device.IconOverride;

    public bool IsDefault => Device.IsDefault;

    /// <summary>Material Symbols device glyph (icon override wins).</summary>
    public string Glyph => M3Glyphs.ForDevice(Device);

    /// <summary>AutoEQ subtitle: "Profile" / "Profile (off)" (output devices only).</summary>
    public string? Subtitle => Device.IsOutput ? Device.AutoEQSubtitle : null;

    public bool HasSubtitle => !string.IsNullOrEmpty(Subtitle);

    /// <summary>Show the AutoEQ wand (output devices that support AutoEQ).</summary>
    public bool ShowAutoEQButton => Device.IsOutput && Device.SupportsAutoEQ;

    public bool IsAutoEQActive => Device.AutoEQEnabled && !string.IsNullOrEmpty(Device.AutoEQProfileId);

    /// <summary>AutoEQ wand tooltip / Narrator name (upstream <c>AutoEQPicker</c>).</summary>
    public static string AutoEQToolTip(bool isOpen) => isOpen ? "Close AutoEQ" : "AutoEQ correction";

    /// <summary>Slider value 0..1 (local while dragging so device round-trips never fight the pointer).</summary>
    public double Volume
    {
        get => _isDragging ? _dragVolume : Device.Volume;
        set
        {
            double v = VolumeMapping.Clamp01(value);
            if (_isDragging) _dragVolume = v;
            if (Math.Abs(v - Device.Volume) < 1e-9 && !_isDragging) return;
            _coordinator.SetDeviceVolume(Device.Uid, v);
            if (Device.IsMuted && v > VolumeMapping.MuteThreshold) _coordinator.SetDeviceMuted(Device.Uid, false);
            RaiseVolumeChanged();
        }
    }

    public int VolumePercent => VolumeMapping.ToPercent(Volume);

    /// <summary>"75%" or the keyboard digit buffer ("7%").</summary>
    public string PercentText => _digitBuffer is not null ? _digitBuffer + "%" : VolumePercent + "%";

    /// <summary>Slider automation status ("75%").</summary>
    public static string FormatPercent(double volume01) => VolumeMapping.ToPercent(volume01) + "%";

    public bool IsMuted => Device.IsMuted;

    /// <summary>
    /// Upstream <c>showMutedIcon</c>: muted <b>or</b> at 0 %. Drives the mute glyph, the VU muted colour, the slider
    /// dim (50 %) and the percentage colour.
    /// </summary>
    public bool IsSilent => Device.IsMuted || VolumePercent == 0;

    public bool IsHidden => Device.IsHidden;

    /// <summary>The default device cannot be hidden.</summary>
    public bool CanToggleHidden => !Device.IsDefault;

    public int PriorityNumber => Device.PriorityNumber;

    /// <summary>Number of devices in this flow (EditablePriority maximum).</summary>
    public int PriorityMaximum => Math.Max(1, _coordinator.Devices(Device.Flow).Count);

    /// <summary>Edit Mode header dim: hidden, non-default devices at 0.5 (upstream). The inspector is not dimmed.</summary>
    public double RowOpacity => _isEditMode && Device.IsHidden && !Device.IsDefault ? DesignTokens.HiddenDeviceOpacity : 1.0;

    /// <summary>Same value as <see cref="RowOpacity"/>, applied to the Edit Mode header only.</summary>
    public double HeaderOpacity => RowOpacity;

    /// <summary>Normal Mode default device: the row uses the M3 selected surface (<c>secondaryContainer</c>).</summary>
    public bool IsSelectedSurface => Device.IsDefault && !_isEditMode;

    public bool IsEditMode
    {
        get => _isEditMode;
        internal set
        {
            if (!SetProperty(ref _isEditMode, value)) return;
            OnPropertyChanged(nameof(IsNormalMode));
            OnPropertyChanged(nameof(RowOpacity));
            OnPropertyChanged(nameof(HeaderOpacity));
            OnPropertyChanged(nameof(IsSelectedSurface));
            OnPropertyChanged(nameof(NameToolTip));
            if (!value) IsInspectorExpanded = false;
        }
    }

    public bool IsNormalMode => !_isEditMode;

    /// <summary>Name tooltip: the device name (Normal Mode) or the device UID (Edit Mode, upstream <c>.help(uid)</c>).</summary>
    public string NameToolTip => _isEditMode ? Device.Uid : Device.Name;

    /// <summary>Inline Device Inspector (Edit Mode `info` ↔ `close`).</summary>
    public bool IsInspectorExpanded
    {
        get => _isInspectorExpanded;
        set
        {
            if (!SetProperty(ref _isInspectorExpanded, value)) return;
            if (value)
            {
                Inspector.Refresh();
                _owner.OnInspectorExpanded(this);
            }
            OnPropertyChanged(nameof(InspectorToggleGlyph));
            OnPropertyChanged(nameof(InspectorToolTip));
            OnPropertyChanged(nameof(InspectorAutomationName));
            _owner.OnInspectorStateChanged();
        }
    }

    public string InspectorToggleGlyph => _isInspectorExpanded ? M3Glyphs.Close : M3Glyphs.Info;

    /// <summary>"Device inspector" / "Close device inspector" (upstream tooltips).</summary>
    public string InspectorToolTip => _isInspectorExpanded ? "Close device inspector" : "Device inspector";

    /// <summary>"Open device inspector" / "Close device inspector" (upstream accessibility labels).</summary>
    public string InspectorAutomationName => _isInspectorExpanded ? "Close device inspector" : "Open device inspector";

    public DeviceInspectorViewModel Inspector => _inspector ??= new DeviceInspectorViewModel(Device, _coordinator, _clock, _owner.Dispatcher);

    public AutoEQPickerViewModel AutoEQPicker => _autoEQPicker ??= _owner.CreateAutoEQPicker(Device);

    public string HiddenGlyph => Device.IsHidden ? M3Glyphs.VisibilityOff : M3Glyphs.Visibility;

    /// <summary>Upstream tooltips: "Cannot hide the default device" / "Show in main view" / "Hide from main view".</summary>
    public string HiddenToolTip => Device.IsDefault ? "Cannot hide the default device" : Device.IsHidden ? "Show in main view" : "Hide from main view";

    /// <summary>Narrator name of the hide toggle (drops the "Cannot…" variant).</summary>
    public string HiddenAutomationName => Device.IsHidden ? "Show in main view" : "Hide from main view";

    // ------------------------------------------------------------------ commands

    /// <summary>Row click: set as system default (input: also locks the input device).</summary>
    [RelayCommand]
    private void SetDefault()
    {
        _owner.Nav.Focus(this);
        if (Device.IsDefault) return;
        _coordinator.SetDefaultDevice(Device.Uid, Device.Flow);
    }

    /// <summary>
    /// Mute button (upstream rules): while showing muted (<see cref="IsSilent"/>), a 0 % device first goes back to
    /// 50 %, then the mute is cleared if set; otherwise the device is muted. The volume is set through the coordinator
    /// directly, so the slider's own "raise unmutes" path cannot toggle the mute a second time.
    /// </summary>
    [RelayCommand]
    private void ToggleMute()
    {
        if (IsSilent)
        {
            if (VolumePercent == 0) _coordinator.SetDeviceVolume(Device.Uid, UnmuteFromZeroVolume);
            if (Device.IsMuted) _coordinator.SetDeviceMuted(Device.Uid, false);
        }
        else
        {
            _coordinator.SetDeviceMuted(Device.Uid, true);
        }
        RaiseVolumeChanged();
    }

    [RelayCommand]
    private void ToggleHidden()
    {
        if (!Device.IsHidden && Device.IsDefault) return;
        _coordinator.SetDeviceHidden(Device.Uid, !Device.IsHidden);
    }

    [RelayCommand]
    private void ToggleInspector() => IsInspectorExpanded = !IsInspectorExpanded;

    /// <summary>EditablePriority commit (1-based number typed by the user; the control only commits valid numbers).</summary>
    public void SetPriorityNumber(int number)
    {
        int count = _coordinator.Devices(Device.Flow).Count;
        if (count == 0 || number < 1 || number > count) return;
        int index = number - 1;
        if (index == Device.PriorityIndex) return;
        _coordinator.MoveDevicePriority(Device.Flow, Device.Uid, index);
    }

    /// <summary>DeviceIconPicker: catalog key, or null for the automatic icon.</summary>
    public void SetIconOverride(string? key) => _coordinator.SetDeviceIconOverride(Device.Uid, key);

    public void BeginVolumeDrag()
    {
        _dragVolume = Device.Volume;
        _isDragging = true;
    }

    public void EndVolumeDrag()
    {
        if (!_isDragging) return;
        _isDragging = false;
        // Resync with whatever the endpoint actually settled on (quantized USB DAC steps etc.).
        RaiseVolumeChanged();
    }

    /// <summary>The owner rebuilt the device list (device count may have changed).</summary>
    internal void NotifyListChanged() => OnPropertyChanged(nameof(PriorityMaximum));

    /// <summary>Engine tier changed (AutoEQ Tier B callout).</summary>
    internal void NotifyTierChanged() => _autoEQPicker?.NotifyTierChanged();

    /// <summary>
    /// Called at 30 fps while the popup is visible. The live peak is fed even while muted so the meter can show
    /// "signal present, silenced" in the muted colour (the meter is bound to <see cref="IsSilent"/>).
    /// </summary>
    public void UpdateMeter(TimeSpan now) => Meter.Update(Device.PeakLevel, now);

    public void Detach()
    {
        if (!_attached) return;
        _attached = false;
        Device.PropertyChanged -= OnDevicePropertyChanged;
        _inspector?.Detach();
        _autoEQPicker?.Detach();
    }

    private void RaiseVolumeChanged()
    {
        OnPropertyChanged(nameof(Volume));
        OnPropertyChanged(nameof(VolumePercent));
        OnPropertyChanged(nameof(PercentText));
        OnPropertyChanged(nameof(IsSilent));
    }

    private void OnDevicePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AudioDevice.Name):
                OnPropertyChanged(nameof(Name));
                OnPropertyChanged(nameof(NameToolTip));
                break;
            case nameof(AudioDevice.Uid):
                OnPropertyChanged(nameof(Uid));
                OnPropertyChanged(nameof(NameToolTip));
                break;
            case nameof(AudioDevice.IsDefault):
                OnPropertyChanged(nameof(IsDefault));
                OnPropertyChanged(nameof(CanToggleHidden));
                OnPropertyChanged(nameof(HiddenToolTip));
                OnPropertyChanged(nameof(RowOpacity));
                OnPropertyChanged(nameof(HeaderOpacity));
                OnPropertyChanged(nameof(IsSelectedSurface));
                break;
            case nameof(AudioDevice.IconOverride):
            case nameof(AudioDevice.FormFactor):
            case nameof(AudioDevice.Transport):
                OnPropertyChanged(nameof(Glyph));
                OnPropertyChanged(nameof(IconOverride));
                break;
            case nameof(AudioDevice.AutoEQSubtitle):
            case nameof(AudioDevice.AutoEQProfileId):
            case nameof(AudioDevice.AutoEQProfileName):
            case nameof(AudioDevice.AutoEQEnabled):
                OnPropertyChanged(nameof(Subtitle));
                OnPropertyChanged(nameof(HasSubtitle));
                OnPropertyChanged(nameof(IsAutoEQActive));
                break;
            case nameof(AudioDevice.SupportsAutoEQ):
                OnPropertyChanged(nameof(ShowAutoEQButton));
                break;
            case nameof(AudioDevice.Volume):
            case nameof(AudioDevice.VolumePercent):
                if (!_isDragging) RaiseVolumeChanged();
                break;
            case nameof(AudioDevice.IsMuted):
                OnPropertyChanged(nameof(IsMuted));
                OnPropertyChanged(nameof(IsSilent));
                break;
            case nameof(AudioDevice.IsHidden):
                OnPropertyChanged(nameof(IsHidden));
                OnPropertyChanged(nameof(HiddenGlyph));
                OnPropertyChanged(nameof(HiddenToolTip));
                OnPropertyChanged(nameof(HiddenAutomationName));
                OnPropertyChanged(nameof(RowOpacity));
                OnPropertyChanged(nameof(HeaderOpacity));
                break;
            case nameof(AudioDevice.PriorityIndex):
            case nameof(AudioDevice.PriorityNumber):
                OnPropertyChanged(nameof(PriorityNumber));
                break;
        }
    }
}
