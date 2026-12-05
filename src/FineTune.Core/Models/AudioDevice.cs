// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace FineTune.Models;

/// <summary>
/// Observable device model maintained by <see cref="FineTune.Services.AudioEngineCoordinator"/>.
/// Mutate only through the coordinator (setters are public for binding convenience).
/// Volume semantics: identity scalar for Hardware/DDC tiers, slider position for Software tier.
/// </summary>
public sealed class AudioDevice : ObservableObject
{
    private string _name;
    private string? _iconPath;
    private string? _iconOverride;
    private DeviceTransport _transport;
    private DeviceFormFactor _formFactor = DeviceFormFactor.Unknown;
    private bool _isDefault;
    private bool _isDefaultComms;
    private bool _supportsAutoEQ;
    private VolumeTier _autoVolumeTier;
    private VolumeTier _effectiveVolumeTier;
    private bool _hasSoftwareVolumeOverride;
    private double _volume = 1.0;
    private bool _isMuted;
    private uint _sampleRate;
    private int _bitsPerSample;
    private int _channels;
    private bool _isFloat;
    private bool _exclusiveInUse;
    private bool _isHidden;
    private int _priorityIndex;
    private string? _autoEQProfileId;
    private string? _autoEQProfileName;
    private string? _autoEQSource;
    private bool _autoEQEnabled;
    private double _peakLevel;
    private IReadOnlyList<uint> _supportedSampleRates = Array.Empty<uint>();

    public AudioDevice(string uid, DataFlow flow, string? name = null)
    {
        Uid = uid;
        Flow = flow;
        _name = string.IsNullOrWhiteSpace(name) ? uid : name;
    }

    public string Uid { get; }
    public DataFlow Flow { get; }
    public bool IsOutput => Flow == DataFlow.Render;
    public bool IsInput => Flow == DataFlow.Capture;

    public string Name { get => _name; set => SetProperty(ref _name, value); }
    public string? IconPath { get => _iconPath; set => SetProperty(ref _iconPath, value); }

    /// <summary>User-chosen glyph name from deviceIconOverrides (null = automatic).</summary>
    public string? IconOverride { get => _iconOverride; set => SetProperty(ref _iconOverride, value); }

    public DeviceTransport Transport
    {
        get => _transport;
        set
        {
            if (SetProperty(ref _transport, value))
            {
                OnPropertyChanged(nameof(IsBluetooth));
                OnPropertyChanged(nameof(TransportDisplayName));
            }
        }
    }

    public DeviceFormFactor FormFactor { get => _formFactor; set => SetProperty(ref _formFactor, value); }

    /// <summary>Current Windows default (eMultimedia) for this flow.</summary>
    public bool IsDefault { get => _isDefault; set => SetProperty(ref _isDefault, value); }
    public bool IsDefaultComms { get => _isDefaultComms; set => SetProperty(ref _isDefaultComms, value); }
    public bool SupportsAutoEQ { get => _supportsAutoEQ; set => SetProperty(ref _supportsAutoEQ, value); }

    /// <summary>Auto-detected tier (before override).</summary>
    public VolumeTier AutoVolumeTier
    {
        get => _autoVolumeTier;
        set { if (SetProperty(ref _autoVolumeTier, value)) OnPropertyChanged(nameof(VolumeTierBadge)); }
    }

    /// <summary>Tier actually in use (after the "Use FineTune's software volume" override).</summary>
    public VolumeTier EffectiveVolumeTier
    {
        get => _effectiveVolumeTier;
        set { if (SetProperty(ref _effectiveVolumeTier, value)) OnPropertyChanged(nameof(VolumeTierBadge)); }
    }

    public bool HasSoftwareVolumeOverride { get => _hasSoftwareVolumeOverride; set => SetProperty(ref _hasSoftwareVolumeOverride, value); }

    /// <summary>0..1. Identity scalar (hardware/DDC) or slider (software).</summary>
    public double Volume
    {
        get => _volume;
        set { if (SetProperty(ref _volume, VolumeMapping.Clamp01(value))) OnPropertyChanged(nameof(VolumePercent)); }
    }

    public int VolumePercent => VolumeMapping.ToPercent(_volume);

    public bool IsMuted { get => _isMuted; set => SetProperty(ref _isMuted, value); }

    public uint SampleRate
    {
        get => _sampleRate;
        set { if (SetProperty(ref _sampleRate, value)) OnPropertyChanged(nameof(FormatDescription)); }
    }

    public int BitsPerSample
    {
        get => _bitsPerSample;
        set { if (SetProperty(ref _bitsPerSample, value)) OnPropertyChanged(nameof(FormatDescription)); }
    }

    public int Channels
    {
        get => _channels;
        set { if (SetProperty(ref _channels, value)) OnPropertyChanged(nameof(FormatDescription)); }
    }

    public bool IsFloat
    {
        get => _isFloat;
        set { if (SetProperty(ref _isFloat, value)) OnPropertyChanged(nameof(FormatDescription)); }
    }

    /// <summary>Hog / exclusive mode detected (Device Inspector warning banner).</summary>
    public bool ExclusiveInUse { get => _exclusiveInUse; set => SetProperty(ref _exclusiveInUse, value); }

    public bool IsHidden { get => _isHidden; set => SetProperty(ref _isHidden, value); }

    /// <summary>0-based index in the flow's priority list (UI shows +1).</summary>
    public int PriorityIndex
    {
        get => _priorityIndex;
        set { if (SetProperty(ref _priorityIndex, value)) OnPropertyChanged(nameof(PriorityNumber)); }
    }

    public int PriorityNumber => _priorityIndex + 1;

    public string? AutoEQProfileId
    {
        get => _autoEQProfileId;
        set { if (SetProperty(ref _autoEQProfileId, value)) OnPropertyChanged(nameof(AutoEQSubtitle)); }
    }

    public string? AutoEQProfileName
    {
        get => _autoEQProfileName;
        set { if (SetProperty(ref _autoEQProfileName, value)) OnPropertyChanged(nameof(AutoEQSubtitle)); }
    }

    public string? AutoEQSource { get => _autoEQSource; set => SetProperty(ref _autoEQSource, value); }

    public bool AutoEQEnabled
    {
        get => _autoEQEnabled;
        set { if (SetProperty(ref _autoEQEnabled, value)) OnPropertyChanged(nameof(AutoEQSubtitle)); }
    }

    /// <summary>"Profile" or "Profile (off)"; null when no profile is selected.</summary>
    public string? AutoEQSubtitle
    {
        get
        {
            if (string.IsNullOrEmpty(_autoEQProfileId)) return null;
            string name = string.IsNullOrEmpty(_autoEQProfileName) ? _autoEQProfileId! : _autoEQProfileName!;
            return _autoEQEnabled ? name : name + " (off)";
        }
    }

    /// <summary>Smoothed VU peak 0..1 (updated by coordinator.UpdatePeaks()).</summary>
    public double PeakLevel { get => _peakLevel; set => SetProperty(ref _peakLevel, value); }

    public IReadOnlyList<uint> SupportedSampleRates { get => _supportedSampleRates; set => SetProperty(ref _supportedSampleRates, value); }

    public bool IsBluetooth => _transport == DeviceTransport.Bluetooth;

    public string TransportDisplayName => _transport.DisplayName();

    /// <summary>"Auto: Hardware" / "Auto: DDC" / "Auto: Software", or "Software (override)".</summary>
    public string VolumeTierBadge => _hasSoftwareVolumeOverride
        ? "Software (override)"
        : "Auto: " + _autoVolumeTier.DisplayName();

    /// <summary>e.g. "48 kHz · 24-bit · Float · 2 ch".</summary>
    public string FormatDescription
    {
        get
        {
            if (_sampleRate == 0) return "Unknown";
            var parts = new List<string>(4) { FormatSampleRate(_sampleRate) };
            if (_bitsPerSample > 0) parts.Add(_bitsPerSample.ToString(CultureInfo.InvariantCulture) + "-bit");
            parts.Add(_isFloat ? "Float" : "Integer");
            if (_channels > 0) parts.Add(_channels.ToString(CultureInfo.InvariantCulture) + " ch");
            return string.Join(" · ", parts);
        }
    }

    /// <summary>44100 → "44.1 kHz", 48000 → "48 kHz".</summary>
    public static string FormatSampleRate(uint rate)
    {
        double khz = rate / 1000.0;
        return (Math.Abs(khz - Math.Round(khz)) < 0.0001
            ? Math.Round(khz).ToString(CultureInfo.InvariantCulture)
            : khz.ToString("0.#", CultureInfo.InvariantCulture)) + " kHz";
    }

    /// <summary>Applies an engine snapshot (does not touch Volume/IsMuted/IsHidden/priority/AutoEQ).</summary>
    public void UpdateFrom(AudioDeviceInfo info)
    {
        if (!string.IsNullOrWhiteSpace(info.Name)) Name = info.Name;
        IconPath = info.IconPath;
        Transport = info.Transport;
        FormFactor = info.FormFactor;
        IsDefault = info.IsDefault;
        IsDefaultComms = info.IsDefaultComms;
        SupportsAutoEQ = info.SupportsAutoEQ;
        AutoVolumeTier = info.VolumeTier;
        if (info.SampleRate != 0) SampleRate = info.SampleRate;
        if (info.BitsPerSample != 0) BitsPerSample = info.BitsPerSample;
        if (info.Channels != 0) Channels = info.Channels;
        IsFloat = info.IsFloat;
        ExclusiveInUse = info.ExclusiveInUse;
    }

    public override string ToString() => $"{Name} ({Uid})";
}
