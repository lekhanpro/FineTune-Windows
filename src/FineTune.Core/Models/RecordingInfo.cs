// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

namespace FineTune.Models;

/// <summary>A finished (or listed) recording on disk.</summary>
public sealed record RecordingInfo
{
    public required string FilePath { get; init; }
    public string FileName => Path.GetFileName(FilePath);
    /// <summary>File name without extension (UI title).</summary>
    public string Title => Path.GetFileNameWithoutExtension(FilePath);
    public RecordingSource? Source { get; init; }
    public string? AppId { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public TimeSpan Duration { get; init; }
    public long SizeBytes { get; init; }
    public int SampleRate { get; init; }
    public int Channels { get; init; }
}
