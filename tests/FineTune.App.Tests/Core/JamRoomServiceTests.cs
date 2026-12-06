// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;
using FineTune.Services;

namespace FineTune.Tests.Core;

/// <summary>
/// Fully scriptable IAudioEngine for the v2 services: the v1 surface is inert, the Jam / recorder / spectrum calls
/// return whatever the test sets and are counted.
/// </summary>
internal sealed class ScriptedEngine : IAudioEngine
{
    private int _nextRecordingId = 1;

    public int AbiVersion => 2;
    public bool IsInitialized => true;
    public EngineTier Tier => EngineTier.FullDsp;
    public bool IsVirtualSinkInstalled => false;
    public bool IsMediaKeyHookActive => false;

    public event EventHandler<DeviceChangedEventArgs>? DeviceChanged { add { } remove { } }
    public event EventHandler<SessionChangedEventArgs>? SessionChanged { add { } remove { } }
    public event EventHandler<MediaKeyEventArgs>? MediaKey { add { } remove { } }
    public event EventHandler<EngineLogEventArgs>? Log { add { } remove { } }

    // ---- Jam
    public EngineResult ConfigureResult { get; set; } = EngineResult.Ok;
    public EngineResult StartResult { get; set; } = EngineResult.Ok;
    public JamStatus JamStatus { get; set; } = JamStatus.Stopped;
    public bool JamStatusAvailable { get; set; } = true;
    public List<JamEngineConfig> Configs { get; } = new();
    public int StartCalls { get; private set; }
    public int StopCalls { get; private set; }
    public int StatusCalls { get; private set; }

    // ---- recorder
    public EngineResult StartRecordingResult { get; set; } = EngineResult.Ok;
    public List<RecordingRequest> RecordingRequests { get; } = new();
    public List<int> StoppedRecordings { get; } = new();
    public Dictionary<int, RecordingStatus> RecordingStatuses { get; } = new();

    // ---- spectrum
    public Func<string, int, float[]>? Spectrum { get; set; }
    public int SpectrumCalls { get; private set; }

    public static JamStatus Running(float latencyMs = 10, int countIn = 0)
        => JamStatus.Stopped with { IsRunning = true, SampleRate = 48000, LatencyMs = latencyMs, CountInBeatsRemaining = countIn };

    public EngineResult JamConfigure(JamEngineConfig config)
    {
        Configs.Add(config);
        return ConfigureResult;
    }

    public EngineResult JamStart()
    {
        StartCalls++;
        return StartResult;
    }

    public EngineResult JamStop()
    {
        StopCalls++;
        JamStatus = JamStatus.Stopped;
        return EngineResult.Ok;
    }

    public bool TryGetJamStatus(out JamStatus status)
    {
        StatusCalls++;
        status = JamStatus;
        return JamStatusAvailable;
    }

    public EngineResult StartRecording(RecordingRequest request, out int recordingId)
    {
        RecordingRequests.Add(request);
        recordingId = 0;
        if (!StartRecordingResult.IsSuccess()) return StartRecordingResult;
        recordingId = _nextRecordingId++;
        RecordingStatuses[recordingId] = new RecordingStatus
        {
            State = request.CountInBars > 0 ? RecordingState.CountIn : RecordingState.Recording,
            Source = request.Source,
            SampleRate = 48000,
            Channels = 2,
            FilePath = request.FilePath,
        };
        return EngineResult.Ok;
    }

    public EngineResult StopRecording(int recordingId)
    {
        StoppedRecordings.Add(recordingId);
        return RecordingStatuses.Remove(recordingId) ? EngineResult.Ok : EngineResult.NotFound;
    }

    public bool TryGetRecordingStatus(int recordingId, out RecordingStatus status)
        => RecordingStatuses.TryGetValue(recordingId, out status);

    public int GetAppSpectrum(string appId, Span<float> bins)
    {
        SpectrumCalls++;
        if (Spectrum is null) return 0;
        var src = Spectrum(appId, bins.Length);
        int n = Math.Min(src.Length, bins.Length);
        src.AsSpan(0, n).CopyTo(bins);
        return n;
    }

    public EngineResult SetSleepFade(float gain01) => EngineResult.Ok;

    // ---- inert v1 surface
    public EngineResult Initialize(string journalPath) => EngineResult.Ok;
    public EngineResult Shutdown() => EngineResult.Ok;
    public EngineResult RunOrphanCleanup() => EngineResult.Ok;
    public IReadOnlyList<AudioDeviceInfo> EnumerateDevices(DataFlow flow) => Array.Empty<AudioDeviceInfo>();
    public EngineResult SetDefaultDevice(string uid, DataFlow flow) => EngineResult.Ok;

    public bool TryGetDeviceVolume(string uid, out float volume01, out bool muted)
    {
        volume01 = 1;
        muted = false;
        return false;
    }

    public EngineResult SetDeviceVolume(string uid, float volume01) => EngineResult.Ok;
    public EngineResult SetDeviceMute(string uid, bool muted) => EngineResult.Ok;
    public EngineResult SetDeviceVolumeTierOverride(string uid, VolumeTier? tier) => EngineResult.Ok;
    public VolumeTier GetEffectiveVolumeTier(string uid) => VolumeTier.Hardware;
    public EngineResult FlushDdc() => EngineResult.Ok;
    public IReadOnlyList<uint> GetSupportedSampleRates(string uid) => Array.Empty<uint>();
    public EngineResult SetDeviceSampleRate(string uid, uint sampleRate) => EngineResult.Ok;
    public EngineResult SetDeviceAutoEQ(string uid, AutoEQProfile? profile, bool enabled, bool preampEnabled) => EngineResult.Ok;
    public IReadOnlyList<AudioSessionInfo> EnumerateSessions() => Array.Empty<AudioSessionInfo>();
    public EngineResult SetAppState(AppAudioState state) => EngineResult.Ok;
    public EngineResult SetAppIgnored(string appId, bool ignored) => EngineResult.Ok;
    public float GetAppPeak(string appId) => 0;
    public float GetDevicePeak(string uid) => 0;
    public EngineResult SetGlobalDspSettings(bool loudnessCompensationEnabled, bool loudnessEqualizationEnabled) => EngineResult.Ok;
    public EngineResult SetSystemSoundsVolume(float volume01) => EngineResult.Ok;
    public float? GetSystemSoundsVolume() => null;
    public EngineResult EnableMediaKeyHook(bool enabled) => EngineResult.Ok;
    public EngineResult PlayVolumeFeedback(float volume01) => EngineResult.Ok;
    public void Dispose() { }
}

/// <summary>ScriptedEngine + settings in a temp folder + recorder + jam service on a ManualClock.</summary>
internal sealed class ScriptedJam : IDisposable
{
    private readonly TempDir _dir = new();

    public ScriptedJam(Action<JamRoomSettings>? seed = null)
    {
        Settings = new SettingsManager(_dir.File("settings.json"), Clock);
        Settings.Load();
        Folder = _dir.File("Jams");
        Settings.Update(s =>
        {
            s.Recorder.OutputFolder = Folder;
            seed?.Invoke(s.JamRoom);
        });
        Recorder = new RecordingService(Engine, Settings, Clock);
        Jam = new JamRoomService(Engine, Settings, Recorder, Clock);
    }

    public ManualClock Clock { get; } = new();
    public ScriptedEngine Engine { get; } = new();
    public SettingsManager Settings { get; }
    public RecordingService Recorder { get; }
    public JamRoomService Jam { get; }
    public string Folder { get; }

    public void GoLive()
    {
        Engine.JamStatus = ScriptedEngine.Running();
        Assert.Equal(EngineResult.Ok, Jam.Start());
        Assert.Equal(JamRoomState.Live, Jam.State);
    }

    public void Dispose()
    {
        Jam.Dispose();
        Recorder.Dispose();
        Settings.Dispose();
        _dir.Dispose();
    }
}

public class JamRoomServiceStateTests
{
    [Fact]
    public void InitialState_IsIdle_NotPolling()
    {
        using var h = new ScriptedJam();
        Assert.Equal(JamRoomState.Idle, h.Jam.State);
        Assert.True(h.Jam.CanStart);
        Assert.False(h.Jam.CanStop);
        Assert.False(h.Jam.CanRecord);
        Assert.False(h.Jam.IsPolling);
        Assert.Null(h.Jam.ActiveRecording);
        Assert.Equal(0, h.Engine.StatusCalls);
    }

    [Fact]
    public void Start_ConfiguresFromSettings_ThenGoesLive()
    {
        using var h = new ScriptedJam(s =>
        {
            s.MetronomeBpm = 132;
            s.TimeSignature = TimeSignature.SixEight;
        });
        var changes = new List<string?>();
        h.Jam.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        h.GoLive();

        var cfg = Assert.Single(h.Engine.Configs);
        Assert.Equal(132, cfg.Bpm);
        Assert.Equal(6, cfg.BeatsPerBar);
        Assert.Equal(1, h.Engine.StartCalls);
        Assert.False(h.Jam.CanStart);
        Assert.True(h.Jam.CanStop);
        Assert.True(h.Jam.CanRecord);
        Assert.Contains(nameof(JamRoomService.State), changes);
        Assert.Contains(nameof(JamRoomService.CanRecord), changes);
    }

    [Fact]
    public void Start_WhileActive_IsNoOp()
    {
        using var h = new ScriptedJam();
        h.GoLive();
        Assert.Equal(EngineResult.Ok, h.Jam.Start());
        Assert.Equal(1, h.Engine.StartCalls);
    }

    [Fact]
    public void Starting_BecomesLive_WhenStatusReportsRunning()
    {
        using var h = new ScriptedJam();
        Assert.Equal(EngineResult.Ok, h.Jam.Start());
        Assert.Equal(JamRoomState.Starting, h.Jam.State);
        Assert.False(h.Jam.CanRecord);
        Assert.True(h.Jam.CanStop);

        h.Clock.Advance(TimeSpan.FromMilliseconds(500));
        Assert.Equal(JamRoomState.Starting, h.Jam.State);

        h.Engine.JamStatus = ScriptedEngine.Running();
        h.Clock.Advance(JamRoomService.StartCheckInterval);
        Assert.Equal(JamRoomState.Live, h.Jam.State);
        Assert.Null(h.Jam.ErrorMessage);
    }

    [Fact]
    public void Starting_TimesOut_ToError_AndStopsEngine()
    {
        using var h = new ScriptedJam();
        h.Jam.Start();
        h.Clock.Advance(JamRoomService.StartTimeout - TimeSpan.FromMilliseconds(100));
        Assert.Equal(JamRoomState.Starting, h.Jam.State);

        h.Clock.Advance(TimeSpan.FromMilliseconds(200));
        Assert.Equal(JamRoomState.Error, h.Jam.State);
        Assert.Contains("did not start", h.Jam.ErrorMessage);
        Assert.Equal(1, h.Engine.StopCalls);
        Assert.True(h.Jam.CanStart);

        // Retry from Error works.
        h.Engine.JamStatus = ScriptedEngine.Running();
        Assert.Equal(EngineResult.Ok, h.Jam.Start());
        Assert.Equal(JamRoomState.Live, h.Jam.State);
        Assert.Null(h.Jam.ErrorMessage);
    }

    [Fact]
    public void Starting_StatusReportsFailure_GoesToError()
    {
        using var h = new ScriptedJam();
        h.Jam.Start();
        h.Engine.JamStatus = JamStatus.Stopped with { HasFailed = true, LastError = unchecked((int)0x88890004) };
        h.Clock.Advance(JamRoomService.StartCheckInterval);
        Assert.Equal(JamRoomState.Error, h.Jam.State);
        Assert.Contains("failed to start", h.Jam.ErrorMessage);
    }

    [Theory]
    [InlineData(true, EngineResult.Unsupported, "engine v2")]
    [InlineData(true, EngineResult.NotFound, "not available")]
    [InlineData(false, EngineResult.DeviceInUse, "exclusive mode")]
    [InlineData(false, EngineResult.Fail, "Could not start")]
    public void EngineFailures_GoToError_WithMessage(bool failConfigure, EngineResult failure, string fragment)
    {
        using var h = new ScriptedJam();
        if (failConfigure) h.Engine.ConfigureResult = failure;
        else h.Engine.StartResult = failure;

        Assert.Equal(failure, h.Jam.Start());
        Assert.Equal(JamRoomState.Error, h.Jam.State);
        Assert.Contains(fragment, h.Jam.ErrorMessage);
        Assert.False(h.Jam.IsPolling);
        Assert.Equal(failConfigure ? 0 : 1, h.Engine.StartCalls);
    }

    [Fact]
    public void Stop_FromAnyActiveState_ReturnsToIdle()
    {
        using var h = new ScriptedJam();
        h.Jam.Start(); // Starting
        h.Jam.Stop();
        Assert.Equal(JamRoomState.Idle, h.Jam.State);
        Assert.Equal(1, h.Engine.StopCalls);
        h.Clock.Advance(JamRoomService.StartTimeout * 2);
        Assert.Equal(JamRoomState.Idle, h.Jam.State); // start watchdog cancelled

        h.GoLive();
        h.Jam.Stop();
        Assert.Equal(JamRoomState.Idle, h.Jam.State);
        Assert.False(h.Jam.Status.IsRunning);

        h.Jam.Stop(); // idempotent
        Assert.Equal(2, h.Engine.StopCalls);
    }

    [Fact]
    public void Stop_FromError_ClearsMessage_WithoutSecondEngineStop()
    {
        using var h = new ScriptedJam();
        h.Engine.StartResult = EngineResult.Fail;
        h.Jam.Start();
        int stops = h.Engine.StopCalls;
        h.Jam.Stop();
        Assert.Equal(JamRoomState.Idle, h.Jam.State);
        Assert.Null(h.Jam.ErrorMessage);
        Assert.Equal(stops, h.Engine.StopCalls);
    }

    [Fact]
    public void Dispose_StopsRoom_AndFurtherStartThrows()
    {
        var h = new ScriptedJam();
        h.GoLive();
        h.Jam.Dispose();
        Assert.Equal(JamRoomState.Idle, h.Jam.State);
        Assert.Throws<ObjectDisposedException>(() => h.Jam.Start());
        h.Dispose();
    }
}

public class JamRoomServicePollingTests
{
    [Fact]
    public void PollsAt30Hz_OnlyWhileVisibleAndActive()
    {
        using var h = new ScriptedJam();
        int updates = 0;
        h.Jam.StatusUpdated += (_, _) => updates++;

        h.Jam.SetVisible(true);
        Assert.True(h.Jam.IsVisible);
        Assert.False(h.Jam.IsPolling);
        h.Clock.Advance(1.0);
        Assert.Equal(0, updates);

        h.GoLive();
        Assert.True(h.Jam.IsPolling);
        h.Clock.Advance(1.0);
        // 33 ms interval → 30 polls in one second (±1 for boundary alignment).
        Assert.InRange(updates, 29, 31);

        h.Jam.SetVisible(false);
        Assert.False(h.Jam.IsPolling);
        int before = updates;
        h.Clock.Advance(2.0);
        Assert.Equal(before, updates);

        h.Jam.SetVisible(true); // immediate refresh on show
        Assert.Equal(before + 1, updates);
        Assert.True(h.Jam.IsPolling);

        h.Jam.Stop();
        Assert.False(h.Jam.IsPolling);
        before = updates;
        h.Clock.Advance(1.0);
        Assert.Equal(before, updates);
    }

    [Fact]
    public void HiddenRoom_IsNeverPolled_WhileLive()
    {
        using var h = new ScriptedJam();
        h.GoLive();
        int calls = h.Engine.StatusCalls;
        h.Clock.Advance(5.0);
        Assert.False(h.Jam.IsPolling);
        Assert.Equal(calls, h.Engine.StatusCalls);
    }

    [Fact]
    public void VisibleStartingRoom_IsPolled_AndGoesLiveFromPoll()
    {
        using var h = new ScriptedJam();
        h.Jam.SetVisible(true);
        h.Jam.Start();
        Assert.Equal(JamRoomState.Starting, h.Jam.State);
        Assert.True(h.Jam.IsPolling);

        h.Engine.JamStatus = ScriptedEngine.Running(latencyMs: 42);
        h.Jam.PollNow();
        Assert.Equal(JamRoomState.Live, h.Jam.State);
        Assert.True(h.Jam.IsLatencyHigh);
    }

    [Fact]
    public void LatencyWarning_FollowsThreshold()
    {
        using var h = new ScriptedJam();
        h.GoLive();
        h.Jam.SetVisible(true);
        h.Engine.JamStatus = ScriptedEngine.Running(latencyMs: (float)JamRoomService.LatencyWarningMs);
        h.Jam.PollNow();
        Assert.False(h.Jam.IsLatencyHigh);
        h.Engine.JamStatus = ScriptedEngine.Running(latencyMs: 31);
        h.Jam.PollNow();
        Assert.True(h.Jam.IsLatencyHigh);
        Assert.Equal(31f, h.Jam.Status.LatencyMs);
    }

    [Fact]
    public void LostStream_WhileRecording_FinalizesRecording_AndGoesToError()
    {
        using var h = new ScriptedJam();
        h.GoLive();
        h.Jam.SetVisible(true);
        Assert.Equal(EngineResult.Ok, h.Jam.StartRecording());
        int id = h.Jam.ActiveRecording!.Id;
        RecordingInfo? finished = null;
        h.Recorder.RecordingFinished += (_, i) => finished = i;

        h.Engine.JamStatus = JamStatus.Stopped with { LastError = 0x1234 };
        h.Clock.Advance(JamRoomService.PollInterval);

        Assert.Equal(JamRoomState.Error, h.Jam.State);
        Assert.Contains("0x00001234", h.Jam.ErrorMessage);
        Assert.Contains(id, h.Engine.StoppedRecordings);
        Assert.NotNull(finished);
        Assert.Null(h.Jam.ActiveRecording);
        Assert.False(h.Recorder.IsRecording);
        Assert.False(h.Jam.IsPolling);
    }

    [Fact]
    public void StatusUnavailable_WhileLive_IsTreatedAsLostStream()
    {
        using var h = new ScriptedJam();
        h.GoLive();
        h.Engine.JamStatusAvailable = false;
        h.Jam.PollNow();
        Assert.Equal(JamRoomState.Error, h.Jam.State);
        Assert.Contains("stopped", h.Jam.ErrorMessage);
    }
}

public class JamRoomServiceRecordingTests
{
    [Fact]
    public void StartRecording_RequiresLive()
    {
        using var h = new ScriptedJam();
        Assert.Equal(EngineResult.NotInitialized, h.Jam.StartRecording());
        h.Jam.Start(); // Starting
        Assert.Equal(EngineResult.NotInitialized, h.Jam.StartRecording());
        Assert.Empty(h.Engine.RecordingRequests);
    }

    [Theory]
    [InlineData(JamRecordSource.Mix, RecordingSource.JamMix, "FineTune Jam 20")]
    [InlineData(JamRecordSource.Input, RecordingSource.JamInput, "FineTune Jam (input) 20")]
    [InlineData(JamRecordSource.Backing, RecordingSource.JamBacking, "FineTune Jam (backing) 20")]
    public void StartRecording_UsesRecordSource_AndTimestampedName(JamRecordSource src, RecordingSource expected, string prefix)
    {
        using var h = new ScriptedJam(s => s.RecordSource = src);
        h.GoLive();
        Assert.Equal(EngineResult.Ok, h.Jam.StartRecording());

        Assert.Equal(JamRoomState.Recording, h.Jam.State);
        Assert.False(h.Jam.CanRecord);
        var req = Assert.Single(h.Engine.RecordingRequests);
        Assert.Equal(expected, req.Source);
        Assert.Null(req.AppId);
        Assert.Equal(h.Folder, Path.GetDirectoryName(req.FilePath));
        Assert.StartsWith(prefix, Path.GetFileName(req.FilePath));
        Assert.EndsWith(".wav", req.FilePath);
        Assert.Same(h.Recorder.ActiveRecordings.Single(), h.Jam.ActiveRecording);

        // Second call while recording is a no-op.
        Assert.Equal(EngineResult.Ok, h.Jam.StartRecording());
        Assert.Single(h.Engine.RecordingRequests);
    }

    [Theory]
    [InlineData(true, 2, 2)]
    [InlineData(false, 2, 0)]
    public void CountIn_OnlyWithMetronome(bool metronome, int bars, int expected)
    {
        using var h = new ScriptedJam(s =>
        {
            s.MetronomeEnabled = metronome;
            s.CountInBars = bars;
        });
        h.GoLive();
        h.Jam.StartRecording();
        Assert.Equal(expected, h.Engine.RecordingRequests.Single().CountInBars);
        Assert.Equal(expected > 0, h.Jam.IsCountingIn);
    }

    [Fact]
    public void CountIn_ReportsBeatsRemaining_UntilEngineStartsWriting()
    {
        using var h = new ScriptedJam(s =>
        {
            s.MetronomeEnabled = true;
            s.CountInBars = 1;
        });
        h.GoLive();
        h.Jam.SetVisible(true);
        h.Jam.StartRecording();
        int id = h.Jam.ActiveRecording!.Id;

        h.Engine.JamStatus = ScriptedEngine.Running(countIn: 3);
        h.Jam.PollNow();
        Assert.True(h.Jam.IsCountingIn);
        Assert.Equal(3, h.Jam.CountInBeatsRemaining);

        var changed = new List<string?>();
        h.Jam.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        h.Engine.RecordingStatuses[id] = h.Engine.RecordingStatuses[id] with { State = RecordingState.Recording, Seconds = 0.1 };
        h.Engine.JamStatus = ScriptedEngine.Running(countIn: 0);
        h.Clock.Advance(RecordingService.StatusInterval);

        Assert.False(h.Jam.IsCountingIn);
        Assert.Equal(0, h.Jam.CountInBeatsRemaining);
        Assert.Contains(nameof(JamRoomService.IsCountingIn), changed);
    }

    [Fact]
    public void StopRecording_ReturnsInfo_AndGoesBackToLive()
    {
        using var h = new ScriptedJam();
        h.GoLive();
        h.Jam.StartRecording();
        string path = h.Jam.ActiveRecording!.FilePath;

        var info = h.Jam.StopRecording();
        Assert.NotNull(info);
        Assert.Equal(path, info!.FilePath);
        Assert.Equal(RecordingSource.JamMix, info.Source);
        Assert.Equal(JamRoomState.Live, h.Jam.State);
        Assert.Null(h.Jam.ActiveRecording);
        Assert.True(h.Jam.CanRecord);

        Assert.Null(h.Jam.StopRecording()); // nothing to stop
    }

    [Fact]
    public void StartRecordingFailure_KeepsLive_WithMessage()
    {
        using var h = new ScriptedJam();
        h.GoLive();
        h.Engine.StartRecordingResult = EngineResult.DeviceInUse;
        Assert.Equal(EngineResult.DeviceInUse, h.Jam.StartRecording());
        Assert.Equal(JamRoomState.Live, h.Jam.State);
        Assert.Contains("Recording could not start", h.Jam.ErrorMessage);
        Assert.Null(h.Jam.ActiveRecording);
    }

    [Fact]
    public void WriterFailure_DetectedByRecorder_ReturnsRoomToLive()
    {
        using var h = new ScriptedJam();
        h.GoLive();
        h.Jam.StartRecording();
        int id = h.Jam.ActiveRecording!.Id;

        h.Engine.RecordingStatuses[id] = h.Engine.RecordingStatuses[id] with { State = RecordingState.Failed, Error = EngineResult.Fail };
        h.Clock.Advance(RecordingService.StatusInterval);

        Assert.Equal(JamRoomState.Live, h.Jam.State);
        Assert.Null(h.Jam.ActiveRecording);
        Assert.Contains("stopped", h.Jam.ErrorMessage);
        Assert.False(h.Recorder.IsRecording);
    }

    [Fact]
    public void RecordingStoppedElsewhere_ReturnsRoomToLive()
    {
        using var h = new ScriptedJam();
        h.GoLive();
        h.Jam.StartRecording();
        int id = h.Jam.ActiveRecording!.Id;

        Assert.NotNull(h.Recorder.Stop(id)); // e.g. the header recording chip
        Assert.Equal(JamRoomState.Live, h.Jam.State);
        Assert.Null(h.Jam.ActiveRecording);
        Assert.True(h.Jam.CanRecord);
    }

    [Fact]
    public void Stop_WhileRecording_StopsRecordingFirst()
    {
        using var h = new ScriptedJam();
        h.GoLive();
        h.Jam.StartRecording();
        int id = h.Jam.ActiveRecording!.Id;
        h.Jam.Stop();
        Assert.Contains(id, h.Engine.StoppedRecordings);
        Assert.Equal(JamRoomState.Idle, h.Jam.State);
        Assert.False(h.Recorder.IsRecording);
    }
}

public class JamRoomServiceSettingsTests
{
    [Fact]
    public void UpdateSettings_Persists_NormalizesAndReconfiguresOnlyWhenActive()
    {
        using var h = new ScriptedJam();
        h.Jam.UpdateSettings(s => s.MetronomeBpm = 999);
        Assert.Equal(JamRoomSettings.MaxBpm, h.Jam.Settings.MetronomeBpm);
        Assert.Equal(JamRoomSettings.MaxBpm, h.Settings.Data.JamRoom.MetronomeBpm);
        Assert.Empty(h.Engine.Configs);

        h.GoLive();
        h.Jam.UpdateSettings(s => s.InputGainDb = 6);
        Assert.Equal(2, h.Engine.Configs.Count);
        Assert.Equal(6f, h.Engine.Configs[^1].InputGainDb);
    }

    [Fact]
    public void Settings_ReturnsDetachedCopy()
    {
        using var h = new ScriptedJam();
        var copy = h.Jam.Settings;
        copy.MetronomeBpm = 50;
        Assert.NotEqual(50, h.Settings.Data.JamRoom.MetronomeBpm);
    }

    [Fact]
    public void ReconfigureFailure_SetsErrorMessage_ButStaysLive()
    {
        using var h = new ScriptedJam();
        h.GoLive();
        h.Engine.ConfigureResult = EngineResult.InvalidArg;
        h.Jam.UpdateSettings(s => s.ReverbMix = 0.5);
        Assert.Equal(JamRoomState.Live, h.Jam.State);
        Assert.Contains("Jam Room settings", h.Jam.ErrorMessage);
    }

    [Fact]
    public void Tap_AveragesIntervals_AndSetsBpm()
    {
        using var h = new ScriptedJam(s => s.MetronomeBpm = 100);
        Assert.Null(h.Jam.Tap());
        Assert.Equal(100, h.Jam.Settings.MetronomeBpm);

        // Intervals 0.5, 0.5, 0.4, 0.6 → mean 0.5 s → 120 BPM.
        foreach (double gap in new[] { 0.5, 0.5, 0.4, 0.6 })
        {
            h.Clock.Advance(gap);
            h.Jam.Tap();
        }
        Assert.Equal(120.0, h.Jam.TapTempo.Bpm);
        Assert.Equal(120, h.Jam.Settings.MetronomeBpm);
        Assert.Equal(5, h.Jam.TapTempo.TapCount);
    }

    [Fact]
    public void Tap_AfterLongPause_StartsOver()
    {
        using var h = new ScriptedJam(s => s.MetronomeBpm = 100);
        h.Jam.Tap();
        h.Clock.Advance(0.5);
        Assert.Equal(120.0, h.Jam.Tap());
        h.Clock.Advance(TapTempo.ResetGap + TimeSpan.FromMilliseconds(1));
        Assert.Null(h.Jam.Tap());
        Assert.Equal(1, h.Jam.TapTempo.TapCount);
        h.Clock.Advance(1.0);
        Assert.Equal(60.0, h.Jam.Tap());
        Assert.Equal(60, h.Jam.Settings.MetronomeBpm);
    }

    [Fact]
    public void Tap_LiveRoom_ReconfiguresEngineBpm()
    {
        using var h = new ScriptedJam();
        h.GoLive();
        h.Jam.Tap();
        h.Clock.Advance(0.25);
        h.Jam.Tap();
        Assert.Equal(240, h.Engine.Configs[^1].Bpm);
    }
}

public class JamTapTempoAveragingTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void KeepsOnlyLastFourIntervals()
    {
        var t = new TapTempo();
        var at = T0;
        t.Tap(at);
        // One slow interval (1 s) followed by four fast ones (0.5 s): the slow one drops out.
        at += TimeSpan.FromSeconds(1);
        t.Tap(at);
        for (int i = 0; i < 4; i++)
        {
            at += TimeSpan.FromSeconds(0.5);
            t.Tap(at);
        }
        Assert.Equal(120.0, t.Bpm);
    }

    [Fact]
    public void RoundsToTenth_AndClampsRange()
    {
        var t = new TapTempo();
        t.Tap(T0);
        Assert.Equal(Math.Round(60.0 / 0.7, 1), t.Tap(T0 + TimeSpan.FromSeconds(0.7)));

        var fast = new TapTempo();
        fast.Tap(T0);
        Assert.Equal(JamRoomSettings.MaxBpm, fast.Tap(T0 + TimeSpan.FromMilliseconds(50)));

        var slow = new TapTempo();
        slow.Tap(T0);
        // Exactly the reset gap is still a valid interval: 2 s → 30 BPM, the slowest tap tempo.
        Assert.Equal(JamRoomSettings.MinBpm, slow.Tap(T0 + TapTempo.ResetGap));
    }

    [Fact]
    public void NonIncreasingTimestamp_Resets()
    {
        var t = new TapTempo();
        t.Tap(T0);
        t.Tap(T0 + TimeSpan.FromSeconds(0.5));
        Assert.Null(t.Tap(T0 + TimeSpan.FromSeconds(0.5)));
        Assert.Equal(1, t.TapCount);
        t.Reset();
        Assert.Equal(0, t.TapCount);
        Assert.Null(t.Bpm);
    }
}
