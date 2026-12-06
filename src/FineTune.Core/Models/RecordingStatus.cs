// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

namespace FineTune.Models;

/// <summary>Values = FT_RecordingState.</summary>
public enum RecordingState
{
    /// <summary>Waiting for the metronome count-in (nothing written yet).</summary>
    CountIn = 0,
    Recording = 1,
    /// <summary>File finalized.</summary>
    Stopped = 2,
    /// <summary>Writer / stream failure; the file is finalized if it was opened.</summary>
    Failed = 3,
}

/// <summary>Managed mirror of FT_RecordingStatus.</summary>
public readonly record struct RecordingStatus
{
    public RecordingState State { get; init; }
    public RecordingSource Source { get; init; }
    public int SampleRate { get; init; }
    public int Channels { get; init; }
    public long FramesWritten { get; init; }
    /// <summary>framesWritten / sampleRate (0 during the count-in).</summary>
    public double Seconds { get; init; }
    /// <summary>Smoothed level of what is written, 0..1.</summary>
    public float Peak { get; init; }
    /// <summary>Frames lost because the writer fell behind.</summary>
    public long DroppedFrames { get; init; }
    /// <summary>Non-Ok when the writer failed (disk full, device lost).</summary>
    public EngineResult Error { get; init; }
    public string? FilePath { get; init; }

    public bool IsActive => State is RecordingState.CountIn or RecordingState.Recording;

    /// <summary>Approximate file size (32-bit float samples + 44-byte header).</summary>
    public long BytesWritten => FramesWritten * Math.Max(1, Channels) * 4L + 44;
}
