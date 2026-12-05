// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Text.Json.Serialization;

namespace FineTune.Models;

/// <summary>
/// Per-app 10-band graphic EQ state (spec §3 Stage 2). JSON: { "bandGains": [10 floats], "isEnabled": bool }.
/// Instances are treated as immutable values by the coordinator; use the With* helpers.
/// </summary>
public sealed class EQSettings : IEquatable<EQSettings>
{
    public const int BandCount = 10;
    public const float MinGainDb = -12f;
    public const float MaxGainDb = 12f;
    public const double BandQ = 1.4;

    /// <summary>ISO centre frequencies (Hz).</summary>
    public static IReadOnlyList<double> Frequencies { get; } = new[] { 31.25, 62.5, 125.0, 250.0, 500.0, 1000.0, 2000.0, 4000.0, 8000.0, 16000.0 };

    /// <summary>UI band labels.</summary>
    public static IReadOnlyList<string> BandLabels { get; } = new[] { "32", "64", "125", "250", "500", "1k", "2k", "4k", "8k", "16k" };

    public EQSettings()
    {
        BandGains = new float[BandCount];
        IsEnabled = true;
    }

    public EQSettings(IEnumerable<float> gains, bool isEnabled)
    {
        BandGains = NormalizeGains(gains);
        IsEnabled = isEnabled;
    }

    [JsonPropertyName("bandGains")]
    public float[] BandGains { get; set; }

    [JsonPropertyName("isEnabled")]
    public bool IsEnabled { get; set; }

    public static EQSettings Flat => new();

    [JsonIgnore]
    public bool IsFlat => BandGains.All(g => Math.Abs(g) < 0.0001f);

    /// <summary>Built-in preset matching the current curve, if any.</summary>
    public EQPreset? MatchingPreset() => EQPresets.Match(NormalizeGains(BandGains));

    public float GainAt(int band) => band >= 0 && band < BandGains.Length ? BandGains[band] : 0f;

    public EQSettings Clone() => new(BandGains, IsEnabled);

    public EQSettings WithEnabled(bool enabled) => new(BandGains, enabled);

    public EQSettings WithGains(IEnumerable<float> gains) => new(gains, IsEnabled);

    public EQSettings WithBand(int band, float gainDb)
    {
        if (band < 0 || band >= BandCount) throw new ArgumentOutOfRangeException(nameof(band));
        var g = NormalizeGains(BandGains);
        g[band] = ClampGain(gainDb);
        return new EQSettings(g, IsEnabled);
    }

    /// <summary>Exactly 10 finite gains clamped to [-12, +12].</summary>
    public EQSettings Normalized() => new(BandGains, IsEnabled);

    public static float ClampGain(float gainDb) => float.IsFinite(gainDb) ? Math.Clamp(gainDb, MinGainDb, MaxGainDb) : 0f;

    public static float[] NormalizeGains(IEnumerable<float>? gains)
    {
        var result = new float[BandCount];
        if (gains is null) return result;
        int i = 0;
        foreach (var g in gains)
        {
            if (i >= BandCount) break;
            result[i++] = ClampGain(g);
        }
        return result;
    }

    public bool Equals(EQSettings? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        if (IsEnabled != other.IsEnabled) return false;
        var a = NormalizeGains(BandGains);
        var b = NormalizeGains(other.BandGains);
        for (int i = 0; i < BandCount; i++)
        {
            if (Math.Abs(a[i] - b[i]) > 0.0001f) return false;
        }
        return true;
    }

    public override bool Equals(object? obj) => obj is EQSettings s && Equals(s);

    public override int GetHashCode()
    {
        var hc = new HashCode();
        hc.Add(IsEnabled);
        foreach (var g in NormalizeGains(BandGains)) hc.Add(MathF.Round(g, 3));
        return hc.ToHashCode();
    }
}
