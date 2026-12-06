// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Text.Json.Serialization;

namespace FineTune.Models;

/// <summary>Per-app part of a <see cref="SceneSnapshot"/>.</summary>
public sealed class SceneAppState
{
    /// <summary>Slider 0..1.</summary>
    [JsonPropertyName("volume")]
    public double Volume { get; set; } = 1.0;

    [JsonPropertyName("muted")]
    public bool Muted { get; set; }

    [JsonPropertyName("boost")]
    public BoostLevel Boost { get; set; } = BoostLevel.X1;

    [JsonPropertyName("eq")]
    public EQSettings EQ { get; set; } = EQSettings.Flat;

    [JsonPropertyName("selectionMode")]
    public DeviceSelectionMode SelectionMode { get; set; } = DeviceSelectionMode.Single;

    /// <summary>Single mode explicit output uid; null = follows the Windows default.</summary>
    [JsonPropertyName("deviceUid")]
    public string? DeviceUid { get; set; }

    /// <summary>Multi mode device set.</summary>
    [JsonPropertyName("selectedDeviceUids")]
    public List<string> SelectedDeviceUids { get; set; } = new();

    public SceneAppState Clone() => new()
    {
        Volume = Volume,
        Muted = Muted,
        Boost = Boost,
        EQ = (EQ ?? EQSettings.Flat).Clone(),
        SelectionMode = SelectionMode,
        DeviceUid = DeviceUid,
        SelectedDeviceUids = new List<string>(SelectedDeviceUids ?? new List<string>()),
    };

    public void Normalize()
    {
        Volume = double.IsFinite(Volume) ? Math.Clamp(Volume, 0.0, 1.0) : 1.0;
        Boost = Boost.Normalize();
        EQ = (EQ ?? EQSettings.Flat).Normalized();
        if (!Enum.IsDefined(SelectionMode)) SelectionMode = DeviceSelectionMode.Single;
        if (string.IsNullOrWhiteSpace(DeviceUid)) DeviceUid = null;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        SelectedDeviceUids = (SelectedDeviceUids ?? new List<string>())
            .Where(u => !string.IsNullOrWhiteSpace(u) && seen.Add(u))
            .Take(AppAudioState.MaxMultiDevices)
            .ToList();
    }
}

/// <summary>Per-device part of a <see cref="SceneSnapshot"/>.</summary>
public sealed class SceneDeviceState
{
    /// <summary>Device volume 0..1.</summary>
    [JsonPropertyName("volume")]
    public double Volume { get; set; } = 1.0;

    [JsonPropertyName("muted")]
    public bool Muted { get; set; }

    public SceneDeviceState Clone() => new() { Volume = Volume, Muted = Muted };
}

/// <summary>
/// The captured mix of a <see cref="Scene"/>: app volumes / mutes / boosts / EQ / routing, device defaults and volumes,
/// loudness toggle. Keys are compared OrdinalIgnoreCase after <see cref="Normalize"/>.
/// </summary>
public sealed class SceneSnapshot
{
    [JsonPropertyName("apps")]
    public Dictionary<string, SceneAppState> Apps { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Output + input device volumes keyed by endpoint uid.</summary>
    [JsonPropertyName("devices")]
    public Dictionary<string, SceneDeviceState> Devices { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("defaultOutputDeviceUid")]
    public string? DefaultOutputDeviceUid { get; set; }

    [JsonPropertyName("defaultInputDeviceUid")]
    public string? DefaultInputDeviceUid { get; set; }

    [JsonPropertyName("loudnessEnabled")]
    public bool LoudnessEnabled { get; set; }

    public SceneSnapshot Clone() => new()
    {
        Apps = (Apps ?? new()).ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase),
        Devices = (Devices ?? new()).ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.OrdinalIgnoreCase),
        DefaultOutputDeviceUid = DefaultOutputDeviceUid,
        DefaultInputDeviceUid = DefaultInputDeviceUid,
        LoudnessEnabled = LoudnessEnabled,
    };

    public void Normalize()
    {
        var apps = new Dictionary<string, SceneAppState>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in Apps ?? new())
        {
            if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value is null) continue;
            kv.Value.Normalize();
            apps[kv.Key] = kv.Value;
        }
        Apps = apps;

        var devices = new Dictionary<string, SceneDeviceState>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in Devices ?? new())
        {
            if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value is null) continue;
            kv.Value.Volume = double.IsFinite(kv.Value.Volume) ? Math.Clamp(kv.Value.Volume, 0.0, 1.0) : 1.0;
            devices[kv.Key] = kv.Value;
        }
        Devices = devices;
        if (string.IsNullOrWhiteSpace(DefaultOutputDeviceUid)) DefaultOutputDeviceUid = null;
        if (string.IsNullOrWhiteSpace(DefaultInputDeviceUid)) DefaultInputDeviceUid = null;
    }
}
