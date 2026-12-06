// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Text.Json.Nodes;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.Tests;

public class SettingsV13Tests
{
    [Fact]
    public void CurrentVersion_Is13()
    {
        Assert.Equal(13, SettingsData.CurrentVersion);
        Assert.Equal(13, new SettingsData().Version);
    }

    [Fact]
    public void V12_MigratesToV13_WithDefaults()
    {
        const string v12 = """
        {
          "version": 12,
          "appVolumes": { "spotify.exe": 0.4 },
          "appSettings": { "hudStyle": "classic", "seedColor": "#abc" }
        }
        """;
        var d = SettingsManager.Deserialize(v12, out int from);
        Assert.Equal(12, from);
        Assert.Equal(13, d.Version);
        Assert.Equal(0.4, d.AppVolumes["spotify.exe"]);
        Assert.Equal(HudStyle.Classic, d.AppSettings.HudStyle);
        Assert.Empty(d.Scenes);
        Assert.Null(d.ActiveScene);
        Assert.Equal("#AABBCC", d.AppSettings.SeedColor);
        Assert.Equal(0xAABBCCu, d.AppSettings.SeedColorRgb);
        Assert.False(d.AppSettings.TranslucentBackground);

        // Jam room defaults
        Assert.Equal(100, d.JamRoom.MetronomeBpm);
        Assert.Equal(TimeSignature.FourFour, d.JamRoom.TimeSignature);
        Assert.Equal(440, d.JamRoom.TunerA4Hz);
        Assert.True(d.JamRoom.MonitorEnabled);
        Assert.Equal(EQSettings.BandCount, d.JamRoom.EQ.BandGains.Length);

        // Recorder + sleep timer defaults
        Assert.Null(d.Recorder.OutputFolder);
        Assert.EndsWith(Path.Combine("Music", "FineTune Jams"), d.Recorder.EffectiveOutputFolder);
        Assert.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), d.Recorder.EffectiveOutputFolder);
        Assert.Equal(30, d.SleepTimer.DefaultMinutes);
        Assert.Equal(60, d.SleepTimer.FadeSeconds);
    }

    [Fact]
    public void V12_Migration_DropsInvalidShapes()
    {
        var root = JsonNode.Parse("""
        { "version": 12, "scenes": { "bad": true }, "activeScene": 5, "jamRoom": [1], "appSettings": { "seedColor": "teal" } }
        """)!.AsObject();
        int from = SettingsMigrator.Migrate(root);
        Assert.Equal(12, from);
        Assert.Equal(13, (int)root["version"]!);
        Assert.IsType<JsonArray>(root["scenes"]);
        Assert.False(root.ContainsKey("activeScene"));
        Assert.IsType<JsonObject>(root["jamRoom"]);
        Assert.IsType<JsonObject>(root["recorder"]);
        Assert.IsType<JsonObject>(root["sleepTimer"]);
        Assert.False(root["appSettings"]!.AsObject().ContainsKey("seedColor"));
        Assert.False((bool)root["appSettings"]!["translucentBackground"]!);
    }

    [Fact]
    public void V10_And_V11_StillMigrate_AllTheWayToV13()
    {
        var d10 = SettingsManager.Deserialize("""{ "version": 10, "appVolumes": { "a.exe": 1.8 } }""", out int f10);
        Assert.Equal(10, f10);
        Assert.Equal(13, d10.Version);
        Assert.Equal(BoostLevel.X2, d10.AppBoosts["a.exe"]);
        Assert.Empty(d10.Scenes);
        Assert.NotNull(d10.JamRoom);

        var d11 = SettingsManager.Deserialize("""{ "version": 11, "appBoosts": { "b.exe": 3.2 } }""", out int f11);
        Assert.Equal(11, f11);
        Assert.Equal(13, d11.Version);
        Assert.Equal(BoostLevel.X3, d11.AppBoosts["b.exe"]);
        Assert.Equal(60, d11.SleepTimer.FadeSeconds);
    }

    [Fact]
    public void V13_RoundTrip_PreservesScenesJamRecorderSleepAndAppearance()
    {
        using var dir = new TempDir();
        var path = dir.File("settings.json");
        var m = new SettingsManager(path, new ManualClock());
        m.Load();
        var scene = new Scene { Name = "Movie", Icon = "movie", AutoApplyOutputDeviceUid = "hdmi" };
        scene.Snapshot.Apps["vlc.exe"] = new SceneAppState { Volume = 0.3, Muted = true, Boost = BoostLevel.X2, DeviceUid = "hdmi" };
        scene.Snapshot.Devices["hdmi"] = new SceneDeviceState { Volume = 0.7 };
        scene.Snapshot.DefaultOutputDeviceUid = "hdmi";
        scene.Snapshot.LoudnessEnabled = true;
        m.Update(s =>
        {
            s.Scenes.Add(scene);
            s.ActiveScene = scene.Id;
            s.JamRoom.MetronomeBpm = 132;
            s.JamRoom.TimeSignature = TimeSignature.SixEight;
            s.JamRoom.BackingAppId = "spotify.exe";
            s.JamRoom.InputChannel = JamInputChannel.Left;
            s.Recorder.OutputFolder = @"C:\Jams";
            s.SleepTimer.LastCustomMinutes = 75;
            s.AppSettings.SeedColor = "#0b57d0";
            s.AppSettings.TranslucentBackground = true;
        }, flushImmediately: true);
        m.Dispose();

        var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        foreach (var key in new[] { "scenes", "activeScene", "jamRoom", "recorder", "sleepTimer" }) Assert.True(json.ContainsKey(key), key);
        Assert.Equal("sixEight", (string)json["jamRoom"]!["timeSignature"]!);
        Assert.Equal("left", (string)json["jamRoom"]!["inputChannel"]!);

        var m2 = new SettingsManager(path, new ManualClock());
        m2.Load();
        var d = m2.Data;
        var s2 = Assert.Single(d.Scenes);
        Assert.Equal(scene.Id, d.ActiveScene);
        Assert.Equal("Movie", s2.Name);
        Assert.Equal("movie", s2.Icon);
        Assert.Equal("hdmi", s2.AutoApplyOutputDeviceUid);
        Assert.Equal(0.3, s2.Snapshot.Apps["VLC.EXE"].Volume);
        Assert.True(s2.Snapshot.Apps["vlc.exe"].Muted);
        Assert.Equal(BoostLevel.X2, s2.Snapshot.Apps["vlc.exe"].Boost);
        Assert.Equal(0.7, s2.Snapshot.Devices["hdmi"].Volume);
        Assert.True(s2.Snapshot.LoudnessEnabled);
        Assert.Equal(132, d.JamRoom.MetronomeBpm);
        Assert.Equal(TimeSignature.SixEight, d.JamRoom.TimeSignature);
        Assert.Equal("spotify.exe", d.JamRoom.BackingAppId);
        Assert.Equal(@"C:\Jams", d.Recorder.EffectiveOutputFolder);
        Assert.Equal(75, d.SleepTimer.LastCustomMinutes);
        Assert.Equal("#0B57D0", d.AppSettings.SeedColor);
        Assert.True(d.AppSettings.TranslucentBackground);
        m2.Dispose();
    }

    [Fact]
    public void Normalize_ClampsJamRanges_AndRepairsScenes()
    {
        var d = new SettingsData();
        d.JamRoom.MetronomeBpm = 999;
        d.JamRoom.InputGainDb = -100;
        d.JamRoom.TunerA4Hz = 500;
        d.JamRoom.DuckAmountDb = 40;
        d.JamRoom.CountInBars = 9;
        d.JamRoom.ReverbMix = double.NaN;
        var a = new Scene { Id = "same", Name = "  " };
        var b = new Scene { Id = "same", Name = "B" };
        d.Scenes.AddRange(new[] { a, b });
        d.ActiveScene = "missing";
        d.Normalize();
        Assert.Equal(JamRoomSettings.MaxBpm, d.JamRoom.MetronomeBpm);
        Assert.Equal(-24, d.JamRoom.InputGainDb);
        Assert.Equal(466, d.JamRoom.TunerA4Hz);
        Assert.Equal(18, d.JamRoom.DuckAmountDb);
        Assert.Equal(2, d.JamRoom.CountInBars);
        Assert.Equal(0, d.JamRoom.ReverbMix);
        Assert.Equal("Scene", d.Scenes[0].Name);
        Assert.NotEqual(d.Scenes[0].Id, d.Scenes[1].Id);
        Assert.Null(d.ActiveScene);
    }

    [Theory]
    [InlineData("#6750a4", "#6750A4")]
    [InlineData("6750A4", "#6750A4")]
    [InlineData("#fff", "#FFFFFF")]
    [InlineData("", null)]
    [InlineData("#12345", null)]
    [InlineData("#GGGGGG", null)]
    public void SeedColor_Normalization(string input, string? expected)
        => Assert.Equal(expected, AppSettings.NormalizeSeedColor(input));

    [Fact]
    public void JamEngineConfig_FromSettings_MapsSignatureAndClamps()
    {
        var s = new JamRoomSettings { TimeSignature = TimeSignature.SixEight, MetronomeBpm = 10, MonitorLevel = 2, BackingAppId = "x.exe" };
        var c = JamEngineConfig.FromSettings(s);
        Assert.Equal(6, c.BeatsPerBar);
        Assert.Equal(8, c.BeatUnit);
        Assert.Equal(30, c.Bpm);
        Assert.Equal(1f, c.MonitorLevel);
        Assert.Equal("x.exe", c.BackingAppId);
        Assert.Equal(10, c.EqGainsDb.Count);
        Assert.Equal(10, s.MetronomeBpm); // source not mutated
    }
}
