// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;
using FineTune.Services;

namespace FineTune.Tests;

public class SceneManagerTests
{
    private static CoordinatorHarness StartedHarness()
    {
        var h = new CoordinatorHarness();
        h.Engine.SeedDevice(Dev.Output(Dev.Speakers, "Speakers", isDefault: true), 0.5f);
        h.Engine.SeedDevice(Dev.Output(Dev.Headphones, "Headphones", DeviceTransport.Usb), 0.4f);
        h.Engine.SeedDevice(Dev.Input(Dev.BuiltInMic, "Mic", isDefault: true));
        h.Engine.SeedSession(Dev.Session("spotify.exe", 100, name: "Spotify"));
        h.Engine.SeedSession(Dev.Session("chrome.exe", 200, name: "Chrome"));
        h.Start();
        return h;
    }

    [Fact]
    public void Capture_RecordsAppsDevicesDefaultsAndLoudness()
    {
        using var h = StartedHarness();
        var c = h.Coordinator;
        c.SetAppVolume("spotify.exe", 0.3);
        c.SetAppMuted("chrome.exe", true);
        c.SetAppBoost("spotify.exe", BoostLevel.X3);
        c.SetAppEQBand("spotify.exe", 2, 6f);
        c.SetAppOutputDevice("chrome.exe", Dev.Headphones);
        c.SetLoudnessEnabled(true);
        c.SetAppVolume("pinned-only.exe", 0.2); // configured, not running

        using var scenes = new SceneManager(c, h.Clock);
        var snap = scenes.CaptureSnapshot();

        Assert.Equal(0.3, snap.Apps["spotify.exe"].Volume, 6);
        Assert.Equal(BoostLevel.X3, snap.Apps["spotify.exe"].Boost);
        Assert.Equal(6f, snap.Apps["spotify.exe"].EQ.BandGains[2]);
        Assert.True(snap.Apps["chrome.exe"].Muted);
        Assert.Equal(Dev.Headphones, snap.Apps["chrome.exe"].DeviceUid, ignoreCase: true);
        Assert.Null(snap.Apps["spotify.exe"].DeviceUid);
        Assert.Equal(0.2, snap.Apps["pinned-only.exe"].Volume, 6);
        Assert.Equal(Dev.Speakers, snap.DefaultOutputDeviceUid, ignoreCase: true);
        Assert.Equal(Dev.BuiltInMic, snap.DefaultInputDeviceUid, ignoreCase: true);
        Assert.Equal(0.5, snap.Devices[Dev.Speakers].Volume, 3);
        Assert.Equal(0.4, snap.Devices[Dev.Headphones].Volume, 3);
        Assert.True(snap.LoudnessEnabled);
    }

    [Fact]
    public void SaveAndApply_RestoresMixImmediately_WhenNotAnimated()
    {
        using var h = StartedHarness();
        var c = h.Coordinator;
        c.SetAppVolume("spotify.exe", 0.25);
        c.SetAppBoost("spotify.exe", BoostLevel.X2);
        c.SetAppOutputDevice("chrome.exe", Dev.Headphones);
        using var scenes = new SceneManager(c, h.Clock);
        var saved = scenes.SaveScene("Focus", "work");
        Assert.Equal(saved.Id, scenes.ActiveSceneId);
        Assert.Single(h.Settings.Data.Scenes);
        Assert.Equal(saved.Id, h.Settings.Data.ActiveScene);

        // Change everything.
        c.SetAppVolume("spotify.exe", 0.9);
        c.SetAppBoost("spotify.exe", BoostLevel.X1);
        c.SetAppMuted("spotify.exe", true);
        c.SetAppOutputDevice("chrome.exe", null);
        c.SetDefaultDevice(Dev.Headphones, DataFlow.Render);
        c.SetDeviceVolume(Dev.Speakers, 0.1);
        c.SetLoudnessEnabled(true);
        scenes.ClearActiveScene();

        SceneAppliedEventArgs? applied = null;
        scenes.SceneApplied += (_, e) => applied = e;
        Assert.True(scenes.ApplyScene("focus", animate: false));

        Assert.Equal(0.25, c.GetAppVolumeState("spotify.exe").Volume, 6);
        Assert.False(c.GetAppVolumeState("spotify.exe").Muted);
        Assert.Equal(BoostLevel.X2, c.GetApp("spotify.exe")!.Boost);
        Assert.Equal(Dev.Headphones, c.GetApp("chrome.exe")!.RoutedDeviceUid, ignoreCase: true);
        Assert.Equal(Dev.Speakers, c.DefaultOutputDeviceUid, ignoreCase: true);
        Assert.Equal(0.5, c.FindDevice(Dev.Speakers)!.Volume, 3);
        Assert.False(c.IsLoudnessEnabled);
        Assert.Equal(saved.Id, scenes.ActiveSceneId);
        Assert.NotNull(applied);
        Assert.False(applied!.IsAutomatic);
        Assert.False(scenes.IsApplying);
    }

    [Fact]
    public void Apply_RampsVolumesSmoothly_AndMutesAtEnd()
    {
        using var h = StartedHarness();
        var c = h.Coordinator;
        c.SetAppVolume("spotify.exe", 0.2);
        c.SetAppMuted("chrome.exe", true);
        using var scenes = new SceneManager(c, h.Clock) { RampDuration = TimeSpan.FromMilliseconds(400) };
        scenes.SaveScene("Quiet");

        c.SetAppVolume("spotify.exe", 1.0);
        c.SetAppMuted("chrome.exe", false);

        scenes.ApplyScene("Quiet");
        Assert.True(scenes.IsApplying);
        Assert.Equal(1.0, c.GetAppVolumeState("spotify.exe").Volume, 6);   // t = 0
        Assert.False(c.GetAppVolumeState("chrome.exe").Muted);            // mutes only at ramp end

        h.Clock.Advance(TimeSpan.FromMilliseconds(210));
        double mid = c.GetAppVolumeState("spotify.exe").Volume;
        Assert.InRange(mid, 0.45, 0.75);                                   // about half way

        h.Clock.Advance(TimeSpan.FromMilliseconds(300));
        Assert.False(scenes.IsApplying);
        Assert.Equal(0.2, c.GetAppVolumeState("spotify.exe").Volume, 6);
        Assert.True(c.GetAppVolumeState("chrome.exe").Muted);
        h.Clock.Advance(1.0);                  // flush the settings debounce; the ramp ticker must be gone
        Assert.Equal(0, h.Clock.PendingCount);
    }

    [Fact]
    public void AutoApply_WhenOutputBecomesDefault()
    {
        using var h = StartedHarness();
        var c = h.Coordinator;
        c.SetAppVolume("spotify.exe", 0.35);
        using var scenes = new SceneManager(c, h.Clock);
        // Captured while Speakers is default: an automatic apply must not move the default back to Speakers.
        var scene = scenes.SaveScene("Headphones mix", autoApplyOutputDeviceUid: Dev.Headphones);
        c.SetAppVolume("spotify.exe", 0.9);
        scenes.ClearActiveScene();

        SceneAppliedEventArgs? applied = null;
        scenes.SceneApplied += (_, e) => applied = e;
        c.SetDefaultDevice(Dev.Headphones, DataFlow.Render);
        h.Clock.Advance(1.0);

        Assert.NotNull(applied);
        Assert.True(applied!.IsAutomatic);
        Assert.Equal(scene.Id, scenes.ActiveSceneId);
        Assert.Equal(0.35, c.GetAppVolumeState("spotify.exe").Volume, 6);
        Assert.Equal(Dev.Headphones, c.DefaultOutputDeviceUid, ignoreCase: true);
    }

    [Fact]
    public void AutoApply_Disabled_DoesNothing()
    {
        using var h = StartedHarness();
        using var scenes = new SceneManager(h.Coordinator, h.Clock) { AutoApplyEnabled = false };
        scenes.SaveScene("HP", autoApplyOutputDeviceUid: Dev.Headphones);
        scenes.ClearActiveScene();
        int applied = 0;
        scenes.SceneApplied += (_, _) => applied++;
        h.Coordinator.SetDefaultDevice(Dev.Headphones, DataFlow.Render);
        Assert.Equal(0, applied);
    }

    [Fact]
    public void Crud_RenameIconAutoDeviceMoveDelete_Persist()
    {
        using var h = StartedHarness();
        using var scenes = new SceneManager(h.Coordinator, h.Clock);
        var a = scenes.SaveScene("A");
        var b = scenes.SaveScene("B");
        var again = scenes.SaveScene("a"); // same name → overwrite, not a third scene
        Assert.Equal(a.Id, again.Id);
        Assert.Equal(2, scenes.Scenes.Count);

        Assert.True(scenes.RenameScene(a.Id, "Gaming"));
        Assert.False(scenes.RenameScene(b.Id, "gaming")); // clash
        Assert.True(scenes.SetSceneIcon(a.Id, "sports_esports"));
        Assert.True(scenes.SetSceneAutoApplyDevice(a.Id, Dev.Headphones));
        Assert.True(scenes.SetSceneAutoApplyDevice(b.Id, Dev.Headphones)); // steals the device rule
        Assert.Null(scenes.FindScene(a.Id)!.AutoApplyOutputDeviceUid);
        Assert.True(scenes.MoveScene(b.Id, 0));
        Assert.Equal(new[] { "B", "Gaming" }, scenes.SceneNames);
        Assert.Equal(new[] { "B", "Gaming" }, h.Settings.Data.Scenes.Select(s => s.Name));
        Assert.Equal("sports_esports", h.Settings.Data.Scenes[1].Icon);

        Assert.True(scenes.DeleteScene(b.Id));
        Assert.Single(scenes.Scenes);
        Assert.Single(h.Settings.Data.Scenes);
        Assert.False(scenes.ApplyScene("B"));
        Assert.Equal("Scene 2", scenes.SaveScene("").Name);
    }

    [Fact]
    public void Scenes_ReloadAfterSettingsReplaced()
    {
        using var h = StartedHarness();
        using var scenes = new SceneManager(h.Coordinator, h.Clock);
        scenes.SaveScene("X");
        h.Settings.ResetToDefaults();
        Assert.Empty(scenes.Scenes);
        Assert.Null(scenes.ActiveScene);
    }

    [Fact]
    public void UrlHandler_SceneCommand_AppliesByName()
    {
        using var h = StartedHarness();
        var c = h.Coordinator;
        c.SetAppVolume("spotify.exe", 0.15);
        using var scenes = new SceneManager(c, h.Clock) { RampDuration = TimeSpan.Zero };
        scenes.SaveScene("Movie Night");
        c.SetAppVolume("spotify.exe", 0.8);

        var urls = new UrlHandler(c, scenes);
        var r = urls.Handle("finetune://scene?name=movie%20night");
        Assert.True(r.Success);
        Assert.Equal(UrlCommandKind.ApplyScene, r.Command!.Kind);
        Assert.Equal("movie night", r.Command.SceneName);
        Assert.Equal(0.15, c.GetAppVolumeState("spotify.exe").Volume, 6);

        c.SetAppVolume("spotify.exe", 0.8);
        Assert.True(urls.Handle("finetune://apply-scene?name=Movie+Night").Success); // form-encoded space fallback
        Assert.Equal(0.15, c.GetAppVolumeState("spotify.exe").Volume, 6);

        var unknown = urls.Handle("finetune://scene?name=Nope");
        Assert.False(unknown.Success);
        Assert.Contains(unknown.Errors, e => e.Contains("Nope"));

        Assert.False(new UrlHandler(c).Handle("finetune://scene?name=Movie%20Night").Success);
        Assert.False(UrlHandler.TryParse("finetune://scene", out _, out var error));
        Assert.Contains("name", error);
    }
}
