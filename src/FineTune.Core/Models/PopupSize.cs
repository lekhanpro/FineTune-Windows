// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

namespace FineTune.Models;

/// <summary>Tray popup size. JSON: "compact" | "comfortable" | "spacious".</summary>
public enum PopupSize
{
    Compact,
    Comfortable,
    Spacious,
}

/// <summary>Popup metrics in DIPs.</summary>
public readonly record struct PopupSizeMetrics(double Width, double Padding, double MaxHeight);

public static class PopupSizeExtensions
{
    public static IReadOnlyList<PopupSize> All { get; } = new[] { PopupSize.Compact, PopupSize.Comfortable, PopupSize.Spacious };

    /// <summary>Compact 470/12/560, Comfortable 510/16/660, Spacious 560/20/760.</summary>
    public static PopupSizeMetrics Metrics(this PopupSize size) => size switch
    {
        PopupSize.Compact => new PopupSizeMetrics(470, 12, 560),
        PopupSize.Spacious => new PopupSizeMetrics(560, 20, 760),
        _ => new PopupSizeMetrics(510, 16, 660),
    };

    public static string DisplayName(this PopupSize size) => size switch
    {
        PopupSize.Compact => "Compact",
        PopupSize.Spacious => "Spacious",
        _ => "Comfortable",
    };
}
