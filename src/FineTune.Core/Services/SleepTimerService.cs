// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using CommunityToolkit.Mvvm.ComponentModel;
using FineTune.Models;

namespace FineTune.Services;

/// <summary>
/// Sleep timer (header overflow → 15/30/45/60/90 min or custom). During the last settings.sleepTimer.fadeSeconds
/// (default 60 s) the global post-DSP gain (IAudioEngine.SetSleepFade) follows <see cref="FadeGain"/> down to 0.
/// On expiry the default output is muted (muteOnExpiry, needs a coordinator) and the fade is restored to 1.
/// UI-thread affine.
/// </summary>
public sealed class SleepTimerService : ObservableObject, IDisposable
{
    public static IReadOnlyList<int> PresetMinutes { get; } = new[] { 15, 30, 45, 60, 90 };
    public static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan FadeTickInterval = TimeSpan.FromMilliseconds(100);

    private readonly IAudioEngine _engine;
    private readonly SettingsManager _settings;
    private readonly IClock _clock;
    private readonly AudioEngineCoordinator? _coordinator;
    private readonly ClockTicker _ticker;
    private SleepTimerState _state = SleepTimerState.Inactive;
    private float _lastFade = 1f;
    private bool _disposed;

    public SleepTimerService(IAudioEngine engine, SettingsManager settings, IClock? clock = null, IDispatcher? dispatcher = null, AudioEngineCoordinator? coordinator = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _clock = clock ?? SystemClock.Instance;
        _coordinator = coordinator;
        _ticker = new ClockTicker(_clock, dispatcher ?? ImmediateDispatcher.Instance, TickInterval, Tick);
    }

    public SleepTimerState State
    {
        get => _state;
        private set
        {
            var wasActive = _state.IsActive;
            _state = value;
            OnPropertyChanged();
            if (wasActive != value.IsActive) OnPropertyChanged(nameof(IsActive));
        }
    }

    public bool IsActive => _state.IsActive;

    public TimeSpan FadeLength => TimeSpan.FromSeconds(_settings.Data.SleepTimer.FadeSeconds);

    /// <summary>The timer reached zero.</summary>
    public event EventHandler? Expired;

    /// <summary>
    /// Fade curve: 1 while <paramref name="remaining"/> ≥ <paramref name="fadeLength"/>, then (r/F)² — a squared
    /// amplitude taper that sounds close to a linear loudness fade — reaching exactly 0 at the end.
    /// </summary>
    public static double FadeGain(TimeSpan remaining, TimeSpan fadeLength)
    {
        if (remaining <= TimeSpan.Zero) return 0.0;
        if (fadeLength <= TimeSpan.Zero || remaining >= fadeLength) return 1.0;
        double x = remaining.TotalMilliseconds / fadeLength.TotalMilliseconds;
        return x * x;
    }

    public void StartMinutes(int minutes)
        => Start(TimeSpan.FromMinutes(Math.Clamp(minutes, SleepTimerSettings.MinMinutes, SleepTimerSettings.MaxMinutes)));

    /// <summary>"Custom…" entry: also remembered as settings.sleepTimer.lastCustomMinutes.</summary>
    public void StartCustom(int minutes)
    {
        int m = Math.Clamp(minutes, SleepTimerSettings.MinMinutes, SleepTimerSettings.MaxMinutes);
        _settings.Update(s => s.SleepTimer.LastCustomMinutes = m);
        StartMinutes(m);
    }

    /// <summary>Starts (or restarts) the timer. Any running fade is reset first.</summary>
    public void Start(TimeSpan duration)
    {
        ThrowIfDisposed();
        if (duration <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(duration));
        var now = _clock.UtcNow;
        SetFade(1f);
        State = new SleepTimerState
        {
            IsActive = true,
            Duration = duration,
            StartedAt = now,
            EndsAt = now + duration,
            Remaining = duration,
            FadeGain = 1.0,
        };
        _ticker.Stop();
        _ticker.Interval = duration <= FadeLength ? FadeTickInterval : TickInterval;
        _ticker.Start();
        Tick();
    }

    /// <summary>Adds time (e.g. "+15 min" on the chip); leaving the fade window restores full volume.</summary>
    public void Extend(TimeSpan by)
    {
        if (!_state.IsActive || by <= TimeSpan.Zero) return;
        State = _state with { Duration = _state.Duration + by, EndsAt = _state.EndsAt + by };
        Tick();
    }

    /// <summary>Stops the timer and restores full volume.</summary>
    public void Cancel()
    {
        _ticker.Stop();
        SetFade(1f);
        if (_state.IsActive) State = SleepTimerState.Inactive;
    }

    public void Dispose()
    {
        if (_disposed) return;
        Cancel();
        _ticker.Dispose();
        _disposed = true;
    }

    private void Tick()
    {
        if (!_state.IsActive) return;
        var now = _clock.UtcNow;
        var remaining = _state.EndsAt - now;
        if (remaining <= TimeSpan.Zero)
        {
            Expire();
            return;
        }
        var fade = FadeLength;
        double gain = FadeGain(remaining, fade);
        SetFade((float)gain);
        bool fading = remaining < fade;
        _ticker.Interval = fading || remaining - fade < TickInterval ? FadeTickInterval : TickInterval;
        State = _state with { Remaining = remaining, IsFading = fading, FadeGain = gain };
    }

    private void Expire()
    {
        _ticker.Stop();
        SetFade(0f);
        State = SleepTimerState.Inactive with { FadeGain = 0.0 };
        Expired?.Invoke(this, EventArgs.Empty);

        if (_settings.Data.SleepTimer.MuteOnExpiry && _coordinator?.DefaultOutputDeviceUid is { } uid)
        {
            _coordinator.SetDeviceMuted(uid, true);
            SetFade(1f);
            State = SleepTimerState.Inactive;
        }
    }

    private void SetFade(float gain)
    {
        // Skip redundant engine calls; the end points 0 and 1 are always delivered exactly.
        if (gain == _lastFade) return;
        if (Math.Abs(gain - _lastFade) < 0.0005f && gain is not 0f and not 1f) return;
        _lastFade = gain;
        _engine.SetSleepFade(gain);
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(SleepTimerService));
    }
}
