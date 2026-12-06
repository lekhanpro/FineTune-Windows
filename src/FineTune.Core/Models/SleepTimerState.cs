// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

namespace FineTune.Models;

/// <summary>Immutable snapshot of the sleep timer (SleepTimerService.State).</summary>
public sealed record SleepTimerState
{
    public static SleepTimerState Inactive { get; } = new();

    public bool IsActive { get; init; }
    public TimeSpan Duration { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset EndsAt { get; init; }
    public TimeSpan Remaining { get; init; }
    /// <summary>True during the final fade window.</summary>
    public bool IsFading { get; init; }
    /// <summary>Current gain passed to IAudioEngine.SetSleepFade (1 = untouched).</summary>
    public double FadeGain { get; init; } = 1.0;

    /// <summary>Elapsed fraction 0..1 for the wavy progress chip.</summary>
    public double Progress => !IsActive || Duration <= TimeSpan.Zero ? 0 : Math.Clamp(1.0 - Remaining.TotalSeconds / Duration.TotalSeconds, 0, 1);

    /// <summary>"29:59" / "1:05:00".</summary>
    public string RemainingLabel
    {
        get
        {
            var r = Remaining < TimeSpan.Zero ? TimeSpan.Zero : Remaining;
            int total = (int)Math.Ceiling(r.TotalSeconds);
            int h = total / 3600, m = total / 60 % 60, s = total % 60;
            return h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m}:{s:00}";
        }
    }
}
