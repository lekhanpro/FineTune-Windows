// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.ViewModels.JamRoom;

/// <summary>
/// Jam Room input card (spec "Input"): capture device + channel (L / R / stereo / mono sum), input gain −24…+24 dB,
/// noise gate + threshold, 10-band EQ (shared <c>EQPanel</c> over settings.jamRoom.eq), "room" reverb mix 0–100 %,
/// monitor on/off + output device + level, live input VU and the latency chip (tip above 30 ms).
/// Created by <see cref="JamRoomViewModel"/> (<see cref="JamRoomViewModel.Input"/>).
/// </summary>
public sealed partial class InputCardViewModel : ObservableObject, IDisposable
{
    public const string DefaultInputLabel = "Windows default input";
    public const string DefaultOutputLabel = "Windows default output";
    public const string UnavailableDeviceLabel = "Unavailable device";
    public const string LatencyTipText = "Use a wired device / exclusive-capable interface";
    public const string FeedbackTipText = "Monitoring through speakers can feed back. Use headphones.";

    /// <summary>Gain slider step (dB).</summary>
    public const double GainStep = 0.5;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly JamRoomViewModel _room;
    private readonly HashSet<AudioDevice> _watched = new();
    private EQPanelViewModel? _eq;
    private bool _isEQExpanded;
    private bool _disposed;

    internal InputCardViewModel(JamRoomViewModel room)
    {
        _room = room;
        ToggleEQCommand = new RelayCommand(() => IsEQExpanded = !IsEQExpanded);
        ResetGainCommand = new RelayCommand(() => InputGainDb = 0, () => Math.Abs(S.InputGainDb) > 1e-9);
        OpenMicrophoneSettingsCommand = room.OpenMicrophoneSettingsCommand;
        Coordinator.InputDevices.CollectionChanged += OnDevicesChanged;
        Coordinator.OutputDevices.CollectionChanged += OnDevicesChanged;
        Coordinator.UserEQPresets.CollectionChanged += OnUserPresetsChanged;
        WatchDevices();
    }

    private JamRoomSettings S => _room.Settings;

    private AudioEngineCoordinator Coordinator => _room.Coordinator;

    public JamRoomViewModel Room => _room;

    // ================================================================== capture device / channel

    /// <summary>Capture device menu: "Windows default input" + every input device; a stored device stays listed when unplugged.</summary>
    public IReadOnlyList<JamChoice> GetInputDeviceChoices() => BuildDeviceChoices(Coordinator.InputDevices, S.InputDeviceUid, DefaultInputLabel);

    public void SelectInputDevice(string? uid)
    {
        if (JamFormat.Same(uid, S.InputDeviceUid)) return;
        _room.UpdateSettings(s =>
        {
            s.InputDeviceUid = uid;
            // A mono device can't do R / stereo: fall back to the mono sum.
            var dev = FindDevice(Coordinator.InputDevices, uid);
            if (dev is { Channels: 1 } && s.InputChannel is JamInputChannel.Right or JamInputChannel.Stereo)
                s.InputChannel = JamInputChannel.MonoSum;
        });
    }

    /// <summary>Picker value: the device name (default input = its current name).</summary>
    public string InputDeviceLabel => DeviceLabel(Coordinator.InputDevices, S.InputDeviceUid, DefaultInputLabel);

    /// <summary>Picker caption: "Input device" or "Input device · Windows default".</summary>
    public string InputDeviceCaption => S.InputDeviceUid is null ? "Input device · Windows default" : "Input device";

    /// <summary>The stored capture device is not connected.</summary>
    public bool IsInputDeviceMissing => S.InputDeviceUid is not null && FindDevice(Coordinator.InputDevices, S.InputDeviceUid) is null;

    /// <summary>"48 kHz · 2 ch" of the selected capture device (empty when unknown).</summary>
    public string InputFormatText
    {
        get
        {
            var dev = SelectedInputDevice;
            if (dev is null) return string.Empty;
            var parts = new List<string>(2);
            if (dev.SampleRate > 0) parts.Add((dev.SampleRate / 1000.0).ToString("0.#", Inv) + " kHz");
            if (dev.Channels > 0) parts.Add(dev.Channels.ToString(Inv) + " ch");
            return string.Join(" · ", parts);
        }
    }

    /// <summary>Selected capture device (default input when following Windows), or null.</summary>
    public AudioDevice? SelectedInputDevice => S.InputDeviceUid is null
        ? Coordinator.InputDevices.FirstOrDefault(d => d.IsDefault)
        : FindDevice(Coordinator.InputDevices, S.InputDeviceUid);

    /// <summary>Selected capture device has a single channel (R / stereo unavailable).</summary>
    public bool IsMonoDevice => SelectedInputDevice is { Channels: 1 };

    /// <summary>Segmented "L / R / Stereo / Mono" index (= <see cref="JamInputChannel"/> value).</summary>
    public int InputChannelIndex
    {
        get => (int)S.InputChannel;
        set
        {
            if (value < 0 || value > 3 || value == (int)S.InputChannel) return;
            if (!IsChannelAvailable(value)) return;
            _room.UpdateSettings(s => s.InputChannel = (JamInputChannel)value);
        }
    }

    /// <summary>Segment labels in <see cref="JamInputChannel"/> order.</summary>
    public static IReadOnlyList<string> ChannelLabels { get; } = new[] { "L", "R", "Stereo", "Mono" };

    /// <summary>Narrator names of the channel segments.</summary>
    public static IReadOnlyList<string> ChannelAutomationNames { get; } = new[] { "Left channel", "Right channel", "Stereo", "Mono (left + right)" };

    /// <summary>Right and stereo need a device with at least two channels.</summary>
    public bool IsChannelAvailable(int index) => index switch
    {
        (int)JamInputChannel.Right or (int)JamInputChannel.Stereo => !IsMonoDevice,
        >= 0 and <= 3 => true,
        _ => false,
    };

    // ================================================================== gain / gate / reverb

    public double MinInputGainDb => JamRoomSettings.MinInputGainDb;

    public double MaxInputGainDb => JamRoomSettings.MaxInputGainDb;

    public IRelayCommand ResetGainCommand { get; }

    /// <summary>Input gain in dB (rounded to 0.5 dB).</summary>
    public double InputGainDb
    {
        get => S.InputGainDb;
        set
        {
            if (!double.IsFinite(value)) return;
            double v = Math.Round(Math.Clamp(value, MinInputGainDb, MaxInputGainDb) / GainStep) * GainStep;
            if (Math.Abs(v - S.InputGainDb) < 1e-6) return;
            _room.UpdateSettings(s => s.InputGainDb = v);
        }
    }

    /// <summary>"+3.5 dB" / "0 dB" / "−6.0 dB".</summary>
    public string InputGainText => FormatGain(S.InputGainDb);

    public static string FormatGain(double db) => JamFormat.SignedDb(db, "0.0");

    public bool GateEnabled
    {
        get => S.GateEnabled;
        set { if (value != S.GateEnabled) _room.UpdateSettings(s => s.GateEnabled = value); }
    }

    public double MinGateThresholdDb => JamRoomSettings.MinGateThresholdDb;

    public double MaxGateThresholdDb => JamRoomSettings.MaxGateThresholdDb;

    /// <summary>Gate threshold in whole dBFS.</summary>
    public double GateThresholdDb
    {
        get => S.GateThresholdDb;
        set
        {
            if (!double.IsFinite(value)) return;
            double v = Math.Round(Math.Clamp(value, MinGateThresholdDb, MaxGateThresholdDb));
            if (Math.Abs(v - S.GateThresholdDb) < 1e-6) return;
            _room.UpdateSettings(s => s.GateThresholdDb = v);
        }
    }

    public string GateThresholdText => FormatThreshold(S.GateThresholdDb);

    public static string FormatThreshold(double db) => JamFormat.SignedDb(db, "0");

    /// <summary>The live input is under the gate threshold (gate closed) — only meaningful while live with the gate on.</summary>
    public bool IsGateClosed => _room.IsLive && S.GateEnabled && InputMeter.DisplayDb < S.GateThresholdDb;

    /// <summary>"Room" reverb wet mix 0..100 %.</summary>
    public double ReverbMixPercent
    {
        get => Math.Round(S.ReverbMix * 100);
        set
        {
            if (!double.IsFinite(value)) return;
            double v = Math.Round(Math.Clamp(value, 0, 100)) / 100.0;
            if (Math.Abs(v - S.ReverbMix) < 1e-6) return;
            _room.UpdateSettings(s => s.ReverbMix = v);
        }
    }

    public string ReverbMixText => FormatReverb(S.ReverbMix * 100);

    public static string FormatReverb(double percent) => percent < 0.5 ? "Off" : JamFormat.Percent(percent / 100.0);

    // ================================================================== EQ

    public IRelayCommand ToggleEQCommand { get; }

    public bool IsEQEnabled => S.EQ?.IsEnabled == true;

    /// <summary>EQ button caption: "Off", "Flat", a preset name, a user preset name, or "Custom".</summary>
    public string EQSummary
    {
        get
        {
            var eq = S.EQ ?? EQSettings.Flat;
            if (!eq.IsEnabled) return "Off";
            if (eq.IsFlat) return "Flat";
            var preset = EQPresets.Match(EQSettings.NormalizeGains(eq.BandGains));
            if (preset is { } p) return p.DisplayName();
            foreach (var user in Coordinator.UserEQPresets)
            {
                if (GainsEqual(user.BandGains, eq.BandGains)) return user.Name;
            }
            return "Custom";
        }
    }

    /// <summary>"EQ · Off" (button text).</summary>
    public string EQButtonText => "EQ · " + EQSummary;

    /// <summary>The inline EQ panel is open.</summary>
    public bool IsEQExpanded
    {
        get => _isEQExpanded;
        set
        {
            if (!SetProperty(ref _isEQExpanded, value)) return;
            OnPropertyChanged(nameof(EQAutomationText));
            if (!value) ReleaseEQ();
        }
    }

    /// <summary>"Equalizer, Off, collapsed".</summary>
    public string EQAutomationText => "Equalizer, " + EQSummary + (IsEQExpanded ? ", expanded" : ", collapsed");

    /// <summary>
    /// The Jam input EQ for the shared <c>EQPanel</c> (built-in + user presets, 10 bands) over settings.jamRoom.eq
    /// (<see cref="JamRoomEQBackend"/>). Created on first use; released when the panel collapses.
    /// </summary>
    public EQPanelViewModel EQ => _eq ??= new EQPanelViewModel(new JamRoomEQBackend(_room.Service, Coordinator));

    // ================================================================== monitor

    public bool MonitorEnabled
    {
        get => S.MonitorEnabled;
        set { if (value != S.MonitorEnabled) _room.UpdateSettings(s => s.MonitorEnabled = value); }
    }

    /// <summary>Monitor output menu: "Windows default output" + output devices.</summary>
    public IReadOnlyList<JamChoice> GetMonitorDeviceChoices() => BuildDeviceChoices(Coordinator.OutputDevices, S.MonitorDeviceUid, DefaultOutputLabel);

    public void SelectMonitorDevice(string? uid)
    {
        if (JamFormat.Same(uid, S.MonitorDeviceUid)) return;
        _room.UpdateSettings(s => s.MonitorDeviceUid = uid);
    }

    public string MonitorDeviceLabel => DeviceLabel(Coordinator.OutputDevices, S.MonitorDeviceUid, DefaultOutputLabel);

    public string MonitorDeviceCaption => S.MonitorDeviceUid is null ? "Monitor output · Windows default" : "Monitor output";

    public bool IsMonitorDeviceMissing => S.MonitorDeviceUid is not null && FindDevice(Coordinator.OutputDevices, S.MonitorDeviceUid) is null;

    /// <summary>Headphones glyph for headphone / headset outputs, speaker otherwise.</summary>
    public string MonitorDeviceGlyph => IsHeadphoneLike(SelectedMonitorDevice) ? JamGlyphs.Headphones : JamGlyphs.Speaker;

    public AudioDevice? SelectedMonitorDevice => S.MonitorDeviceUid is null
        ? Coordinator.OutputDevices.FirstOrDefault(d => d.IsDefault)
        : FindDevice(Coordinator.OutputDevices, S.MonitorDeviceUid);

    public double MonitorLevelPercent
    {
        get => Math.Round(S.MonitorLevel * 100);
        set
        {
            if (!double.IsFinite(value)) return;
            double v = Math.Round(Math.Clamp(value, 0, 100)) / 100.0;
            if (Math.Abs(v - S.MonitorLevel) < 1e-6) return;
            _room.UpdateSettings(s => s.MonitorLevel = v);
        }
    }

    public string MonitorLevelText => JamFormat.Percent(S.MonitorLevel);

    /// <summary>Monitoring is on and the monitor output is a speaker endpoint (form factor Speakers): feedback risk.</summary>
    public bool ShowFeedbackTip
    {
        get
        {
            if (!S.MonitorEnabled) return false;
            var output = SelectedMonitorDevice;
            if (output is null) return false;
            return output.FormFactor == DeviceFormFactor.Speakers;
        }
    }

    public string FeedbackTip => FeedbackTipText;

    // ================================================================== meter / latency

    /// <summary>Post-gain input level (8-segment ballistics, spec VU thresholds).</summary>
    public VUMeterBallistics InputMeter { get; } = new();

    /// <summary>Input level as 0..1 of the −60…0 dBFS meter range.</summary>
    public double InputLevel => JamFormat.DbToUnit(InputMeter.DisplayDb);

    /// <summary>"−18 dB" while live, "−∞ dB" otherwise.</summary>
    public string InputLevelText => _room.IsLive ? JamFormat.MeterDb(InputMeter.DisplayDb) : JamFormat.MeterDb(double.NegativeInfinity);

    /// <summary>Held peak at / above −1 dBFS (clip warning).</summary>
    public bool IsClipping => _room.IsLive && InputMeter.HeldDb >= -1.0;

    /// <summary>Narrator: "Input level minus 18 dB" (+ ", clipping").</summary>
    public string InputLevelAutomationText => "Input level " + JamFormat.Spoken(InputLevelText) + (IsClipping ? ", clipping" : string.Empty);

    public bool HasLatency => _room.Status.IsRunning && _room.Status.LatencyMs > 0;

    public double LatencyMs => HasLatency ? _room.Status.LatencyMs : 0;

    /// <summary>Latency chip: "12 ms" (or "— ms" while stopped).</summary>
    public string LatencyText => HasLatency ? Math.Round(_room.Status.LatencyMs).ToString("0", Inv) + " ms" : "— ms";

    /// <summary>Latency &gt; 30 ms: show <see cref="LatencyTip"/>.</summary>
    public bool IsLatencyHigh => HasLatency && _room.Status.LatencyMs > JamRoomService.LatencyWarningMs;

    public string LatencyTip => LatencyTipText;

    /// <summary>Tooltip / Narrator text of the latency chip.</summary>
    public string LatencyDetail => HasLatency
        ? string.Format(Inv, "Latency {0:0} ms (input {1:0.#} ms, output {2:0.#} ms{3}){4}",
            _room.Status.LatencyMs, _room.Status.CaptureLatencyMs, _room.Status.RenderLatencyMs,
            _room.Status.IsLowLatency ? ", low-latency mode" : string.Empty,
            IsLatencyHigh ? ". " + LatencyTipText + "." : string.Empty)
        : "Latency is measured while the room is live.";

    public string SampleRateText => _room.Status.IsRunning && _room.Status.SampleRate > 0
        ? (_room.Status.SampleRate / 1000.0).ToString("0.#", Inv) + " kHz"
        : string.Empty;

    // ================================================================== microphone privacy

    public IRelayCommand OpenMicrophoneSettingsCommand { get; }

    /// <summary>Capture refused by Settings › Privacy › Microphone: show the banner with "Open Settings".</summary>
    public bool IsMicrophoneAccessDenied => _room.IsMicrophoneAccessDenied;

    public string MicrophoneAccessText => JamRoomViewModel.MicrophoneAccessText;

    // ================================================================== room plumbing (called by JamRoomViewModel)

    internal void OnSettingsChanged(JamRoomSettings old, JamRoomSettings n)
    {
        if (!JamFormat.Same(old.InputDeviceUid, n.InputDeviceUid))
        {
            RaiseDeviceLabels();
        }
        if (old.InputChannel != n.InputChannel) OnPropertyChanged(nameof(InputChannelIndex));
        if (old.InputGainDb != n.InputGainDb)
        {
            Raise(nameof(InputGainDb), nameof(InputGainText));
            ResetGainCommand.NotifyCanExecuteChanged();
        }
        if (old.GateEnabled != n.GateEnabled) OnPropertyChanged(nameof(GateEnabled));
        if (old.GateThresholdDb != n.GateThresholdDb) Raise(nameof(GateThresholdDb), nameof(GateThresholdText));
        if (old.GateEnabled != n.GateEnabled || old.GateThresholdDb != n.GateThresholdDb) RaiseMeter();
        if (old.ReverbMix != n.ReverbMix) Raise(nameof(ReverbMixPercent), nameof(ReverbMixText));
        if (!Equals(old.EQ, n.EQ)) Raise(nameof(IsEQEnabled), nameof(EQSummary), nameof(EQButtonText), nameof(EQAutomationText));
        if (old.MonitorEnabled != n.MonitorEnabled) Raise(nameof(MonitorEnabled), nameof(ShowFeedbackTip));
        if (!JamFormat.Same(old.MonitorDeviceUid, n.MonitorDeviceUid)) RaiseMonitorDevice();
        if (old.MonitorLevel != n.MonitorLevel) Raise(nameof(MonitorLevelPercent), nameof(MonitorLevelText));
    }

    internal void OnStatus(JamStatus st, TimeSpan now)
    {
        if (st.IsRunning) InputMeter.Update(st.InputPeak, now);
        else InputMeter.Reset();
        RaiseMeter();
        OnLatencyChanged();
    }

    internal void OnRoomStateChanged()
    {
        RaiseMeter();
        OnLatencyChanged();
    }

    /// <summary>Raises the latency values that changed (status arrives at 30 Hz; the chip rarely changes).</summary>
    internal void OnLatencyChanged()
    {
        RaiseIfChanged(ref _lastLatencyText, LatencyText, nameof(LatencyText), nameof(LatencyMs), nameof(HasLatency));
        RaiseIfChanged(ref _lastLatencyHigh, IsLatencyHigh, nameof(IsLatencyHigh));
        RaiseIfChanged(ref _lastLatencyDetail, LatencyDetail, nameof(LatencyDetail));
        RaiseIfChanged(ref _lastSampleRateText, SampleRateText, nameof(SampleRateText));
    }

    private string? _lastLatencyText;
    private bool? _lastLatencyHigh;
    private string? _lastLatencyDetail;
    private string? _lastSampleRateText;
    private string? _lastLevelText;
    private bool? _lastClipping;
    private bool? _lastGateClosed;
    private double _lastLevel = double.NaN;

    private void RaiseIfChanged<T>(ref T? last, T value, params string[] names)
    {
        if (EqualityComparer<T?>.Default.Equals(last, value)) return;
        last = value;
        Raise(names);
    }

    internal void OnMicrophoneAccessChanged() => OnPropertyChanged(nameof(IsMicrophoneAccessDenied));

    internal void ResetMeters()
    {
        InputMeter.Reset();
        RaiseMeter();
    }

    internal void RaiseDeviceLabels()
    {
        Raise(nameof(InputDeviceLabel), nameof(InputDeviceCaption), nameof(IsInputDeviceMissing), nameof(InputFormatText),
            nameof(SelectedInputDevice), nameof(IsMonoDevice));
        RaiseMonitorDevice();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Coordinator.InputDevices.CollectionChanged -= OnDevicesChanged;
        Coordinator.OutputDevices.CollectionChanged -= OnDevicesChanged;
        Coordinator.UserEQPresets.CollectionChanged -= OnUserPresetsChanged;
        foreach (var d in _watched) d.PropertyChanged -= OnDevicePropertyChanged;
        _watched.Clear();
        ReleaseEQ();
    }

    // ================================================================== internals

    private void RaiseMonitorDevice() => Raise(nameof(MonitorDeviceLabel), nameof(MonitorDeviceCaption), nameof(IsMonitorDeviceMissing),
        nameof(MonitorDeviceGlyph), nameof(SelectedMonitorDevice), nameof(ShowFeedbackTip));

    /// <summary>Raises the meter-derived values that changed (the segments themselves notify through <see cref="InputMeter"/>).</summary>
    private void RaiseMeter()
    {
        double level = InputLevel;
        if (double.IsNaN(_lastLevel) || Math.Abs(level - _lastLevel) > 0.005)
        {
            _lastLevel = level;
            OnPropertyChanged(nameof(InputLevel));
        }
        string text = InputLevelText;
        bool clipping = IsClipping;
        if (!string.Equals(text, _lastLevelText, StringComparison.Ordinal) || clipping != _lastClipping)
        {
            _lastLevelText = text;
            _lastClipping = clipping;
            Raise(nameof(InputLevelText), nameof(IsClipping), nameof(InputLevelAutomationText));
        }
        RaiseIfChanged(ref _lastGateClosed, IsGateClosed, nameof(IsGateClosed));
    }

    private void ReleaseEQ()
    {
        _eq?.Detach();
        _eq = null;
    }

    private void OnDevicesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        WatchDevices();
        RaiseDeviceLabels();
    }

    private void OnUserPresetsChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        Raise(nameof(EQSummary), nameof(EQButtonText), nameof(EQAutomationText));

    private void OnDevicePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AudioDevice.Name) or nameof(AudioDevice.IsDefault) or nameof(AudioDevice.Channels)
            or nameof(AudioDevice.SampleRate) or nameof(AudioDevice.FormFactor))
        {
            RaiseDeviceLabels();
        }
    }

    private void WatchDevices()
    {
        var current = new HashSet<AudioDevice>(Coordinator.InputDevices.Concat(Coordinator.OutputDevices));
        foreach (var gone in _watched.Where(d => !current.Contains(d)).ToList())
        {
            gone.PropertyChanged -= OnDevicePropertyChanged;
            _watched.Remove(gone);
        }
        foreach (var d in current)
        {
            if (_watched.Add(d)) d.PropertyChanged += OnDevicePropertyChanged;
        }
    }

    private void Raise(params string[] names)
    {
        foreach (var name in names) OnPropertyChanged(name);
    }

    private static bool IsHeadphoneLike(AudioDevice? d) =>
        d is not null && (d.FormFactor is DeviceFormFactor.Headphones or DeviceFormFactor.Headset or DeviceFormFactor.Handset);

    private static AudioDevice? FindDevice(IEnumerable<AudioDevice> devices, string? uid) =>
        uid is null ? null : devices.FirstOrDefault(d => JamFormat.Same(d.Uid, uid));

    internal static IReadOnlyList<JamChoice> BuildDeviceChoices(IEnumerable<AudioDevice> devices, string? selectedUid, string defaultLabel)
    {
        var all = devices.Where(d => !d.IsHidden || JamFormat.Same(d.Uid, selectedUid)).ToList();
        var def = all.FirstOrDefault(d => d.IsDefault);
        var list = new List<JamChoice> { new(null, defaultLabel, def?.Name, selectedUid is null) };
        bool listed = selectedUid is null;
        foreach (var d in all)
        {
            bool sel = JamFormat.Same(d.Uid, selectedUid);
            listed |= sel;
            list.Add(new JamChoice(d.Uid, d.Name, d.IsDefault ? "Default" : null, sel));
        }
        if (!listed) list.Add(new JamChoice(selectedUid, UnavailableDeviceLabel, "Disconnected", true));
        return list;
    }

    private static string DeviceLabel(IEnumerable<AudioDevice> devices, string? uid, string defaultLabel)
    {
        if (uid is null)
        {
            var def = devices.FirstOrDefault(d => d.IsDefault);
            return def is null ? defaultLabel : def.Name;
        }
        return FindDevice(devices, uid)?.Name ?? UnavailableDeviceLabel;
    }

    private static bool GainsEqual(IReadOnlyList<float> a, IReadOnlyList<float> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++) if (Math.Abs(a[i] - b[i]) > 0.01f) return false;
        return true;
    }
}
