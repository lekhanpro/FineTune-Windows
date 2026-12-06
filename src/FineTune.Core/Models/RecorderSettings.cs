// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace FineTune.Models;

/// <summary>settings.json v13 → "recorder".</summary>
public sealed class RecorderSettings
{
    /// <summary>Output folder; null / empty = <see cref="DefaultOutputFolder"/> (%USERPROFILE%\Music\FineTune Jams).</summary>
    [JsonPropertyName("outputFolder")]
    public string? OutputFolder { get; set; }

    /// <summary>Show "Open folder" toast when a recording finishes.</summary>
    [JsonPropertyName("notifyOnFinish")]
    public bool NotifyOnFinish { get; set; } = true;

    /// <summary>How many recordings the "Recent" list shows.</summary>
    [JsonPropertyName("recentCount")]
    public int RecentCount { get; set; } = 10;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    public static string DefaultOutputFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Music", "FineTune Jams");

    [JsonIgnore]
    public string EffectiveOutputFolder => string.IsNullOrWhiteSpace(OutputFolder) ? DefaultOutputFolder : OutputFolder!;

    public RecorderSettings Clone()
    {
        var c = (RecorderSettings)MemberwiseClone();
        c.ExtensionData = ExtensionData is null ? null : new Dictionary<string, JsonElement>(ExtensionData);
        return c;
    }

    public void Normalize()
    {
        if (string.IsNullOrWhiteSpace(OutputFolder)) OutputFolder = null;
        RecentCount = Math.Clamp(RecentCount, 1, 100);
    }
}
