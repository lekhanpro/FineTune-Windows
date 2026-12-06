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

    /// <summary>v13: Material color seed "#RRGGBB"; null = follow the Windows accent color.</summary>
    [JsonPropertyName("seedColor")]
    public string? SeedColor { get; set; }

    /// <summary>v13: Settings → Appearance "Translucent background" (Mica tint behind the popup). Off by default.</summary>
    [JsonPropertyName("translucentBackground")]
    public bool TranslucentBackground { get; set; }

    /// <summary>Seed swatches offered next to "Windows accent".</summary>
    public static IReadOnlyList<string> SeedColorSwatches { get; } = new[] { "#6750A4", "#0B57D0", "#146C2E", "#B3261E", "#8C5000", "#006A6A" };

    /// <summary>"#rgb" / "#rrggbb" / "rrggbb" → "#RRGGBB"; anything else → null (Windows accent).</summary>
    public static string? NormalizeSeedColor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string v = value.Trim().TrimStart('#');
        if (v.Length == 3) v = string.Concat(v.Select(c => new string(c, 2)));
        if (v.Length != 6 || !v.All(Uri.IsHexDigit)) return null;
        return "#" + v.ToUpperInvariant();
    }

    /// <summary>Seed as 0xRRGGBB, or null when following the Windows accent.</summary>
    [JsonIgnore]
    public uint? SeedColorRgb => NormalizeSeedColor(SeedColor) is { } hex ? Convert.ToUInt32(hex[1..], 16) : null;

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
        SeedColor = NormalizeSeedColor(SeedColor);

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
