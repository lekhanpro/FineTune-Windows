// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;
using FineTune.Services;

namespace FineTune.Tests.Core;

public class SleepTimerServiceTests
{
    private static CoordinatorHarness StartedHarness(Action<SettingsData>? seed = null)
    {
        var h = new CoordinatorHarness(seedSettings: seed);
        h.Engine.SeedDevice(Dev.Output(Dev.Speakers, "Speakers", isDefault: true));
        h.Start();
        return h;
    }

    [Fact]
    public void FadeGain_EdgeCases()
    {
        Assert.Equal(1.0, SleepTimerService.FadeGain(TimeSpan.FromSeconds(5), TimeSpan.Zero));
        Assert.Equal(0.0, SleepTimerService.FadeGain(TimeSpan.Zero, TimeSpan.Zero));
        Assert.Equal(0.5625, SleepTimerService.FadeGain(TimeSpan.FromSeconds(45), TimeSpan.FromSeconds(60)), 9);
    }

    [Fact]
    public void Presets_EachStartWithFullGainAndCorrectDuration()
    {
        using var h = StartedHarness();
        int baseline = h.Clock.PendingCount;                   // coordinator / settings timers
        using var sleep = new SleepTimerService(h.Engine, h.Settings, h.Clock, null, h.Coordinator);
        foreach (int m in SleepTimerService.PresetMinutes)
        {
            sleep.StartMinutes(m);
            Assert.True(sleep.IsActive);
            Assert.Equal(TimeSpan.FromMinutes(m), sleep.State.Duration);
            Assert.Equal(1.0, sleep.State.FadeGain);
            Assert.False(sleep.State.IsFading);
            Assert.Equal(0.0, sleep.State.Progress, 9);
        }
        Assert.Equal(baseline + 1, h.Clock.PendingCount);     // exactly one live tick
        sleep.Cancel();
        Assert.Equal(baseline, h.Clock.PendingCount);
    }

    [Fact]
    public void FadeWindow_TicksFast_AndGainFollowsCurve()
    {
        using var h = StartedHarness();
        using var sleep = new SleepTimerService(h.Engine, h.Settings, h.Clock, null, h.Coordinator);
        sleep.StartMinutes(15);
        h.Clock.Advance(TimeSpan.FromMinutes(14));
        int before = h.Engine.SleepFadeHistory.Count;
        h.Clock.Advance(10);                                   // 50 s remaining
        int calls = h.Engine.SleepFadeHistory.Count - before;
        Assert.True(calls >= 50, $"expected ~100 ms fade ticks, got {calls} engine calls in 10 s");
        Assert.InRange(h.Engine.SleepFade, (float)(SleepTimerService.FadeGain(TimeSpan.FromSeconds(50.1), TimeSpan.FromSeconds(60)) - 0.01),
            (float)(SleepTimerService.FadeGain(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(60)) + 0.001));
        Assert.True(sleep.State.IsFading);
        Assert.Equal("0:50", sleep.State.RemainingLabel);
    }

    [Fact]
    public void Restart_DuringFade_RestoresFullGain()
    {
        using var h = StartedHarness();
        using var sleep = new SleepTimerService(h.Engine, h.Settings, h.Clock, null, h.Coordinator);
        sleep.StartMinutes(1);
        h.Clock.Advance(50);
        Assert.True(h.Engine.SleepFade < 0.05f);
        sleep.StartMinutes(30);
        Assert.Equal(1f, h.Engine.SleepFade);
        Assert.False(sleep.State.IsFading);
        Assert.Equal(TimeSpan.FromMinutes(30), sleep.State.Duration);
    }

    [Fact]
    public void MuteOnExpiryDisabled_HoldsSilence_AndLeavesDeviceUnmuted()
    {
        using var h = StartedHarness(s => s.SleepTimer.MuteOnExpiry = false);
        using var sleep = new SleepTimerService(h.Engine, h.Settings, h.Clock, null, h.Coordinator);
        int expired = 0;
        sleep.Expired += (_, _) => expired++;
        sleep.StartMinutes(1);
        h.Clock.Advance(61);
        Assert.Equal(1, expired);
        Assert.False(sleep.IsActive);
        Assert.Equal(0f, h.Engine.SleepFade);
        Assert.False(h.Coordinator.FindDevice(Dev.Speakers)!.IsMuted);
        sleep.Cancel();
        Assert.Equal(1f, h.Engine.SleepFade);
    }

    [Fact]
    public void CustomFadeLength_FromSettings()
    {
        using var h = StartedHarness(s => s.SleepTimer.FadeSeconds = 120);
        using var sleep = new SleepTimerService(h.Engine, h.Settings, h.Clock, null, h.Coordinator);
        Assert.Equal(TimeSpan.FromSeconds(120), sleep.FadeLength);
        sleep.StartMinutes(5);
        h.Clock.Advance(TimeSpan.FromMinutes(3) + TimeSpan.FromSeconds(1));
        Assert.True(sleep.State.IsFading);
        Assert.True(h.Engine.SleepFade < 1f);
    }

    [Fact]
    public void Clamping_Extend_Inactive_AndDispose()
    {
        using var h = StartedHarness();
        var sleep = new SleepTimerService(h.Engine, h.Settings, h.Clock, null, h.Coordinator);
        sleep.Extend(TimeSpan.FromMinutes(5));                 // inactive: no-op
        Assert.False(sleep.IsActive);

        sleep.StartMinutes(0);
        Assert.Equal(TimeSpan.FromMinutes(SleepTimerSettings.MinMinutes), sleep.State.Duration);
        sleep.StartCustom(100_000);
        Assert.Equal(SleepTimerSettings.MaxMinutes, h.Settings.Data.SleepTimer.LastCustomMinutes);
        Assert.Throws<ArgumentOutOfRangeException>(() => sleep.Start(TimeSpan.Zero));

        var changed = new List<string?>();
        sleep.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        sleep.Dispose();
        Assert.Contains(nameof(SleepTimerService.IsActive), changed);
        Assert.False(sleep.IsActive);
        Assert.Equal(1f, h.Engine.SleepFade);
        Assert.Throws<ObjectDisposedException>(() => sleep.StartMinutes(15));
        sleep.Dispose();
    }
}
