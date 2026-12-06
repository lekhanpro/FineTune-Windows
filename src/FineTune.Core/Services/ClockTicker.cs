// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

namespace FineTune.Services;

/// <summary>
/// Repeating tick on top of <see cref="IClock.Schedule"/> (one-shot chaining, so a ManualClock drives it in tests).
/// Each tick is marshalled through the <see cref="IDispatcher"/>. Not thread-safe: Start/Stop on the owning thread.
/// </summary>
internal sealed class ClockTicker : IDisposable
{
    private readonly IClock _clock;
    private readonly IDispatcher _dispatcher;
    private readonly Action _onTick;
    private IDisposable? _pending;
    private long _generation;

    public ClockTicker(IClock clock, IDispatcher dispatcher, TimeSpan interval, Action onTick)
    {
        _clock = clock;
        _dispatcher = dispatcher;
        Interval = interval;
        _onTick = onTick;
    }

    public TimeSpan Interval { get; set; }

    public bool IsRunning { get; private set; }

    public void Start()
    {
        if (IsRunning) return;
        IsRunning = true;
        ScheduleNext(Interlocked.Increment(ref _generation));
    }

    public void Stop()
    {
        if (!IsRunning) return;
        IsRunning = false;
        Interlocked.Increment(ref _generation);
        _pending?.Dispose();
        _pending = null;
    }

    public void Dispose() => Stop();

    private void ScheduleNext(long generation)
    {
        _pending = _clock.Schedule(Interval, () => _dispatcher.Post(() =>
        {
            if (!IsRunning || generation != Interlocked.Read(ref _generation)) return;
            _onTick();
            if (IsRunning && generation == Interlocked.Read(ref _generation)) ScheduleNext(generation);
        }));
    }
}
