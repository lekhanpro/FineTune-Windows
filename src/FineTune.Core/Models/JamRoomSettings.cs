// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace FineTune.Models;

/// <summary>Which capture channel(s) feed the Jam Room chain (values = FT_JamChannelMode).</summary>
public enum JamInputChannel
{
    /// <summary>Channel 1 only, played centred (mono instrument on input 1).</summary>
    Left = 0,
    /// <summary>Channel 2 only (falls back to 1 on mono devices).</summary>
    Right = 1,
    /// <summary>Channels 1+2 as a stereo pair.</summary>
    Stereo = 2,
    /// <summary>(1+2)/2, played centred.</summary>
    MonoSum = 3,
}

public enum TimeSignature
{
    TwoFour = 0,
    ThreeFour = 1,
    FourFour = 2,
    SixEight = 3,
}

/// <summary>What a Jam Room recording captures.</summary>
public enum JamRecordSource
{
    Input = 0,
    Backing = 1,
    Mix = 2,
}

public static class TimeSignatureExtensions
{
    public static IReadOnlyList<TimeSignature> All { get; } = new[] { TimeSignature.TwoFour, TimeSignature.ThreeFour, TimeSignature.FourFour, TimeSignature.SixEight };

    public static int BeatsPerBar(this TimeSignature ts) => ts switch
    {
        TimeSignature.TwoFour => 2,
        TimeSignature.ThreeFour => 3,
        TimeSignature.SixEight => 6,
        _ => 4,
    };

    /// <summary>Note value of one beat (4 = quarter, 8 = eighth).</summary>
    public static int BeatUnit(this TimeSignature ts) => ts == TimeSignature.SixEight ? 8 : 4;

    public static string Label(this TimeSignature ts) => $"{ts.BeatsPerBar()}/{ts.BeatUnit()}";
}

/// <summary>settings.json v13 → "jamRoom". Ranges are enforced by <see cref="Normalize"/>.</summary>
public sealed class JamRoomSettings
{
    public const double MinInputGainDb = -24, MaxInputGainDb = 24;
    public const double MinGateThresholdDb = -80, MaxGateThresholdDb = 0;
    public const double MaxDuckAmountDb = 18;
    public const int MinBpm = 30, MaxBpm = 300;
    public const double MinA4Hz = 415, MaxA4Hz = 466, DefaultA4Hz = 440;
    public const int MaxCountInBars = 2;

    // ---- Input ----
    /// <summary>Capture endpoint uid; null = Windows default input.</summary>
    [JsonPropertyName("inputDeviceUid")]
    public string? InputDeviceUid { get; set; }

    [JsonPropertyName("inputChannel")]
    public JamInputChannel InputChannel { get; set; } = JamInputChannel.MonoSum;

    [JsonPropertyName("inputGainDb")]
    public double InputGainDb { get; set; }

    [JsonPropertyName("gateEnabled")]
    public bool GateEnabled { get; set; }

    [JsonPropertyName("gateThresholdDb")]
    public double GateThresholdDb { get; set; } = -50;

    [JsonPropertyName("eq")]
    public EQSettings EQ { get; set; } = new(new float[EQSettings.BandCount], isEnabled: false);

    /// <summary>"Room" reverb wet mix 0..1 (UI shows 0–100 %).</summary>
    [JsonPropertyName("reverbMix")]
    public double ReverbMix { get; set; }

    /// <summary>Reverb room size 0..1.</summary>
    [JsonPropertyName("reverbRoomSize")]
    public double ReverbRoomSize { get; set; } = 0.5;

    /// <summary>Reverb high-frequency damping 0..1.</summary>
    [JsonPropertyName("reverbDamping")]
    public double ReverbDamping { get; set; } = 0.5;

    // ---- Monitor ----
    [JsonPropertyName("monitorEnabled")]
    public bool MonitorEnabled { get; set; } = true;

    /// <summary>Render endpoint uid for monitoring; null = Windows default output.</summary>
    [JsonPropertyName("monitorDeviceUid")]
    public string? MonitorDeviceUid { get; set; }

    [JsonPropertyName("monitorLevel")]
    public double MonitorLevel { get; set; } = 0.8;

    // ---- Backing track ----
    [JsonPropertyName("backingAppId")]
    public string? BackingAppId { get; set; }

    [JsonPropertyName("backingLevel")]
    public double BackingLevel { get; set; } = 0.7;

    [JsonPropertyName("backingMuted")]
    public bool BackingMuted { get; set; }

    [JsonPropertyName("duckEnabled")]
    public bool DuckEnabled { get; set; }

    /// <summary>Ducking depth 0..18 dB (attack 50 ms / release 400 ms in the engine).</summary>
    [JsonPropertyName("duckAmountDb")]
    public double DuckAmountDb { get; set; } = 6;

    // ---- Metronome ----
    [JsonPropertyName("metronomeEnabled")]
    public bool MetronomeEnabled { get; set; }

    [JsonPropertyName("metronomeBpm")]
    public int MetronomeBpm { get; set; } = 100;

    [JsonPropertyName("timeSignature")]
    public TimeSignature TimeSignature { get; set; } = TimeSignature.FourFour;

    [JsonPropertyName("accentFirstBeat")]
    public bool AccentFirstBeat { get; set; } = true;

    [JsonPropertyName("metronomeLevel")]
    public double MetronomeLevel { get; set; } = 0.6;

    /// <summary>Count-in bars before a recording starts (0..2).</summary>
    [JsonPropertyName("countInBars")]
    public int CountInBars { get; set; } = 1;

    // ---- Tuner ----
    [JsonPropertyName("tunerEnabled")]
    public bool TunerEnabled { get; set; } = true;

    [JsonPropertyName("tunerA4Hz")]
    public double TunerA4Hz { get; set; } = DefaultA4Hz;

    // ---- Recording ----
    [JsonPropertyName("recordSource")]
    public JamRecordSource RecordSource { get; set; } = JamRecordSource.Mix;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    public JamRoomSettings Clone()
    {
        var c = (JamRoomSettings)MemberwiseClone();
        c.EQ = (EQ ?? EQSettings.Flat).Clone();
        c.ExtensionData = ExtensionData is null ? null : new Dictionary<string, JsonElement>(ExtensionData);
        return c;
    }

    public void Normalize()
    {
        if (string.IsNullOrWhiteSpace(InputDeviceUid)) InputDeviceUid = null;
        if (string.IsNullOrWhiteSpace(MonitorDeviceUid)) MonitorDeviceUid = null;
        if (string.IsNullOrWhiteSpace(BackingAppId)) BackingAppId = null;
        if (!Enum.IsDefined(InputChannel)) InputChannel = JamInputChannel.MonoSum;
        if (!Enum.IsDefined(TimeSignature)) TimeSignature = TimeSignature.FourFour;
        if (!Enum.IsDefined(RecordSource)) RecordSource = JamRecordSource.Mix;
        InputGainDb = Clamp(InputGainDb, MinInputGainDb, MaxInputGainDb, 0);
        GateThresholdDb = Clamp(GateThresholdDb, MinGateThresholdDb, MaxGateThresholdDb, -50);
        EQ = (EQ ?? new EQSettings(new float[EQSettings.BandCount], false)).Normalized();
        ReverbMix = Clamp(ReverbMix, 0, 1, 0);
        ReverbRoomSize = Clamp(ReverbRoomSize, 0, 1, 0.5);
        ReverbDamping = Clamp(ReverbDamping, 0, 1, 0.5);
        MonitorLevel = Clamp(MonitorLevel, 0, 1, 0.8);
        BackingLevel = Clamp(BackingLevel, 0, 1, 0.7);
        DuckAmountDb = Clamp(DuckAmountDb, 0, MaxDuckAmountDb, 6);
        MetronomeBpm = Math.Clamp(MetronomeBpm, MinBpm, MaxBpm);
        MetronomeLevel = Clamp(MetronomeLevel, 0, 1, 0.6);
        CountInBars = Math.Clamp(CountInBars, 0, MaxCountInBars);
        TunerA4Hz = Clamp(TunerA4Hz, MinA4Hz, MaxA4Hz, DefaultA4Hz);
    }

    private static double Clamp(double v, double min, double max, double fallback)
        => double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;
}
