// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace FineTune.Models;

/// <summary>settings.json → "appSettings" (spec §6). Property names are exact camelCase keys.</summary>
public sealed class AppSettings
{
    public const double MinDefaultNewAppVolume = 0.10;
    public const double MaxDefaultNewAppVolume = 1.00;

    [JsonPropertyName("launchAtLogin")]
    public bool LaunchAtLogin { get; set; }

    [JsonPropertyName("menuBarIconStyle")]
    public MenuBarIconStyle MenuBarIconStyle { get; set; } = MenuBarIconStyle.Default;

    /// <summary>Slider 0.1..1.0 applied to apps seen for the first time.</summary>
    [JsonPropertyName("defaultNewAppVolume")]
    public double DefaultNewAppVolume { get; set; } = 1.0;

    [JsonPropertyName("lockInputDevice")]
    public bool LockInputDevice { get; set; } = true;

    [JsonPropertyName("showDeviceDisconnectAlerts")]
    public bool ShowDeviceDisconnectAlerts { get; set; } = true;

    [JsonPropertyName("loudnessCompensationEnabled")]
    public bool LoudnessCompensationEnabled { get; set; }

    [JsonPropertyName("loudnessEqualizationEnabled")]
    public bool LoudnessEqualizationEnabled { get; set; }

    [JsonPropertyName("hudStyle")]
    public HudStyle HudStyle { get; set; } = HudStyle.Tahoe;

    [JsonPropertyName("mediaKeyControlEnabled")]
    public bool MediaKeyControlEnabled { get; set; }

    [JsonPropertyName("volumeHotkeyStep")]
    public VolumeHotkeyStep VolumeHotkeyStep { get; set; } = VolumeHotkeyStep.Normal;

    /// <summary>Keyed by <see cref="ShortcutActionExtensions.Key"/> ("togglePopup", …).</summary>
    [JsonPropertyName("customShortcuts")]
    public Dictionary<string, KeyBinding> CustomShortcuts { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("appearance")]
    public AppearanceMode Appearance { get; set; } = AppearanceMode.System;

    [JsonPropertyName("popupSize")]
    public PopupSize PopupSize { get; set; } = PopupSize.Comfortable;

    // ---- Windows-port additions (additive keys; documented in docs/CORE_API.md) ----

    /// <summary>Updates tab: "Automatic updates" toggle (daily GitHub Releases check).</summary>
    [JsonPropertyName("automaticUpdateChecks")]
    public bool AutomaticUpdateChecks { get; set; } = true;

    /// <summary>Updates tab: "Last checked".</summary>
    [JsonPropertyName("lastUpdateCheck")]
    public DateTimeOffset? LastUpdateCheck { get; set; }

    /// <summary>Unknown keys from newer versions are preserved on save.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    /// <summary>Settings → Audio "Loudness Compensation" unified toggle state.</summary>
    [JsonIgnore]
    public bool IsUnifiedLoudnessEnabled => LoudnessCompensationEnabled || LoudnessEqualizationEnabled;

    /// <summary>Matches AppSettings.setUnifiedLoudnessEnabled: sets both flags together.</summary>
    public void SetUnifiedLoudnessEnabled(bool enabled)
    {
        LoudnessCompensationEnabled = enabled;
        LoudnessEqualizationEnabled = enabled;
    }

    public void Normalize()
    {
        DefaultNewAppVolume = double.IsNaN(DefaultNewAppVolume)
            ? 1.0
            : Math.Clamp(DefaultNewAppVolume, MinDefaultNewAppVolume, MaxDefaultNewAppVolume);
        if (!Enum.IsDefined(MenuBarIconStyle)) MenuBarIconStyle = MenuBarIconStyle.Default;
        if (!Enum.IsDefined(HudStyle)) HudStyle = HudStyle.Tahoe;
        if (!Enum.IsDefined(VolumeHotkeyStep)) VolumeHotkeyStep = VolumeHotkeyStep.Normal;
        if (!Enum.IsDefined(Appearance)) Appearance = AppearanceMode.System;
        if (!Enum.IsDefined(PopupSize)) PopupSize = PopupSize.Comfortable;

        var shortcuts = new Dictionary<string, KeyBinding>(StringComparer.OrdinalIgnoreCase);
        if (CustomShortcuts is not null)
        {
            foreach (var kv in CustomShortcuts)
            {
                var action = ShortcutActionExtensions.FromKey(kv.Key);
                if (action is null || kv.Value is null || !kv.Value.IsValid) continue;
                shortcuts[action.Value.Key()] = kv.Value;
            }
        }
        CustomShortcuts = shortcuts;
    }
}
