// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Services;

namespace FineTune.Tests.Core;

public class SpectrumServiceCoreTests
{
    [Fact]
    public void NoSubscription_NoPolling()
    {
        var clock = new ManualClock();
        var engine = new ScriptedEngine();
        using var svc = new SpectrumService(engine, clock);
        Assert.False(svc.IsPolling);
        Assert.Equal(0, svc.SubscriberCount);
        clock.Advance(5.0);
        Assert.Equal(0, engine.SpectrumCalls);
    }

    [Fact]
    public void PollsAt30Fps_OnlyWhileSubscribed()
    {
        var clock = new ManualClock();
        var engine = new ScriptedEngine { Spectrum = (_, n) => new float[n] };
        using var svc = new SpectrumService(engine, clock);
        int frames = 0;
        var sub = svc.Subscribe("spotify.exe", _ => frames++);
        Assert.Equal(1, frames); // first frame immediately
        Assert.True(svc.IsPolling);

        clock.Advance(1.0);
        Assert.InRange(frames, 1 + 29, 1 + 31);

        sub.Dispose();
        Assert.False(svc.IsPolling);
        Assert.Equal(0, svc.SubscriberCount);
        int calls = engine.SpectrumCalls;
        clock.Advance(2.0);
        Assert.Equal(calls, engine.SpectrumCalls);

        sub.Dispose(); // idempotent
        Assert.Equal(0, svc.SubscriberCount);
    }

    [Fact]
    public void PollingContinues_UntilLastSubscriberLeaves()
    {
        var clock = new ManualClock();
        var engine = new ScriptedEngine();
        using var svc = new SpectrumService(engine, clock);
        var a = svc.Subscribe("a.exe", _ => { });
        var b = svc.Subscribe("b.exe", _ => { });
        Assert.Equal(2, svc.SubscriberCount);
        a.Dispose();
        Assert.True(svc.IsPolling);
        b.Dispose();
        Assert.False(svc.IsPolling);
    }

    [Fact]
    public void Bars_RiseInstantly_FallByFactorPerFrame()
    {
        var clock = new ManualClock();
        float level = 1f;
        var engine = new ScriptedEngine { Spectrum = (_, n) => Enumerable.Repeat(level, n).ToArray() };
        using var svc = new SpectrumService(engine, clock);
        SpectrumFrame? last = null;
        using var sub = svc.Subscribe("a.exe", f => last = f, binCount: 8);

        Assert.Equal(8, last!.Bins.Length);
        Assert.All(last.Bins, b => Assert.Equal(1f, b));

        level = 0f;
        clock.Advance(SpectrumService.FrameInterval);
        Assert.All(last.Bins, b => Assert.Equal(SpectrumService.FallPerFrame, b, 5));
        clock.Advance(SpectrumService.FrameInterval);
        Assert.All(last.Bins, b => Assert.Equal(SpectrumService.FallPerFrame * SpectrumService.FallPerFrame, b, 5));

        level = 0.9f; // above the decayed value → jumps
        clock.Advance(SpectrumService.FrameInterval);
        Assert.All(last.Bins, b => Assert.Equal(0.9f, b, 5));
    }

    [Fact]
    public void InvalidEngineValues_AreClampedAndShortReadsZeroFilled()
    {
        var clock = new ManualClock();
        var engine = new ScriptedEngine { Spectrum = (_, _) => new[] { 2f, -1f, float.NaN, float.PositiveInfinity } };
        using var svc = new SpectrumService(engine, clock);
        SpectrumFrame? f = null;
        using var sub = svc.Subscribe("a.exe", x => f = x, binCount: 6);
        Assert.Equal(new[] { 1f, 0f, 0f, 0f, 0f, 0f }, f!.Bins);
    }

    [Fact]
    public void Frames_AreSnapshots_PerSubscriber()
    {
        var clock = new ManualClock();
        var engine = new ScriptedEngine { Spectrum = (app, n) => Enumerable.Repeat(app == "a.exe" ? 0.25f : 0.75f, n).ToArray() };
        using var svc = new SpectrumService(engine, clock);
        var a = new List<SpectrumFrame>();
        var b = new List<SpectrumFrame>();
        using var sa = svc.Subscribe(" a.exe ", a.Add, 4);
        using var sb = svc.Subscribe("b.exe", b.Add, 16);
        clock.Advance(SpectrumService.FrameInterval);

        Assert.Equal("a.exe", a[0].AppId);
        Assert.Equal(4, a[^1].Bins.Length);
        Assert.Equal(16, b[^1].Bins.Length);
        Assert.Equal(0.25f, a[^1].Bins[0]);
        Assert.Equal(0.75f, b[^1].Bins[0]);
        Assert.NotSame(a[0].Bins, a[^1].Bins);
    }

    [Fact]
    public void Subscriber_DisposingAnotherMidFrame_StopsItsDelivery()
    {
        var clock = new ManualClock();
        using var svc = new SpectrumService(new ScriptedEngine(), clock);
        IDisposable? second = null;
        int secondFrames = 0;
        bool disposeNow = false;
        using var first = svc.Subscribe("a.exe", _ =>
        {
            if (disposeNow) second?.Dispose();
        });
        second = svc.Subscribe("b.exe", _ => secondFrames++);
        Assert.Equal(1, secondFrames);

        disposeNow = true;
        svc.PollNow();
        Assert.Equal(1, secondFrames);
        Assert.Equal(1, svc.SubscriberCount);
    }

    [Fact]
    public void ArgumentValidation_AndDisposedService()
    {
        var svc = new SpectrumService(new ScriptedEngine(), new ManualClock());
        Assert.Throws<ArgumentException>(() => svc.Subscribe(" ", _ => { }));
        Assert.Throws<ArgumentNullException>(() => svc.Subscribe("a.exe", null!));
        var sub = svc.Subscribe("a.exe", _ => { }, binCount: 0);
        svc.Dispose();
        Assert.False(svc.IsPolling);
        svc.PollNow(); // no-op
        sub.Dispose(); // safe after service disposal
        Assert.Throws<ObjectDisposedException>(() => svc.Subscribe("a.exe", _ => { }));
    }

    [Fact]
    public void BinCount_IsClampedTo1And256()
    {
        using var svc = new SpectrumService(new ScriptedEngine(), new ManualClock());
        SpectrumFrame? small = null, big = null;
        using var s1 = svc.Subscribe("a.exe", f => small = f, 0);
        using var s2 = svc.Subscribe("a.exe", f => big = f, 10_000);
        Assert.Single(small!.Bins);
        Assert.Equal(256, big!.Bins.Length);
    }

    [Fact]
    public void LogBandCenters_GeometricSpacing()
    {
        var c = SpectrumService.LogBandCenters(SpectrumService.DefaultBinCount);
        Assert.Equal(48, c.Length);
        Assert.True(c[0] > 20 && c[^1] < 20000);
        double ratio = c[1] / c[0];
        for (int i = 2; i < c.Length; i++) Assert.Equal(ratio, c[i] / c[i - 1], 9);
        Assert.Equal(Math.Pow(1000, 1.0 / 48), ratio, 9);
        Assert.Empty(SpectrumService.LogBandCenters(0));
    }
}
