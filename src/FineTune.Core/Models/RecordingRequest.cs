// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

namespace FineTune.Models;

/// <summary>What the engine records (values = FT_RecordingSource, ABI v2).</summary>
public enum RecordingSource
{
    /// <summary>Processed jam input (no metronome); needs a running jam.</summary>
    JamInput = 0,
    /// <summary>Backing app as heard in the room; needs a running jam.</summary>
    JamBacking = 1,
    /// <summary>Jam input + backing.</summary>
    JamMix = 2,
    /// <summary>One app's audio via process loopback (works in Tier A and B).</summary>
    App = 3,
}

public static class RecordingSourceExtensions
{
    public static RecordingSource FromJam(JamRecordSource source) => source switch
    {
        JamRecordSource.Input => RecordingSource.JamInput,
        JamRecordSource.Backing => RecordingSource.JamBacking,
        _ => RecordingSource.JamMix,
    };

    public static bool IsJam(this RecordingSource source) => source != RecordingSource.App;
}

/// <summary>Managed mirror of FT_RecordingRequest: WAV 32-bit float stereo at the source rate is written to
/// <see cref="FilePath"/>. <see cref="CountInBars"/> (jam sources, 0..4) delays writing by a metronome count-in.</summary>
public sealed record RecordingRequest(RecordingSource Source, string? AppId, string FilePath)
{
    public int CountInBars { get; init; }
}
