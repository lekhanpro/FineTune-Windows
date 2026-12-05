// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Text.Json;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.Tests;

public class EQPresetTests
{
    public static IEnumerable<object[]> SpecPresets() => new[]
    {
        new object[] { EQPreset.Flat, "Flat", EQPresetCategory.Utility, new float[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 } },
        new object[] { EQPreset.BassBoost, "Bass Boost", EQPresetCategory.Utility, new float[] { 6, 6, 5, -1, 0, 0, 0, 0, 0, 0 } },
        new object[] { EQPreset.BassCut, "Bass Cut", EQPresetCategory.Utility, new float[] { -6, -5, -4, -2, 0, 0, 0, 0, 0, 0 } },
        new object[] { EQPreset.TrebleBoost, "Treble Boost", EQPresetCategory.Utility, new float[] { 0, 0, 0, 0, 0, 0, 2, 4, 5, 6 } },
        new object[] { EQPreset.VocalClarity, "Vocal Clarity", EQPresetCategory.Speech, new float[] { -4, -2, -1, -3, 0, 2, 4, 4, 1, 0 } },
        new object[] { EQPreset.Podcast, "Podcast", EQPresetCategory.Speech, new float[] { -6, -4, -2, -1, 0, 2, 4, 3, 1, 0 } },
        new object[] { EQPreset.SpokenWord, "Spoken Word", EQPresetCategory.Speech, new float[] { -8, -6, -3, -2, 0, 2, 4, 4, 2, 0 } },
        new object[] { EQPreset.Loudness, "Loudness", EQPresetCategory.Listening, new float[] { 5, 4, 2, 0, -2, -2, 0, 2, 4, 5 } },
        new object[] { EQPreset.LateNight, "Late Night", EQPresetCategory.Listening, new float[] { -6, -4, -2, 0, 0, 1, 2, 2, 1, 0 } },
        new object[] { EQPreset.SmallSpeakers, "Small Speakers", EQPresetCategory.Listening, new float[] { 3, 4, 5, 2, 0, 1, 2, 2, 1, 0 } },
        new object[] { EQPreset.Rock, "Rock", EQPresetCategory.Music, new float[] { 4, 3, 2, 0, -1, 0, 2, 3, 2, 1 } },
        new object[] { EQPreset.Pop, "Pop", EQPresetCategory.Music, new float[] { 3, 3, 2, 0, -1, 1, 2, 3, 3, 4 } },
        new object[] { EQPreset.Electronic, "Electronic", EQPresetCategory.Music, new float[] { 7, 6, 4, 0, -2, -2, 1, 3, 4, 3 } },
        new object[] { EQPreset.Jazz, "Jazz", EQPresetCategory.Music, new float[] { 3, 2, 1, 0, 0, 0, 1, 2, 2, 1 } },
        new object[] { EQPreset.Classical, "Classical", EQPresetCategory.Music, new float[] { 0, 0, 0, 0, 0, 0, 1, 2, 2, 2 } },
        new object[] { EQPreset.HipHop, "Hip-Hop", EQPresetCategory.Music, new float[] { 6, 5, 4, 0, -1, 0, 2, 3, 4, 3 } },
        new object[] { EQPreset.RnB, "R&B", EQPresetCategory.Music, new float[] { 4, 4, 3, 1, -1, 0, 2, 3, 3, 2 } },
        new object[] { EQPreset.Deep, "Deep", EQPresetCategory.Music, new float[] { 5, 6, 4, 1, -2, -2, 0, 1, 2, 1 } },
        new object[] { EQPreset.Acoustic, "Acoustic", EQPresetCategory.Music, new float[] { 0, 1, 2, 2, 1, 0, 1, 2, 2, 1 } },
        new object[] { EQPreset.Movie, "Movie", EQPresetCategory.Media, new float[] { 4, 4, 3, -1, -1, 1, 3, 3, 2, 1 } },
    };

    [Theory]
    [MemberData(nameof(SpecPresets))]
    public void Preset_MatchesSpec(EQPreset preset, string name, EQPresetCategory category, float[] gains)
    {
        Assert.Equal(name, preset.DisplayName());
        Assert.Equal(category, preset.Category());
        Assert.Equal(gains, preset.BandGains());
        Assert.Equal(preset, EQPresets.Match(gains));
    }

    [Fact]
    public void ThereAre20PresetsIn5Categories()
    {
        Assert.Equal(20, EQPresets.All.Count);
        Assert.Equal(5, EQPresets.Categories.Count);
        Assert.Equal(new[] { 4, 3, 3, 9, 1 }, EQPresets.Categories.Select(c => EQPresets.InCategory(c).Count).ToArray());
        Assert.Equal(20, EQPresets.All.Select(p => p.DisplayName()).Distinct().Count());
    }

    [Fact]
    public void BandGains_ReturnsDefensiveCopy()
    {
        var g = EQPreset.Rock.BandGains();
        g[0] = 99;
        Assert.Equal(4f, EQPreset.Rock.BandGains()[0]);
    }

    [Fact]
    public void Frequencies_AndLabels_MatchSpec()
    {
        Assert.Equal(new[] { 31.25, 62.5, 125.0, 250.0, 500.0, 1000.0, 2000.0, 4000.0, 8000.0, 16000.0 }, EQSettings.Frequencies);
        Assert.Equal(new[] { "32", "64", "125", "250", "500", "1k", "2k", "4k", "8k", "16k" }, EQSettings.BandLabels);
        Assert.Equal(1.4, EQSettings.BandQ);
    }

    [Fact]
    public void EQSettings_ClampsAndPads()
    {
        var eq = new EQSettings(new[] { 20f, -20f, float.NaN, 3f }, true);
        Assert.Equal(10, eq.BandGains.Length);
        Assert.Equal(12f, eq.BandGains[0]);
        Assert.Equal(-12f, eq.BandGains[1]);
        Assert.Equal(0f, eq.BandGains[2]);
        Assert.Equal(3f, eq.BandGains[3]);
        Assert.Equal(0f, eq.BandGains[9]);
        Assert.Equal(12f, eq.WithBand(5, 40f).GainAt(5));
        Assert.Throws<ArgumentOutOfRangeException>(() => eq.WithBand(10, 1f));
    }

    [Fact]
    public void EQSettings_JsonShape()
    {
        var eq = EQPreset.Pop.ToSettings(enabled: false);
        string json = JsonSerializer.Serialize(eq, FineTuneJson.Compact);
        Assert.Contains("\"bandGains\":[3,3,2,0,-1,1,2,3,3,4]", json);
        Assert.Contains("\"isEnabled\":false", json);
        var back = JsonSerializer.Deserialize<EQSettings>(json, FineTuneJson.Options)!;
        Assert.Equal(eq, back);
        Assert.Equal(EQPreset.Pop, back.MatchingPreset());
    }

    [Fact]
    public void UserPreset_RoundTrips()
    {
        var p = new UserEQPreset("Mine", new float[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 });
        Assert.Equal(10f, p.ToSettings().GainAt(9));
        var clone = p.Clone();
        Assert.Equal(p.Id, clone.Id);
        Assert.NotSame(p.BandGains, clone.BandGains);
    }
}
