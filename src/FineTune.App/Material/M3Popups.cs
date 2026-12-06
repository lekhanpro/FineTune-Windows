// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FineTune.Material;

// M3Menu and M3Dialog live in Controls/M3Menu.cs and Controls/M3Dialog.cs (styles in Controls/DisplayControls.xaml).

/// <summary>Resource lookups shared by the popup helpers.</summary>
internal static class M3Resources
{
    /// <summary>
    /// Finds an application-level <see cref="Style"/> by key, including nested merged dictionaries
    /// (App.xaml → MaterialResources.xaml → Controls/*.xaml). Later merged dictionaries win, as in XAML lookup.
    /// </summary>
    public static Style? FindStyle(string key)
    {
        if (Application.Current?.Resources is not { } resources) return null;
        return Find(resources, key, depth: 0) as Style;
    }

    private static object? Find(ResourceDictionary dictionary, string key, int depth)
    {
        if (dictionary.TryGetValue(key, out object? value)) return value;
        if (depth > 8) return null;
        IList<ResourceDictionary> merged = dictionary.MergedDictionaries;
        for (int i = merged.Count - 1; i >= 0; i--)
        {
            if (Find(merged[i], key, depth + 1) is { } found) return found;
        }
        return null;
    }
}

/// <summary>Plain Material 3 tooltips (inverseSurface, 4 dp corners).</summary>
public static class M3Tooltip
{
    public const string StyleKey = "M3ToolTipStyle";

    public static ToolTip Set(DependencyObject element, string? text)
    {
        ArgumentNullException.ThrowIfNull(element);
        var tip = new ToolTip { Content = text ?? string.Empty };
        if (M3Resources.FindStyle(StyleKey) is { } style) tip.Style = style;
        ToolTipService.SetToolTip(element, string.IsNullOrEmpty(text) ? null : tip);
        return tip;
    }
}
