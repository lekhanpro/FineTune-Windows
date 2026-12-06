// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;
using FineTune.Services;

namespace FineTune.Tests.Core;

/// <summary>ABI v2 surface of IAudioEngine as simulated by FakeAudioEngine (animated, deterministic via AnimationClock).</summary>
public class V13FakeEngineTests
{
    private static (FakeAudioEngine Engine, Clock Clock) Create(double start = 100.0)
    {
        var clock = new Clock { T = start };
        return (CreateWithClock(clock), clock);
    }

    private sealed class Clock
    {
        public double T;
    }

    private static FakeAudioEngine CreateWithClock(Clock clock)
    {
        var e = new FakeAudioEngine();
        Assert.True(e.Initialize("journal.json").IsSuccess());
        e.AnimationClock = () => clock.T;
        return e;
    }

    [Fact]
    public void AbiVersion_Is2()
    {
        var (e, _) = Create();
        Assert.Equal(2, e.AbiVersion);
    }

    [Fact]
    public void DefaultInterfaceMethods_ReportUnsupported()
    {
        IAudioEngine v1 = new AbiV1Engine();
        Assert.Equal(EngineResult.Unsupported, v1.JamConfigure(new JamEngineConfig()));
        Assert.Equal(EngineResult.Unsupported, v1.JamStart());
        Assert.Equal(EngineResult.Unsupported, v1.JamStop());
        Assert.False(v1.TryGetJamStatus(out var js));
        Assert.Equal(-1, js.BeatIndex);
        Assert.Equal(EngineResult.Unsupported, v1.StartRecording(new RecordingRequest(RecordingSource.App, "a.exe", "x.wav"), out int id));
        Assert.Equal(0, id);
        Assert.Equal(EngineResult.Unsupported, v1.StopRecording(1));
        Assert.False(v1.TryGetRecordingStatus(1, out _));
        Assert.Equal(0, v1.GetAppSpectrum("a.exe", new float[48]));
        Assert.Equal(EngineResult.Unsupported, v1.SetSleepFade(0.5f));
    }

    [Fact]
    public void JamStart_RequiresConfigAndInitialize()
    {
        var notInit = new FakeAudioEngine();
        Assert.Equal(EngineResult.NotInitialized, notInit.JamStart());

        var (e, _) = Create();
        Assert.Equal(EngineResult.InvalidArg, e.JamStart());
        Assert.False(e.TryGetJamStatus(out _));
        Assert.Equal(EngineResult.Ok, e.JamConfigure(new JamEngineConfig()));
        Assert.True(e.TryGetJamStatus(out var stopped));
        Assert.False(stopped.IsRunning);
        Assert.Equal(EngineResult.Ok, e.JamStart());
        Assert.True(e.IsJamRunning);
        Assert.True(e.TryGetJamStatus(out var live));
        Assert.True(live.IsRunning);
        Assert.Equal(48000, live.SampleRate);
        Assert.Equal(EngineResult.Ok, e.JamStop());
        Assert.True(e.TryGetJamStatus(out var after));
        Assert.False(after.IsRunning);
    }

    [Fact]
    public void JamStatus_InputPeaks_AnimateWithinRange()
    {
        var clock = new Clock { T = 10 };
        var e = CreateWithClock(clock);
        e.JamConfigure(new JamEngineConfig { MonitorEnabled = true, MonitorLevel = 1f });
        e.JamStart();
        var peaks = new List<float>();
        for (int i = 0; i < 40; i++)
        {
            clock.T = 10 + i * 0.05;
            Assert.True(e.TryGetJamStatus(out var s));
            Assert.InRange(s.InputPeak, 0f, 1f);
            Assert.InRange(s.OutputPeak, 0f, 1f);
            peaks.Add(s.InputPeak);
        }
        Assert.True(peaks.Max() - peaks.Min() > 0.2f, "input peak should visibly animate (strum envelope)");
    }

    [Fact]
    public void JamStatus_BeatIndex_FollowsBpm()
    {
        var clock = new Clock { T = 0 };
        var e = CreateWithClock(clock);
        e.JamConfigure(new JamEngineConfig { MetronomeEnabled = true, Bpm = 120, BeatsPerBar = 3 });
        e.JamStart();

        clock.T = 0.1;
        e.TryGetJamStatus(out var s0);
        Assert.Equal(0, s0.BeatIndex);
        clock.T = 2.6; // 120 BPM → 0.5 s/beat → beat 5 = bar 1, beat 2
        e.TryGetJamStatus(out var s5);
        Assert.Equal(5, s5.BeatIndex);
        Assert.Equal(1, s5.MetronomeBar);
        Assert.Equal(2, s5.MetronomeBeat);
        Assert.Equal(2, s5.BeatInBar(TimeSignature.ThreeFour));

        e.JamConfigure(new JamEngineConfig { MetronomeEnabled = false });
        e.TryGetJamStatus(out var off);
        Assert.Equal(-1, off.BeatIndex);
        Assert.Equal(-1, off.MetronomeBeat);
    }

    [Fact]
    public void JamStatus_Tuner_CyclesGuitarStrings_WithSmallCents()
    {
        var clock = new Clock { T = 0 };
        var e = CreateWithClock(clock);
        e.JamConfigure(new JamEngineConfig { TunerEnabled = true, TunerA4Hz = 440f });
        e.JamStart();
        var seen = new HashSet<int>();
        for (int i = 0; i < 120; i++)
        {
            clock.T = i * 0.1 + 0.01; // just after each strum attack too
            e.TryGetJamStatus(out var s);
            if (s.TunerNote < 0) continue;
            seen.Add(s.TunerNote);
            Assert.InRange(s.TunerCents, -50f, 50f);
            var (note, cents) = TunerMath.FromFrequency(s.TunerHz, 440);
            Assert.Equal(s.TunerNote, note);
            Assert.Equal(s.TunerCents, cents, 0.5);
        }
        Assert.True(seen.Count >= 4, $"tuner should cycle notes, saw {string.Join(",", seen)}");
        Assert.All(seen, n => Assert.Contains(n, new[] { 40, 45, 50, 55, 59, 64 }));
    }

    [Fact]
    public void JamStatus_GateMutesQuietInput_AndTunerOffReportsNoNote()
    {
        var clock = new Clock { T = 0.9 }; // late in the strum decay
        var e = CreateWithClock(clock);
        e.JamConfigure(new JamEngineConfig { GateEnabled = true, GateThresholdDb = 0f, TunerEnabled = false });
        e.JamStart();
        e.TryGetJamStatus(out var s);
        Assert.Equal(0f, s.InputPeak);
        Assert.Equal(-1, s.TunerNote);
        Assert.False(s.HasPitch);
    }

    [Fact]
    public void JamStatus_DelayedStream_AndStreamLost()
    {
        var (e, _) = Create();
        e.JamReportsRunningImmediately = false;
        e.JamConfigure(new JamEngineConfig());
        Assert.Equal(EngineResult.Ok, e.JamStart());
        e.TryGetJamStatus(out var pending);
        Assert.False(pending.IsRunning);
        e.SimulateJamStreamStarted();
        e.TryGetJamStatus(out var live);
        Assert.True(live.IsRunning);
        e.SimulateJamStreamLost();
        e.TryGetJamStatus(out var lost);
        Assert.False(lost.IsRunning);
    }

    [Fact]
    public void JamStart_PropagatesConfiguredFailure()
    {
        var (e, _) = Create();
        e.JamConfigure(new JamEngineConfig());
        e.JamStartResult = EngineResult.DeviceInUse;
        Assert.Equal(EngineResult.DeviceInUse, e.JamStart());
        Assert.False(e.IsJamRunning);
    }

    [Fact]
    public void Latency_ReportsSplitAndLowLatencyFlag()
    {
        var (e, _) = Create();
        e.JamLatencyMs = 42f;
        e.JamConfigure(new JamEngineConfig());
        e.JamStart();
        e.TryGetJamStatus(out var s);
        Assert.Equal(42f, s.LatencyMs);
        Assert.Equal(42f, s.CaptureLatencyMs + s.RenderLatencyMs, 3);
        Assert.False(s.IsLowLatency);
    }

    [Fact]
    public void Spectrum_48Bars_InRange_AnimatedAndScaledByPeak()
    {
        var clock = new Clock { T = 3 };
        var e = CreateWithClock(clock);
        e.SetAppPeak("spotify.exe", 0.75f);
        var a = new float[48];
        Assert.Equal(48, e.GetAppSpectrum("spotify.exe", a));
        Assert.All(a, v => Assert.InRange(v, 0f, 1f));
        Assert.True(a.Max() > 0.1f);

        clock.T = 3.4;
        var b = new float[48];
        e.GetAppSpectrum("spotify.exe", b);
        Assert.True(a.Zip(b, (x, y) => Math.Abs(x - y)).Sum() > 0.5f, "spectrum should move over time");

        e.SetAppPeak("quiet.exe", 0f);
        var q = new float[48];
        e.GetAppSpectrum("quiet.exe", q);
        Assert.True(q.Sum() < b.Sum() + a.Sum(), "louder app → taller bars on average");

        Assert.Equal(0, e.GetAppSpectrum("", new float[48]));
        Assert.Equal(0, e.GetAppSpectrum("spotify.exe", Span<float>.Empty));
        Assert.Equal(7, e.GetAppSpectrum("spotify.exe", new float[7]));
    }

    [Fact]
    public void Spectrum_MutedApp_IsSilent()
    {
        var (e, _) = Create();
        e.SetAppState(new AppAudioState { AppId = "vlc.exe", SliderVolume = 1.0, Muted = true });
        var bins = new float[48];
        e.GetAppSpectrum("vlc.exe", bins);
        Assert.All(bins, v => Assert.InRange(v, 0f, 0.6f));
    }

    [Fact]
    public void AppRecording_ReportsProgress_AndWritesValidWav()
    {
        using var dir = new TempDir();
        var clock = new Clock { T = 50 };
        var e = CreateWithClock(clock);
        string path = Path.Combine(dir.Path, "sub", "Spotify 2026-12-06 21-05-33.wav");
        Assert.Equal(EngineResult.Ok, e.StartRecording(new RecordingRequest(RecordingSource.App, "spotify.exe", path), out int id));
        Assert.True(id > 0);
        Assert.Single(e.ActiveRecordingRequests);

        clock.T = 52.5;
        Assert.True(e.TryGetRecordingStatus(id, out var st));
        Assert.Equal(RecordingState.Recording, st.State);
        Assert.True(st.IsActive);
        Assert.Equal(2.5, st.Seconds, 3);
        Assert.Equal(2.5 * 48000, st.FramesWritten, 1);
        Assert.Equal(st.FramesWritten * 2 * 4 + 44, st.BytesWritten);
        Assert.Equal(path, st.FilePath);

        Assert.Equal(EngineResult.Ok, e.StopRecording(id));
        Assert.False(e.TryGetRecordingStatus(id, out _));
        Assert.Equal(EngineResult.NotFound, e.StopRecording(id));
        Assert.True(File.Exists(path));
        var bytes = File.ReadAllBytes(path);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(bytes, 8, 4));
        Assert.Equal(3, BitConverter.ToInt16(bytes, 20)); // WAVE_FORMAT_IEEE_FLOAT
    }

    [Fact]
    public void Recording_ValidatesRequests()
    {
        var (e, _) = Create();
        Assert.Equal(EngineResult.InvalidArg, e.StartRecording(new RecordingRequest(RecordingSource.App, null, "a.wav"), out _));
        Assert.Equal(EngineResult.InvalidArg, e.StartRecording(new RecordingRequest(RecordingSource.App, "a.exe", " "), out _));
        Assert.Equal(EngineResult.NotInitialized, e.StartRecording(new RecordingRequest(RecordingSource.JamMix, null, "a.wav"), out _));
        e.StartRecordingResult = EngineResult.Fail;
        Assert.Equal(EngineResult.Fail, e.StartRecording(new RecordingRequest(RecordingSource.App, "a.exe", "a.wav"), out int id));
        Assert.Equal(0, id);
    }

    [Fact]
    public void JamRecording_CountIn_FromBpmAndBeatsPerBar()
    {
        var clock = new Clock { T = 0 };
        var e = CreateWithClock(clock);
        e.WriteRecordingFiles = false;
        e.JamConfigure(new JamEngineConfig { MetronomeEnabled = true, Bpm = 120, BeatsPerBar = 4 });
        e.JamStart();
        var req = new RecordingRequest(RecordingSource.JamMix, null, "jam.wav") { CountInBars = 1 }; // 4 beats × 0.5 s = 2 s
        Assert.Equal(EngineResult.Ok, e.StartRecording(req, out int id));

        clock.T = 0.6;
        e.TryGetRecordingStatus(id, out var counting);
        Assert.Equal(RecordingState.CountIn, counting.State);
        Assert.Equal(0, counting.FramesWritten);
        e.TryGetJamStatus(out var js);
        Assert.Equal(3, js.CountInBeatsRemaining);

        clock.T = 3.0;
        e.TryGetRecordingStatus(id, out var rec);
        Assert.Equal(RecordingState.Recording, rec.State);
        Assert.Equal(1.0, rec.Seconds, 3);
        e.TryGetJamStatus(out var js2);
        Assert.Equal(0, js2.CountInBeatsRemaining);
        Assert.Equal(EngineResult.Ok, e.StopRecording(id));
    }

    [Fact]
    public void SleepFade_ClampsAndRecordsHistory()
    {
        var (e, _) = Create();
        Assert.Equal(1f, e.SleepFade);
        e.SetSleepFade(0.5f);
        e.SetSleepFade(2f);
        e.SetSleepFade(-1f);
        e.SetSleepFade(float.NaN);
        Assert.Equal(new[] { 0.5f, 1f, 0f, 1f }, e.SleepFadeHistory);
        Assert.Equal(1f, e.SleepFade);
    }

    [Fact]
    public void SeedLiveJam_RunsWithoutStart_ForScreenshots()
    {
        var e = new FakeAudioEngine();
        e.AnimationClock = () => 5.0;
        e.SeedLiveJam(new JamEngineConfig { BackingAppId = "spotify.exe", BackingLevel = 1f, MetronomeEnabled = true });
        Assert.True(e.TryGetJamStatus(out var s));
        Assert.True(s.IsRunning);
        Assert.True(s.BackingActive);
        Assert.True(s.BackingPeak > 0f);
        Assert.True(s.BeatIndex >= 0);
    }

    [Fact]
    public void Ducking_LowersBackingWhileInputPlays()
    {
        var clock = new Clock { T = 0.02 }; // right after the strum attack
        var e = CreateWithClock(clock);
        e.JamConfigure(new JamEngineConfig { BackingAppId = "spotify.exe", DuckEnabled = true, DuckAmountDb = 18f });
        e.JamStart();
        e.TryGetJamStatus(out var ducked);
        Assert.True(ducked.DuckGainDb < -3f);

        e.JamConfigure(new JamEngineConfig { BackingAppId = "spotify.exe", DuckEnabled = false });
        e.TryGetJamStatus(out var plain);
        Assert.Equal(0f, plain.DuckGainDb);
        Assert.True(plain.BackingPeak > ducked.BackingPeak);
    }

    /// <summary>An engine implementing only the ABI-v1 members (v2 members fall back to the interface defaults).</summary>
    private sealed class AbiV1Engine : IAudioEngine
    {
        private readonly FakeAudioEngine _inner = new();
        public int AbiVersion => 1;
        public bool IsInitialized => _inner.IsInitialized;
        public EngineTier Tier => _inner.Tier;
        public bool IsVirtualSinkInstalled => _inner.IsVirtualSinkInstalled;
        public bool IsMediaKeyHookActive => _inner.IsMediaKeyHookActive;
        public event EventHandler<DeviceChangedEventArgs>? DeviceChanged { add { } remove { } }
        public event EventHandler<SessionChangedEventArgs>? SessionChanged { add { } remove { } }
        public event EventHandler<MediaKeyEventArgs>? MediaKey { add { } remove { } }
        public event EventHandler<EngineLogEventArgs>? Log { add { } remove { } }
        public EngineResult Initialize(string journalPath) => _inner.Initialize(journalPath);
        public EngineResult Shutdown() => _inner.Shutdown();
        public EngineResult RunOrphanCleanup() => _inner.RunOrphanCleanup();
        public IReadOnlyList<AudioDeviceInfo> EnumerateDevices(DataFlow flow) => _inner.EnumerateDevices(flow);
        public EngineResult SetDefaultDevice(string uid, DataFlow flow) => _inner.SetDefaultDevice(uid, flow);
        public bool TryGetDeviceVolume(string uid, out float volume01, out bool muted) => _inner.TryGetDeviceVolume(uid, out volume01, out muted);
        public EngineResult SetDeviceVolume(string uid, float volume01) => _inner.SetDeviceVolume(uid, volume01);
        public EngineResult SetDeviceMute(string uid, bool muted) => _inner.SetDeviceMute(uid, muted);
        public EngineResult SetDeviceVolumeTierOverride(string uid, VolumeTier? tier) => _inner.SetDeviceVolumeTierOverride(uid, tier);
        public VolumeTier GetEffectiveVolumeTier(string uid) => _inner.GetEffectiveVolumeTier(uid);
        public EngineResult FlushDdc() => _inner.FlushDdc();
        public IReadOnlyList<uint> GetSupportedSampleRates(string uid) => _inner.GetSupportedSampleRates(uid);
        public EngineResult SetDeviceSampleRate(string uid, uint sampleRate) => _inner.SetDeviceSampleRate(uid, sampleRate);
        public EngineResult SetDeviceAutoEQ(string uid, AutoEQProfile? profile, bool enabled, bool preampEnabled) => _inner.SetDeviceAutoEQ(uid, profile, enabled, preampEnabled);
        public IReadOnlyList<AudioSessionInfo> EnumerateSessions() => _inner.EnumerateSessions();
        public EngineResult SetAppState(AppAudioState state) => _inner.SetAppState(state);
        public EngineResult SetAppIgnored(string appId, bool ignored) => _inner.SetAppIgnored(appId, ignored);
        public float GetAppPeak(string appId) => _inner.GetAppPeak(appId);
        public float GetDevicePeak(string uid) => _inner.GetDevicePeak(uid);
        public EngineResult SetGlobalDspSettings(bool loudnessCompensationEnabled, bool loudnessEqualizationEnabled) => _inner.SetGlobalDspSettings(loudnessCompensationEnabled, loudnessEqualizationEnabled);
        public EngineResult SetSystemSoundsVolume(float volume01) => _inner.SetSystemSoundsVolume(volume01);
        public float? GetSystemSoundsVolume() => _inner.GetSystemSoundsVolume();
        public EngineResult EnableMediaKeyHook(bool enabled) => _inner.EnableMediaKeyHook(enabled);
        public EngineResult PlayVolumeFeedback(float volume01) => _inner.PlayVolumeFeedback(volume01);
        public void Dispose() => _inner.Dispose();
    }
}
