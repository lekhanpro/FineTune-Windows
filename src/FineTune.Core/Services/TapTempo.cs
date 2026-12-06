// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;

namespace FineTune.Services;

/// <summary>
/// Tap-tempo estimator: averages the last <see cref="MaxIntervals"/> intervals between taps; a pause longer than
/// <see cref="ResetGap"/> starts a new measurement. Result clamped to the metronome range and rounded to 0.1 BPM.
/// </summary>
public sealed class TapTempo
{
    public static readonly TimeSpan ResetGap = TimeSpan.FromSeconds(2);
    public const int MaxIntervals = 4;

    private readonly Queue<double> _intervals = new();
    private DateTimeOffset? _lastTap;

    public int TapCount { get; private set; }

    /// <summary>Current estimate (null until two taps).</summary>
    public double? Bpm { get; private set; }

    /// <summary>Registers a tap at <paramref name="at"/>; returns the BPM estimate (null on the first tap of a run).</summary>
    public double? Tap(DateTimeOffset at)
    {
        if (_lastTap is { } last)
        {
            var gap = at - last;
            if (gap <= TimeSpan.Zero || gap > ResetGap)
            {
                Reset();
            }
            else
            {
                _intervals.Enqueue(gap.TotalSeconds);
                while (_intervals.Count > MaxIntervals) _intervals.Dequeue();
            }
        }
        _lastTap = at;
        TapCount++;

        if (_intervals.Count == 0)
        {
            Bpm = null;
            return null;
        }
        double avg = _intervals.Average();
        double bpm = Math.Clamp(60.0 / avg, JamRoomSettings.MinBpm, JamRoomSettings.MaxBpm);
        Bpm = Math.Round(bpm, 1);
        return Bpm;
    }

    public void Reset()
    {
        _intervals.Clear();
        _lastTap = null;
        TapCount = 0;
        Bpm = null;
    }
}
