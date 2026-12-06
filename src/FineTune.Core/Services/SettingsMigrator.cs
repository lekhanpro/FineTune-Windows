// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Globalization;
using System.Text.Json.Nodes;
using FineTune.Models;

namespace FineTune.Services;

/// <summary>
/// Upgrades raw settings JSON (v10 / v11) to the v12 schema in place, before typed deserialization.
///
/// The macOS FineTune v10/v11 layouts are not formally documented, so the following
/// ASSUMPTIONS are applied (each step is idempotent and tolerant of keys being absent):
///
/// v10 → v11
///  1. appVolumes values &gt; 1.0 encoded legacy amplification (pre-BoostLevel). The slider becomes 1.0 and
///     appBoosts[app] = nearest of 2x/3x/4x for ceil(value) (only if appBoosts has no entry for the app).
///  2. Multi-device routing did not exist: every app in appDeviceRouting gets appDeviceSelectionMode = "single";
///     appSelectedDeviceUIDs is created empty.
///  3. pinnedApps had no pinnedAppInfo: an entry { persistenceIdentifier, displayName derived from the id } is created.
///  4. appSettings.volumeHotkeyStep was numeric (percent 12.5 or fraction 0.125): mapped to the nearest named step.
///  5. appEQSettings values may be a bare array of band gains: wrapped as { bandGains, isEnabled: true }.
///
/// v11 → v12
///  1. appBoosts values were float multipliers (1.0, 1.5, 2.0 …): snapped to integer levels 1..4.
///  2. Unified loudness toggle: when only loudnessCompensationEnabled exists, loudnessEqualizationEnabled copies it.
///  3. Software volume tier introduced: softwareDeviceVolumes / softwareDeviceMuteStates / softwareDeviceSavedVolumes /
///     deviceVolumeTierOverride are created empty. ddcSavedVolumes missing for a muted DDC device = its ddcVolumes value.
///  4. ignoredApps had no ignoredAppInfo: derived like pinnedAppInfo.
///  5. deviceAutoEQ values were bare profile-id strings: wrapped as { profileId, enabled: true }.
///  6. EQ objects using "enabled"/"gains" keys are renamed to "isEnabled"/"bandGains".
///
/// v12 → v13 (Windows port, additive)
///  1. "scenes" (array) and "activeScene" (string id) added; invalid shapes dropped.
///  2. "jamRoom", "recorder", "sleepTimer" objects created empty (typed defaults apply).
///  3. appSettings.translucentBackground = false; appSettings.seedColor normalized to "#RRGGBB" or removed.
///
/// Files with version &lt; 10 (or no version) are treated as v10. Files newer than v13 are loaded best-effort
/// (unknown keys preserved through JsonExtensionData) and re-saved with the current version.
/// </summary>
public static class SettingsMigrator
{
    public const int OldestSupportedVersion = 10;

    /// <summary>Migrates <paramref name="root"/> in place; returns the version the document had before migration.</summary>
    public static int Migrate(JsonObject root)
    {
        ArgumentNullException.ThrowIfNull(root);
        int original = ReadVersion(root);
        int version = Math.Max(original, OldestSupportedVersion);

        if (version == 10)
        {
            MigrateV10ToV11(root);
            version = 11;
        }
        if (version == 11)
        {
            MigrateV11ToV12(root);
            version = 12;
        }
        if (version == 12)
        {
            MigrateV12ToV13(root);
            version = 13;
        }
        root["version"] = SettingsData.CurrentVersion;
        return original;
    }

    public static int ReadVersion(JsonObject root)
    {
        if (root["version"] is JsonValue v)
        {
            if (v.TryGetValue(out int i)) return i;
            if (v.TryGetValue(out double d) && double.IsFinite(d)) return (int)d;
            if (v.TryGetValue(out string? s) && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int p)) return p;
        }
        return OldestSupportedVersion;
    }

    private static void MigrateV10ToV11(JsonObject root)
    {
        // 1. Legacy amplification inside appVolumes.
        var volumes = Obj(root, "appVolumes");
        var boosts = Obj(root, "appBoosts");
        foreach (var key in volumes.Select(kv => kv.Key).ToList())
        {
            double? v = Number(volumes[key]);
            if (v is null) continue;
            if (v.Value > 1.0)
            {
                volumes[key] = 1.0;
                if (!ContainsKeyIgnoreCase(boosts, key))
                {
                    boosts[key] = (int)BoostLevelExtensions.FromMultiplier(Math.Min(4.0, Math.Ceiling(v.Value)));
                }
            }
        }

        // 2. Routing mode.
        var routing = Obj(root, "appDeviceRouting");
        var modes = Obj(root, "appDeviceSelectionMode");
        Obj(root, "appSelectedDeviceUIDs");
        foreach (var kv in routing)
        {
            if (!ContainsKeyIgnoreCase(modes, kv.Key)) modes[kv.Key] = "single";
        }

        // 3. Pinned app info.
        DeriveAppInfo(root, "pinnedApps", "pinnedAppInfo");

        // 4. Numeric hotkey step.
        if (root["appSettings"] is JsonObject app && app["volumeHotkeyStep"] is JsonValue step)
        {
            double? n = Number(step);
            if (n is not null)
            {
                var named = VolumeHotkeyStepExtensions.FromNumber(n.Value);
                app["volumeHotkeyStep"] = named switch
                {
                    VolumeHotkeyStep.Coarse => "coarse",
                    VolumeHotkeyStep.Fine => "fine",
                    VolumeHotkeyStep.ExtraFine => "extraFine",
                    _ => "normal",
                };
            }
        }

        // 5. Bare EQ arrays.
        NormalizeEqObjects(root);
    }

    private static void MigrateV11ToV12(JsonObject root)
    {
        // 1. Float boosts → integer levels.
        var boosts = Obj(root, "appBoosts");
        foreach (var key in boosts.Select(kv => kv.Key).ToList())
        {
            double? n = Number(boosts[key]);
            boosts[key] = (int)BoostLevelExtensions.FromMultiplier(n ?? 1.0);
        }

        // 2. Unified loudness.
        if (root["appSettings"] is JsonObject app)
        {
            if (app.ContainsKey("loudnessCompensationEnabled") && !app.ContainsKey("loudnessEqualizationEnabled"))
            {
                app["loudnessEqualizationEnabled"] = app["loudnessCompensationEnabled"]?.DeepClone();
            }
        }

        // 3. Software tier + DDC saved volumes.
        Obj(root, "softwareDeviceVolumes");
        Obj(root, "softwareDeviceMuteStates");
        Obj(root, "softwareDeviceSavedVolumes");
        Obj(root, "deviceVolumeTierOverride");
        var ddcVolumes = Obj(root, "ddcVolumes");
        var ddcMutes = Obj(root, "ddcMuteStates");
        var ddcSaved = Obj(root, "ddcSavedVolumes");
        foreach (var kv in ddcMutes.ToList())
        {
            bool muted = kv.Value is JsonValue mv && mv.TryGetValue(out bool b) && b;
            if (!muted || ContainsKeyIgnoreCase(ddcSaved, kv.Key)) continue;
            double? vol = Number(ddcVolumes[kv.Key]);
            if (vol is not null) ddcSaved[kv.Key] = (int)Math.Clamp(Math.Round(vol.Value), 0, 100);
        }

        // 4. Ignored app info.
        DeriveAppInfo(root, "ignoredApps", "ignoredAppInfo");

        // 5. Bare AutoEQ profile ids.
        var autoEq = Obj(root, "deviceAutoEQ");
        foreach (var key in autoEq.Select(kv => kv.Key).ToList())
        {
            if (autoEq[key] is JsonValue sv && sv.TryGetValue(out string? id) && !string.IsNullOrWhiteSpace(id))
            {
                autoEq[key] = new JsonObject { ["profileId"] = id, ["enabled"] = true };
            }
        }

        // 6. EQ key renames.
        NormalizeEqObjects(root);
    }

    private static void MigrateV12ToV13(JsonObject root)
    {
        // 1. Scenes: a non-array value (never valid) is dropped; activeScene must be a string id.
        if (root["scenes"] is not JsonArray) root["scenes"] = new JsonArray();
        if (root["activeScene"] is not null && !(root["activeScene"] is JsonValue av && av.TryGetValue(out string? _)))
        {
            root.Remove("activeScene");
        }

        // 2. New sections are created empty (typed defaults fill every field on deserialization).
        foreach (var key in new[] { "jamRoom", "recorder", "sleepTimer" })
        {
            if (root[key] is not JsonObject) root[key] = new JsonObject();
        }

        // 3. Appearance: seedColor (null = Windows accent) and translucentBackground (default off).
        var app = Obj(root, "appSettings");
        if (!app.ContainsKey("translucentBackground")) app["translucentBackground"] = false;
        if (app["seedColor"] is JsonValue sc && sc.TryGetValue(out string? seed))
        {
            string? normalized = AppSettings.NormalizeSeedColor(seed);
            if (normalized is null) app.Remove("seedColor");
            else app["seedColor"] = normalized;
        }
        else
        {
            app.Remove("seedColor");
        }
    }

    private static void NormalizeEqObjects(JsonObject root)
    {
        var eq = Obj(root, "appEQSettings");
        foreach (var key in eq.Select(kv => kv.Key).ToList())
        {
            // Objects are fixed up in place (re-assigning a parented node would throw).
            if (eq[key] is JsonObject existing) NormalizeEqObject(existing);
            else eq[key] = NormalizeEq(eq[key]);
        }
        if (root["userEQPresets"] is JsonArray presets)
        {
            foreach (var p in presets.OfType<JsonObject>())
            {
                if (!p.ContainsKey("bandGains") && p["gains"] is JsonArray g)
                {
                    p["bandGains"] = g.DeepClone();
                    p.Remove("gains");
                }
            }
        }
    }

    /// <summary>Builds a fresh EQ object for a non-object node (bare gains array or garbage).</summary>
    private static JsonNode NormalizeEq(JsonNode? node) => node switch
    {
        JsonArray arr => new JsonObject { ["bandGains"] = arr.DeepClone(), ["isEnabled"] = true },
        _ => new JsonObject { ["bandGains"] = new JsonArray(), ["isEnabled"] = true },
    };

    private static void NormalizeEqObject(JsonObject o)
    {
        if (!o.ContainsKey("bandGains") && o["gains"] is JsonArray g)
        {
            o["bandGains"] = g.DeepClone();
            o.Remove("gains");
        }
        if (!o.ContainsKey("isEnabled") && o["enabled"] is JsonNode en)
        {
            o["isEnabled"] = en.DeepClone();
            o.Remove("enabled");
        }
        if (!o.ContainsKey("isEnabled")) o["isEnabled"] = true;
    }

    private static void DeriveAppInfo(JsonObject root, string listKey, string infoKey)
    {
        var info = Obj(root, infoKey);
        if (root[listKey] is not JsonArray list) return;
        foreach (var item in list)
        {
            if (item is not JsonValue v || !v.TryGetValue(out string? id) || string.IsNullOrWhiteSpace(id)) continue;
            if (ContainsKeyIgnoreCase(info, id)) continue;
            info[id] = new JsonObject
            {
                ["persistenceIdentifier"] = id,
                ["displayName"] = AppIdentity.DisplayNameFromId(id),
            };
        }
    }

    private static JsonObject Obj(JsonObject root, string key)
    {
        if (root[key] is JsonObject existing) return existing;
        var created = new JsonObject();
        root[key] = created;
        return created;
    }

    private static bool ContainsKeyIgnoreCase(JsonObject obj, string key)
        => obj.Any(kv => string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase));

    private static double? Number(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue(out double d)) return double.IsFinite(d) ? d : null;
        if (v.TryGetValue(out int i)) return i;
        if (v.TryGetValue(out long l)) return l;
        if (v.TryGetValue(out string? s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double p)) return p;
        return null;
    }
}
