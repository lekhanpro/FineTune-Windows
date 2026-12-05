// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;

namespace FineTune.DesignSystem;

/// <summary>
/// Segoe Fluent Icons code points used by the popup (Windows equivalents of FineTune's SF Symbols), plus the
/// device icon gallery used by <c>DeviceIconPicker</c> (values persisted in <c>deviceIconOverrides</c>).
/// </summary>
public static class Glyphs
{
    public const string FontFamily = "Segoe Fluent Icons,Segoe MDL2 Assets";

    // speaker / mic
    public const string Speaker = "";       // speaker (Output tab)
    public const string Volume0 = "";
    public const string Volume1 = "";
    public const string Volume2 = "";
    public const string Volume3 = "";
    public const string Muted = "";
    public const string Microphone = "";    // mic (Input tab)
    public const string MicrophoneOff = "";

    // header / footer
    public const string Edit = "";           // pencil
    public const string CheckMark = "";      // checkmark
    public const string Settings = "";       // gearshape
    public const string Heart = "";
    public const string HeartFill = "";
    public const string Power = "";

    // rows
    public const string Equalizer = "";      // sliders
    public const string Close = "";          // xmark
    public const string Info = "";           // info.circle
    public const string AutoEQ = "";         // wand (personalize brush)
    public const string ChevronRight = "";
    public const string ChevronDown = "";
    public const string ChevronUp = "";
    public const string DragHandle = "";
    public const string Pin = "";            // pin
    public const string PinFill = "";        // pin.fill
    public const string Eye = "";            // eye
    public const string EyeSlash = "";       // eye.slash
    public const string Copy = "";
    public const string Warning = "";
    public const string Add = "";
    public const string Rename = "";
    public const string Delete = "";
    public const string Search = "";
    public const string Star = "";
    public const string StarFill = "";
    public const string OpenFile = "";
    public const string Bluetooth = "";
    public const string Download = "";
    public const string Multi = "";          // view all (stacked) for Multi-device

    // devices
    public const string Speakers = "";
    public const string Headphone = "";
    public const string Headset = "";
    public const string Monitor = "";
    public const string Laptop = "";
    public const string Usb = "";
    public const string Phone = "";
    public const string Game = "";
    public const string Car = "";
    public const string Music = "";
    public const string Microphone2 = "";

    /// <summary>Microphone glyph (slashed when muted).</summary>
    public static string MicrophoneFor(bool muted) => muted ? MicrophoneOff : Microphone;

    /// <summary>Speaker glyph for a volume level: 0 / 1..33 / 34..66 / 67..100 / muted.</summary>
    public static string SpeakerForVolume(double volume01, bool muted)
    {
        if (muted) return Muted;
        int percent = VolumeMapping.ToPercent(volume01);
        return percent switch
        {
            0 => Volume0,
            <= 33 => Volume1,
            <= 66 => Volume2,
            _ => Volume3,
        };
    }

    /// <summary>The user-selectable device icon gallery (key persisted in deviceIconOverrides → glyph).</summary>
    public static IReadOnlyList<DeviceIconChoice> DeviceIconGallery { get; } = new[]
    {
        new DeviceIconChoice("speakers", "Speakers", Speakers),
        new DeviceIconChoice("headphones", "Headphones", Headphone),
        new DeviceIconChoice("headset", "Headset", Headset),
        new DeviceIconChoice("monitor", "Monitor", Monitor),
        new DeviceIconChoice("laptop", "Laptop", Laptop),
        new DeviceIconChoice("microphone", "Microphone", Microphone),
        new DeviceIconChoice("bluetooth", "Bluetooth", Bluetooth),
        new DeviceIconChoice("usb", "USB", Usb),
        new DeviceIconChoice("phone", "Phone", Phone),
        new DeviceIconChoice("game", "Game", Game),
        new DeviceIconChoice("car", "Car", Car),
        new DeviceIconChoice("music", "Music", Music),
    };

    /// <summary>Glyph for a gallery key (case-insensitive), or null for unknown keys.</summary>
    public static string? GlyphForIconKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        foreach (var choice in DeviceIconGallery)
        {
            if (string.Equals(choice.Key, key, StringComparison.OrdinalIgnoreCase)) return choice.Glyph;
        }
        // A raw single-character glyph stored by an older build is accepted as-is.
        return key.Length == 1 && key[0] >= '' && key[0] <= '' ? key : null;
    }

    /// <summary>Automatic device glyph from form factor / transport (icon override wins when set).</summary>
    public static string ForDevice(AudioDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        string? overridden = GlyphForIconKey(device.IconOverride);
        if (overridden is not null) return overridden;
        if (device.IsInput)
        {
            return device.FormFactor == DeviceFormFactor.Headset ? Headset : Microphone;
        }
        return device.FormFactor switch
        {
            DeviceFormFactor.Headphones => Headphone,
            DeviceFormFactor.Headset or DeviceFormFactor.Handset => Headset,
            DeviceFormFactor.DigitalDisplay => Monitor,
            _ => device.Transport switch
            {
                DeviceTransport.Hdmi or DeviceTransport.DisplayPort => Monitor,
                DeviceTransport.Bluetooth => Headphone,
                DeviceTransport.Usb => Usb,
                _ => Speakers,
            },
        };
    }
}

/// <summary>An entry in the device icon gallery.</summary>
public sealed record DeviceIconChoice(string Key, string DisplayName, string Glyph);
