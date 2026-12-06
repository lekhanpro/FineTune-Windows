// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Text.Json;
using System.Text.Json.Nodes;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.Tests.Core;

/// <summary>v13 models (scenes, jam, recorder, sleep timer, appearance) and the v12→v13 migrator edge cases.</summary>
public class V13ModelTests
{
    // ---------------------------------------------------------------- appearance

    [Fact]
    public void Appearance_Defaults_FollowSystemAndAccent()
    {
        var a = AppearanceSettings.Default;
        Assert.Equal(AppearanceMode.System, a.Mode);
        Assert.Null(a.SeedColor);
        Assert.True(a.UsesWindowsAccent);
        Assert.False(a.TranslucentBackground);
        Assert.Null(a.SelectedSwatch);
        Assert.Equal(0x0078D4u, a.ResolveSeed(0x0078D4));
        Assert.Equal(0x6750A4u, a.ResolveSeed(null));
    }

    [Fact]
    public void Appearance_SeedIsNormalized_AndMatchesSwatch()
    {
        var a = new AppearanceSettings { SeedColor = "0b57d0" };
        Assert.Equal("#0B57D0", a.SeedColor);
        Assert.Equal(0x0B57D0u, a.SeedColorRgb);
        Assert.Equal("Blue", a.SelectedSwatch?.Name);
        Assert.Equal(0x0B57D0u, a.ResolveSeed(0x123456));

        Assert.Null(new AppearanceSettings { SeedColor = "not a color" }.SeedColor);
        Assert.Null(new AppearanceSettings { SeedColor = "#123456" }.SelectedSwatch);
    }

    [Fact]
    public void Appearance_Swatches_MatchAppSettingsSwatches()
    {
        Assert.Equal(AppSettings.SeedColorSwatches, AppearanceSettings.Swatches.Select(s => s.Hex));
        Assert.Equal(6, AppearanceSettings.Swatches.Count);
        Assert.All(AppearanceSettings.Swatches, s => Assert.Equal(s.Hex, AppearanceSettings.ToHex(s.Rgb)));
    }

    [Theory]
    [InlineData(AppearanceMode.System, true, true)]
    [InlineData(AppearanceMode.System, false, false)]
    [InlineData(AppearanceMode.Dark, false, true)]
    [InlineData(AppearanceMode.Light, true, false)]
    public void Appearance_IsDark(AppearanceMode mode, bool systemDark, bool expected)
        => Assert.Equal(expected, new AppearanceSettings { Mode = mode }.IsDark(systemDark));

    [Fact]
    public void Appearance_RoundTripsThroughAppSettings()
    {
        var app = new AppSettings();
        var a = new AppearanceSettings { Mode = AppearanceMode.Dark, SeedColor = "#146c2e", TranslucentBackground = true };
        a.ApplyTo(app);
        Assert.Equal(AppearanceMode.Dark, app.Appearance);
        Assert.Equal("#146C2E", app.SeedColor);
        Assert.True(app.TranslucentBackground);
        Assert.Equal(a, AppearanceSettings.From(app));
        Assert.Equal("#ABCDEF", AppearanceSettings.ToHex(0xFFABCDEF));
    }

    // ---------------------------------------------------------------- recorder / sleep timer

    [Fact]
    public void Recorder_DefaultFolder_IsMusicFineTuneJams()
    {
        string expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Music", "FineTune Jams");
        Assert.Equal(expected, RecorderSettings.DefaultOutputFolder);
        var r = new RecorderSettings { OutputFolder = "  " };
        r.Normalize();
        Assert.Null(r.OutputFolder);
        Assert.Equal(expected, r.EffectiveOutputFolder);
        r.OutputFolder = @"E:\Jams";
        Assert.Equal(@"E:\Jams", r.EffectiveOutputFolder);
        Assert.Equal(expected, new SettingsData().Recorder.EffectiveOutputFolder);
    }

    [Fact]
    public void SleepTimer_Defaults_AndClamping()
    {
        var s = new SleepTimerSettings();
        Assert.Equal(30, s.DefaultMinutes);
        Assert.Equal(20, s.LastCustomMinutes);
        Assert.Equal(60, s.FadeSeconds);
        Assert.True(s.MuteOnExpiry);
        s.DefaultMinutes = 0;
        s.LastCustomMinutes = 100000;
        s.FadeSeconds = 1;
        s.Normalize();
        Assert.Equal(SleepTimerSettings.MinMinutes, s.DefaultMinutes);
        Assert.Equal(SleepTimerSettings.MaxMinutes, s.LastCustomMinutes);
        Assert.Equal(5, s.FadeSeconds);
    }

    [Fact]
    public void SleepTimerState_LabelsAndProgress()
    {
        Assert.False(SleepTimerState.Inactive.IsActive);
        Assert.Equal(0, SleepTimerState.Inactive.Progress);
        Assert.Equal(1.0, SleepTimerState.Inactive.FadeGain);

        var s = new SleepTimerState { IsActive = true, Duration = TimeSpan.FromMinutes(30), Remaining = TimeSpan.FromSeconds(1799.2) };
        Assert.Equal("30:00", s.RemainingLabel);
        Assert.InRange(s.Progress, 0, 0.001);
        Assert.Equal("1:05:00", (s with { Duration = TimeSpan.FromMinutes(90), Remaining = TimeSpan.FromMinutes(65) }).RemainingLabel);
        Assert.Equal("0:00", (s with { Remaining = TimeSpan.FromSeconds(-3) }).RemainingLabel);
        Assert.Equal(0.5, (s with { Remaining = TimeSpan.FromMinutes(15) }).Progress, 6);
    }

    [Fact]
    public void RecordingStatus_ActiveAndBytes()
    {
        var st = new RecordingStatus { State = RecordingState.CountIn, Channels = 2, FramesWritten = 0 };
        Assert.True(st.IsActive);
        Assert.Equal(44, st.BytesWritten);
        Assert.False((st with { State = RecordingState.Stopped }).IsActive);
        Assert.Equal(48000L * 2 * 4 + 44, (st with { State = RecordingState.Recording, FramesWritten = 48000 }).BytesWritten);
        Assert.Equal(RecordingSource.JamInput, RecordingSourceExtensions.FromJam(JamRecordSource.Input));
        Assert.Equal(RecordingSource.JamBacking, RecordingSourceExtensions.FromJam(JamRecordSource.Backing));
        Assert.Equal(RecordingSource.JamMix, RecordingSourceExtensions.FromJam(JamRecordSource.Mix));
        Assert.False(RecordingSource.App.IsJam());
        Assert.True(RecordingSource.JamMix.IsJam());
    }

    [Fact]
    public void RecordingInfo_DerivesNames()
    {
        var info = new RecordingInfo { FilePath = Path.Combine("C:", "Jams", "FineTune Jam 2026-12-06 21-05-33.wav") };
        Assert.Equal("FineTune Jam 2026-12-06 21-05-33.wav", info.FileName);
        Assert.Equal("FineTune Jam 2026-12-06 21-05-33", info.Title);
        var req = new RecordingRequest(RecordingSource.JamMix, null, "x.wav") { CountInBars = 2 };
        Assert.Equal(2, req.CountInBars);
    }

    // ---------------------------------------------------------------- jam / tuner

    [Fact]
    public void Enums_MatchNativeNumbering()
    {
        Assert.Equal(0, (int)JamInputChannel.Left);
        Assert.Equal(1, (int)JamInputChannel.Right);
        Assert.Equal(2, (int)JamInputChannel.Stereo);
        Assert.Equal(3, (int)JamInputChannel.MonoSum);
        Assert.Equal(3, (int)RecordingSource.App);
        Assert.Equal(3, (int)RecordingState.Failed);
        Assert.Equal(new[] { JamRoomState.Idle, JamRoomState.Starting, JamRoomState.Live, JamRoomState.Recording, JamRoomState.Error },
            Enum.GetValues<JamRoomState>());
    }

    [Theory]
    [InlineData(TimeSignature.TwoFour, 2, 4, "2/4")]
    [InlineData(TimeSignature.ThreeFour, 3, 4, "3/4")]
    [InlineData(TimeSignature.FourFour, 4, 4, "4/4")]
    [InlineData(TimeSignature.SixEight, 6, 8, "6/8")]
    public void TimeSignature_Mapping(TimeSignature ts, int beats, int unit, string label)
    {
        Assert.Equal(beats, ts.BeatsPerBar());
        Assert.Equal(unit, ts.BeatUnit());
        Assert.Equal(label, ts.Label());
    }

    [Theory]
    [InlineData(440.0, 440.0, 69, 0.0, "A4")]
    [InlineData(82.4069, 440.0, 40, 0.0, "E2")]
    [InlineData(329.6276, 440.0, 64, 0.0, "E4")]
    [InlineData(445.0, 440.0, 69, 19.56, "A4")]
    [InlineData(432.0, 432.0, 69, 0.0, "A4")]
    [InlineData(277.1826, 440.0, 61, 0.0, "C♯4")]
    public void TunerMath_FromFrequency(double hz, double a4, int note, double cents, string label)
    {
        var (n, c) = TunerMath.FromFrequency(hz, a4);
        Assert.Equal(note, n);
        Assert.Equal(cents, c, 1);
        Assert.Equal(label, TunerMath.NoteLabel(n));
        Assert.Equal(hz, TunerMath.Frequency(n, a4) * Math.Pow(2, c / 1200), 2);
    }

    [Fact]
    public void TunerMath_EdgeCases()
    {
        Assert.Equal((-1, 0.0), TunerMath.FromFrequency(0));
        Assert.Equal((-1, 0.0), TunerMath.FromFrequency(double.NaN));
        Assert.Equal(string.Empty, TunerMath.NoteLabel(-1));
        Assert.True(TunerMath.IsInTune(-5));
        Assert.False(TunerMath.IsInTune(5.1));
    }

    [Fact]
    public void JamStatus_Stopped_AndHasPitch()
    {
        var s = JamStatus.Stopped;
        Assert.False(s.IsRunning);
        Assert.Equal(-1, s.BeatIndex);
        Assert.Equal(-1, s.BeatInBar(TimeSignature.FourFour));
        Assert.False(s.HasPitch);
        var p = s with { TunerNote = 45, TunerHz = 110f, TunerConfidence = 0.9f, BeatIndex = 7, MetronomeBeat = -1 };
        Assert.True(p.HasPitch);
        Assert.Equal(1, p.BeatInBar(TimeSignature.ThreeFour));
        Assert.False((p with { TunerConfidence = 0.2f }).HasPitch);
    }

    [Fact]
    public void JamRoomSettings_JsonRoundTrip_PreservesUnknownKeys()
    {
        var s = new JamRoomSettings { MetronomeBpm = 132, TimeSignature = TimeSignature.SixEight, InputChannel = JamInputChannel.Right, BackingAppId = "spotify.exe" };
        string json = JsonSerializer.Serialize(s, FineTuneJson.Options);
        var node = JsonNode.Parse(json)!.AsObject();
        node["futureKey"] = 7;
        var back = JsonSerializer.Deserialize<JamRoomSettings>(node.ToJsonString(), FineTuneJson.Options)!;
        Assert.Equal(132, back.MetronomeBpm);
        Assert.Equal(TimeSignature.SixEight, back.TimeSignature);
        Assert.Equal(JamInputChannel.Right, back.InputChannel);
        Assert.Equal("spotify.exe", back.BackingAppId);
        Assert.NotNull(back.ExtensionData);
        Assert.True(back.ExtensionData!.ContainsKey("futureKey"));
        var clone = back.Clone();
        clone.EQ = clone.EQ.Clone();
        Assert.NotSame(back.ExtensionData, clone.ExtensionData);
    }

    [Fact]
    public void JamEngineConfig_DefaultsMatchSettingsDefaults()
    {
        var fromDefaults = JamEngineConfig.FromSettings(new JamRoomSettings());
        var plain = new JamEngineConfig();
        Assert.Equal(plain.InputChannel, fromDefaults.InputChannel);
        Assert.Equal(plain.GateThresholdDb, fromDefaults.GateThresholdDb);
        Assert.Equal(plain.MonitorLevel, fromDefaults.MonitorLevel);
        Assert.Equal(plain.BackingLevel, fromDefaults.BackingLevel);
        Assert.Equal(plain.DuckAmountDb, fromDefaults.DuckAmountDb);
        Assert.Equal(plain.Bpm, fromDefaults.Bpm);
        Assert.Equal(plain.BeatsPerBar, fromDefaults.BeatsPerBar);
        Assert.Equal(plain.TunerA4Hz, fromDefaults.TunerA4Hz);
        Assert.False(fromDefaults.ReverbEnabled);
        Assert.Equal(EQSettings.BandCount, fromDefaults.EqGainsDb.Count);
    }

    // ---------------------------------------------------------------- scenes

    [Fact]
    public void Scene_Normalize_FillsIdNameIcon_AndCloneIsDeep()
    {
        var scene = new Scene { Id = "", Name = "  ", Icon = "" };
        scene.Normalize();
        Assert.False(string.IsNullOrWhiteSpace(scene.Id));
        Assert.False(string.IsNullOrWhiteSpace(scene.Name));
        Assert.Equal(Scene.DefaultIcon, scene.Icon);
        Assert.Contains(Scene.DefaultIcon, Scene.SuggestedIcons);

        scene.Snapshot.Apps["spotify.exe"] = new SceneAppState { Volume = 0.4, Muted = true };
        var clone = scene.Clone();
        clone.Snapshot.Apps["spotify.exe"].Volume = 0.9;
        Assert.Equal(0.4, scene.Snapshot.Apps["spotify.exe"].Volume);
    }

    // ---------------------------------------------------------------- migrator

    [Fact]
    public void Migrator_V12_NonObjectSections_AreReplaced()
    {
        var root = JsonNode.Parse("""
            { "version": 12, "jamRoom": 5, "recorder": "x", "sleepTimer": [1], "scenes": {"a":1}, "activeScene": 3,
              "appSettings": { "seedColor": 123 } }
            """)!.AsObject();
        Assert.Equal(12, SettingsMigrator.Migrate(root));
        Assert.Equal(13, (int)root["version"]!);
        Assert.IsType<JsonObject>(root["jamRoom"]);
        Assert.IsType<JsonObject>(root["recorder"]);
        Assert.IsType<JsonObject>(root["sleepTimer"]);
        Assert.IsType<JsonArray>(root["scenes"]);
        Assert.False(root.ContainsKey("activeScene"));
        var app = root["appSettings"]!.AsObject();
        Assert.False(app.ContainsKey("seedColor"));
        Assert.False((bool)app["translucentBackground"]!);
    }

    [Fact]
    public void Migrator_V12_KeepsExistingTranslucentFlag_AndNormalizesSeed()
    {
        var root = JsonNode.Parse("""{ "version": 12, "appSettings": { "translucentBackground": true, "seedColor": "#abc" } }""")!.AsObject();
        SettingsMigrator.Migrate(root);
        var app = root["appSettings"]!.AsObject();
        Assert.True((bool)app["translucentBackground"]!);
        Assert.Equal("#AABBCC", (string)app["seedColor"]!);
    }

    [Fact]
    public void Migrator_V13_IsNotRemigrated()
    {
        var root = JsonNode.Parse("""{ "version": 13, "scenes": [], "jamRoom": { "metronomeBpm": 90 } }""")!.AsObject();
        Assert.Equal(13, SettingsMigrator.Migrate(root));
        Assert.Equal(90, (int)root["jamRoom"]!["metronomeBpm"]!);
    }

    [Fact]
    public void Deserialize_V12File_YieldsTypedV13Defaults()
    {
        var d = SettingsManager.Deserialize("""{ "version": 12, "appVolumes": { "spotify.exe": 0.5 } }""", out int from);
        Assert.Equal(12, from);
        Assert.Equal(SettingsData.CurrentVersion, d.Version);
        Assert.Empty(d.Scenes);
        Assert.Null(d.ActiveScene);
        Assert.Equal(100, d.JamRoom.MetronomeBpm);
        Assert.True(d.JamRoom.MonitorEnabled);
        Assert.Null(d.Recorder.OutputFolder);
        Assert.Equal(30, d.SleepTimer.DefaultMinutes);
        Assert.Null(d.AppSettings.SeedColor);
        Assert.False(d.AppSettings.TranslucentBackground);
        Assert.Equal(AppearanceSettings.Default, AppearanceSettings.From(d.AppSettings));
    }
}
