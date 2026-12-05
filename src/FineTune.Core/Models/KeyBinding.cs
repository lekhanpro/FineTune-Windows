// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;

namespace FineTune.Models;

/// <summary>Hotkey modifiers. Values equal Win32 MOD_ALT/MOD_CONTROL/MOD_SHIFT/MOD_WIN.</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 0x1,
    Control = 0x2,
    Shift = 0x4,
    Windows = 0x8,
}

/// <summary>
/// A recorded global shortcut: modifiers + Win32 virtual-key code.
/// JSON: { "modifiers": "control, alt", "virtualKey": 70 }.
/// </summary>
public sealed record KeyBinding
{
    public KeyBinding()
    {
    }

    public KeyBinding(HotkeyModifiers modifiers, int virtualKey)
    {
        Modifiers = modifiers;
        VirtualKey = virtualKey;
    }

    [JsonPropertyName("modifiers")]
    public HotkeyModifiers Modifiers { get; init; }

    [JsonPropertyName("virtualKey")]
    public int VirtualKey { get; init; }

    /// <summary>"Ctrl+Alt+Shift+Win+F".</summary>
    [JsonIgnore]
    public string DisplayString
    {
        get
        {
            var sb = new StringBuilder();
            if (Modifiers.HasFlag(HotkeyModifiers.Control)) sb.Append("Ctrl+");
            if (Modifiers.HasFlag(HotkeyModifiers.Alt)) sb.Append("Alt+");
            if (Modifiers.HasFlag(HotkeyModifiers.Shift)) sb.Append("Shift+");
            if (Modifiers.HasFlag(HotkeyModifiers.Windows)) sb.Append("Win+");
            sb.Append(KeyName(VirtualKey));
            return sb.ToString();
        }
    }

    /// <summary>Individual key-cap labels for a recorder UI: ["Ctrl", "Alt", "F"].</summary>
    [JsonIgnore]
    public IReadOnlyList<string> KeyCaps
    {
        get
        {
            var caps = new List<string>(5);
            if (Modifiers.HasFlag(HotkeyModifiers.Control)) caps.Add("Ctrl");
            if (Modifiers.HasFlag(HotkeyModifiers.Alt)) caps.Add("Alt");
            if (Modifiers.HasFlag(HotkeyModifiers.Shift)) caps.Add("Shift");
            if (Modifiers.HasFlag(HotkeyModifiers.Windows)) caps.Add("Win");
            caps.Add(KeyName(VirtualKey));
            return caps;
        }
    }

    /// <summary>
    /// Valid when the key is a real non-modifier key and, unless it is a function / media / pause key,
    /// at least one modifier is held (bare letters would break typing system-wide).
    /// </summary>
    [JsonIgnore]
    public bool IsValid
    {
        get
        {
            if (VirtualKey <= 0 || VirtualKey > 0xFE) return false;
            if (IsModifierKey(VirtualKey)) return false;
            if (Modifiers == HotkeyModifiers.None) return IsStandaloneKey(VirtualKey);
            return true;
        }
    }

    public override string ToString() => DisplayString;

    public static bool IsModifierKey(int vk) => vk is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or (>= 0xA0 and <= 0xA5);

    /// <summary>F1–F24, Pause, media / browser keys may be bound without modifiers.</summary>
    public static bool IsStandaloneKey(int vk) => vk is (>= 0x70 and <= 0x87) or 0x13 or (>= 0xA6 and <= 0xB7);

    public static string KeyName(int vk)
    {
        if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();
        if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
        if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x6F).ToString(CultureInfo.InvariantCulture);
        if (vk >= 0x60 && vk <= 0x69) return "Num " + (vk - 0x60).ToString(CultureInfo.InvariantCulture);
        return vk switch
        {
            0x08 => "Backspace",
            0x09 => "Tab",
            0x0D => "Enter",
            0x13 => "Pause",
            0x14 => "Caps Lock",
            0x1B => "Esc",
            0x20 => "Space",
            0x21 => "Page Up",
            0x22 => "Page Down",
            0x23 => "End",
            0x24 => "Home",
            0x25 => "←",
            0x26 => "↑",
            0x27 => "→",
            0x28 => "↓",
            0x2C => "Print Screen",
            0x2D => "Insert",
            0x2E => "Delete",
            0x6A => "Num *",
            0x6B => "Num +",
            0x6D => "Num -",
            0x6E => "Num .",
            0x6F => "Num /",
            0x90 => "Num Lock",
            0x91 => "Scroll Lock",
            0xAD => "Volume Mute",
            0xAE => "Volume Down",
            0xAF => "Volume Up",
            0xB0 => "Next Track",
            0xB1 => "Previous Track",
            0xB2 => "Stop",
            0xB3 => "Play/Pause",
            0xBA => ";",
            0xBB => "=",
            0xBC => ",",
            0xBD => "-",
            0xBE => ".",
            0xBF => "/",
            0xC0 => "`",
            0xDB => "[",
            0xDC => "\\",
            0xDD => "]",
            0xDE => "'",
            _ => "0x" + vk.ToString("X2", CultureInfo.InvariantCulture),
        };
    }
}
