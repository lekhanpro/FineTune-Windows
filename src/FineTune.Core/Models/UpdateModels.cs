// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Globalization;

namespace FineTune.Models;

/// <summary>An available release (GitHub Releases via Velopack).</summary>
/// <param name="Version">Semantic version string of the release, e.g. "1.2.0".</param>
/// <param name="ReleaseNotesMarkdown">Release notes (may be null).</param>
/// <param name="DownloadSizeBytes">Size of the package that will be downloaded (delta or full), 0 when unknown.</param>
/// <param name="IsDelta">True when a delta package will be used.</param>
public sealed record UpdateInfo(string Version, string? ReleaseNotesMarkdown, long DownloadSizeBytes, bool IsDelta)
{
    /// <summary>"12.3 MB" / "820 KB" / null when unknown.</summary>
    public string? DownloadSizeDisplay => DownloadSizeBytes <= 0 ? null : FormatBytes(DownloadSizeBytes);

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        double kb = bytes / 1024.0;
        if (kb < 1024) return kb.ToString("0", CultureInfo.InvariantCulture) + " KB";
        double mb = kb / 1024.0;
        return mb.ToString("0.0", CultureInfo.InvariantCulture) + " MB";
    }
}

/// <summary>Outcome of one update check.</summary>
public enum UpdateCheckStatus
{
    /// <summary>The running version is the newest.</summary>
    UpToDate,
    /// <summary><see cref="UpdateCheckResult.Update"/> describes a newer release.</summary>
    UpdateAvailable,
    /// <summary>Updates are not possible (portable / development build not installed by Velopack).</summary>
    NotSupported,
    /// <summary>Network or feed error (<see cref="UpdateCheckResult.ErrorMessage"/>).</summary>
    Failed,
}

public sealed record UpdateCheckResult(UpdateCheckStatus Status, UpdateInfo? Update, string? ErrorMessage)
{
    public static UpdateCheckResult UpToDate { get; } = new(UpdateCheckStatus.UpToDate, null, null);
    public static UpdateCheckResult NotSupported { get; } = new(UpdateCheckStatus.NotSupported, null, null);
    public static UpdateCheckResult Available(UpdateInfo info) => new(UpdateCheckStatus.UpdateAvailable, info, null);
    public static UpdateCheckResult Failure(string message) => new(UpdateCheckStatus.Failed, null, message);
}

/// <summary>UI state of the Settings → Updates tab.</summary>
public enum UpdateState
{
    Idle,
    Checking,
    UpToDate,
    UpdateAvailable,
    Downloading,
    ReadyToInstall,
    NotSupported,
    Failed,
}

/// <summary>"Last checked" relative timestamps ("Just now", "5 minutes ago", "Yesterday", "3 days ago", "Never").</summary>
public static class RelativeTimeFormatter
{
    public static string Format(DateTimeOffset? then, DateTimeOffset now)
    {
        if (then is null) return "Never";
        var delta = now - then.Value;
        if (delta < TimeSpan.Zero) delta = TimeSpan.Zero;
        if (delta < TimeSpan.FromMinutes(1)) return "Just now";
        if (delta < TimeSpan.FromHours(1)) return Plural((int)delta.TotalMinutes, "minute") + " ago";
        if (delta < TimeSpan.FromDays(1)) return Plural((int)delta.TotalHours, "hour") + " ago";
        if (delta < TimeSpan.FromDays(2)) return "Yesterday";
        if (delta < TimeSpan.FromDays(30)) return Plural((int)delta.TotalDays, "day") + " ago";
        if (delta < TimeSpan.FromDays(365)) return Plural((int)(delta.TotalDays / 30), "month") + " ago";
        return Plural((int)(delta.TotalDays / 365), "year") + " ago";
    }

    private static string Plural(int n, string unit)
        => n.ToString(CultureInfo.InvariantCulture) + " " + unit + (n == 1 ? string.Empty : "s");
}
