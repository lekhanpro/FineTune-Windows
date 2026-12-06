// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Diagnostics;
using FineTune.Models;

namespace FineTune.Services;

/// <summary>
/// ABI v2 simulation: Jam Room, recorder, spectrum and sleep fade. Produces plausible animated data
/// (used by unit tests and the off-screen screenshot mode). Animation is driven by <see cref="AnimationClock"/>.
/// </summary>
public sealed partial class FakeAudioEngine
{
    private static readonly int[] TunerCycle = { 40, 45, 50, 55, 59, 64 }; // E2 A2 D3 G3 B3 E4
    private static readonly Stopwatch WallClock = Stopwatch.StartNew();

    private readonly Dictionary<int, FakeRecording> _recordings = new();
    private int _nextRecordingId = 1;
    private double _jamStartedAt;

    /// <summary>Animation time source in seconds (default: process wall clock). Set a constant for deterministic frames.</summary>
    public Func<double> AnimationClock { get; set; } = () => WallClock.Elapsed.TotalSeconds;

    /// <summary>Last FT_JamConfigure payload.</summary>
    public JamEngineConfig? JamConfig { get; private set; }

    public bool IsJamRunning { get; private set; }

    /// <summary>Result JamStart returns (simulate device failures).</summary>
    public EngineResult JamStartResult { get; set; } = EngineResult.Ok;

    /// <summary>When false, JamStart succeeds but status reports not running until <see cref="SimulateJamStreamStarted"/>.</summary>
    public bool JamReportsRunningImmediately { get; set; } = true;

    public float JamLatencyMs { get; set; } = 11.5f;

    /// <summary>Result StartRecording returns.</summary>
    public EngineResult StartRecordingResult { get; set; } = EngineResult.Ok;

    /// <summary>Write a short, valid 32-bit float WAV to the requested path on StopRecording.</summary>
    public bool WriteRecordingFiles { get; set; } = true;

    /// <summary>Last SetSleepFade value (1 = off).</summary>
    public float SleepFade { get; private set; } = 1f;

    public List<float> SleepFadeHistory { get; } = new();

    public IReadOnlyDictionary<int, RecordingRequest> ActiveRecordingRequests
    {
        get { lock (_gate) return _recordings.ToDictionary(kv => kv.Key, kv => kv.Value.Request); }
    }

    private bool _jamStreamRunning;

    // ------------------------------------------------------------------ jam room

    public EngineResult JamConfigure(JamEngineConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        Record($"JamConfigure({config.InputDeviceUid ?? "default"},{config.Bpm})");
        lock (_gate) JamConfig = config;
        return EngineResult.Ok;
    }

    public EngineResult JamStart()
    {
        Record("JamStart()");
        if (!IsInitialized) return EngineResult.NotInitialized;
        if (JamConfig is null) return EngineResult.InvalidArg;
        if (!JamStartResult.IsSuccess()) return JamStartResult;
        lock (_gate)
        {
            IsJamRunning = true;
            _jamStreamRunning = JamReportsRunningImmediately;
            _jamStartedAt = AnimationClock();
        }
        return EngineResult.Ok;
    }

    public EngineResult JamStop()
    {
        Record("JamStop()");
        lock (_gate)
        {
            IsJamRunning = false;
            _jamStreamRunning = false;
        }
        return EngineResult.Ok;
    }

    /// <summary>Delayed stream start (pairs with <see cref="JamReportsRunningImmediately"/> = false).</summary>
    public void SimulateJamStreamStarted()
    {
        lock (_gate) _jamStreamRunning = IsJamRunning;
    }

    /// <summary>Device lost while live.</summary>
    public void SimulateJamStreamLost()
    {
        lock (_gate) _jamStreamRunning = false;
    }

    public bool TryGetJamStatus(out JamStatus status)
    {
        JamEngineConfig? cfg;
        bool running;
        double started;
        lock (_gate)
        {
            cfg = JamConfig;
            running = IsJamRunning && _jamStreamRunning;
            started = _jamStartedAt;
        }
        if (cfg is null)
        {
            status = JamStatus.Stopped;
            return false;
        }
        if (!running)
        {
            status = JamStatus.Stopped;
            return true;
        }

        double t = AnimationClock();
        double elapsed = Math.Max(0, t - started);

        // Strum envelope: sharp attack, exponential decay, re-triggered every 1.25 s.
        double phase = elapsed / 1.25 - Math.Floor(elapsed / 1.25);
        double env = Math.Exp(-3.2 * phase) * (0.88 + 0.12 * Math.Sin(t * 9.0));
        double gain = Math.Pow(10, cfg.InputGainDb / 20.0);
        float input = (float)Math.Clamp((0.04 + 0.7 * env) * gain, 0, 1);
        if (cfg.GateEnabled && 20 * Math.Log10(Math.Max(input, 1e-6)) < cfg.GateThresholdDb) input = 0f;
        bool backingActive = cfg.BackingAppId is not null;
        double backing = !backingActive || cfg.BackingMuted ? 0 : cfg.BackingLevel * (0.35 + 0.1 * Math.Sin(t * 3.1));
        double duckDb = cfg.DuckEnabled ? -cfg.DuckAmountDb * input : 0;
        backing *= Math.Pow(10, duckDb / 20.0);
        float output = cfg.MonitorEnabled ? (float)Math.Clamp(input * cfg.MonitorLevel + backing, 0, 1) : (float)Math.Clamp(backing, 0, 1);

        double beatSeconds = 60.0 / Math.Max(1, cfg.Bpm);
        int beatIndex = cfg.MetronomeEnabled ? (int)Math.Floor(elapsed / beatSeconds) : -1;
        int beatsPerBar = Math.Max(1, cfg.BeatsPerBar);

        int countIn = 0;
        lock (_gate)
        {
            foreach (var rec in _recordings.Values)
            {
                double wait = rec.WritesFrom - t;
                if (wait > 0) countIn = Math.Max(countIn, (int)Math.Ceiling(wait / beatSeconds - 1e-9));
            }
        }

        int note = -1;
        float hz = 0, cents = 0, confidence = 0;
        if (cfg.TunerEnabled && input > 0.06f)
        {
            int index = (int)Math.Floor(elapsed / 2.0) % TunerCycle.Length;
            double notePhase = elapsed / 2.0 - Math.Floor(elapsed / 2.0);
            double drift = 22.0 * Math.Sin(t * 1.7) * Math.Exp(-1.5 * notePhase);
            note = TunerCycle[index];
            cents = (float)drift;
            hz = (float)(TunerMath.Frequency(note, cfg.TunerA4Hz) * Math.Pow(2, drift / 1200.0));
            confidence = (float)Math.Clamp(0.55 + 0.4 * env, 0, 1);
        }

        status = new JamStatus
        {
            IsRunning = true,
            SampleRate = 48000,
            InputPeak = input,
            OutputPeak = output,
            BackingPeak = (float)Math.Clamp(backing, 0, 1),
            DuckGainDb = (float)duckDb,
            CaptureLatencyMs = JamLatencyMs * 0.45f,
            RenderLatencyMs = JamLatencyMs * 0.55f,
            LatencyMs = JamLatencyMs,
            IsLowLatency = JamLatencyMs <= 20f,
            BeatIndex = beatIndex,
            MetronomeBeat = beatIndex < 0 ? -1 : beatIndex % beatsPerBar,
            MetronomeBar = beatIndex < 0 ? 0 : beatIndex / beatsPerBar,
            CountInBeatsRemaining = countIn,
            BackingActive = backingActive,
            TunerHz = hz,
            TunerNote = note,
            TunerCents = cents,
            TunerConfidence = confidence,
        };
        return true;
    }

    // ------------------------------------------------------------------ recorder

    public EngineResult StartRecording(RecordingRequest request, out int recordingId)
    {
        ArgumentNullException.ThrowIfNull(request);
        recordingId = 0;
        Record($"StartRecording({request.Source},{request.AppId ?? "-"},{Path.GetFileName(request.FilePath)},{request.CountInBars})");
        if (!IsInitialized) return EngineResult.NotInitialized;
        if (string.IsNullOrWhiteSpace(request.FilePath)) return EngineResult.InvalidArg;
        if (request.Source == RecordingSource.App && string.IsNullOrWhiteSpace(request.AppId)) return EngineResult.InvalidArg;
        if (request.Source.IsJam() && !IsJamRunning) return EngineResult.NotInitialized;
        if (!StartRecordingResult.IsSuccess()) return StartRecordingResult;
        double now = AnimationClock();
        double countIn = 0;
        var cfg = JamConfig;
        if (request.Source.IsJam() && cfg is not null && request.CountInBars > 0)
        {
            countIn = Math.Clamp(request.CountInBars, 0, 4) * Math.Max(1, cfg.BeatsPerBar) * 60.0 / Math.Max(1, cfg.Bpm);
        }
        lock (_gate)
        {
            recordingId = _nextRecordingId++;
            _recordings[recordingId] = new FakeRecording(request, now + countIn);
        }
        return EngineResult.Ok;
    }

    public EngineResult StopRecording(int recordingId)
    {
        Record($"StopRecording({recordingId})");
        FakeRecording rec;
        lock (_gate)
        {
            if (!_recordings.Remove(recordingId, out rec!)) return EngineResult.NotFound;
        }
        if (WriteRecordingFiles)
        {
            double written = AnimationClock() - rec.WritesFrom;
            double seconds = written <= 0 ? 0 : Math.Clamp(written, 0.05, 0.5); // short sample of the real length
            const int rate = 48000;
            int frames = (int)(seconds * rate);
            var samples = new float[frames * 2];
            for (int i = 0; i < frames; i++)
            {
                float s = (float)(0.1 * Math.Sin(2 * Math.PI * 220.0 * i / rate));
                samples[2 * i] = s;
                samples[2 * i + 1] = s;
            }
            string? dir = Path.GetDirectoryName(rec.Request.FilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            WavFile.WriteFloat32(rec.Request.FilePath, rate, 2, samples);
        }
        return EngineResult.Ok;
    }

    public bool TryGetRecordingStatus(int recordingId, out RecordingStatus status)
    {
        FakeRecording? rec;
        lock (_gate)
        {
            if (!_recordings.TryGetValue(recordingId, out rec))
            {
                status = default;
                return false;
            }
        }
        double written = AnimationClock() - rec.WritesFrom;
        double seconds = Math.Max(0, written);
        const int rate = 48000;
        status = new RecordingStatus
        {
            State = written < 0 ? RecordingState.CountIn : RecordingState.Recording,
            Source = rec.Request.Source,
            SampleRate = rate,
            Channels = 2,
            FramesWritten = (long)(seconds * rate),
            Seconds = seconds,
            Peak = written < 0 ? 0f : (float)(0.3 + 0.25 * Math.Sin(seconds * 5.0)),
            Error = EngineResult.Ok,
            FilePath = rec.Request.FilePath,
        };
        return true;
    }


    // ------------------------------------------------------------------ spectrum

    public int GetAppSpectrum(string appId, Span<float> bins)
    {
        if (bins.Length == 0 || string.IsNullOrWhiteSpace(appId)) return 0;
        float peak;
        AppAudioState? state;
        lock (_gate)
        {
            peak = _appPeaks.TryGetValue(appId, out var p) ? p : 0.5f;
            AppStates.TryGetValue(appId, out state);
        }
        if (state is not null && state.Muted) peak = 0f;
        double level = Math.Clamp(0.25 + peak, 0, 1);
        double t = AnimationClock();
        var centers = SpectrumService.LogBandCenters(bins.Length);
        int n = bins.Length;
        for (int i = 0; i < n; i++)
        {
            double x = n == 1 ? 0 : (double)i / (n - 1);
            double tilt = 0.9 - 0.5 * x;                                               // pink-ish fall-off
            double kick = 0.25 * Math.Exp(-Math.Pow((x - 0.08) / 0.07, 2)) * (0.5 + 0.5 * Math.Sin(t * 7.5));
            double voice = 0.18 * Math.Exp(-Math.Pow((x - 0.45) / 0.12, 2));
            double motion = 0.5 + 0.5 * Math.Sin(t * (2.3 + i * 0.29) + i * 1.7);
            double v = (tilt * (0.5 + 0.5 * motion) + kick + voice) * level;
            if (state is not null && state.EQ.IsEnabled) v *= Math.Pow(10, EqGainAt(state.EQ, centers[i]) / 40.0);
            bins[i] = (float)Math.Clamp(v, 0, 1);
        }
        return n;
    }

    private static double EqGainAt(EQSettings eq, double hz)
    {
        var f = EQSettings.Frequencies;
        int best = 0;
        double bestDist = double.MaxValue;
        for (int b = 0; b < f.Count; b++)
        {
            double d = Math.Abs(Math.Log2(hz / f[b]));
            if (d < bestDist)
            {
                bestDist = d;
                best = b;
            }
        }
        return eq.GainAt(best);
    }

    // ------------------------------------------------------------------ sleep fade

    public EngineResult SetSleepFade(float gain01)
    {
        float g = float.IsFinite(gain01) ? Math.Clamp(gain01, 0f, 1f) : 1f;
        lock (_gate)
        {
            SleepFade = g;
            SleepFadeHistory.Add(g);
        }
        return EngineResult.Ok;
    }

    /// <summary>Preconfigures a running Jam Room with a backing app — for screenshots / design time.</summary>
    public void SeedLiveJam(JamEngineConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        lock (_gate)
        {
            JamConfig = config;
            IsJamRunning = true;
            _jamStreamRunning = true;
            _jamStartedAt = AnimationClock();
        }
    }

    /// <summary>An active fake recording; <see cref="WritesFrom"/> = animation time when the count-in ends.</summary>
    private sealed record FakeRecording(RecordingRequest Request, double WritesFrom);
}
