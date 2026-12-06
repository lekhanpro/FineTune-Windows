// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace FineTune.Models;

/// <summary>
/// Root of %LOCALAPPDATA%\FineTune\settings.json — FineTune v12 schema (spec §6) plus the additive
/// Windows v13 keys (scenes, activeScene, jamRoom, recorder, sleepTimer; see docs/CORE_API_V2.md).
/// Every key is exactly the camelCase name from the spec. All dictionaries are keyed
/// case-insensitively (OrdinalIgnoreCase) after <see cref="Normalize"/>.
/// Mutate only through <see cref="FineTune.Services.SettingsManager.Update"/>.
/// </summary>
public sealed class SettingsData
{
    public const int CurrentVersion = 13;

    private static Dictionary<string, T> NewMap<T>() => new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("version")]
    public int Version { get; set; } = CurrentVersion;

    /// <summary>appId → slider 0..1.</summary>
    [JsonPropertyName("appVolumes")]
    public Dictionary<string, double> AppVolumes { get; set; } = NewMap<double>();

    /// <summary>appId → explicit single-mode device uid (absent = follows Windows default).</summary>
    [JsonPropertyName("appDeviceRouting")]
    public Dictionary<string, string> AppDeviceRouting { get; set; } = NewMap<string>();

    [JsonPropertyName("appMutes")]
    public Dictionary<string, bool> AppMutes { get; set; } = NewMap<bool>();

    [JsonPropertyName("appBoosts")]
    public Dictionary<string, BoostLevel> AppBoosts { get; set; } = NewMap<BoostLevel>();

    [JsonPropertyName("appEQSettings")]
    public Dictionary<string, EQSettings> AppEQSettings { get; set; } = NewMap<EQSettings>();

    [JsonPropertyName("appDeviceSelectionMode")]
    public Dictionary<string, DeviceSelectionMode> AppDeviceSelectionMode { get; set; } = NewMap<DeviceSelectionMode>();

    [JsonPropertyName("appSelectedDeviceUIDs")]
    public Dictionary<string, List<string>> AppSelectedDeviceUIDs { get; set; } = NewMap<List<string>>();

    [JsonPropertyName("lockedInputDeviceUID")]
    public string? LockedInputDeviceUID { get; set; }

    [JsonPropertyName("preferredInputDeviceUID")]
    public string? PreferredInputDeviceUID { get; set; }

    [JsonPropertyName("pinnedApps")]
    public List<string> PinnedApps { get; set; } = new();

    [JsonPropertyName("pinnedAppInfo")]
    public Dictionary<string, PinnedAppInfo> PinnedAppInfo { get; set; } = NewMap<PinnedAppInfo>();

    [JsonPropertyName("ignoredApps")]
    public List<string> IgnoredApps { get; set; } = new();

    [JsonPropertyName("ignoredAppInfo")]
    public Dictionary<string, PinnedAppInfo> IgnoredAppInfo { get; set; } = NewMap<PinnedAppInfo>();

    /// <summary>DDC monitor volume 0..100 (matches monitor OSD).</summary>
    [JsonPropertyName("ddcVolumes")]
    public Dictionary<string, int> DdcVolumes { get; set; } = NewMap<int>();

    [JsonPropertyName("ddcMuteStates")]
    public Dictionary<string, bool> DdcMuteStates { get; set; } = NewMap<bool>();

    /// <summary>Pre-mute DDC volume 0..100.</summary>
    [JsonPropertyName("ddcSavedVolumes")]
    public Dictionary<string, int> DdcSavedVolumes { get; set; } = NewMap<int>();

    /// <summary>Software-tier device slider 0..1.</summary>
    [JsonPropertyName("softwareDeviceVolumes")]
    public Dictionary<string, double> SoftwareDeviceVolumes { get; set; } = NewMap<double>();

    [JsonPropertyName("softwareDeviceMuteStates")]
    public Dictionary<string, bool> SoftwareDeviceMuteStates { get; set; } = NewMap<bool>();

    [JsonPropertyName("softwareDeviceSavedVolumes")]
    public Dictionary<string, double> SoftwareDeviceSavedVolumes { get; set; } = NewMap<double>();

    [JsonPropertyName("deviceVolumeTierOverride")]
    public Dictionary<string, VolumeTier> DeviceVolumeTierOverride { get; set; } = NewMap<VolumeTier>();

    /// <summary>Device uid → glyph name chosen in DeviceIconPicker.</summary>
    [JsonPropertyName("deviceIconOverrides")]
    public Dictionary<string, string> DeviceIconOverrides { get; set; } = NewMap<string>();

    [JsonPropertyName("outputDevicePriority")]
    public List<string> OutputDevicePriority { get; set; } = new();

    [JsonPropertyName("inputDevicePriority")]
    public List<string> InputDevicePriority { get; set; } = new();

    [JsonPropertyName("hiddenOutputDeviceUIDs")]
    public List<string> HiddenOutputDeviceUIDs { get; set; } = new();

    [JsonPropertyName("hiddenInputDeviceUIDs")]
    public List<string> HiddenInputDeviceUIDs { get; set; } = new();

    [JsonPropertyName("deviceAutoEQ")]
    public Dictionary<string, DeviceAutoEQSetting> DeviceAutoEQ { get; set; } = NewMap<DeviceAutoEQSetting>();

    /// <summary>AutoEQ profile ids (catalog relative paths or "imported/&lt;name&gt;").</summary>
    [JsonPropertyName("favoriteAutoEQProfiles")]
    public List<string> FavoriteAutoEQProfiles { get; set; } = new();

    [JsonPropertyName("autoEQPreampEnabled")]
    public bool AutoEQPreampEnabled { get; set; } = true;

    [JsonPropertyName("userEQPresets")]
    public List<UserEQPreset> UserEQPresets { get; set; } = new();

    [JsonPropertyName("appSettings")]
    public AppSettings AppSettings { get; set; } = new();

    // ---- v13 (additive) ----

    /// <summary>Saved scenes in user order.</summary>
    [JsonPropertyName("scenes")]
    public List<Scene> Scenes { get; set; } = new();

    /// <summary>Id of the scene applied last (null = none).</summary>
    [JsonPropertyName("activeScene")]
    public string? ActiveScene { get; set; }

    [JsonPropertyName("jamRoom")]
    public JamRoomSettings JamRoom { get; set; } = new();

    [JsonPropertyName("recorder")]
    public RecorderSettings Recorder { get; set; } = new();

    [JsonPropertyName("sleepTimer")]
    public SleepTimerSettings SleepTimer { get; set; } = new();

    /// <summary>Unknown keys are preserved on save.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    public List<string> PriorityList(DataFlow flow) => flow == DataFlow.Render ? OutputDevicePriority : InputDevicePriority;

    public List<string> HiddenList(DataFlow flow) => flow == DataFlow.Render ? HiddenOutputDeviceUIDs : HiddenInputDeviceUIDs;

    /// <summary>
    /// Repairs nulls, rebuilds every map with OrdinalIgnoreCase keys, de-duplicates lists
    /// (case-insensitive, first wins), clamps numeric ranges and normalizes EQ curves.
    /// </summary>
    public void Normalize()
    {
        Version = CurrentVersion;
        AppVolumes = RebuildValues(AppVolumes, v => double.IsFinite(v) ? Math.Clamp(v, 0.0, 1.0) : (double?)null);
        AppDeviceRouting = RebuildRefs(AppDeviceRouting, v => string.IsNullOrWhiteSpace(v) ? null : v);
        AppMutes = RebuildValues(AppMutes, v => (bool?)v);
        AppBoosts = RebuildValues(AppBoosts, v => (BoostLevel?)v.Normalize());
        AppEQSettings = RebuildRefs(AppEQSettings, v => v?.Normalized());
        AppDeviceSelectionMode = RebuildValues(AppDeviceSelectionMode, v => (DeviceSelectionMode?)(Enum.IsDefined(v) ? v : DeviceSelectionMode.Single));
        AppSelectedDeviceUIDs = RebuildRefs(AppSelectedDeviceUIDs, v => v is null ? null : Dedupe(v));
        if (string.IsNullOrWhiteSpace(LockedInputDeviceUID)) LockedInputDeviceUID = null;
        if (string.IsNullOrWhiteSpace(PreferredInputDeviceUID)) PreferredInputDeviceUID = null;
        PinnedApps = Dedupe(PinnedApps);
        PinnedAppInfo = RebuildRefs(PinnedAppInfo, v => v);
        IgnoredApps = Dedupe(IgnoredApps);
        IgnoredAppInfo = RebuildRefs(IgnoredAppInfo, v => v);
        DdcVolumes = RebuildValues(DdcVolumes, v => (int?)Math.Clamp(v, 0, 100));
        DdcMuteStates = RebuildValues(DdcMuteStates, v => (bool?)v);
        DdcSavedVolumes = RebuildValues(DdcSavedVolumes, v => (int?)Math.Clamp(v, 0, 100));
        SoftwareDeviceVolumes = RebuildValues(SoftwareDeviceVolumes, v => double.IsFinite(v) ? Math.Clamp(v, 0.0, 1.0) : (double?)null);
        SoftwareDeviceMuteStates = RebuildValues(SoftwareDeviceMuteStates, v => (bool?)v);
        SoftwareDeviceSavedVolumes = RebuildValues(SoftwareDeviceSavedVolumes, v => double.IsFinite(v) ? Math.Clamp(v, 0.0, 1.0) : (double?)null);
        DeviceVolumeTierOverride = RebuildValues(DeviceVolumeTierOverride, v => Enum.IsDefined(v) ? v : (VolumeTier?)null);
        DeviceIconOverrides = RebuildRefs(DeviceIconOverrides, v => string.IsNullOrWhiteSpace(v) ? null : v);
        OutputDevicePriority = Dedupe(OutputDevicePriority);
        InputDevicePriority = Dedupe(InputDevicePriority);
        HiddenOutputDeviceUIDs = Dedupe(HiddenOutputDeviceUIDs);
        HiddenInputDeviceUIDs = Dedupe(HiddenInputDeviceUIDs);
        DeviceAutoEQ = RebuildRefs(DeviceAutoEQ, v => v is null || string.IsNullOrWhiteSpace(v.ProfileId) ? null : v);
        FavoriteAutoEQProfiles = Dedupe(FavoriteAutoEQProfiles);

        var presets = new List<UserEQPreset>();
        var presetIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in UserEQPresets ?? new List<UserEQPreset>())
        {
            if (p is null) continue;
            if (string.IsNullOrWhiteSpace(p.Id) || !presetIds.Add(p.Id)) p.Id = Guid.NewGuid().ToString("D");
            if (string.IsNullOrWhiteSpace(p.Name)) p.Name = "Custom";
            p.BandGains = EQSettings.NormalizeGains(p.BandGains);
            presets.Add(p);
        }
        UserEQPresets = presets;

        AppSettings ??= new AppSettings();
        AppSettings.Normalize();

        var scenes = new List<Scene>();
        var sceneIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var scene in Scenes ?? new List<Scene>())
        {
            if (scene is null) continue;
            scene.Normalize();
            if (!sceneIds.Add(scene.Id))
            {
                scene.Id = Guid.NewGuid().ToString("D");
                sceneIds.Add(scene.Id);
            }
            scenes.Add(scene);
        }
        Scenes = scenes;
        if (string.IsNullOrWhiteSpace(ActiveScene) || !sceneIds.Contains(ActiveScene)) ActiveScene = null;
        JamRoom ??= new JamRoomSettings();
        JamRoom.Normalize();
        Recorder ??= new RecorderSettings();
        Recorder.Normalize();
        SleepTimer ??= new SleepTimerSettings();
        SleepTimer.Normalize();
    }

    private static Dictionary<string, T> RebuildValues<T>(Dictionary<string, T>? source, Func<T, T?> map) where T : struct
    {
        var result = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        if (source is null) return result;
        foreach (var kv in source)
        {
            if (string.IsNullOrWhiteSpace(kv.Key)) continue;
            T? mapped = map(kv.Value);
            if (mapped.HasValue) result[kv.Key] = mapped.Value;
        }
        return result;
    }

    private static Dictionary<string, T> RebuildRefs<T>(Dictionary<string, T>? source, Func<T, T?> map) where T : class
    {
        var result = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        if (source is null) return result;
        foreach (var kv in source)
        {
            if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value is null) continue;
            T? mapped = map(kv.Value);
            if (mapped is not null) result[kv.Key] = mapped;
        }
        return result;
    }

    private static List<string> Dedupe(IEnumerable<string>? source)
    {
        var list = new List<string>();
        if (source is null) return list;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in source)
        {
            if (string.IsNullOrWhiteSpace(s)) continue;
            if (seen.Add(s)) list.Add(s);
        }
        return list;
    }
}
