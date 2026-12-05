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
/// </summary>
public sealed partial class DeviceRowViewModel : ObservableObject, INavigableRow
{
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
            if (SetProperty(ref _digitBuffer, value)) OnPropertyChanged(nameof(PercentText));
        }
    }

    public void StepVolume(int direction, bool largeStep) => _coordinator.StepDeviceVolume(Device.Uid, direction, largeStep);

    public void SetVolumePercent(int percent)
    {
        double v = VolumeMapping.FromPercent(Math.Clamp(percent, 0, 100));
        _coordinator.SetDeviceVolume(Device.Uid, v);
        if (Device.IsMuted && v > VolumeMapping.MuteThreshold) _coordinator.SetDeviceMuted(Device.Uid, false);
    }

    void INavigableRow.ToggleMute() => _coordinator.ToggleDeviceMute(Device.Uid);

    // ------------------------------------------------------------------ display

    public string Uid => Device.Uid;

    public string Name => Device.Name;

    public bool IsOutput => Device.IsOutput;

    public bool IsInput => Device.IsInput;

    /// <summary>Custom icon gallery key (null = automatic icon).</summary>
    public string? IconOverride => Device.IconOverride;

    public bool IsDefault => Device.IsDefault;

    /// <summary>Segoe Fluent glyph (icon override wins).</summary>
    public string Glyph => Glyphs.ForDevice(Device);

    /// <summary>AutoEQ subtitle: "Profile" / "Profile (off)" (output devices only).</summary>
    public string? Subtitle => Device.IsOutput ? Device.AutoEQSubtitle : null;

    public bool HasSubtitle => !string.IsNullOrEmpty(Subtitle);

    /// <summary>Show the AutoEQ wand (output devices that support AutoEQ).</summary>
    public bool ShowAutoEQButton => Device.IsOutput && Device.SupportsAutoEQ;

    public bool IsAutoEQActive => Device.AutoEQEnabled && !string.IsNullOrEmpty(Device.AutoEQProfileId);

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
            OnPropertyChanged();
            OnPropertyChanged(nameof(VolumePercent));
            OnPropertyChanged(nameof(PercentText));
        }
    }

    public int VolumePercent => VolumeMapping.ToPercent(Volume);

    /// <summary>"75%" or the keyboard digit buffer ("7_").</summary>
    public string PercentText => _digitBuffer is not null ? _digitBuffer + "%" : VolumePercent + "%";

    public bool IsMuted => Device.IsMuted;

    public bool IsHidden => Device.IsHidden;

    /// <summary>The default device cannot be hidden.</summary>
    public bool CanToggleHidden => !Device.IsDefault;

    public int PriorityNumber => Device.PriorityNumber;

    /// <summary>Number of devices in this flow (EditablePriority maximum).</summary>
    public int PriorityMaximum => Math.Max(1, _coordinator.Devices(Device.Flow).Count);

    /// <summary>Hidden devices are dimmed in Edit Mode.</summary>
    public double RowOpacity => _isEditMode && Device.IsHidden ? DesignTokens.InactiveOpacity : 1.0;

    public bool IsEditMode
    {
        get => _isEditMode;
        internal set
        {
            if (!SetProperty(ref _isEditMode, value)) return;
            OnPropertyChanged(nameof(IsNormalMode));
            OnPropertyChanged(nameof(RowOpacity));
            if (!value) IsInspectorExpanded = false;
        }
    }

    public bool IsNormalMode => !_isEditMode;

    /// <summary>Inline Device Inspector (Edit Mode `info.circle` ↔ `xmark`).</summary>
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
            _owner.OnInspectorStateChanged();
        }
    }

    public string InspectorToggleGlyph => _isInspectorExpanded ? Glyphs.Close : Glyphs.Info;

    public DeviceInspectorViewModel Inspector => _inspector ??= new DeviceInspectorViewModel(Device, _coordinator, _clock, _owner.Dispatcher);

    public AutoEQPickerViewModel AutoEQPicker => _autoEQPicker ??= _owner.CreateAutoEQPicker(Device);

    public string HiddenGlyph => Device.IsHidden ? Glyphs.EyeSlash : Glyphs.Eye;

    public string HiddenToolTip => Device.IsDefault ? "The default device is always visible" : Device.IsHidden ? "Show device" : "Hide device";

    // ------------------------------------------------------------------ commands

    /// <summary>Row click: set as system default (input: also locks the input device).</summary>
    [RelayCommand]
    private void SetDefault()
    {
        _owner.Nav.Focus(this);
        if (Device.IsDefault) return;
        _coordinator.SetDefaultDevice(Device.Uid, Device.Flow);
    }

    [RelayCommand]
    private void ToggleMute() => _coordinator.ToggleDeviceMute(Device.Uid);

    [RelayCommand]
    private void ToggleHidden()
    {
        if (!Device.IsHidden && Device.IsDefault) return;
        _coordinator.SetDeviceHidden(Device.Uid, !Device.IsHidden);
    }

    [RelayCommand]
    private void ToggleInspector() => IsInspectorExpanded = !IsInspectorExpanded;

    /// <summary>EditablePriority commit (1-based number typed by the user).</summary>
    public void SetPriorityNumber(int number)
    {
        int count = _coordinator.Devices(Device.Flow).Count;
        if (count == 0) return;
        int index = Math.Clamp(number, 1, count) - 1;
        if (index == Device.PriorityIndex) return;
        _coordinator.MoveDevicePriority(Device.Flow, Device.Uid, index);
    }

    /// <summary>DeviceIconPicker: gallery key, or null for the automatic icon.</summary>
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
        OnPropertyChanged(nameof(Volume));
        OnPropertyChanged(nameof(VolumePercent));
        OnPropertyChanged(nameof(PercentText));
    }

    /// <summary>The owner rebuilt the device list (device count may have changed).</summary>
    internal void NotifyListChanged() => OnPropertyChanged(nameof(PriorityMaximum));

    /// <summary>Engine tier changed (AutoEQ Tier B callout).</summary>
    internal void NotifyTierChanged() => _autoEQPicker?.NotifyTierChanged();

    /// <summary>Called at 30 fps while the popup is visible.</summary>
    public void UpdateMeter(TimeSpan now) => Meter.Update(Device.IsMuted ? 0.0 : Device.PeakLevel, now);

    public void Detach()
    {
        if (!_attached) return;
        _attached = false;
        Device.PropertyChanged -= OnDevicePropertyChanged;
        _inspector?.Detach();
        _autoEQPicker?.Detach();
    }

    private void OnDevicePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AudioDevice.Name):
                OnPropertyChanged(nameof(Name));
                break;
            case nameof(AudioDevice.IsDefault):
                OnPropertyChanged(nameof(IsDefault));
                OnPropertyChanged(nameof(CanToggleHidden));
                OnPropertyChanged(nameof(HiddenToolTip));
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
                if (!_isDragging)
                {
                    OnPropertyChanged(nameof(Volume));
                    OnPropertyChanged(nameof(VolumePercent));
                    OnPropertyChanged(nameof(PercentText));
                }
                break;
            case nameof(AudioDevice.IsMuted):
                OnPropertyChanged(nameof(IsMuted));
                break;
            case nameof(AudioDevice.IsHidden):
                OnPropertyChanged(nameof(IsHidden));
                OnPropertyChanged(nameof(HiddenGlyph));
                OnPropertyChanged(nameof(HiddenToolTip));
                OnPropertyChanged(nameof(RowOpacity));
                break;
            case nameof(AudioDevice.PriorityIndex):
            case nameof(AudioDevice.PriorityNumber):
                OnPropertyChanged(nameof(PriorityNumber));
                break;
        }
    }
}
