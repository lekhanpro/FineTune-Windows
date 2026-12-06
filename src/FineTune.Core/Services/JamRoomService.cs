// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FineTune.Models;

namespace FineTune.Services;

/// <summary>
/// Jam Room controller (spec "Jam Room"): owns settings.jamRoom, the Idle → Starting → Live ⇄ Recording state machine
/// (Error on failure), status polling (30 Hz, only while the Jam view is visible) and tap tempo. Recording count-in
/// runs inside the engine (sample-accurate with the metronome; FT_RecordingRequest.countInBars).
/// UI-thread affine; timer ticks are marshalled through IDispatcher.
/// </summary>
public sealed class JamRoomService : ObservableObject, IDisposable
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(33);
    public static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan StartCheckInterval = TimeSpan.FromMilliseconds(50);
    public const double LatencyWarningMs = 30;

    private readonly IAudioEngine _engine;
    private readonly SettingsManager _settings;
    private readonly RecordingService _recorder;
    private readonly IClock _clock;
    private readonly ClockTicker _pollTicker;
    private readonly ClockTicker _startTicker;
    private DateTimeOffset _startDeadline;
    private JamRoomState _state = JamRoomState.Idle;
    private string? _errorMessage;
    private JamStatus _status = JamStatus.Stopped;
    private bool _isVisible;
    private RecordingSession? _activeRecording;
    private bool _disposed;

    public JamRoomService(IAudioEngine engine, SettingsManager settings, RecordingService recorder, IClock? clock = null, IDispatcher? dispatcher = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _recorder = recorder ?? throw new ArgumentNullException(nameof(recorder));
        _clock = clock ?? SystemClock.Instance;
        var d = dispatcher ?? ImmediateDispatcher.Instance;
        _pollTicker = new ClockTicker(_clock, d, PollInterval, PollNow);
        _startTicker = new ClockTicker(_clock, d, StartCheckInterval, CheckStarted);
        _recorder.RecordingFailed += OnRecorderFailed;
        _recorder.RecordingFinished += OnRecorderFinished;
    }

    // ------------------------------------------------------------------ state

    public JamRoomState State
    {
        get => _state;
        private set
        {
            if (!SetProperty(ref _state, value)) return;
            OnPropertyChanged(nameof(CanStart));
            OnPropertyChanged(nameof(CanStop));
            OnPropertyChanged(nameof(CanRecord));
            OnPropertyChanged(nameof(IsActive));
            UpdatePolling();
        }
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    public JamStatus Status
    {
        get => _status;
        private set
        {
            _status = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsLatencyHigh));
            OnPropertyChanged(nameof(CountInBeatsRemaining));
        }
    }

    /// <summary>A copy of settings.jamRoom (mutate through <see cref="UpdateSettings"/>).</summary>
    public JamRoomSettings Settings => _settings.Data.JamRoom.Clone();

    public bool IsVisible => _isVisible;

    public bool IsPolling => _pollTicker.IsRunning;

    public bool IsActive => _state is JamRoomState.Starting or JamRoomState.Live or JamRoomState.Recording;

    public bool CanStart => _state is JamRoomState.Idle or JamRoomState.Error;

    public bool CanStop => IsActive;

    public bool CanRecord => _state == JamRoomState.Live;

    /// <summary>The active recording waits for its metronome count-in.</summary>
    public bool IsCountingIn => _activeRecording?.IsCountingIn ?? false;

    /// <summary>Beats left in the count-in (from the polled status; 0 when not counting in).</summary>
    public int CountInBeatsRemaining => IsCountingIn ? Math.Max(0, _status.CountInBeatsRemaining) : 0;

    /// <summary>Show the "Use a wired device / exclusive-capable interface" tip.</summary>
    public bool IsLatencyHigh => _status.IsRunning && _status.LatencyMs > LatencyWarningMs;

    public RecordingSession? ActiveRecording
    {
        get => _activeRecording;
        private set
        {
            var old = _activeRecording;
            if (!SetProperty(ref _activeRecording, value)) return;
            if (old is not null) old.PropertyChanged -= OnRecordingPropertyChanged;
            if (value is not null) value.PropertyChanged += OnRecordingPropertyChanged;
            OnPropertyChanged(nameof(IsCountingIn));
            OnPropertyChanged(nameof(CountInBeatsRemaining));
        }
    }

    public TapTempo TapTempo { get; } = new();

    /// <summary>Raised after every status poll.</summary>
    public event EventHandler<JamStatus>? StatusUpdated;

    // ------------------------------------------------------------------ lifecycle

    /// <summary>Idle/Error → Starting → Live. Returns the first failing engine result (state becomes Error).</summary>
    public EngineResult Start()
    {
        ThrowIfDisposed();
        if (!CanStart) return EngineResult.Ok;
        ErrorMessage = null;
        _startDeadline = _clock.UtcNow + StartTimeout;
        State = JamRoomState.Starting;

        var r = _engine.JamConfigure(JamEngineConfig.FromSettings(_settings.Data.JamRoom));
        if (!r.IsSuccess()) return Fail(r, "configure");
        r = _engine.JamStart();
        if (!r.IsSuccess()) return Fail(r, "start");

        if (_engine.TryGetJamStatus(out var st) && st.IsRunning)
        {
            Status = st;
            State = JamRoomState.Live;
        }
        else
        {
            _startTicker.Start();
        }
        return EngineResult.Ok;
    }

    /// <summary>Any → Idle (finalizes a recording first).</summary>
    public void Stop()
    {
        if (_state == JamRoomState.Idle) return;
        StopActiveRecording();
        _startTicker.Stop();
        if (_state != JamRoomState.Error) _engine.JamStop();
        Status = JamStatus.Stopped;
        ErrorMessage = null;
        State = JamRoomState.Idle;
    }

    /// <summary>
    /// Live → Recording. With the metronome on, the engine first counts in settings.jamRoom.countInBars bars
    /// (<see cref="IsCountingIn"/>). A start failure keeps Live and sets <see cref="ErrorMessage"/>.
    /// </summary>
    public EngineResult StartRecording()
    {
        ThrowIfDisposed();
        if (_state == JamRoomState.Recording) return EngineResult.Ok;
        if (_state != JamRoomState.Live) return EngineResult.NotInitialized;

        var s = _settings.Data.JamRoom;
        int countIn = s.MetronomeEnabled ? s.CountInBars : 0;
        var r = _recorder.TryStartJamRecording(s.RecordSource, countIn, out var session);
        if (!r.IsSuccess() || session is null)
        {
            ErrorMessage = $"Recording could not start: {r.Describe()}";
            return r.IsSuccess() ? EngineResult.Fail : r;
        }
        ErrorMessage = null;
        ActiveRecording = session;
        State = JamRoomState.Recording;
        return r;
    }

    /// <summary>Recording → Live (a pending count-in is discarded). Returns the finished file.</summary>
    public RecordingInfo? StopRecording()
    {
        var info = StopActiveRecording();
        if (_state == JamRoomState.Recording) State = JamRoomState.Live;
        return info;
    }

    /// <summary>The Jam view became visible / hidden: status is polled at 30 Hz only while visible and the room is
    /// Starting / Live / Recording.</summary>
    public void SetVisible(bool visible)
    {
        if (_isVisible == visible) return;
        _isVisible = visible;
        OnPropertyChanged(nameof(IsVisible));
        UpdatePolling();
        if (visible && IsActive) PollNow();
    }

    /// <summary>One status poll (FT_JamGetStatus). Detects a lost / failed stream (→ Error).</summary>
    public void PollNow()
    {
        if (_disposed) return;
        if (!_engine.TryGetJamStatus(out var st)) st = JamStatus.Stopped;
        Status = st;
        if (_state == JamRoomState.Starting)
        {
            EvaluateStarting(st);
        }
        else if (_state is JamRoomState.Live or JamRoomState.Recording && !st.IsRunning)
        {
            StopActiveRecording();
            _engine.JamStop();
            ErrorMessage = st.LastError != 0
                ? $"The audio stream stopped (error 0x{st.LastError:X8})."
                : "The audio stream stopped (device disconnected or taken in exclusive mode).";
            State = JamRoomState.Error;
        }
        StatusUpdated?.Invoke(this, st);
    }

    /// <summary>Persists a settings change and reconfigures the running chain.</summary>
    public void UpdateSettings(Action<JamRoomSettings> mutate)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        _settings.Update(d =>
        {
            mutate(d.JamRoom);
            d.JamRoom.Normalize();
        });
        OnPropertyChanged(nameof(Settings));
        if (IsActive)
        {
            var r = _engine.JamConfigure(JamEngineConfig.FromSettings(_settings.Data.JamRoom));
            if (!r.IsSuccess()) ErrorMessage = $"Could not apply the Jam Room settings: {r.Describe()}";
        }
    }

    /// <summary>Tap tempo: after two taps within 2 s the metronome BPM follows the averaged taps.</summary>
    public double? Tap()
    {
        double? bpm = TapTempo.Tap(_clock.UtcNow);
        if (bpm is { } b) UpdateSettings(s => s.MetronomeBpm = (int)Math.Round(b));
        return bpm;
    }

    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        _disposed = true;
        _recorder.RecordingFailed -= OnRecorderFailed;
        _recorder.RecordingFinished -= OnRecorderFinished;
        _pollTicker.Dispose();
        _startTicker.Dispose();
    }

    // ------------------------------------------------------------------ internals

    private void CheckStarted()
    {
        if (_state != JamRoomState.Starting)
        {
            _startTicker.Stop();
            return;
        }
        if (!_engine.TryGetJamStatus(out var st)) st = JamStatus.Stopped;
        EvaluateStarting(st);
    }

    /// <summary>Starting → Live when the stream runs; → Error when it reports failure or the start deadline passed.</summary>
    private void EvaluateStarting(JamStatus st)
    {
        if (_state != JamRoomState.Starting) return;
        if (st.IsRunning)
        {
            _startTicker.Stop();
            Status = st;
            State = JamRoomState.Live;
            return;
        }
        if (st.HasFailed || _clock.UtcNow >= _startDeadline)
        {
            _startTicker.Stop();
            _engine.JamStop();
            ErrorMessage = st.HasFailed ? "The audio device failed to start." : "The audio device did not start in time.";
            State = JamRoomState.Error;
        }
    }

    private RecordingInfo? StopActiveRecording()
    {
        var session = _activeRecording;
        if (session is null) return null;
        ActiveRecording = null;
        return _recorder.Stop(session.Id);
    }

    private void OnRecordingPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(RecordingSession.IsCountingIn)) return;
        OnPropertyChanged(nameof(IsCountingIn));
        OnPropertyChanged(nameof(CountInBeatsRemaining));
    }

    private void OnRecorderFailed(object? sender, string message)
    {
        var session = _activeRecording;
        if (session is null || _recorder.ActiveRecordings.Contains(session)) return;
        ActiveRecording = null;
        ErrorMessage = message;
        if (_state == JamRoomState.Recording) State = JamRoomState.Live;
    }

    /// <summary>The Jam recording was stopped elsewhere (e.g. the header recording chip): Recording → Live.</summary>
    private void OnRecorderFinished(object? sender, RecordingInfo info)
    {
        var session = _activeRecording;
        if (session is null || _recorder.ActiveRecordings.Contains(session)) return;
        if (!string.Equals(session.FilePath, info.FilePath, StringComparison.OrdinalIgnoreCase)) return;
        ActiveRecording = null;
        if (_state == JamRoomState.Recording) State = JamRoomState.Live;
    }

    private EngineResult Fail(EngineResult r, string step)
    {
        _startTicker.Stop();
        _engine.JamStop();
        ErrorMessage = r switch
        {
            EngineResult.Unsupported => "The Jam Room needs the FineTune engine v2.",
            EngineResult.NotInitialized => "The audio engine is not running.",
            EngineResult.NotFound => "The selected input or monitor device is not available.",
            EngineResult.InvalidArg => "No input device is available.",
            EngineResult.DeviceInUse => "The device is used in exclusive mode by another application.",
            _ => $"Could not {step} the Jam Room: {r.Describe()}",
        };
        State = JamRoomState.Error;
        return r;
    }

    private void UpdatePolling()
    {
        bool shouldPoll = !_disposed && _isVisible && IsActive;
        if (shouldPoll) _pollTicker.Start();
        else _pollTicker.Stop();
        OnPropertyChanged(nameof(IsPolling));
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(JamRoomService));
    }
}
