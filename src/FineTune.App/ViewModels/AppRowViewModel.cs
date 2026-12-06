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
/// Glyph properties are Material Symbols Rounded code points (<see cref="M3Glyphs"/>) since the M3 redesign.
/// </summary>
public sealed partial class AppRowViewModel : ObservableObject, INavigableRow
{
    /// <summary>Status text of a pinned app that is not running.</summary>
    public const string NotRunningText = "Not running";

    /// <summary>Volume restored when unmuting an app that sits at 0 % (upstream AppRowControls: gain 1.0).</summary>
    public const double UnmuteFromZeroVolume = 1.0;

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
    private DateTimeOffset _lastEQToggle = DateTimeOffset.MinValue;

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
            if (!SetProperty(ref _digitBuffer, value)) return;
            OnPropertyChanged(nameof(PercentText));
            OnPropertyChanged(nameof(HasDigitBuffer));
        }
    }

    /// <summary>The popup-owned keyboard digit buffer targets this row (EditablePercentage editing style).</summary>
    public bool HasDigitBuffer => _digitBuffer is not null;

    /// <summary>←/→ and mouse wheel: one step (Shift = 2×) on the perceptual slider (VolumeMapping).</summary>
    public void StepVolume(int direction, bool largeStep) => _coordinator.StepAppVolume(App.AppId, direction, largeStep);

    /// <summary>
    /// Digit entry / EditablePercentage commit (0..100). Raising the volume of a muted app unmutes it (an intentional
    /// Windows deviation: upstream's percentage field does not unmute).
    /// </summary>
    public void SetVolumePercent(int percent)
    {
        double v = VolumeMapping.FromPercent(Math.Clamp(percent, 0, 100));
        _coordinator.SetAppVolume(App.AppId, v);
        if (App.IsMuted && v > VolumeMapping.MuteThreshold) _coordinator.SetAppMuted(App.AppId, false);
    }

    /// <summary>Keyboard M: plain mute toggle (upstream engine <c>toggleMute</c>).</summary>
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

    /// <summary>
    /// Normal Mode header opacity: pinned inactive apps at 0.6 (upstream dims the whole header, not the EQ panel);
    /// ignored apps are dimmed too.
    /// </summary>
    public double RowOpacity => App.IsInactive || App.IsIgnored ? DesignTokens.InactiveOpacity : 1.0;

    /// <summary>Edit grid icon opacity: 0.4 for ignored apps only (upstream <c>AppEditRow</c>).</summary>
    public double EditIconOpacity => App.IsIgnored ? DesignTokens.IgnoredIconOpacity : 1.0;

    /// <summary>Edit grid: ignored app names use the secondary (onSurfaceVariant) colour.</summary>
    public bool IsNameDimmed => App.IsIgnored;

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

    /// <summary>
    /// Upstream <c>showMutedIcon</c>: muted <b>or</b> at 0 %. Drives the mute glyph, the VU muted colour, the slider
    /// dim (50 %) and the percentage colour.
    /// </summary>
    public bool IsSilent => App.IsMuted || VolumePercent == 0;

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

    public string EQToggleGlyph => _isEQExpanded ? M3Glyphs.Close : M3Glyphs.Tune;

    /// <summary>Upstream tooltip and accessibility label: "Equalizer" / "Close Equalizer".</summary>
    public string EQToolTip => _isEQExpanded ? "Close Equalizer" : "Equalizer";

    public EQPanelViewModel EQ => _eq ??= new EQPanelViewModel(App, _coordinator, _owner);

    public DevicePickerViewModel DevicePicker => _devicePicker ??= new DevicePickerViewModel(App, _coordinator, _owner);

    /// <summary>Pin glyph (render with <c>Fill = IsPinned</c> for <c>pin.fill</c>).</summary>
    public string PinGlyph => M3Glyphs.PushPin;

    /// <summary>Upstream tooltips "Pin app" / "Unpin app".</summary>
    public string PinToolTip => App.IsPinned ? "Unpin app" : "Pin app";

    /// <summary>Longer Narrator help text for the pin toggle.</summary>
    public string PinHelpText => App.IsPinned ? "Stop keeping this app listed when it is not running" : "Keep this app listed when it is not running";

    /// <summary>Upstream: the pin button is hidden for ignored apps.</summary>
    public bool ShowPinButton => !App.IsIgnored;

    public string IgnoreGlyph => App.IsIgnored ? M3Glyphs.VisibilityOff : M3Glyphs.Visibility;

    /// <summary>Upstream tooltips "Ignore app" / "Stop ignoring".</summary>
    public string IgnoreToolTip => App.IsIgnored ? "Stop ignoring" : "Ignore app";

    /// <summary>Longer Narrator help text for the ignore toggle.</summary>
    public string IgnoreHelpText => App.IsIgnored ? "FineTune manages this app again" : "FineTune leaves this app alone";

    /// <summary>The app icon brings the app's window to the foreground (running apps only).</summary>
    public bool CanBringToFront => App.IsActive && (App.PrimaryProcessId != 0 || App.ProcessIds.Count > 0);

    /// <summary>App icon tooltip and Narrator name (upstream "Open <i>App</i>").</summary>
    public string OpenAppText => "Open " + App.DisplayName;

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

    /// <summary>
    /// Mute button (upstream <c>AppRowControls</c>): while showing muted (<see cref="IsSilent"/>), an app at 0 % first
    /// goes back to 100 %, then the mute is cleared if set; otherwise the app is muted. The volume is set through the
    /// coordinator directly, so the slider's "raise unmutes" path cannot toggle the mute a second time. Also used by
    /// <c>InactiveAppRow</c> (settings of a pinned app that is not running).
    /// </summary>
    [RelayCommand]
    private void ToggleMute()
    {
        _owner.Nav.Focus(this);
        if (IsSilent)
        {
            if (VolumePercent == 0) _coordinator.SetAppVolume(App.AppId, UnmuteFromZeroVolume);
            if (App.IsMuted) _coordinator.SetAppMuted(App.AppId, false);
        }
        else
        {
            _coordinator.SetAppMuted(App.AppId, true);
        }
        RaiseVolumeChanged();
    }

    /// <summary>BoostChevrons: 1x → 2x → 3x → 4x → 1x.</summary>
    [RelayCommand]
    private void CycleBoost()
    {
        _coordinator.CycleAppBoost(App.AppId);
        OnPropertyChanged(nameof(Boost));
        OnPropertyChanged(nameof(BoostLabel));
    }

    /// <summary>EQ button. Ignored within <see cref="DesignTokens.EQToggleDebounce"/> (0.4 s) of the previous toggle.</summary>
    [RelayCommand]
    private void ToggleEQ()
    {
        DateTimeOffset now = _owner.Clock.UtcNow;
        if (now - _lastEQToggle < DesignTokens.EQToggleDebounce && now >= _lastEQToggle) return;
        _lastEQToggle = now;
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

    /// <summary>
    /// Called at 30 fps while the popup is visible. The engine peak is measured before the mute gain (Tier A tap), so
    /// it is fed even while muted and the meter shows it in the muted colour (bound to <see cref="IsSilent"/>);
    /// pinned apps that are not running always read 0.
    /// </summary>
    public void UpdateMeter(TimeSpan now) => Meter.Update(App.IsInactive ? 0.0 : App.PeakLevel, now);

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
        OnPropertyChanged(nameof(IsSilent));
    }

    private void OnAppPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AudioApp.DisplayName):
                OnPropertyChanged(nameof(DisplayName));
                OnPropertyChanged(nameof(OpenAppText));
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
                OnPropertyChanged(nameof(PinHelpText));
                break;
            case nameof(AudioApp.IsIgnored):
                OnPropertyChanged(nameof(IsIgnored));
                OnPropertyChanged(nameof(IgnoreGlyph));
                OnPropertyChanged(nameof(IgnoreToolTip));
                OnPropertyChanged(nameof(IgnoreHelpText));
                OnPropertyChanged(nameof(ShowPinButton));
                OnPropertyChanged(nameof(RowOpacity));
                OnPropertyChanged(nameof(EditIconOpacity));
                OnPropertyChanged(nameof(IsNameDimmed));
                break;
            case nameof(AudioApp.Volume):
            case nameof(AudioApp.VolumePercent):
                if (!_isDragging) RaiseVolumeChanged();
                break;
            case nameof(AudioApp.IsMuted):
                OnPropertyChanged(nameof(IsMuted));
                OnPropertyChanged(nameof(IsSilent));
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
