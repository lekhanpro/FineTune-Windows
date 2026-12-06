// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// Code points of Material Symbols / Material Icons (Apache-2.0, Google LLC). Every entry below was verified present in
// both assets/fonts/MaterialSymbolsRounded.ttf and assets/fonts/MaterialIconsRound-Regular.otf (cmap lookup,
// 2026-12-06), so filled and outlined rendering both work.

using FineTune.Models;

namespace FineTune.ViewModels;

/// <summary>One choice of the scene icon picker.</summary>
public sealed record SceneIconOption(string Name, string Glyph, string Label);

/// <summary>
/// Maps the Material Symbols names stored in <see cref="Scene.Icon"/> (settings.json) to glyph code points.
/// WinUI-free so view models can expose glyph strings directly.
/// </summary>
public static class SceneIconCatalog
{
    private static readonly SceneIconOption[] OptionsArray =
    {
        new("tune", "\uE429", "Tune"),
        new("headphones", "\uF01F", "Headphones"),
        new("speaker", "\uE32D", "Speaker"),
        new("movie", "\uE02C", "Movie"),
        new("sports_esports", "\uEA28", "Gaming"),
        new("work", "\uE8F9", "Work"),
        new("nightlight", "\uF03D", "Night"),
        new("music_note", "\uE405", "Music"),
        new("mic", "\uE029", "Microphone"),
        new("groups", "\uF233", "Meeting"),
        new("podcasts", "\uF048", "Podcast"),
        new("videocam", "\uE04B", "Video call"),
        new("local_cafe", "\uE541", "Café"),
        new("self_improvement", "\uEA78", "Focus"),
        new("fitness_center", "\uEB43", "Workout"),
        new("home", "\uE88A", "Home"),
        new("school", "\uE80C", "Study"),
        new("radio", "\uE03E", "Radio"),
        new("theaters", "\uE8DA", "Theatre"),
        new("celebration", "\uEA65", "Party"),
    };

    private static readonly Dictionary<string, SceneIconOption> ByName =
        OptionsArray.ToDictionary(o => o.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Every icon the picker offers (the <see cref="Scene.SuggestedIcons"/> first, in their order).</summary>
    public static IReadOnlyList<SceneIconOption> Options { get; } = BuildOrderedOptions();

    /// <summary>Glyph of the default scene icon ("tune").</summary>
    public static string DefaultGlyph => ByName[Scene.DefaultIcon].Glyph;

    /// <summary>Glyph for a stored icon name; unknown / blank names fall back to "tune".</summary>
    public static string GlyphFor(string? iconName)
        => iconName is not null && ByName.TryGetValue(iconName.Trim(), out var o) ? o.Glyph : DefaultGlyph;

    /// <summary>Human label for a stored icon name ("Gaming" for sports_esports).</summary>
    public static string LabelFor(string? iconName)
        => iconName is not null && ByName.TryGetValue(iconName.Trim(), out var o) ? o.Label : ByName[Scene.DefaultIcon].Label;

    /// <summary>True when the picker knows <paramref name="iconName"/>.</summary>
    public static bool IsKnown(string? iconName) => iconName is not null && ByName.ContainsKey(iconName.Trim());

    /// <summary>Normalizes a stored name to a known one (case-insensitive) or the default.</summary>
    public static string Normalize(string? iconName)
        => iconName is not null && ByName.TryGetValue(iconName.Trim(), out var o) ? o.Name : Scene.DefaultIcon;

    private static IReadOnlyList<SceneIconOption> BuildOrderedOptions()
    {
        var list = new List<SceneIconOption>();
        foreach (string name in Scene.SuggestedIcons)
        {
            if (ByName.TryGetValue(name, out var o) && !list.Contains(o)) list.Add(o);
        }
        foreach (var o in OptionsArray)
        {
            if (!list.Contains(o)) list.Add(o);
        }
        return list;
    }
}
