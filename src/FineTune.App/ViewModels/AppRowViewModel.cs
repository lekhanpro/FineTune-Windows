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
/// One app row (spec §6 Apps Section): active audio apps and pinned inactive apps in Normal Mode (inactive apps stay
/// configurable for volume, boost, mute, routing and EQ before launch) and every app incl. ignored ones in the Edit
/// Mode grid (pin / ignore toggles). All mutations go through <see cref="AudioEngineCoordinator"/>.
/// </summary>
public sealed partial class AppRowViewModel : ObservableObject, INavigableRow
{
    /// <summary>Status text of a pinned app that is not running.</summary>
    public const string NotRunningText = "Not running";

    private readonly AudioEngineCoordinator _coordinator;
    private readonly TrayPopupViewModel _owner;
    private EQPanelViewModel? _eq;
    private DevicePickerViewModel? _devicePicker;
    private bool _isDragging;
    private double _dragVolume;
    private bool _isKeyboardFocused;
    private string? _digitBuffer;
    private bool _isEQExpanded;
    private bool _isEditMode;
    private bool _attached;

    public AppRowViewModel(AudioApp app, AudioEngineCoordinator coordinator, TrayPopupViewModel owner)
    {
        App = app ?? throw new ArgumentNullException(nameof(app));
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        App.PropertyChanged += OnAppPropertyChanged;
        _attached = true;
    }

    public AudioApp App { get; }

    public TrayPopupViewModel Owner => _owner;

    public VUMeterBallistics Meter { get; } = new();

    // ------------------------------------------------------------------ INavigableRow

    public NavRowKind Kind => NavRowKind.App;

    public string NavKey => App.AppId;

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

    /// <summary>←/→ and mouse wheel: one step (Shift = 2×) on the perceptual slider (VolumeMapping).</summary>
    public void StepVolume(int direction, bool largeStep) => _coordinator.StepAppVolume(App.AppId, direction, largeStep);

    /// <summary>Digit entry / EditablePercentage commit (0..100). Raising the volume of a muted app unmutes it.</summary>
    public void SetVolumePercent(int percent)
    {
        double v = VolumeMapping.FromPercent(Math.Clamp(percent, 0, 100));
        _coordinator.SetAppVolume(App.AppId, v);
        if (App.IsMuted && v > VolumeMapping.MuteThreshold) _coordinator.SetAppMuted(App.AppId, false);
    }

    void INavigableRow.ToggleMute() => _coordinator.ToggleAppMute(App.AppId);

    // ------------------------------------------------------------------ display

    public string AppId => App.AppId;

    public string DisplayName => App.DisplayName;

    public bool IsActive => App.IsActive;

    public bool IsInactive => App.IsInactive;

    /// <summary>"Not running" for pinned inactive apps (null for active apps).</summary>
    public string? StatusText => App.IsInactive ? NotRunningText : null;

    public bool HasStatusText => App.IsInactive;

    public bool IsPinned => App.IsPinned;

    public bool IsIgnored => App.IsIgnored;

    /// <summary>Inactive (pinned, not running) and ignored apps are dimmed.</summary>
    public double RowOpacity => App.IsInactive || App.IsIgnored ? DesignTokens.InactiveOpacity : 1.0;

    /// <summary>Slider value 0..1 (local while dragging so model round-trips never fight the pointer).</summary>
    public double Volume
    {
        get => _isDragging ? _dragVolume : App.Volume;
        set
        {
            double v = VolumeMapping.Clamp01(value);
            if (_isDragging) _dragVolume = v;
            if (Math.Abs(v - App.Volume) < 1e-9 && !_isDragging) return;
            _coordinator.SetAppVolume(App.AppId, v);
            if (App.IsMuted && v > VolumeMapping.MuteThreshold) _coordinator.SetAppMuted(App.AppId, false);
            RaiseVolumeChanged();
        }
    }

    public int VolumePercent => VolumeMapping.ToPercent(Volume);

    /// <summary>"75%" or the keyboard digit buffer ("7%").</summary>
    public string PercentText => _digitBuffer is not null ? _digitBuffer + "%" : VolumePercent + "%";

    public bool IsMuted => App.IsMuted;

    /// <summary>Boost level (BoostChevrons). Setting it applies through the coordinator.</summary>
    public BoostLevel Boost
    {
        get => App.Boost;
        set
        {
            var level = value.Normalize();
            if (level == App.Boost) return;
            _coordinator.SetAppBoost(App.AppId, level);
            OnPropertyChanged();
            OnPropertyChanged(nameof(BoostLabel));
        }
    }

    public string BoostLabel => App.BoostLabel;

    /// <summary>Boost needs the Full DSP engine (Tier A); the chevrons are dimmed otherwise.</summary>
    public bool IsBoostAvailable => _owner.IsFullDspAvailable;

    /// <summary>Routing subtitle shown when the app does not follow the Windows default.</summary>
    public string? RoutingSubtitle => App.FollowsDefault ? null : App.RoutingSubtitle;

    public bool HasRoutingSubtitle => !string.IsNullOrEmpty(RoutingSubtitle);

    /// <summary>Inline EQ panel (only one app EQ is expanded at a time).</summary>
    public bool IsEQExpanded
    {
        get => _isEQExpanded;
        set
        {
            if (!SetProperty(ref _isEQExpanded, value)) return;
            if (value)
            {
                EQ.Refresh();
                _owner.OnAppEQExpanded(this);
            }
            else if (_eq is not null)
            {
                _eq.CancelPresetName();
            }
            OnPropertyChanged(nameof(EQToggleGlyph));
            OnPropertyChanged(nameof(EQToolTip));
        }
    }

    public string EQToggleGlyph => _isEQExpanded ? Glyphs.Close : Glyphs.Equalizer;

    public string EQToolTip => _isEQExpanded ? "Close equalizer" : "Equalizer";

    public EQPanelViewModel EQ => _eq ??= new EQPanelViewModel(App, _coordinator, _owner);

    public DevicePickerViewModel DevicePicker => _devicePicker ??= new DevicePickerViewModel(App, _coordinator, _owner);

    public string PinGlyph => App.IsPinned ? Glyphs.PinFill : Glyphs.Pin;

    public string PinToolTip => App.IsPinned ? "Unpin app" : "Pin app (keep it listed when not running)";

    public string IgnoreGlyph => App.IsIgnored ? Glyphs.EyeSlash : Glyphs.Eye;

    public string IgnoreToolTip => App.IsIgnored ? "Stop ignoring app" : "Ignore app (FineTune leaves it alone)";

    /// <summary>The app icon brings the app's window to the foreground (running apps only).</summary>
    public bool CanBringToFront => App.IsActive && (App.PrimaryProcessId != 0 || App.ProcessIds.Count > 0);

    public bool IsEditMode
    {
        get => _isEditMode;
        internal set
        {
            if (!SetProperty(ref _isEditMode, value)) return;
            OnPropertyChanged(nameof(IsNormalMode));
            if (value) IsEQExpanded = false;
        }
    }

    public bool IsNormalMode => !_isEditMode;

    // ------------------------------------------------------------------ commands

    [RelayCommand]
    private void ToggleMute()
    {
        _owner.Nav.Focus(this);
        _coordinator.ToggleAppMute(App.AppId);
    }

    /// <summary>BoostChevrons: 1x → 2x → 3x → 4x → 1x.</summary>
    [RelayCommand]
    private void CycleBoost()
    {
        _coordinator.CycleAppBoost(App.AppId);
        OnPropertyChanged(nameof(Boost));
        OnPropertyChanged(nameof(BoostLabel));
    }

    [RelayCommand]
    private void ToggleEQ()
    {
        _owner.Nav.Focus(this);
        IsEQExpanded = !IsEQExpanded;
    }

    [RelayCommand]
    private void TogglePinned() => _coordinator.SetAppPinned(App.AppId, !App.IsPinned);

    [RelayCommand]
    private void ToggleIgnored() => _coordinator.SetAppIgnored(App.AppId, !App.IsIgnored);

    [RelayCommand]
    private void BringToFront()
    {
        if (!CanBringToFront) return;
        _owner.RequestActivateApp(App);
    }

    public void BeginVolumeDrag()
    {
        _dragVolume = App.Volume;
        _isDragging = true;
    }

    public void EndVolumeDrag()
    {
        if (!_isDragging) return;
        _isDragging = false;
        RaiseVolumeChanged();
    }

    /// <summary>Called at 30 fps while the popup is visible.</summary>
    public void UpdateMeter(TimeSpan now) => Meter.Update(App.IsMuted || App.IsInactive ? 0.0 : App.PeakLevel, now);

    /// <summary>Engine tier changed (Boost / EQ / Multi availability).</summary>
    internal void NotifyTierChanged()
    {
        OnPropertyChanged(nameof(IsBoostAvailable));
        _eq?.NotifyTierChanged();
        _devicePicker?.NotifyTierChanged();
    }

    /// <summary>Output device list changed (DevicePicker options).</summary>
    internal void NotifyDevicesChanged() => _devicePicker?.Refresh();

    public void Detach()
    {
        if (!_attached) return;
        _attached = false;
        App.PropertyChanged -= OnAppPropertyChanged;
        _eq?.Detach();
        _devicePicker?.Detach();
    }

    private void RaiseVolumeChanged()
    {
        OnPropertyChanged(nameof(Volume));
        OnPropertyChanged(nameof(VolumePercent));
        OnPropertyChanged(nameof(PercentText));
    }

    private void OnAppPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AudioApp.DisplayName):
                OnPropertyChanged(nameof(DisplayName));
                break;
            case nameof(AudioApp.IsActive):
            case nameof(AudioApp.IsInactive):
                OnPropertyChanged(nameof(IsActive));
                OnPropertyChanged(nameof(IsInactive));
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(HasStatusText));
                OnPropertyChanged(nameof(RowOpacity));
                OnPropertyChanged(nameof(CanBringToFront));
                break;
            case nameof(AudioApp.PrimaryProcessId):
            case nameof(AudioApp.ProcessIds):
                OnPropertyChanged(nameof(CanBringToFront));
                break;
            case nameof(AudioApp.IsPinned):
                OnPropertyChanged(nameof(IsPinned));
                OnPropertyChanged(nameof(PinGlyph));
                OnPropertyChanged(nameof(PinToolTip));
                break;
            case nameof(AudioApp.IsIgnored):
                OnPropertyChanged(nameof(IsIgnored));
                OnPropertyChanged(nameof(IgnoreGlyph));
                OnPropertyChanged(nameof(IgnoreToolTip));
                OnPropertyChanged(nameof(RowOpacity));
                break;
            case nameof(AudioApp.Volume):
            case nameof(AudioApp.VolumePercent):
                if (!_isDragging) RaiseVolumeChanged();
                break;
            case nameof(AudioApp.IsMuted):
                OnPropertyChanged(nameof(IsMuted));
                break;
            case nameof(AudioApp.Boost):
            case nameof(AudioApp.BoostLabel):
                OnPropertyChanged(nameof(Boost));
                OnPropertyChanged(nameof(BoostLabel));
                break;
            case nameof(AudioApp.RoutingSubtitle):
            case nameof(AudioApp.FollowsDefault):
            case nameof(AudioApp.SelectionMode):
            case nameof(AudioApp.RoutedDeviceUid):
                OnPropertyChanged(nameof(RoutingSubtitle));
                OnPropertyChanged(nameof(HasRoutingSubtitle));
                break;
        }
    }
}
