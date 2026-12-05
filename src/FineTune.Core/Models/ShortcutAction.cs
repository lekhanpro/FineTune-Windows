// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

namespace FineTune.Models;

/// <summary>The 4 recordable global shortcut actions. JSON keys: togglePopup, frontmostAppVolumeUp, frontmostAppVolumeDown, frontmostAppMuteToggle.</summary>
public enum ShortcutAction
{
    TogglePopup,
    FrontmostAppVolumeUp,
    FrontmostAppVolumeDown,
    FrontmostAppMuteToggle,
}

public static class ShortcutActionExtensions
{
    public static IReadOnlyList<ShortcutAction> All { get; } = new[]
    {
        ShortcutAction.TogglePopup, ShortcutAction.FrontmostAppVolumeUp, ShortcutAction.FrontmostAppVolumeDown, ShortcutAction.FrontmostAppMuteToggle,
    };

    /// <summary>Persistence key in appSettings.customShortcuts.</summary>
    public static string Key(this ShortcutAction action) => action switch
    {
        ShortcutAction.TogglePopup => "togglePopup",
        ShortcutAction.FrontmostAppVolumeUp => "frontmostAppVolumeUp",
        ShortcutAction.FrontmostAppVolumeDown => "frontmostAppVolumeDown",
        ShortcutAction.FrontmostAppMuteToggle => "frontmostAppMuteToggle",
        _ => action.ToString(),
    };

    public static ShortcutAction? FromKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        foreach (var a in All)
        {
            if (string.Equals(a.Key(), key.Trim(), StringComparison.OrdinalIgnoreCase)) return a;
        }
        return null;
    }

    public static string DisplayName(this ShortcutAction action) => action switch
    {
        ShortcutAction.TogglePopup => "Toggle FineTune Popup",
        ShortcutAction.FrontmostAppVolumeUp => "App Volume Up",
        ShortcutAction.FrontmostAppVolumeDown => "App Volume Down",
        ShortcutAction.FrontmostAppMuteToggle => "App Mute Toggle",
        _ => action.ToString(),
    };

    /// <summary>Volume up/down support key-repeat (450 ms initial delay, 60 ms interval).</summary>
    public static bool SupportsKeyRepeat(this ShortcutAction action)
        => action is ShortcutAction.FrontmostAppVolumeUp or ShortcutAction.FrontmostAppVolumeDown;
}
