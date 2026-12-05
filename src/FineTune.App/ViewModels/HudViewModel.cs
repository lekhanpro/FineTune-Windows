// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FineTune.DesignSystem;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.ViewModels;

/// <summary>What the volume HUD is currently showing.</summary>
public enum HudVariant
{
    /// <summary>Default output device volume (media keys).</summary>
    DeviceVolume,
    /// <summary>Per-app volume (global hotkeys).</summary>
    AppVolume,
    /// <summary>Per-app mute toggle (global hotkey).</summary>
    AppMute,
    /// <summary>"Not controlled / not playing audio" feedback.</summary>
    NoControllableApp,
}

/// <summary>
/// State shared by the Tahoe and Classic HUD windows. WinUI-free: it reads and writes volume only through
/// <see cref="AudioEngineCoordinator"/> and follows the shown <see cref="AudioDevice"/> / <see cref="AudioApp"/>
/// live while attached. All members must be used on the UI thread.
/// </summary>
public sealed class HudViewModel : ObservableObject, IDisposable
{
    /// <summary>Feedback text of the "No controllable app" HUD (spec §5).</summary>
    public const string NotControlledText = "Not controlled / not playing audio";

    private readonly AudioEngineCoordinator _coordinator;
    private AudioDevice? _device;
    private AudioApp? _app;
    private string? _deviceUid;
    private string? _appId;
    private bool _suppressSliderWrite;

    private HudVariant _variant;
    private string _title = string.Empty;
    private double _volume;
    private bool _isMuted;
    private double _sliderValue;

    public HudViewModel(AudioEngineCoordinator coordinator)
    {
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
    }

    /// <summary>Raised when the user changes the volume from the HUD (slider, wheel, mute button).</summary>
    public event EventHandler? UserInteracted;

    public HudVariant Variant
    {
        get => _variant;
        private set
        {
            if (SetProperty(ref _variant, value))
            {
                OnPropertyChanged(nameof(IsControllable));
                OnPropertyChanged(nameof(IsNoControllableApp));
                OnPropertyChanged(nameof(IsAppVariant));
                OnPropertyChanged(nameof(Caption));
                OnPropertyChanged(nameof(HasCaption));
                RaiseDerived();
            }
        }
    }

    /// <summary>Device or app display name.</summary>
    public string Title
    {
        get => _title;
        private set
        {
            if (SetProperty(ref _title, value))
            {
                OnPropertyChanged(nameof(Caption));
                OnPropertyChanged(nameof(HasCaption));
            }
        }
    }

    /// <summary>0..1 (device scalar or app slider position).</summary>
    public double Volume
    {
        get => _volume;
        private set
        {
            if (SetProperty(ref _volume, VolumeMapping.Clamp01(value))) RaiseDerived();
        }
    }

    public bool IsMuted
    {
        get => _isMuted;
        private set
        {
            if (SetProperty(ref _isMuted, value)) RaiseDerived();
        }
    }

    /// <summary>True for device / app variants (slider, wheel and mute button active).</summary>
    public bool IsControllable => _variant != HudVariant.NoControllableApp;

    public bool IsNoControllableApp => _variant == HudVariant.NoControllableApp;

    public bool IsAppVariant => _variant is HudVariant.AppVolume or HudVariant.AppMute or HudVariant.NoControllableApp;

    /// <summary>0..100 (rounded half away from zero, as everywhere else in FineTune).</summary>
    public int Percent => IsNoControllableApp ? 0 : VolumeMapping.ToPercent(_volume);

    /// <summary>Right-aligned tabular percentage ("Muted" while muted, empty for the feedback HUD).</summary>
    public string PercentText => _variant switch
    {
        HudVariant.NoControllableApp => string.Empty,
        _ when _isMuted => "Muted",
        _ => Percent.ToString(System.Globalization.CultureInfo.CurrentCulture) + "%",
    };

    /// <summary>Speaker glyph: 0 / 1..33 / 34..66 / 67..100 / muted (Segoe Fluent Icons).</summary>
    public string SpeakerGlyph => IsNoControllableApp ? Glyphs.Muted : Glyphs.SpeakerForVolume(_volume, _isMuted);

    /// <summary>True when the speaker glyph is drawn in the mute colour (system red, 85 %).</summary>
    public bool IsMuteIndicatorVisible => _isMuted && IsControllable;

    /// <summary>Inverse of <see cref="IsMuteIndicatorVisible"/> (normal foreground glyph).</summary>
    public bool IsSpeakerGlyphVisible => !IsMuteIndicatorVisible;

    /// <summary>Speaker wave bucket (0 = muted/zero, 1..3).</summary>
    public int SpeakerLevel => IsNoControllableApp ? 0 : HudStyleExtensions.SpeakerLevel(_volume, _isMuted);

    /// <summary>Classic HUD: number of lit tiles out of <see cref="HudStyleExtensions.ClassicSegmentCount"/>.</summary>
    public int LitSegments
    {
        get
        {
            if (IsNoControllableApp || _isMuted) return 0;
            int count = HudStyleExtensions.ClassicSegmentCount;
            return Math.Clamp((int)Math.Round(Percent / 100.0 * count, MidpointRounding.AwayFromZero), 0, count);
        }
    }

    /// <summary>Second line: feedback text for the no-app HUD, "Muted"/"Unmuted" for the mute HUD.</summary>
    public string Subtitle => _variant switch
    {
        HudVariant.NoControllableApp => NotControlledText,
        HudVariant.AppMute => _isMuted ? "Muted" : "Unmuted",
        _ => string.Empty,
    };

    /// <summary>Classic HUD caption: empty for the device HUD (glyph + tiles only, like the original).</summary>
    public string Caption => _variant switch
    {
        HudVariant.DeviceVolume => string.Empty,
        HudVariant.NoControllableApp => _title.Length > 0 ? _title + " · Not playing audio" : "Not playing audio",
        _ => _title,
    };

    /// <summary>True when <see cref="Caption"/> is not empty.</summary>
    public bool HasCaption => Caption.Length > 0;

    /// <summary>Slider position 0..100 (two-way bound). Writes go to the coordinator.</summary>
    public double SliderValue
    {
        get => _sliderValue;
        set
        {
            double clamped = double.IsNaN(value) ? 0 : Math.Clamp(value, 0, 100);
            if (!SetProperty(ref _sliderValue, clamped)) return;
            if (_suppressSliderWrite || !IsControllable) return;
            ApplySliderVolume(clamped / 100.0);
        }
    }

    /// <summary>The device uid shown (device variant), else null.</summary>
    public string? DeviceUid => _deviceUid;

    /// <summary>The app id shown (app variants), else null.</summary>
    public string? AppId => _appId;

    // ------------------------------------------------------------------ loading

    public void ShowDevice(string? deviceUid, string title, double volume, bool isMuted)
    {
        Detach();
        _deviceUid = deviceUid;
        _device = deviceUid is null ? null : _coordinator.FindDevice(deviceUid);
        if (_device is not null)
        {
            _device.PropertyChanged += OnDevicePropertyChanged;
            title = string.IsNullOrEmpty(_device.Name) ? title : _device.Name;
            volume = _device.Volume;
            isMuted = _device.IsMuted;
        }
        Apply(HudVariant.DeviceVolume, title, volume, isMuted);
    }

    public void ShowApp(string? appId, string title, double volume, bool isMuted, bool muteVariant)
    {
        Detach();
        _app = appId is null ? null : _coordinator.GetApp(appId);
        _appId = _app?.AppId ?? appId;
        if (_app is not null)
        {
            _app.PropertyChanged += OnAppPropertyChanged;
            title = string.IsNullOrEmpty(_app.DisplayName) ? title : _app.DisplayName;
            volume = _app.Volume;
            isMuted = _app.IsMuted;
        }
        Apply(muteVariant ? HudVariant.AppMute : HudVariant.AppVolume, title, volume, isMuted);
    }

    public void ShowNoControllableApp(string? appId, string title)
    {
        Detach();
        _appId = appId;
        Apply(HudVariant.NoControllableApp, title, 0, false);
    }

    /// <summary>Stops following the shown device / app (called when the HUD hides).</summary>
    public void Detach()
    {
        if (_device is not null) _device.PropertyChanged -= OnDevicePropertyChanged;
        if (_app is not null) _app.PropertyChanged -= OnAppPropertyChanged;
        _device = null;
        _app = null;
        _deviceUid = null;
        _appId = null;
    }

    public void Dispose() => Detach();

    // ------------------------------------------------------------------ user actions

    /// <summary>Mouse-wheel / keyboard step by the configured VolumeHotkeyStep (Shift = 2×).</summary>
    public void Step(int direction, bool largeStep)
    {
        if (!IsControllable || direction == 0) return;
        direction = Math.Sign(direction);
        if (_variant == HudVariant.DeviceVolume)
        {
            if (_deviceUid is null) return;
            _coordinator.StepDeviceVolume(_deviceUid, direction, largeStep);
            RefreshFromModel();
        }
        else if (_appId is not null)
        {
            _coordinator.StepAppVolume(_appId, direction, largeStep);
            RefreshFromModel();
        }
        UserInteracted?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Speaker button: toggles mute of the shown device / app.</summary>
    public void ToggleMute()
    {
        if (!IsControllable) return;
        if (_variant == HudVariant.DeviceVolume)
        {
            if (_deviceUid is null) return;
            _coordinator.ToggleDeviceMute(_deviceUid);
        }
        else if (_appId is not null)
        {
            _coordinator.ToggleAppMute(_appId);
        }
        else
        {
            return;
        }
        RefreshFromModel();
        UserInteracted?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ internals

    private void ApplySliderVolume(double volume01)
    {
        if (_variant == HudVariant.DeviceVolume)
        {
            if (_deviceUid is null) return;
            _coordinator.SetDeviceVolume(_deviceUid, volume01);
            if (_isMuted && volume01 > VolumeMapping.MuteThreshold) _coordinator.SetDeviceMuted(_deviceUid, false);
        }
        else
        {
            if (_appId is null) return;
            _coordinator.SetAppVolume(_appId, volume01);
            if (_isMuted && volume01 > VolumeMapping.MuteThreshold) _coordinator.SetAppMuted(_appId, false);
        }

        // Reflect the result without echoing back into the slider while it is being dragged.
        _suppressSliderWrite = true;
        try
        {
            RefreshFromModel(updateSlider: false);
            if (_device is null && _app is null)
            {
                Volume = volume01;
                if (volume01 > VolumeMapping.MuteThreshold) IsMuted = false;
            }
        }
        finally
        {
            _suppressSliderWrite = false;
        }
        UserInteracted?.Invoke(this, EventArgs.Empty);
    }

    private void Apply(HudVariant variant, string title, double volume, bool isMuted)
    {
        Variant = variant;
        Title = title ?? string.Empty;
        Volume = volume;
        IsMuted = isMuted;
        OnPropertyChanged(nameof(Subtitle));
        SyncSlider();
    }

    private void RefreshFromModel(bool updateSlider = true)
    {
        if (_device is not null)
        {
            Volume = _device.Volume;
            IsMuted = _device.IsMuted;
        }
        else if (_app is not null)
        {
            Volume = _app.Volume;
            IsMuted = _app.IsMuted;
        }
        else if (_variant == HudVariant.DeviceVolume && _deviceUid is not null)
        {
            var device = _coordinator.FindDevice(_deviceUid);
            if (device is not null)
            {
                Volume = device.Volume;
                IsMuted = device.IsMuted;
            }
        }
        else if (_variant is HudVariant.AppVolume or HudVariant.AppMute && _appId is not null)
        {
            var state = _coordinator.GetAppVolumeState(_appId);
            Volume = state.Volume;
            IsMuted = state.Muted;
        }
        if (updateSlider) SyncSlider();
    }

    private void SyncSlider()
    {
        bool previous = _suppressSliderWrite;
        _suppressSliderWrite = true;
        try
        {
            SliderValue = IsNoControllableApp ? 0 : Percent;
        }
        finally
        {
            _suppressSliderWrite = previous;
        }
    }

    private void RaiseDerived()
    {
        OnPropertyChanged(nameof(Percent));
        OnPropertyChanged(nameof(PercentText));
        OnPropertyChanged(nameof(SpeakerGlyph));
        OnPropertyChanged(nameof(SpeakerLevel));
        OnPropertyChanged(nameof(IsMuteIndicatorVisible));
        OnPropertyChanged(nameof(IsSpeakerGlyphVisible));
        OnPropertyChanged(nameof(LitSegments));
        OnPropertyChanged(nameof(Subtitle));
    }

    private void OnDevicePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!ReferenceEquals(sender, _device) || _device is null) return;
        switch (e.PropertyName)
        {
            case nameof(AudioDevice.Volume):
            case nameof(AudioDevice.VolumePercent):
            case nameof(AudioDevice.IsMuted):
            case null:
            case "":
                RefreshFromModel(updateSlider: !_suppressSliderWrite);
                break;
            case nameof(AudioDevice.Name):
                if (!string.IsNullOrEmpty(_device.Name)) Title = _device.Name;
                break;
        }
    }

    private void OnAppPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!ReferenceEquals(sender, _app) || _app is null) return;
        switch (e.PropertyName)
        {
            case nameof(AudioApp.Volume):
            case nameof(AudioApp.VolumePercent):
            case nameof(AudioApp.IsMuted):
            case nameof(AudioApp.VolumeState):
            case null:
            case "":
                RefreshFromModel(updateSlider: !_suppressSliderWrite);
                break;
            case nameof(AudioApp.DisplayName):
                if (!string.IsNullOrEmpty(_app.DisplayName)) Title = _app.DisplayName;
                break;
        }
    }
}
