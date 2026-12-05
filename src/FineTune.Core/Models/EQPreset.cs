// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

namespace FineTune.Models;

/// <summary>The 20 built-in EQ presets (spec §3 Stage 2).</summary>
public enum EQPreset
{
    // Utility
    Flat,
    BassBoost,
    BassCut,
    TrebleBoost,
    // Speech
    VocalClarity,
    Podcast,
    SpokenWord,
    // Listening
    Loudness,
    LateNight,
    SmallSpeakers,
    // Music
    Rock,
    Pop,
    Electronic,
    Jazz,
    Classical,
    HipHop,
    RnB,
    Deep,
    Acoustic,
    // Media
    Movie,
}

public enum EQPresetCategory
{
    Utility,
    Speech,
    Listening,
    Music,
    Media,
}

public static class EQPresets
{
    private static readonly Dictionary<EQPreset, float[]> Gains = new()
    {
        [EQPreset.Flat] = new float[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 },
        [EQPreset.BassBoost] = new float[] { 6, 6, 5, -1, 0, 0, 0, 0, 0, 0 },
        [EQPreset.BassCut] = new float[] { -6, -5, -4, -2, 0, 0, 0, 0, 0, 0 },
        [EQPreset.TrebleBoost] = new float[] { 0, 0, 0, 0, 0, 0, 2, 4, 5, 6 },
        [EQPreset.VocalClarity] = new float[] { -4, -2, -1, -3, 0, 2, 4, 4, 1, 0 },
        [EQPreset.Podcast] = new float[] { -6, -4, -2, -1, 0, 2, 4, 3, 1, 0 },
        [EQPreset.SpokenWord] = new float[] { -8, -6, -3, -2, 0, 2, 4, 4, 2, 0 },
        [EQPreset.Loudness] = new float[] { 5, 4, 2, 0, -2, -2, 0, 2, 4, 5 },
        [EQPreset.LateNight] = new float[] { -6, -4, -2, 0, 0, 1, 2, 2, 1, 0 },
        [EQPreset.SmallSpeakers] = new float[] { 3, 4, 5, 2, 0, 1, 2, 2, 1, 0 },
        [EQPreset.Rock] = new float[] { 4, 3, 2, 0, -1, 0, 2, 3, 2, 1 },
        [EQPreset.Pop] = new float[] { 3, 3, 2, 0, -1, 1, 2, 3, 3, 4 },
        [EQPreset.Electronic] = new float[] { 7, 6, 4, 0, -2, -2, 1, 3, 4, 3 },
        [EQPreset.Jazz] = new float[] { 3, 2, 1, 0, 0, 0, 1, 2, 2, 1 },
        [EQPreset.Classical] = new float[] { 0, 0, 0, 0, 0, 0, 1, 2, 2, 2 },
        [EQPreset.HipHop] = new float[] { 6, 5, 4, 0, -1, 0, 2, 3, 4, 3 },
        [EQPreset.RnB] = new float[] { 4, 4, 3, 1, -1, 0, 2, 3, 3, 2 },
        [EQPreset.Deep] = new float[] { 5, 6, 4, 1, -2, -2, 0, 1, 2, 1 },
        [EQPreset.Acoustic] = new float[] { 0, 1, 2, 2, 1, 0, 1, 2, 2, 1 },
        [EQPreset.Movie] = new float[] { 4, 4, 3, -1, -1, 1, 3, 3, 2, 1 },
    };

    /// <summary>All 20 presets in menu order (grouped by category).</summary>
    public static IReadOnlyList<EQPreset> All { get; } = (EQPreset[])Enum.GetValues(typeof(EQPreset));

    public static IReadOnlyList<EQPresetCategory> Categories { get; } = new[]
    {
        EQPresetCategory.Utility, EQPresetCategory.Speech, EQPresetCategory.Listening, EQPresetCategory.Music, EQPresetCategory.Media,
    };

    public static IReadOnlyList<EQPreset> InCategory(EQPresetCategory category) => All.Where(p => p.Category() == category).ToArray();

    /// <summary>A copy of the preset's 10 band gains in dB.</summary>
    public static float[] BandGains(this EQPreset preset) => (float[])Gains[preset].Clone();

    public static EQSettings ToSettings(this EQPreset preset, bool enabled = true) => new(preset.BandGains(), enabled);

    public static EQPresetCategory Category(this EQPreset preset) => preset switch
    {
        EQPreset.Flat or EQPreset.BassBoost or EQPreset.BassCut or EQPreset.TrebleBoost => EQPresetCategory.Utility,
        EQPreset.VocalClarity or EQPreset.Podcast or EQPreset.SpokenWord => EQPresetCategory.Speech,
        EQPreset.Loudness or EQPreset.LateNight or EQPreset.SmallSpeakers => EQPresetCategory.Listening,
        EQPreset.Movie => EQPresetCategory.Media,
        _ => EQPresetCategory.Music,
    };

    public static string DisplayName(this EQPreset preset) => preset switch
    {
        EQPreset.Flat => "Flat",
        EQPreset.BassBoost => "Bass Boost",
        EQPreset.BassCut => "Bass Cut",
        EQPreset.TrebleBoost => "Treble Boost",
        EQPreset.VocalClarity => "Vocal Clarity",
        EQPreset.Podcast => "Podcast",
        EQPreset.SpokenWord => "Spoken Word",
        EQPreset.Loudness => "Loudness",
        EQPreset.LateNight => "Late Night",
        EQPreset.SmallSpeakers => "Small Speakers",
        EQPreset.Rock => "Rock",
        EQPreset.Pop => "Pop",
        EQPreset.Electronic => "Electronic",
        EQPreset.Jazz => "Jazz",
        EQPreset.Classical => "Classical",
        EQPreset.HipHop => "Hip-Hop",
        EQPreset.RnB => "R&B",
        EQPreset.Deep => "Deep",
        EQPreset.Acoustic => "Acoustic",
        EQPreset.Movie => "Movie",
        _ => preset.ToString(),
    };

    public static string DisplayName(this EQPresetCategory category) => category switch
    {
        EQPresetCategory.Utility => "Utility",
        EQPresetCategory.Speech => "Speech",
        EQPresetCategory.Listening => "Listening",
        EQPresetCategory.Music => "Music",
        EQPresetCategory.Media => "Media",
        _ => category.ToString(),
    };

    /// <summary>The built-in preset whose gains equal <paramref name="gains"/> (±0.01 dB), if any.</summary>
    public static EQPreset? Match(IReadOnlyList<float> gains)
    {
        if (gains.Count != EQSettings.BandCount) return null;
        foreach (var preset in All)
        {
            var g = Gains[preset];
            bool equal = true;
            for (int i = 0; i < g.Length; i++)
            {
                if (Math.Abs(g[i] - gains[i]) > 0.01f) { equal = false; break; }
            }
            if (equal) return preset;
        }
        return null;
    }
}
