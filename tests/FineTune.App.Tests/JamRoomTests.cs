// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;
using FineTune.Services;

namespace FineTune.Tests;

/// <summary>Fake engine + settings + recorder + jam service on a ManualClock; recordings go to a temp folder.</summary>
internal sealed class JamHarness : IDisposable
{
    private readonly TempDir _dir = new();

    public JamHarness(Action<JamRoomSettings>? seed = null)
    {
        Clock = new ManualClock();
        Engine = new FakeAudioEngine();
        Engine.Initialize(_dir.File("journal.json"));
        var start = Clock.UtcNow;
        Engine.AnimationClock = () => (Clock.UtcNow - start).TotalSeconds;
        Settings = new SettingsManager(_dir.File("settings.json"), Clock);
        Settings.Load();
        RecordingsFolder = _dir.File("Jams");
        Settings.Update(s =>
        {
            s.Recorder.OutputFolder = RecordingsFolder;
            seed?.Invoke(s.JamRoom);
        });
        Recorder = new RecordingService(Engine, Settings, Clock);
        Jam = new JamRoomService(Engine, Settings, Recorder, Clock);
    }

    public ManualClock Clock { get; }
    public FakeAudioEngine Engine { get; }
    public SettingsManager Settings { get; }
    public RecordingService Recorder { get; }
    public JamRoomService Jam { get; }
    public string RecordingsFolder { get; }
    public string SettingsPath => Settings.SettingsPath;

    public void Dispose()
    {
        Jam.Dispose();
        Recorder.Dispose();
        Settings.Dispose();
        Engine.Dispose();
        _dir.Dispose();
    }
}

public class JamRoomStateMachineTests
{
    [Fact]
    public void Start_GoesLive_ThenStop_GoesIdle()
    {
        using var h = new JamHarness(s => s.MetronomeBpm = 128);
        var states = new List<JamRoomState>();
        h.Jam.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(JamRoomService.State)) states.Add(h.Jam.State); };
        Assert.True(h.Jam.CanStart);
        Assert.Equal(EngineResult.Ok, h.Jam.Start());
        Assert.Equal(JamRoomState.Live, h.Jam.State);
        Assert.Equal(new[] { JamRoomState.Starting, JamRoomState.Live }, states);
        Assert.Equal(128, h.Engine.JamConfig!.Bpm);
        Assert.True(h.Engine.IsJamRunning);
        Assert.True(h.Jam.CanRecord);
        Assert.False(h.Jam.CanStart);

        h.Jam.Stop();
        Assert.Equal(JamRoomState.Idle, h.Jam.State);
        Assert.False(h.Engine.IsJamRunning);
        Assert.False(h.Jam.Status.IsRunning);
    }

    [Fact]
    public void DelayedStream_StaysStarting_UntilRunning()
    {
        using var h = new JamHarness();
        h.Engine.JamReportsRunningImmediately = false;
        h.Jam.Start();
        Assert.Equal(JamRoomState.Starting, h.Jam.State);
        h.Clock.Advance(0.2);
        Assert.Equal(JamRoomState.Starting, h.Jam.State);
        h.Engine.SimulateJamStreamStarted();
        h.Clock.Advance(0.06);
        Assert.Equal(JamRoomState.Live, h.Jam.State);
        Assert.False(h.Jam.IsPolling); // not visible → no polling
        h.Clock.Advance(1.0);          // start check stopped, settings debounce flushed
        Assert.Equal(0, h.Clock.PendingCount);
    }

    [Fact]
    public void StartTimeout_GoesToError_AndCanRestart()
    {
        using var h = new JamHarness();
        h.Engine.JamReportsRunningImmediately = false;
        h.Jam.Start();
        h.Clock.Advance(JamRoomService.StartTimeout + TimeSpan.FromMilliseconds(100));
        Assert.Equal(JamRoomState.Error, h.Jam.State);
        Assert.False(string.IsNullOrEmpty(h.Jam.ErrorMessage));
        Assert.True(h.Jam.CanStart);
        Assert.False(h.Engine.IsJamRunning);

        h.Engine.JamReportsRunningImmediately = true;
        Assert.Equal(EngineResult.Ok, h.Jam.Start());
        Assert.Equal(JamRoomState.Live, h.Jam.State);
        Assert.Null(h.Jam.ErrorMessage);
    }

    [Theory]
    [InlineData(EngineResult.DeviceInUse, "exclusive")]
    [InlineData(EngineResult.Unsupported, "engine v2")]
    public void EngineFailure_GoesToError_WithMessage(EngineResult failure, string fragment)
    {
        using var h = new JamHarness();
        h.Engine.JamStartResult = failure;
        Assert.Equal(failure, h.Jam.Start());
        Assert.Equal(JamRoomState.Error, h.Jam.State);
        Assert.Contains(fragment, h.Jam.ErrorMessage);
        h.Jam.Stop();
        Assert.Equal(JamRoomState.Idle, h.Jam.State);
        Assert.Null(h.Jam.ErrorMessage);
    }

    [Fact]
    public void Polling_OnlyWhileVisibleAndLive_At30Hz()
    {
        using var h = new JamHarness(s => s.MetronomeEnabled = true);
        int updates = 0;
        h.Jam.StatusUpdated += (_, _) => updates++;

        h.Jam.SetVisible(true);
        Assert.False(h.Jam.IsPolling); // idle → no polling
        h.Clock.Advance(1.0);
        Assert.Equal(0, updates);

        h.Jam.Start();
        Assert.True(h.Jam.IsPolling);
        updates = 0;
        h.Clock.Advance(1.0);
        Assert.InRange(updates, 28, 32);
        Assert.True(h.Jam.Status.IsRunning);
        Assert.True(h.Jam.Status.BeatIndex >= 0);

        h.Jam.SetVisible(false);
        Assert.False(h.Jam.IsPolling);
        updates = 0;
        h.Clock.Advance(1.0);
        Assert.Equal(0, updates);
        Assert.Equal(0, h.Clock.PendingCount);
    }

    [Fact]
    public void LostStream_DetectedByPoll_GoesToError()
    {
        using var h = new JamHarness();
        h.Jam.Start();
        h.Jam.SetVisible(true);
        h.Engine.SimulateJamStreamLost();
        h.Clock.Advance(0.05);
        Assert.Equal(JamRoomState.Error, h.Jam.State);
        Assert.False(h.Jam.IsPolling);
        Assert.Contains("stream stopped", h.Jam.ErrorMessage);
    }

    [Fact]
    public void Recording_WithoutCountIn_WritesTimestampedWav()
    {
        using var h = new JamHarness(s => { s.MetronomeEnabled = false; s.RecordSource = JamRecordSource.Mix; });
        Assert.Equal(EngineResult.NotInitialized, h.Jam.StartRecording()); // not live yet
        h.Jam.Start();
        Assert.Equal(EngineResult.Ok, h.Jam.StartRecording());
        Assert.Equal(JamRoomState.Recording, h.Jam.State);
        var session = h.Jam.ActiveRecording!;
        Assert.Equal(RecordingSource.JamMix, session.Source);
        Assert.StartsWith(h.RecordingsFolder, session.FilePath);
        Assert.Matches(@"^FineTune Jam \d{4}-\d{2}-\d{2} \d{2}-\d{2}-\d{2}\.wav$", Path.GetFileName(session.FilePath));

        h.Clock.Advance(2.0);
        Assert.InRange(session.Elapsed.TotalSeconds, 1.7, 2.1);
        var info = h.Jam.StopRecording();
        Assert.Equal(JamRoomState.Live, h.Jam.State);
        Assert.NotNull(info);
        Assert.True(File.Exists(info!.FilePath));
        Assert.Equal(RecordingSource.JamMix, info.Source);
        Assert.True(info.Duration > TimeSpan.Zero);
        Assert.Null(h.Jam.ActiveRecording);
    }

    [Fact]
    public void Recording_CountIn_WaitsOneBar()
    {
        using var h = new JamHarness(s =>
        {
            s.MetronomeEnabled = true;
            s.MetronomeBpm = 100;           // 0.6 s per beat
            s.TimeSignature = TimeSignature.FourFour;
            s.CountInBars = 1;
            s.RecordSource = JamRecordSource.Input;
        });
        h.Jam.Start();
        var countInChanges = 0;
        h.Jam.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(JamRoomService.IsCountingIn)) countInChanges++; };
        h.Jam.StartRecording();
        Assert.Equal(JamRoomState.Recording, h.Jam.State);
        Assert.True(h.Jam.IsCountingIn);
        Assert.False(h.Jam.CanRecord);
        Assert.Contains(h.Engine.Calls, c => c.StartsWith("StartRecording(JamInput") && c.EndsWith(",1)")); // engine-side count-in
        h.Jam.PollNow();
        Assert.Equal(4, h.Jam.CountInBeatsRemaining);

        h.Clock.Advance(1.85);                 // 3 of 4 beats (0.6 s each)
        h.Jam.PollNow();
        Assert.True(h.Jam.IsCountingIn);
        Assert.Equal(1, h.Jam.CountInBeatsRemaining);
        Assert.Equal(TimeSpan.Zero, h.Jam.ActiveRecording!.Elapsed);

        h.Clock.Advance(0.7);                  // count-in over (2.4 s); recorder status poll picks it up
        h.Jam.PollNow();
        Assert.False(h.Jam.IsCountingIn);
        Assert.Equal(0, h.Jam.CountInBeatsRemaining);
        Assert.True(countInChanges >= 2);
        Assert.Equal(JamRoomState.Recording, h.Jam.State);
        Assert.Equal(RecordingSource.JamInput, h.Jam.ActiveRecording!.Source);
        Assert.InRange(h.Jam.ActiveRecording.Elapsed.TotalSeconds, 0.05, 0.2);
        Assert.Contains("(input)", Path.GetFileName(h.Jam.ActiveRecording.FilePath));
    }

    [Fact]
    public void StopDuringCountIn_CancelsRecording()
    {
        using var h = new JamHarness(s => { s.MetronomeEnabled = true; s.CountInBars = 2; });
        h.Jam.Start();
        h.Jam.StartRecording();
        Assert.True(h.Jam.IsCountingIn);
        var info = h.Jam.StopRecording();
        Assert.False(h.Jam.IsCountingIn);
        h.Clock.Advance(10);
        Assert.Equal(JamRoomState.Live, h.Jam.State);
        Assert.Empty(h.Recorder.ActiveRecordings);
        Assert.Equal(TimeSpan.Zero, info!.Duration); // nothing written before the count-in ended
    }

    [Fact]
    public void Stop_WhileRecording_FinalizesFile()
    {
        using var h = new JamHarness();
        h.Jam.Start();
        h.Jam.StartRecording();
        string path = h.Jam.ActiveRecording!.FilePath;
        h.Clock.Advance(0.3);
        h.Jam.Stop();
        Assert.Equal(JamRoomState.Idle, h.Jam.State);
        Assert.True(File.Exists(path));
        Assert.False(h.Recorder.IsRecording);
    }

    [Fact]
    public void UpdateSettings_PersistsAndReconfiguresWhileLive()
    {
        using var h = new JamHarness();
        h.Jam.Start();
        h.Jam.UpdateSettings(s => { s.InputGainDb = 6; s.MetronomeBpm = 500; s.BackingAppId = "spotify.exe"; });
        Assert.Equal(6f, h.Engine.JamConfig!.InputGainDb);
        Assert.Equal(300, h.Engine.JamConfig.Bpm);
        Assert.Equal("spotify.exe", h.Engine.JamConfig.BackingAppId);
        Assert.Equal(300, h.Jam.Settings.MetronomeBpm);
        h.Settings.FlushSync();

        var reloaded = new SettingsManager(h.SettingsPath, new ManualClock());
        reloaded.Load();
        Assert.Equal(6, reloaded.Data.JamRoom.InputGainDb);
        Assert.Equal("spotify.exe", reloaded.Data.JamRoom.BackingAppId);
        reloaded.Dispose();
    }

    [Fact]
    public void Tap_SetsMetronomeBpm()
    {
        using var h = new JamHarness();
        Assert.Null(h.Jam.Tap());
        h.Clock.Advance(0.5);
        Assert.Equal(120, h.Jam.Tap());
        Assert.Equal(120, h.Jam.Settings.MetronomeBpm);
    }

    [Fact]
    public void FakeEngine_ProducesPlausibleAnimatedJamStatus()
    {
        using var h = new JamHarness(s => { s.MetronomeEnabled = true; s.MetronomeBpm = 120; s.TunerEnabled = true; });
        h.Jam.Start();
        var seenNotes = new HashSet<int>();
        float maxPeak = 0, minPeak = 1;
        int lastBeat = -1;
        for (int i = 0; i < 400; i++)
        {
            h.Clock.Advance(0.033);
            h.Jam.PollNow();
            var st = h.Jam.Status;
            Assert.InRange(st.InputPeak, 0f, 1f);
            Assert.InRange(st.OutputPeak, 0f, 1f);
            Assert.True(st.BeatIndex >= lastBeat);
            lastBeat = st.BeatIndex;
            maxPeak = Math.Max(maxPeak, st.InputPeak);
            minPeak = Math.Min(minPeak, st.InputPeak);
            if (st.HasPitch)
            {
                seenNotes.Add(st.TunerNote);
                Assert.InRange(st.TunerCents, -50f, 50f);
                var (note, _) = TunerMath.FromFrequency(st.TunerHz, 440);
                Assert.Equal(st.TunerNote, note);
            }
        }
        Assert.True(maxPeak - minPeak > 0.3f, "input peak animates");
        Assert.InRange(lastBeat, 24, 28);           // ~13.2 s at 120 BPM
        Assert.True(seenNotes.Count >= 4, "tuner cycles through strings");
        Assert.False(h.Jam.IsLatencyHigh);
        h.Engine.JamLatencyMs = 42;
        h.Jam.PollNow();
        Assert.True(h.Jam.IsLatencyHigh);
    }
}

public class TapTempoTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 6, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TwoTapsHalfSecondApart_Is120()
    {
        var t = new TapTempo();
        Assert.Null(t.Tap(T0));
        Assert.Equal(120.0, t.Tap(T0.AddSeconds(0.5)));
        Assert.Equal(2, t.TapCount);
    }

    [Fact]
    public void AveragesLastFourIntervals()
    {
        var t = new TapTempo();
        var at = T0;
        t.Tap(at);
        foreach (var gap in new[] { 1.0, 0.5, 0.5, 0.5, 0.5 }) // first (slow) interval falls out of the window
        {
            at = at.AddSeconds(gap);
            t.Tap(at);
        }
        Assert.Equal(120.0, t.Bpm);

        var u = new TapTempo();
        at = T0;
        u.Tap(at);
        foreach (var gap in new[] { 0.5, 0.6, 0.5, 0.6 })
        {
            at = at.AddSeconds(gap);
            u.Tap(at);
        }
        Assert.Equal(Math.Round(60.0 / 0.55, 1), u.Bpm);
    }

    [Fact]
    public void LongPause_StartsOver()
    {
        var t = new TapTempo();
        t.Tap(T0);
        t.Tap(T0.AddSeconds(0.5));
        Assert.Null(t.Tap(T0.AddSeconds(3.0)));
        Assert.Equal(1, t.TapCount);
        Assert.Null(t.Bpm);
        Assert.Equal(60.0, t.Tap(T0.AddSeconds(4.0)));
    }

    [Fact]
    public void ClampedToMetronomeRange()
    {
        var t = new TapTempo();
        t.Tap(T0);
        Assert.Equal(300.0, t.Tap(T0.AddMilliseconds(100)));
        t.Reset();
        t.Tap(T0);
        Assert.Equal(30.2, t.Tap(T0.AddSeconds(1.99)));  // slowest measurable tempo (gap just under the reset)
    }
}

public class TunerMathTests
{
    [Theory]
    [InlineData(440.0, 69, "A4")]
    [InlineData(82.4069, 40, "E2")]
    [InlineData(261.6256, 60, "C4")]
    [InlineData(1318.51, 88, "E6")]
    public void FromFrequency_NearestNote(double hz, int midi, string label)
    {
        var (note, cents) = TunerMath.FromFrequency(hz);
        Assert.Equal(midi, note);
        Assert.InRange(cents, -0.5, 0.5);
        Assert.Equal(label, TunerMath.NoteLabel(note));
    }

    [Fact]
    public void A4Reference_ShiftsCents()
    {
        var (note, cents) = TunerMath.FromFrequency(440.0, 442.0);
        Assert.Equal(69, note);
        Assert.InRange(cents, -8.0, -7.6); // 1200*log2(440/442) ≈ -7.85
        Assert.Equal(466.1638, TunerMath.Frequency(70), 3);
        Assert.Equal("A♯", TunerMath.NoteName(70));
        Assert.True(TunerMath.IsInTune(4.9));
        Assert.False(TunerMath.IsInTune(-5.1));
        Assert.Equal((-1, 0.0), TunerMath.FromFrequency(0));
    }
}
