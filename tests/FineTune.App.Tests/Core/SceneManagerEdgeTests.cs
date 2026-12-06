// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;
using FineTune.Services;

namespace FineTune.Tests.Core;

public class SceneManagerEdgeTests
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
    public void ManualApply_SwitchingDefaultToAutoApplyDevice_DoesNotTriggerOtherScene()
    {
        using var h = StartedHarness();
        var c = h.Coordinator;
        using var scenes = new SceneManager(c, h.Clock) { RampDuration = TimeSpan.Zero };

        c.SetDefaultDevice(Dev.Headphones, DataFlow.Render);
        c.SetAppVolume("spotify.exe", 0.6);
        var music = scenes.SaveScene("Music");                       // default output = Headphones
        c.SetDefaultDevice(Dev.Speakers, DataFlow.Render);
        c.SetAppVolume("spotify.exe", 0.1);
        var auto = scenes.SaveScene("HP auto", autoApplyOutputDeviceUid: Dev.Headphones);

        var applied = new List<SceneAppliedEventArgs>();
        scenes.SceneApplied += (_, e) => applied.Add(e);
        Assert.True(scenes.ApplyScene(music.Id));

        Assert.Single(applied);
        Assert.False(applied[0].IsAutomatic);
        Assert.Equal(music.Id, scenes.ActiveSceneId);
        Assert.Equal(Dev.Headphones, c.DefaultOutputDeviceUid, ignoreCase: true);
        Assert.Equal(0.6, c.GetAppVolumeState("spotify.exe").Volume, 6);
        Assert.NotEqual(auto.Id, scenes.ActiveSceneId);
    }

    [Fact]
    public void AutoApply_IgnoresCaptureFlow_AndUnrelatedDevices()
    {
        using var h = StartedHarness();
        h.Engine.SeedDevice(Dev.Input(Dev.UsbMic, "USB mic", DeviceTransport.Usb));
        h.Clock.Advance(2.0);
        using var scenes = new SceneManager(h.Coordinator, h.Clock);
        scenes.SaveScene("HP", autoApplyOutputDeviceUid: Dev.Headphones);
        scenes.ClearActiveScene();
        int applied = 0;
        scenes.SceneApplied += (_, _) => applied++;

        h.Coordinator.SetDefaultDevice(Dev.UsbMic, DataFlow.Capture);
        Assert.Equal(0, applied);
        Assert.Null(scenes.ActiveScene);
    }

    [Fact]
    public void Apply_UnmutesAtRampStart_AndRampsFromSilenceUp()
    {
        using var h = StartedHarness();
        var c = h.Coordinator;
        c.SetAppVolume("spotify.exe", 0.8);
        using var scenes = new SceneManager(c, h.Clock) { RampDuration = TimeSpan.FromMilliseconds(300) };
        scenes.SaveScene("Loud");
        c.SetAppMuted("spotify.exe", true);
        c.SetAppVolume("spotify.exe", 0.2);

        scenes.ApplyScene("Loud");
        Assert.False(c.GetAppVolumeState("spotify.exe").Muted);         // unmuted at ramp start
        Assert.Equal(0.2, c.GetAppVolumeState("spotify.exe").Volume, 6);

        double last = 0.2;
        for (int i = 0; i < 12; i++)
        {
            h.Clock.Advance(TimeSpan.FromMilliseconds(30));
            double v = c.GetAppVolumeState("spotify.exe").Volume;
            Assert.True(v >= last - 1e-9, "monotonic ramp");
            last = v;
        }
        Assert.Equal(0.8, c.GetAppVolumeState("spotify.exe").Volume, 6);
        Assert.False(scenes.IsApplying);
    }

    [Fact]
    public void DeviceVolumes_Ramp_AndMissingDevicesAreSkipped()
    {
        using var h = StartedHarness();
        var c = h.Coordinator;
        using var scenes = new SceneManager(c, h.Clock) { RampDuration = TimeSpan.FromMilliseconds(300) };
        var scene = scenes.SaveScene("Dev");
        scene.Snapshot.Devices["{0.0.0.00000000}.{gone}"] = new SceneDeviceState { Volume = 0.9 };
        c.SetDeviceVolume(Dev.Speakers, 1.0);

        scenes.ApplyScene(scene);                                        // must not throw for the missing device
        h.Clock.Advance(TimeSpan.FromMilliseconds(150));
        Assert.InRange(c.FindDevice(Dev.Speakers)!.Volume, 0.6, 0.9);
        h.Clock.Advance(TimeSpan.FromMilliseconds(300));
        Assert.Equal(0.5, c.FindDevice(Dev.Speakers)!.Volume, 3);
    }

    [Fact]
    public void InterruptingRamp_ContinuesFromCurrentValue_WithoutJump()
    {
        using var h = StartedHarness();
        var c = h.Coordinator;
        using var scenes = new SceneManager(c, h.Clock) { RampDuration = TimeSpan.FromMilliseconds(400) };
        c.SetAppVolume("spotify.exe", 0.0);
        scenes.SaveScene("Zero");
        c.SetAppVolume("spotify.exe", 1.0);
        scenes.SaveScene("Full");

        scenes.ApplyScene("Zero");
        h.Clock.Advance(TimeSpan.FromMilliseconds(210));
        double mid = c.GetAppVolumeState("spotify.exe").Volume;
        Assert.InRange(mid, 0.3, 0.7);

        scenes.ApplyScene("Full");
        Assert.Equal(mid, c.GetAppVolumeState("spotify.exe").Volume, 6);  // no snap to 0 first
        h.Clock.Advance(TimeSpan.FromMilliseconds(500));
        Assert.Equal(1.0, c.GetAppVolumeState("spotify.exe").Volume, 6);
        Assert.Equal("Full", scenes.ActiveScene!.Name);
    }

    [Fact]
    public void Dispose_CompletesRunningRamp_AndStopsTicking()
    {
        using var h = StartedHarness();
        var c = h.Coordinator;
        var scenes = new SceneManager(c, h.Clock);
        c.SetAppVolume("spotify.exe", 0.3);
        scenes.SaveScene("S");
        c.SetAppVolume("spotify.exe", 0.9);
        scenes.ApplyScene("S");
        Assert.True(scenes.IsApplying);

        scenes.Dispose();
        Assert.Equal(0.3, c.GetAppVolumeState("spotify.exe").Volume, 6);
        h.Clock.Advance(1.0);
        Assert.Equal(0, h.Clock.PendingCount);
        scenes.Dispose();                                                // idempotent
    }

    [Fact]
    public void FindScene_ByIdOrName_AndSaveOverwriteKeepsIdentity()
    {
        using var h = StartedHarness();
        using var scenes = new SceneManager(h.Coordinator, h.Clock);
        var a = scenes.SaveScene("  Evening  ", "nights_stay", Dev.Headphones);
        Assert.Equal("Evening", a.Name);
        Assert.Same(scenes.FindScene(a.Id), scenes.FindScene("EVENING"));
        Assert.Null(scenes.FindScene(""));
        Assert.Null(scenes.FindScene("nope"));

        h.Clock.Advance(5.0);
        var b = scenes.SaveScene("evening");                             // overwrite keeps icon/auto rule
        Assert.Equal(a.Id, b.Id);
        Assert.Equal("nights_stay", b.Icon);
        Assert.Equal(Dev.Headphones, b.AutoApplyOutputDeviceUid, ignoreCase: true);
        Assert.True(b.UpdatedAt > a.UpdatedAt);
        Assert.Equal(a.CreatedAt, b.CreatedAt);

        Assert.True(scenes.UpdateSceneSnapshot(a.Id));
        Assert.False(scenes.UpdateSceneSnapshot("missing"));
        Assert.False(scenes.SetSceneIcon(a.Id, " "));
        Assert.True(scenes.SetSceneAutoApplyDevice(a.Id, null));
        Assert.Null(scenes.FindScene(a.Id)!.AutoApplyOutputDeviceUid);
    }

    [Fact]
    public void ScenesPersistAcrossManagers()
    {
        using var h = StartedHarness();
        string id;
        using (var first = new SceneManager(h.Coordinator, h.Clock))
        {
            id = first.SaveScene("Keep").Id;
        }
        using var second = new SceneManager(h.Coordinator, h.Clock);
        Assert.Single(second.Scenes);
        Assert.Equal(id, second.ActiveSceneId);
        Assert.Equal(new[] { "Keep" }, second.SceneNames);
        Assert.True(second.TryApplySceneByName(" keep "));
        Assert.False(second.TryApplySceneByName("other"));
    }

    [Fact]
    public void UrlParse_SceneVerbs_DecodeName()
    {
        Assert.True(UrlHandler.TryParse("finetune://scene?name=Late%20Night%20%26%20Chill", out var cmd, out _));
        Assert.Equal(UrlCommandKind.ApplyScene, cmd!.Kind);
        Assert.Equal("Late Night & Chill", cmd.SceneName);

        Assert.True(UrlHandler.TryParse("finetune://apply-scene?name=Focus", out var alias, out _));
        Assert.Equal(UrlCommandKind.ApplyScene, alias!.Kind);
        Assert.Equal("Focus", alias.SceneName);

        Assert.False(UrlHandler.TryParse("finetune://scene?name=%20%20", out _, out var err));
        Assert.Contains("name", err);
    }
}
