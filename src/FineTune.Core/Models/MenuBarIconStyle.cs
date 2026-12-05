// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

namespace FineTune.Models;

/// <summary>Tray icon style. JSON: "default" | "speaker" | "device" | "waveform" | "equalizer".</summary>
public enum MenuBarIconStyle
{
    Default,
    Speaker,
    Device,
    Waveform,
    Equalizer,
}

public static class MenuBarIconStyleExtensions
{
    public static IReadOnlyList<MenuBarIconStyle> All { get; } = new[]
    {
        MenuBarIconStyle.Default, MenuBarIconStyle.Speaker, MenuBarIconStyle.Device, MenuBarIconStyle.Waveform, MenuBarIconStyle.Equalizer,
    };

    public static string DisplayName(this MenuBarIconStyle style) => style switch
    {
        MenuBarIconStyle.Speaker => "Speaker",
        MenuBarIconStyle.Device => "Device",
        MenuBarIconStyle.Waveform => "Waveform",
        MenuBarIconStyle.Equalizer => "Equalizer",
        _ => "Default",
    };

    /// <summary>Duration of the transient device-switch flash.</summary>
    public static readonly TimeSpan DeviceFlashDuration = TimeSpan.FromSeconds(1.5);
}

/// <summary>Speaker icon level for the "Speaker" tray style: zero / low (&lt;34%) / mid (&lt;67%) / high / muted.</summary>
public enum SpeakerIconLevel
{
    Zero,
    Low,
    Mid,
    High,
    Muted,
}

public static class SpeakerIconLevelHelper
{
    public static SpeakerIconLevel From(double volume01, bool muted)
    {
        if (muted) return SpeakerIconLevel.Muted;
        int pct = VolumeMapping.ToPercent(volume01);
        if (pct <= 0) return SpeakerIconLevel.Zero;
        if (pct < 34) return SpeakerIconLevel.Low;
        if (pct < 67) return SpeakerIconLevel.Mid;
        return SpeakerIconLevel.High;
    }
}
