// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.Concurrent;

namespace FineTune.Services;

/// <summary>Time + one-shot timer abstraction (testability for debounce, grace periods, echo windows).</summary>
public interface IClock
{
    DateTimeOffset UtcNow { get; }

    /// <summary>Runs <paramref name="callback"/> once after <paramref name="delay"/>. Dispose the handle to cancel.
    /// Callbacks may run on any thread (SystemClock: thread pool).</summary>
    IDisposable Schedule(TimeSpan delay, Action callback);
}

/// <summary>Wall clock backed by System.Threading.Timer (timers are rooted until fired or disposed).</summary>
public sealed class SystemClock : IClock
{
    public static SystemClock Instance { get; } = new();

    private static readonly ConcurrentDictionary<ScheduledTimer, byte> Live = new();

    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

    public IDisposable Schedule(TimeSpan delay, Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        if (delay < TimeSpan.Zero) delay = TimeSpan.Zero;
        var t = new ScheduledTimer(callback);
        Live[t] = 0;
        t.Start(delay);
        return t;
    }

    private sealed class ScheduledTimer : IDisposable
    {
        private readonly Action _callback;
        private Timer? _timer;
        private int _state; // 0 pending, 1 fired/cancelled

        public ScheduledTimer(Action callback) => _callback = callback;

        public void Start(TimeSpan delay)
        {
            _timer = new Timer(static s => ((ScheduledTimer)s!).Fire(), this, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _timer.Change(delay, Timeout.InfiniteTimeSpan);
        }

        private void Fire()
        {
            if (Interlocked.Exchange(ref _state, 1) != 0) return;
            Live.TryRemove(this, out _);
            _timer?.Dispose();
            _callback();
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _state, 1) != 0) return;
            Live.TryRemove(this, out _);
            _timer?.Dispose();
        }
    }
}

/// <summary>Deterministic clock for tests and design-time: time only moves on <see cref="Advance"/>.
/// Due callbacks run synchronously on the advancing thread, in due-time order.</summary>
public sealed class ManualClock : IClock
{
    private readonly object _gate = new();
    private readonly List<Entry> _entries = new();
    private DateTimeOffset _now;
    private long _sequence;

    public ManualClock() : this(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero))
    {
    }

    public ManualClock(DateTimeOffset start) => _now = start;

    public DateTimeOffset UtcNow
    {
        get { lock (_gate) return _now; }
    }

    public int PendingCount
    {
        get { lock (_gate) return _entries.Count(e => !e.Cancelled); }
    }

    public IDisposable Schedule(TimeSpan delay, Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        if (delay < TimeSpan.Zero) delay = TimeSpan.Zero;
        lock (_gate)
        {
            var e = new Entry(_now + delay, _sequence++, callback, this);
            _entries.Add(e);
            return e;
        }
    }

    /// <summary>Advances time, firing every callback due at or before the new time.</summary>
    public void Advance(TimeSpan by)
    {
        if (by < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(by));
        DateTimeOffset target;
        lock (_gate) target = _now + by;
        while (true)
        {
            Entry? next = null;
            lock (_gate)
            {
                foreach (var e in _entries)
                {
                    if (e.Cancelled || e.Due > target) continue;
                    if (next is null || e.Due < next.Due || (e.Due == next.Due && e.Sequence < next.Sequence)) next = e;
                }
                if (next is null)
                {
                    _now = target;
                    _entries.RemoveAll(x => x.Cancelled);
                    return;
                }
                _entries.Remove(next);
                if (next.Due > _now) _now = next.Due;
                next.Cancelled = true;
            }
            next.Callback();
        }
    }

    public void Advance(double seconds) => Advance(TimeSpan.FromSeconds(seconds));

    private sealed class Entry : IDisposable
    {
        private readonly ManualClock _owner;

        public Entry(DateTimeOffset due, long sequence, Action callback, ManualClock owner)
        {
            Due = due;
            Sequence = sequence;
            Callback = callback;
            _owner = owner;
        }

        public DateTimeOffset Due { get; }
        public long Sequence { get; }
        public Action Callback { get; }
        public bool Cancelled { get; set; }

        public void Dispose()
        {
            lock (_owner._gate) Cancelled = true;
        }
    }
}
