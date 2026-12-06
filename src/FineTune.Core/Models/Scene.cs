// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace FineTune.Models;

/// <summary>A named, recallable mix (settings v13 "scenes").</summary>
public sealed class Scene
{
    public const string DefaultIcon = "tune";

    /// <summary>Material Symbols names offered by the scene icon picker.</summary>
    public static IReadOnlyList<string> SuggestedIcons { get; } = new[]
    {
        "tune", "headphones", "speaker", "movie", "sports_esports", "work", "nightlight", "music_note", "mic", "groups",
    };

    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("D");

    [JsonPropertyName("name")]
    public string Name { get; set; } = "Scene";

    /// <summary>Material Symbols Rounded glyph name.</summary>
    [JsonPropertyName("icon")]
    public string Icon { get; set; } = DefaultIcon;

    [JsonPropertyName("createdAt")]
    public DateTimeOffset CreatedAt { get; set; }

    [JsonPropertyName("updatedAt")]
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>When set, the scene is applied automatically when this output device becomes the Windows default.</summary>
    [JsonPropertyName("autoApplyOutputDeviceUid")]
    public string? AutoApplyOutputDeviceUid { get; set; }

    [JsonPropertyName("snapshot")]
    public SceneSnapshot Snapshot { get; set; } = new();

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    public Scene Clone() => new()
    {
        Id = Id,
        Name = Name,
        Icon = Icon,
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt,
        AutoApplyOutputDeviceUid = AutoApplyOutputDeviceUid,
        Snapshot = (Snapshot ?? new SceneSnapshot()).Clone(),
        ExtensionData = ExtensionData is null ? null : new Dictionary<string, JsonElement>(ExtensionData),
    };

    public void Normalize()
    {
        if (string.IsNullOrWhiteSpace(Id)) Id = Guid.NewGuid().ToString("D");
        Name = string.IsNullOrWhiteSpace(Name) ? "Scene" : Name.Trim();
        if (string.IsNullOrWhiteSpace(Icon)) Icon = DefaultIcon;
        if (string.IsNullOrWhiteSpace(AutoApplyOutputDeviceUid)) AutoApplyOutputDeviceUid = null;
        Snapshot ??= new SceneSnapshot();
        Snapshot.Normalize();
    }

    public override string ToString() => Name;
}
