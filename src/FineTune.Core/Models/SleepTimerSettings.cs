// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace FineTune.Models;

/// <summary>settings.json v13 → "sleepTimer".</summary>
public sealed class SleepTimerSettings
{
    public const int MinMinutes = 1, MaxMinutes = 720;

    /// <summary>Preset highlighted in the header overflow menu.</summary>
    [JsonPropertyName("defaultMinutes")]
    public int DefaultMinutes { get; set; } = 30;

    /// <summary>Last value typed in "Custom…".</summary>
    [JsonPropertyName("lastCustomMinutes")]
    public int LastCustomMinutes { get; set; } = 20;

    /// <summary>Length of the final fade (spec: last 60 s).</summary>
    [JsonPropertyName("fadeSeconds")]
    public int FadeSeconds { get; set; } = 60;

    /// <summary>When the timer ends, mute the default output (visible state) and restore the fade gain.</summary>
    [JsonPropertyName("muteOnExpiry")]
    public bool MuteOnExpiry { get; set; } = true;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    public SleepTimerSettings Clone()
    {
        var c = (SleepTimerSettings)MemberwiseClone();
        c.ExtensionData = ExtensionData is null ? null : new Dictionary<string, JsonElement>(ExtensionData);
        return c;
    }

    public void Normalize()
    {
        DefaultMinutes = Math.Clamp(DefaultMinutes, MinMinutes, MaxMinutes);
        LastCustomMinutes = Math.Clamp(LastCustomMinutes, MinMinutes, MaxMinutes);
        FadeSeconds = Math.Clamp(FadeSeconds, 5, 300);
    }
}
