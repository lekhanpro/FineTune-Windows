// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

namespace FineTune.Models;

/// <summary>Managed mirror of FT_JamConfig (ABI v2): everything the engine needs to run the Jam Room chain.</summary>
public sealed record JamEngineConfig
{
    public string? InputDeviceUid { get; init; }
    public JamInputChannel InputChannel { get; init; } = JamInputChannel.MonoSum;
    public float InputGainDb { get; init; }
    public bool GateEnabled { get; init; }
    public float GateThresholdDb { get; init; } = -50f;
    public bool EqEnabled { get; init; }
    /// <summary>10 band gains in dB (EQSettings.Frequencies).</summary>
    public IReadOnlyList<float> EqGainsDb { get; init; } = new float[EQSettings.BandCount];
    /// <summary>FT_JamConfig.reverbEnabled (true when the mix is above 0).</summary>
    public bool ReverbEnabled { get; init; }
    public float ReverbMix { get; init; }
    public float ReverbRoomSize { get; init; } = 0.5f;
    public float ReverbDamping { get; init; } = 0.5f;
    public bool MonitorEnabled { get; init; } = true;
    public string? MonitorDeviceUid { get; init; }
    public float MonitorLevel { get; init; } = 0.8f;
    public string? BackingAppId { get; init; }
    public float BackingLevel { get; init; } = 0.7f;
    public bool BackingMuted { get; init; }
    public bool DuckEnabled { get; init; }
    public float DuckAmountDb { get; init; } = 6f;
    public bool MetronomeEnabled { get; init; }
    public int Bpm { get; init; } = 100;
    public int BeatsPerBar { get; init; } = 4;
    public int BeatUnit { get; init; } = 4;
    public bool AccentFirstBeat { get; init; } = true;
    public float MetronomeLevel { get; init; } = 0.6f;
    public bool TunerEnabled { get; init; } = true;
    public float TunerA4Hz { get; init; } = 440f;

    public static JamEngineConfig FromSettings(JamRoomSettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var n = s.Clone();
        n.Normalize();
        return new JamEngineConfig
        {
            InputDeviceUid = n.InputDeviceUid,
            InputChannel = n.InputChannel,
            InputGainDb = (float)n.InputGainDb,
            GateEnabled = n.GateEnabled,
            GateThresholdDb = (float)n.GateThresholdDb,
            EqEnabled = n.EQ.IsEnabled,
            EqGainsDb = n.EQ.BandGains.ToArray(),
            ReverbEnabled = n.ReverbMix > 0,
            ReverbMix = (float)n.ReverbMix,
            ReverbRoomSize = (float)n.ReverbRoomSize,
            ReverbDamping = (float)n.ReverbDamping,
            MonitorEnabled = n.MonitorEnabled,
            MonitorDeviceUid = n.MonitorDeviceUid,
            MonitorLevel = (float)n.MonitorLevel,
            BackingAppId = n.BackingAppId,
            BackingLevel = (float)n.BackingLevel,
            BackingMuted = n.BackingMuted,
            DuckEnabled = n.DuckEnabled,
            DuckAmountDb = (float)n.DuckAmountDb,
            MetronomeEnabled = n.MetronomeEnabled,
            Bpm = n.MetronomeBpm,
            BeatsPerBar = n.TimeSignature.BeatsPerBar(),
            BeatUnit = n.TimeSignature.BeatUnit(),
            AccentFirstBeat = n.AccentFirstBeat,
            MetronomeLevel = (float)n.MetronomeLevel,
            TunerEnabled = n.TunerEnabled,
            TunerA4Hz = (float)n.TunerA4Hz,
        };
    }
}
