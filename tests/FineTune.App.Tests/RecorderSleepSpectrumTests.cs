// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;
using FineTune.Services;

namespace FineTune.Tests;

public class RecordingServiceTests
{
    [Fact]
    public void BuildFileName_UsesLabelAndTimestamp()
    {
        var t = new DateTimeOffset(2026, 12, 6, 21, 5, 33, TimeSpan.FromHours(1));
        Assert.Equal("Spotify 2026-12-06 21-05-33.wav", RecordingService.BuildFileName("Spotify", t));
        Assert.Equal("FineTune Jam 2026-12-06 21-05-33.wav", RecordingService.BuildFileName(RecordingService.JamLabel(JamRecordSource.Mix), t));
        Assert.Equal("FineTune Jam (backing) 2026-12-06 21-05-33.wav", RecordingService.BuildFileName(RecordingService.JamLabel(JamRecordSource.Backing), t));
        Assert.Equal("Recording 2026-12-06 21-05-33.wav", RecordingService.BuildFileName("  ", t));
    }

    [Theory]
    [InlineData("AC/DC: Live?", "AC_DC_ Live_")]
    [InlineData("  ..dots..  ", "dots")]
    [InlineData("CON", "_CON")]
    [InlineData("a|b*c\"d<e>f", "a_b_c_d_e_f")]
    public void SanitizeFileName_ProducesValidNames(string input, string expected)
        => Assert.Equal(expected, RecordingService.SanitizeFileName(input));

    [Fact]
    public void UniquePath_AppendsCounter()
    {
        using var dir = new TempDir();
        string first = RecordingService.UniquePath(dir.Path, "x.wav");
        File.WriteAllBytes(first, Array.Empty<byte>());
        string second = RecordingService.UniquePath(dir.Path, "x.wav");
        Assert.Equal(Path.Combine(dir.Path, "x (2).wav"), second);
        File.WriteAllBytes(second, Array.Empty<byte>());
        Assert.Equal(Path.Combine(dir.Path, "x (3).wav"), RecordingService.UniquePath(dir.Path, "x.wav"));
    }

    [Fact]
    public void AppRecording_StartStop_ListRecent()
    {
        using var h = new JamHarness();
        var r = h.Recorder;
        Assert.Equal(EngineResult.Ok, r.TryStartAppRecording("spotify.exe", "Spotify", out var s1));
        Assert.NotNull(s1);
        Assert.True(r.IsRecording);
        Assert.Equal(EngineResult.Ok, r.TryStartAppRecording("SPOTIFY.EXE", "Spotify", out var again));
        Assert.Same(s1, again);                                  // one recording per app
        Assert.Single(r.ActiveRecordings);
        Assert.Contains(h.Engine.ActiveRecordingRequests.Values, q => q.Source == RecordingSource.App && q.AppId == "spotify.exe");
        Assert.StartsWith("Spotify ", Path.GetFileName(s1!.FilePath));

        h.Clock.Advance(1.0);
        Assert.Equal("00:01", s1.ElapsedLabel);
        Assert.True(s1.BytesWritten > 0);

        RecordingInfo? finished = null;
        r.RecordingFinished += (_, i) => finished = i;
        var info = r.Stop(s1.Id);
        Assert.NotNull(info);
        Assert.Same(info, finished);
        Assert.False(r.IsRecording);
        Assert.Equal("spotify.exe", info!.AppId);
        Assert.Equal(48000, info.SampleRate);
        Assert.Equal(2, info.Channels);
        Assert.True(info.Duration > TimeSpan.Zero);
        Assert.Equal(0, h.Clock.PendingCount);                   // status ticker stops with the last recording

        // A name collision (same label + second) gets a " (2)" suffix.
        File.WriteAllBytes(Path.Combine(h.RecordingsFolder, RecordingService.BuildFileName("Spotify", h.Clock.UtcNow.ToLocalTime())), Array.Empty<byte>());
        r.TryStartAppRecording("spotify.exe", "Spotify", out var s2);
        Assert.EndsWith(" (2).wav", s2!.FilePath);
        h.Clock.Advance(0.2);
        r.Stop(s2.Id);

        var recent = r.ListRecent();
        Assert.Equal(3, recent.Count);
        Assert.All(recent, x => Assert.EndsWith(".wav", x.FileName));
        Assert.Contains(recent, x => x.Title.EndsWith(" (2)") && x.Duration > TimeSpan.Zero);
        Assert.Single(r.ListRecent(1));
        Assert.Null(r.Stop(12345));
    }

    [Fact]
    public void InvalidOrFailingStart_ReportsFailure()
    {
        using var h = new JamHarness();
        Assert.Equal(EngineResult.InvalidArg, h.Recorder.TryStartAppRecording(" ", null, out _));
        string? failure = null;
        h.Recorder.RecordingFailed += (_, m) => failure = m;
        h.Engine.StartRecordingResult = EngineResult.DriverRequired;
        Assert.Equal(EngineResult.DriverRequired, h.Recorder.TryStartAppRecording("vlc.exe", null, out var s));
        Assert.Null(s);
        Assert.NotNull(failure);
        Assert.False(h.Recorder.IsRecording);
        // Jam recording needs a live jam.
        h.Engine.StartRecordingResult = EngineResult.Ok;
        Assert.Equal(EngineResult.NotInitialized, h.Recorder.TryStartJamRecording(JamRecordSource.Mix, out _));
    }

    [Fact]
    public void OutputFolder_DefaultsToMusicFineTuneJams_AndCanBeChanged()
    {
        using var h = new JamHarness();
        h.Recorder.SetOutputFolder(null);
        Assert.Equal(RecorderSettings.DefaultOutputFolder, h.Recorder.OutputFolder);
        Assert.EndsWith(Path.Combine("Music", "FineTune Jams"), h.Recorder.OutputFolder);
        h.Recorder.SetOutputFolder(h.RecordingsFolder);
        Assert.Equal(h.RecordingsFolder, h.Recorder.OutputFolder);
        Assert.Empty(h.Recorder.ListRecent()); // folder does not exist yet
    }

    [Fact]
    public void WavFile_RoundTripsHeader()
    {
        using var dir = new TempDir();
        string path = dir.File("t.wav");
        var samples = new float[48000 * 2];
        WavFile.WriteFloat32(path, 48000, 2, samples);
        Assert.True(WavFile.TryReadInfo(path, out var info));
        Assert.Equal(WavFile.FormatIeeeFloat, info.FormatTag);
        Assert.Equal(2, info.Channels);
        Assert.Equal(48000, info.SampleRate);
        Assert.Equal(32, info.BitsPerSample);
        Assert.Equal(48000, info.Frames);
        Assert.Equal(1.0, info.Duration.TotalSeconds, 6);
        Assert.Equal(44 + 2 + 12 + samples.Length * 4, new FileInfo(path).Length);

        File.WriteAllText(dir.File("bad.wav"), "not a wav");
        Assert.False(WavFile.TryReadInfo(dir.File("bad.wav"), out _));
        Assert.Null(RecordingService.ReadWavInfo(dir.File("missing.wav")));
    }
}

public class SleepTimerTests
{
    [Fact]
    public void FadeCurve_FlatThenSquaredToZero()
    {
        var fade = TimeSpan.FromSeconds(60);
        Assert.Equal(1.0, SleepTimerService.FadeGain(TimeSpan.FromMinutes(10), fade));
        Assert.Equal(1.0, SleepTimerService.FadeGain(TimeSpan.FromSeconds(60), fade));
        Assert.Equal(0.25, SleepTimerService.FadeGain(TimeSpan.FromSeconds(30), fade), 9);
        Assert.Equal(0.01, SleepTimerService.FadeGain(TimeSpan.FromSeconds(6), fade), 9);
        Assert.Equal(0.0, SleepTimerService.FadeGain(TimeSpan.Zero, fade));
        Assert.Equal(0.0, SleepTimerService.FadeGain(TimeSpan.FromSeconds(-1), fade));
        double prev = 1.0;
        for (int s = 60; s >= 0; s--)
        {
            double g = SleepTimerService.FadeGain(TimeSpan.FromSeconds(s), fade);
            Assert.InRange(g, 0.0, 1.0);
            Assert.True(g <= prev + 1e-12, "monotonic");
            prev = g;
        }
    }

    [Fact]
    public void Timer_FadesDuringLastMinute_ThenMutesDefaultOutput()
    {
        using var h = new CoordinatorHarness();
        h.Engine.SeedDevice(Dev.Output(Dev.Speakers, "Speakers", isDefault: true));
        h.Start();
        using var sleep = new SleepTimerService(h.Engine, h.Settings, h.Clock, null, h.Coordinator);
        int expired = 0;
        sleep.Expired += (_, _) => expired++;

        sleep.StartMinutes(2);
        Assert.True(sleep.IsActive);
        Assert.Equal("2:00", sleep.State.RemainingLabel);

        h.Clock.Advance(59);
        Assert.Equal(1f, h.Engine.SleepFade);
        Assert.False(sleep.State.IsFading);
        Assert.Equal("1:01", sleep.State.RemainingLabel);

        h.Clock.Advance(31);                 // 30 s remaining
        Assert.True(sleep.State.IsFading);
        Assert.InRange(h.Engine.SleepFade, 0.24f, 0.26f);
        Assert.InRange(sleep.State.Progress, 0.74, 0.76);

        h.Clock.Advance(31);
        Assert.Equal(1, expired);
        Assert.False(sleep.IsActive);
        Assert.Contains(0f, h.Engine.SleepFadeHistory);
        Assert.True(h.Coordinator.FindDevice(Dev.Speakers)!.IsMuted);
        Assert.Equal(1f, h.Engine.SleepFade);   // restored after the visible mute
        Assert.Equal(0, h.Clock.PendingCount);

        // Fade history is non-increasing until it hits zero.
        var history = h.Engine.SleepFadeHistory;
        int zero = history.IndexOf(0f);
        for (int i = 1; i <= zero; i++) Assert.True(history[i] <= history[i - 1]);
    }

    [Fact]
    public void Expiry_WithoutCoordinator_HoldsSilence_UntilCancel()
    {
        using var h = new JamHarness();
        using var sleep = new SleepTimerService(h.Engine, h.Settings, h.Clock);
        sleep.Start(TimeSpan.FromSeconds(10));    // shorter than the fade: fades from the start
        Assert.True(sleep.State.IsFading);
        Assert.True(h.Engine.SleepFade < 0.1f);
        h.Clock.Advance(11);
        Assert.Equal(0f, h.Engine.SleepFade);
        sleep.Cancel();
        Assert.Equal(1f, h.Engine.SleepFade);
    }

    [Fact]
    public void Cancel_And_Extend_RestoreVolume()
    {
        using var h = new JamHarness();
        using var sleep = new SleepTimerService(h.Engine, h.Settings, h.Clock);
        sleep.StartMinutes(1);
        h.Clock.Advance(45);
        Assert.True(h.Engine.SleepFade < 0.1f);
        sleep.Extend(TimeSpan.FromMinutes(15));
        Assert.Equal(1f, h.Engine.SleepFade);
        Assert.False(sleep.State.IsFading);
        Assert.Equal(TimeSpan.FromMinutes(16), sleep.State.Duration);
        sleep.Cancel();
        Assert.False(sleep.IsActive);
        Assert.Equal(1f, h.Engine.SleepFade);
        Assert.Equal(0, h.Clock.PendingCount);
    }

    [Fact]
    public void Custom_RemembersMinutes_AndPresetsMatchSpec()
    {
        using var h = new JamHarness();
        using var sleep = new SleepTimerService(h.Engine, h.Settings, h.Clock);
        sleep.StartCustom(75);
        Assert.Equal(75, h.Settings.Data.SleepTimer.LastCustomMinutes);
        Assert.Equal(TimeSpan.FromMinutes(75), sleep.State.Duration);
        Assert.Equal("1:15:00", sleep.State.RemainingLabel);
        Assert.Equal(new[] { 15, 30, 45, 60, 90 }, SleepTimerService.PresetMinutes);
    }
}

public class SpectrumServiceTests
{
    [Fact]
    public void PollsOnlyWhileSubscribed_At30Fps()
    {
        using var h = new JamHarness();
        h.Engine.SetAppPeak("spotify.exe", 0.6f);
        using var spectrum = new SpectrumService(h.Engine, h.Clock);
        Assert.False(spectrum.IsPolling);

        var frames = new List<SpectrumFrame>();
        var sub = spectrum.Subscribe("spotify.exe", frames.Add);
        Assert.True(spectrum.IsPolling);
        Assert.Single(frames);                   // first frame immediately
        h.Clock.Advance(1.0);
        Assert.InRange(frames.Count, 29, 32);
        Assert.All(frames, f =>
        {
            Assert.Equal(SpectrumService.DefaultBinCount, f.Bins.Length);
            Assert.All(f.Bins, b => Assert.InRange(b, 0f, 1f));
        });
        Assert.True(frames[^1].Bins.Max() > 0.2f);
        Assert.False(frames[^1].Bins.SequenceEqual(frames[^10].Bins)); // animated

        sub.Dispose();
        Assert.False(spectrum.IsPolling);
        Assert.Equal(0, spectrum.SubscriberCount);
        int count = frames.Count;
        h.Clock.Advance(1.0);
        Assert.Equal(count, frames.Count);
        Assert.Equal(0, h.Clock.PendingCount);
    }

    [Fact]
    public void LogBandCenters_AreLogSpacedWithinRange()
    {
        var c = SpectrumService.LogBandCenters(48);
        Assert.Equal(48, c.Length);
        Assert.True(c[0] > 20 && c[^1] < 20000);
        double ratio = c[1] / c[0];
        for (int i = 2; i < c.Length; i++) Assert.Equal(ratio, c[i] / c[i - 1], 6);
        Assert.Empty(SpectrumService.LogBandCenters(0));
    }

    [Fact]
    public void EngineWithoutV2_DeliversSilentFrames()
    {
        using var h = new JamHarness();
        IAudioEngine v1 = new V1OnlyEngine(h.Engine);
        Assert.Equal(EngineResult.Unsupported, v1.JamStart());
        Assert.False(v1.TryGetJamStatus(out var st));
        Assert.Equal(-1, st.BeatIndex);
        Assert.Equal(EngineResult.Unsupported, v1.SetSleepFade(0.5f));
        using var spectrum = new SpectrumService(v1, h.Clock);
        SpectrumFrame? frame = null;
        using var sub = spectrum.Subscribe("x.exe", f => frame = f, 16);
        Assert.NotNull(frame);
        Assert.All(frame!.Bins, b => Assert.Equal(0f, b));
    }

    /// <summary>Forwards the v1 surface only, so the default interface methods (ABI v2) are exercised.</summary>
    private sealed class V1OnlyEngine : IAudioEngine
    {
        private readonly IAudioEngine _inner;

        public V1OnlyEngine(IAudioEngine inner) => _inner = inner;

        public int AbiVersion => 1;
        public bool IsInitialized => _inner.IsInitialized;
        public EngineTier Tier => _inner.Tier;
        public bool IsVirtualSinkInstalled => _inner.IsVirtualSinkInstalled;
        public bool IsMediaKeyHookActive => _inner.IsMediaKeyHookActive;

        public event EventHandler<DeviceChangedEventArgs>? DeviceChanged { add => _inner.DeviceChanged += value; remove => _inner.DeviceChanged -= value; }
        public event EventHandler<SessionChangedEventArgs>? SessionChanged { add => _inner.SessionChanged += value; remove => _inner.SessionChanged -= value; }
        public event EventHandler<MediaKeyEventArgs>? MediaKey { add => _inner.MediaKey += value; remove => _inner.MediaKey -= value; }
        public event EventHandler<EngineLogEventArgs>? Log { add => _inner.Log += value; remove => _inner.Log -= value; }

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
        public EngineResult SetGlobalDspSettings(bool c, bool e) => _inner.SetGlobalDspSettings(c, e);
        public EngineResult SetSystemSoundsVolume(float volume01) => _inner.SetSystemSoundsVolume(volume01);
        public float? GetSystemSoundsVolume() => _inner.GetSystemSoundsVolume();
        public EngineResult EnableMediaKeyHook(bool enabled) => _inner.EnableMediaKeyHook(enabled);
        public EngineResult PlayVolumeFeedback(float volume01) => _inner.PlayVolumeFeedback(volume01);
        public void Dispose() { }
    }
}
