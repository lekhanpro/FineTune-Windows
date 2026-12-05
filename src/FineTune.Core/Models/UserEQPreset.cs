// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Text.Json.Serialization;

namespace FineTune.Models;

/// <summary>A user-saved EQ curve. JSON: { "id", "name", "bandGains" }.</summary>
public sealed class UserEQPreset
{
    public UserEQPreset()
    {
        Id = Guid.NewGuid().ToString("D");
        Name = "Custom";
        BandGains = new float[EQSettings.BandCount];
    }

    public UserEQPreset(string name, IEnumerable<float> gains)
    {
        Id = Guid.NewGuid().ToString("D");
        Name = name;
        BandGains = EQSettings.NormalizeGains(gains);
    }

    [JsonPropertyName("id")]
    public string Id { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; }

    [JsonPropertyName("bandGains")]
    public float[] BandGains { get; set; }

    public EQSettings ToSettings(bool enabled = true) => new(BandGains, enabled);

    public UserEQPreset Clone() => new() { Id = Id, Name = Name, BandGains = EQSettings.NormalizeGains(BandGains) };
}
