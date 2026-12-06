// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Text.Json.Nodes;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.Tests;

public class SettingsManagerTests
{
    [Fact]
    public void Load_WithoutFile_CreatesDefaultsOnDisk()
    {
        using var dir = new TempDir();
        var m = new SettingsManager(dir.File("settings.json"), new ManualClock());
        m.Load();
        Assert.Equal(SettingsLoadOutcome.CreatedDefaults, m.LoadOutcome);
        Assert.True(File.Exists(m.SettingsPath));
        var root = JsonNode.Parse(File.ReadAllText(m.SettingsPath))!.AsObject();
        Assert.Equal(SettingsData.CurrentVersion, (int)root["version"]!);
        Assert.True((bool)root["appSettings"]!["lockInputDevice"]!);
        Assert.Equal("comfortable", (string)root["appSettings"]!["popupSize"]!);
        Assert.Equal("tahoe", (string)root["appSettings"]!["hudStyle"]!);
        Assert.Equal("normal", (string)root["appSettings"]!["volumeHotkeyStep"]!);
        Assert.Equal(1.0, (double)root["appSettings"]!["defaultNewAppVolume"]!);
    }

    [Fact]
    public void RoundTrip_PreservesEveryV12Key()
    {
        using var dir = new TempDir();
        var path = dir.File("settings.json");
        var m = new SettingsManager(path, new ManualClock());
        m.Load();
        m.Update(s =>
        {
            s.AppVolumes["spotify.exe"] = 0.42;
            s.AppDeviceRouting["spotify.exe"] = Dev.Headphones;
            s.AppMutes["chrome.exe"] = true;
            s.AppBoosts["vlc.exe"] = BoostLevel.X3;
            s.AppEQSettings["vlc.exe"] = EQPreset.Rock.ToSettings();
            s.AppDeviceSelectionMode["discord.exe"] = DeviceSelectionMode.Multi;
            s.AppSelectedDeviceUIDs["discord.exe"] = new List<string> { Dev.Speakers, Dev.Headphones };
            s.LockedInputDeviceUID = Dev.BuiltInMic;
            s.PreferredInputDeviceUID = Dev.UsbMic;
            s.PinnedApps.Add("spotify.exe");
            s.PinnedAppInfo["spotify.exe"] = new PinnedAppInfo { PersistenceIdentifier = "spotify.exe", DisplayName = "Spotify", ExePath = @"C:\Spotify\Spotify.exe" };
            s.IgnoredApps.Add("teams.exe");
            s.IgnoredAppInfo["teams.exe"] = new PinnedAppInfo { PersistenceIdentifier = "teams.exe", DisplayName = "Teams" };
            s.DdcVolumes[Dev.Monitor] = 35;
            s.DdcMuteStates[Dev.Monitor] = true;
            s.DdcSavedVolumes[Dev.Monitor] = 35;
            s.SoftwareDeviceVolumes[Dev.Hdmi] = 0.7;
            s.SoftwareDeviceMuteStates[Dev.Hdmi] = false;
            s.SoftwareDeviceSavedVolumes[Dev.Hdmi] = 0.6;
            s.DeviceVolumeTierOverride[Dev.Hdmi] = VolumeTier.Software;
            s.DeviceIconOverrides[Dev.Headphones] = "headphones";
            s.OutputDevicePriority.AddRange(new[] { Dev.Headphones, Dev.Speakers });
            s.InputDevicePriority.Add(Dev.UsbMic);
            s.HiddenOutputDeviceUIDs.Add(Dev.Hdmi);
            s.HiddenInputDeviceUIDs.Add(Dev.BtMic);
            s.DeviceAutoEQ[Dev.Headphones] = new DeviceAutoEQSetting { ProfileId = "oratory1990/over-ear/Sennheiser HD 650", ProfileName = "Sennheiser HD 650", Source = "oratory1990", Enabled = false };
            s.FavoriteAutoEQProfiles.Add("oratory1990/over-ear/Sennheiser HD 650");
            s.AutoEQPreampEnabled = false;
            s.UserEQPresets.Add(new UserEQPreset("Mine", new float[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }));
            var a = s.AppSettings;
            a.LaunchAtLogin = true;
            a.MenuBarIconStyle = MenuBarIconStyle.Equalizer;
            a.DefaultNewAppVolume = 0.6;
            a.LockInputDevice = false;
            a.ShowDeviceDisconnectAlerts = false;
            a.SetUnifiedLoudnessEnabled(true);
            a.HudStyle = HudStyle.Classic;
            a.MediaKeyControlEnabled = true;
            a.VolumeHotkeyStep = VolumeHotkeyStep.ExtraFine;
            a.CustomShortcuts["togglePopup"] = new KeyBinding(HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x46);
            a.Appearance = AppearanceMode.Dark;
            a.PopupSize = PopupSize.Spacious;
        });
        m.FlushSync();

        var root = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        string[] keys =
        {
            "version", "appVolumes", "appDeviceRouting", "appMutes", "appBoosts", "appEQSettings", "appDeviceSelectionMode",
            "appSelectedDeviceUIDs", "lockedInputDeviceUID", "preferredInputDeviceUID", "pinnedApps", "pinnedAppInfo",
            "ignoredApps", "ignoredAppInfo", "ddcVolumes", "ddcMuteStates", "ddcSavedVolumes", "softwareDeviceVolumes",
            "softwareDeviceMuteStates", "softwareDeviceSavedVolumes", "deviceVolumeTierOverride", "deviceIconOverrides",
            "outputDevicePriority", "inputDevicePriority", "hiddenOutputDeviceUIDs", "hiddenInputDeviceUIDs", "deviceAutoEQ",
            "favoriteAutoEQProfiles", "autoEQPreampEnabled", "userEQPresets", "appSettings",
        };
        foreach (var k in keys) Assert.True(root.ContainsKey(k), "missing key " + k);
        string[] appKeys =
        {
            "launchAtLogin", "menuBarIconStyle", "defaultNewAppVolume", "lockInputDevice", "showDeviceDisconnectAlerts",
            "loudnessCompensationEnabled", "loudnessEqualizationEnabled", "hudStyle", "mediaKeyControlEnabled",
            "volumeHotkeyStep", "customShortcuts", "appearance", "popupSize",
        };
        foreach (var k in appKeys) Assert.True(root["appSettings"]!.AsObject().ContainsKey(k), "missing appSettings key " + k);
        Assert.Equal(3, (int)root["appBoosts"]!["vlc.exe"]!);
        Assert.Equal("multi", (string)root["appDeviceSelectionMode"]!["discord.exe"]!);
        Assert.Equal("software", (string)root["deviceVolumeTierOverride"]![Dev.Hdmi]!);
        Assert.Equal("extraFine", (string)root["appSettings"]!["volumeHotkeyStep"]!);

        var m2 = new SettingsManager(path, new ManualClock());
        m2.Load();
        Assert.Equal(SettingsLoadOutcome.Loaded, m2.LoadOutcome);
        var d = m2.Data;
        Assert.Equal(0.42, d.AppVolumes["SPOTIFY.EXE"], 9);
        Assert.Equal(BoostLevel.X3, d.AppBoosts["vlc.exe"]);
        Assert.Equal(EQPreset.Rock, d.AppEQSettings["vlc.exe"].MatchingPreset());
        Assert.Equal(DeviceSelectionMode.Multi, d.AppDeviceSelectionMode["discord.exe"]);
        Assert.Equal(2, d.AppSelectedDeviceUIDs["discord.exe"].Count);
        Assert.Equal(Dev.UsbMic, d.PreferredInputDeviceUID);
        Assert.Equal(@"C:\Spotify\Spotify.exe", d.PinnedAppInfo["spotify.exe"].ExePath);
        Assert.Equal(35, d.DdcSavedVolumes[Dev.Monitor]);
        Assert.Equal(VolumeTier.Software, d.DeviceVolumeTierOverride[Dev.Hdmi]);
        Assert.False(d.DeviceAutoEQ[Dev.Headphones].Enabled);
        Assert.False(d.AutoEQPreampEnabled);
        Assert.Equal("Mine", d.UserEQPresets.Single().Name);
        Assert.Equal(VolumeHotkeyStep.ExtraFine, d.AppSettings.VolumeHotkeyStep);
        Assert.Equal(new KeyBinding(HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x46), d.AppSettings.CustomShortcuts["togglePopup"]);
        Assert.Equal(PopupSize.Spacious, d.AppSettings.PopupSize);
        Assert.True(d.AppSettings.LoudnessCompensationEnabled && d.AppSettings.LoudnessEqualizationEnabled);
        m.Dispose();
        m2.Dispose();
    }

    [Fact]
    public void Debounce_WritesOnce_300msAfterLastUpdate()
    {
        using var dir = new TempDir();
        var clock = new ManualClock();
        var m = new SettingsManager(dir.File("settings.json"), clock);
        m.Load();
        DateTime stamp0 = File.GetLastWriteTimeUtc(m.SettingsPath);
        string initial = File.ReadAllText(m.SettingsPath);

        m.Update(s => s.AppVolumes["a.exe"] = 0.1);
        clock.Advance(TimeSpan.FromMilliseconds(200));
        m.Update(s => s.AppVolumes["a.exe"] = 0.2);
        clock.Advance(TimeSpan.FromMilliseconds(299));
        Assert.Equal(initial, File.ReadAllText(m.SettingsPath));
        Assert.True(m.IsDirty);

        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.False(m.IsDirty);
        Assert.Contains("\"a.exe\": 0.2", File.ReadAllText(m.SettingsPath));
        Assert.Equal(TimeSpan.FromMilliseconds(300), SettingsManager.DebounceInterval);
        Assert.True(File.GetLastWriteTimeUtc(m.SettingsPath) >= stamp0);
        m.Dispose();
    }

    [Fact]
    public void FlushSync_WritesImmediately_Atomically()
    {
        using var dir = new TempDir();
        var clock = new ManualClock();
        var m = new SettingsManager(dir.File("settings.json"), clock);
        m.Load();
        m.Update(s => s.AppMutes["spotify.exe"] = true, flushImmediately: true);
        Assert.Contains("\"spotify.exe\": true", File.ReadAllText(m.SettingsPath));
        Assert.False(File.Exists(m.TempPath));
        Assert.True(File.Exists(m.BackupPath), "File.Replace keeps the previous file as settings.json.bak");
        Assert.Equal(0, clock.PendingCount);
        m.Dispose();
    }

    [Fact]
    public void CorruptFile_FallsBackToBackup()
    {
        using var dir = new TempDir();
        var path = dir.File("settings.json");
        var m = new SettingsManager(path, new ManualClock());
        m.Load();
        m.Update(s => s.AppVolumes["keep.exe"] = 0.3, flushImmediately: true);
        m.Update(s => s.AppVolumes["keep.exe"] = 0.4, flushImmediately: true); // .bak now holds 0.3
        m.Dispose();
        File.WriteAllText(path, "{ this is not json");

        var m2 = new SettingsManager(path, new ManualClock());
        m2.Load();
        Assert.Equal(SettingsLoadOutcome.RecoveredFromBackup, m2.LoadOutcome);
        Assert.Equal(0.3, m2.Data.AppVolumes["keep.exe"], 9);
        Assert.NotNull(m2.CorruptFileBackupPath);
        Assert.True(File.Exists(m2.CorruptFileBackupPath));
        m2.Dispose();
    }

    [Fact]
    public void CorruptFile_WithoutBackup_UsesDefaults()
    {
        using var dir = new TempDir();
        var path = dir.File("settings.json");
        File.WriteAllText(path, "[1,2,3]");
        var m = new SettingsManager(path, new ManualClock());
        m.Load();
        Assert.Equal(SettingsLoadOutcome.RecoveredWithDefaults, m.LoadOutcome);
        Assert.Empty(m.Data.AppVolumes);
        Assert.Equal(SettingsData.CurrentVersion, (int)JsonNode.Parse(File.ReadAllText(path))!["version"]!);
        m.Dispose();
    }

    [Fact]
    public void NormalizesOutOfRangeValues_AndPreservesUnknownKeys()
    {
        using var dir = new TempDir();
        var path = dir.File("settings.json");
        File.WriteAllText(path, """
        {
          "version": 12,
          "appVolumes": { "a.exe": 3.5, "b.exe": -1 },
          "ddcVolumes": { "m": 250 },
          "outputDevicePriority": ["x", "X", "", "y"],
          "appSettings": { "defaultNewAppVolume": 0.01, "customShortcuts": { "bogus": { "modifiers": "control", "virtualKey": 70 } }, "futureFlag": true },
          "someFutureKey": { "nested": 1 }
        }
        """);
        var m = new SettingsManager(path, new ManualClock());
        m.Load();
        Assert.Equal(1.0, m.Data.AppVolumes["a.exe"]);
        Assert.Equal(0.0, m.Data.AppVolumes["b.exe"]);
        Assert.Equal(100, m.Data.DdcVolumes["m"]);
        Assert.Equal(new[] { "x", "y" }, m.Data.OutputDevicePriority);
        Assert.Equal(0.1, m.Data.AppSettings.DefaultNewAppVolume, 9);
        Assert.Empty(m.Data.AppSettings.CustomShortcuts);
        m.Update(s => s.AppMutes["a.exe"] = true, flushImmediately: true);
        var root = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        Assert.True(root.ContainsKey("someFutureKey"));
        Assert.True((bool)root["appSettings"]!["futureFlag"]!);
        m.Dispose();
    }

    [Fact]
    public void ResetToDefaults_RaisesDataReplaced()
    {
        using var dir = new TempDir();
        var m = new SettingsManager(dir.File("settings.json"), new ManualClock());
        m.Load();
        m.Update(s => s.AppVolumes["a.exe"] = 0.2);
        int replaced = 0;
        m.DataReplaced += (_, _) => replaced++;
        m.ResetToDefaults();
        Assert.Equal(1, replaced);
        Assert.Empty(m.Data.AppVolumes);
        Assert.DoesNotContain("a.exe", File.ReadAllText(m.SettingsPath));
        m.Dispose();
    }
}

public class SettingsMigrationTests
{
    [Fact]
    public void V10_MigratesToCurrent()
    {
        const string v10 = """
        {
          "version": 10,
          "appVolumes": { "Spotify.exe": 1.8, "chrome.exe": 0.5 },
          "appDeviceRouting": { "chrome.exe": "dev-1" },
          "pinnedApps": ["spotify.exe"],
          "appEQSettings": { "chrome.exe": [1, 2, 3, 4, 5, 6, 7, 8, 9, 10] },
          "appSettings": { "volumeHotkeyStep": 12.5, "loudnessCompensationEnabled": true }
        }
        """;
        var d = SettingsManager.Deserialize(v10, out int from);
        Assert.Equal(10, from);
        Assert.Equal(SettingsData.CurrentVersion, d.Version);
        Assert.Equal(1.0, d.AppVolumes["spotify.exe"]);
        Assert.Equal(BoostLevel.X2, d.AppBoosts["spotify.exe"]);
        Assert.Equal(0.5, d.AppVolumes["chrome.exe"]);
        Assert.False(d.AppBoosts.ContainsKey("chrome.exe"));
        Assert.Equal(DeviceSelectionMode.Single, d.AppDeviceSelectionMode["chrome.exe"]);
        Assert.Equal("Spotify", d.PinnedAppInfo["spotify.exe"].DisplayName);
        Assert.Equal(VolumeHotkeyStep.Coarse, d.AppSettings.VolumeHotkeyStep);
        Assert.Equal(10f, d.AppEQSettings["chrome.exe"].BandGains[9]);
        Assert.True(d.AppEQSettings["chrome.exe"].IsEnabled);
        Assert.True(d.AppSettings.LoudnessEqualizationEnabled); // unified loudness (v11 → v12)
    }

    [Fact]
    public void V11_MigratesToCurrent()
    {
        const string v11 = """
        {
          "version": 11,
          "appBoosts": { "spotify.exe": 1.5, "vlc.exe": 3.2, "x.exe": 1.0 },
          "ddcVolumes": { "mon": 40 },
          "ddcMuteStates": { "mon": true },
          "ignoredApps": ["discord.exe"],
          "deviceAutoEQ": { "hp": "oratory1990/over-ear/Sennheiser HD 650" },
          "appEQSettings": { "vlc.exe": { "gains": [0, 0, 0, 0, 0, 0, 0, 0, 0, 3], "enabled": false } },
          "userEQPresets": [ { "id": "p1", "name": "Old", "gains": [1, 1, 1, 1, 1, 1, 1, 1, 1, 1] } ],
          "appSettings": { "loudnessCompensationEnabled": true }
        }
        """;
        var d = SettingsManager.Deserialize(v11, out int from);
        Assert.Equal(11, from);
        Assert.Equal(BoostLevel.X2, d.AppBoosts["spotify.exe"]);
        Assert.Equal(BoostLevel.X3, d.AppBoosts["vlc.exe"]);
        Assert.Equal(BoostLevel.X1, d.AppBoosts["x.exe"]);
        Assert.Equal(40, d.DdcSavedVolumes["mon"]);
        Assert.Equal("Discord", d.IgnoredAppInfo["discord.exe"].DisplayName);
        Assert.Equal("oratory1990/over-ear/Sennheiser HD 650", d.DeviceAutoEQ["hp"].ProfileId);
        Assert.True(d.DeviceAutoEQ["hp"].Enabled);
        Assert.False(d.AppEQSettings["vlc.exe"].IsEnabled);
        Assert.Equal(3f, d.AppEQSettings["vlc.exe"].BandGains[9]);
        Assert.Equal(1f, d.UserEQPresets.Single().BandGains[0]);
        Assert.True(d.AppSettings.LoudnessCompensationEnabled);
        Assert.True(d.AppSettings.LoudnessEqualizationEnabled);
        Assert.NotNull(d.SoftwareDeviceVolumes);
    }

    [Fact]
    public void MissingVersion_TreatedAsV10_AndFileIsRewritten()
    {
        using var dir = new TempDir();
        var path = dir.File("settings.json");
        File.WriteAllText(path, """{ "appVolumes": { "a.exe": 2.6 } }""");
        var m = new SettingsManager(path, new ManualClock());
        m.Load();
        Assert.Equal(SettingsLoadOutcome.Migrated, m.LoadOutcome);
        Assert.Equal(10, m.LoadedFromVersion);
        Assert.Equal(BoostLevel.X3, m.Data.AppBoosts["a.exe"]);
        var root = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.Equal(SettingsData.CurrentVersion, (int)root["version"]!);
        m.Dispose();
    }
}
