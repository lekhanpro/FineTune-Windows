// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

namespace FineTune.Models;

/// <summary>Theme. JSON: "system" | "light" | "dark".</summary>
public enum AppearanceMode
{
    System,
    Light,
    Dark,
}

public static class AppearanceModeExtensions
{
    public static IReadOnlyList<AppearanceMode> All { get; } = new[] { AppearanceMode.System, AppearanceMode.Light, AppearanceMode.Dark };

    public static string DisplayName(this AppearanceMode mode) => mode switch
    {
        AppearanceMode.Light => "Light",
        AppearanceMode.Dark => "Dark",
        _ => "System",
    };
}
