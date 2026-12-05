// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;

namespace FineTune.Services;

/// <summary>Foreground (frontmost) window owner, resolved through helper / parent processes.</summary>
/// <param name="ProcessId">Owner pid of the foreground window (UWP: the hosted app, not ApplicationFrameHost).</param>
/// <param name="AppId">Normalized app id (lowercase exe name or AUMID) when known.</param>
/// <param name="DisplayName">Friendly name for the "not playing audio" HUD.</param>
/// <param name="ProcessChain">The pid followed by its ancestors (nearest first).</param>
public sealed record ForegroundAppInfo(uint ProcessId, string? AppId, string? DisplayName, IReadOnlyList<uint> ProcessChain);

/// <summary>Abstraction over GetForegroundWindow/GetWindowThreadProcessId (WindowsForegroundAppProvider in the App).</summary>
public interface IForegroundAppProvider
{
    ForegroundAppInfo? GetForegroundApp();
}

/// <summary>Provider that never reports a foreground app (tests / design-time).</summary>
public sealed class NullForegroundAppProvider : IForegroundAppProvider
{
    public ForegroundAppInfo? GetForegroundApp() => null;
}

public enum TargetResolutionReason
{
    /// <summary>The foreground app is audible.</summary>
    Foreground,
    /// <summary>The previously targeted app is still audible.</summary>
    LastTargeted,
    /// <summary>First audible candidate.</summary>
    FirstAudible,
    /// <summary>Nothing audible; <see cref="TargetResolution.Foreground"/> names the frontmost app for the feedback HUD.</summary>
    NothingAudible,
}

public sealed record TargetResolution(AudioApp? App, TargetResolutionReason Reason, ForegroundAppInfo? Foreground);

/// <summary>
/// Picks the app global hotkeys act on (spec §5):
///  1. candidates = apps audible now (active session in AudioSessionStateActive, or VU peak &gt; 0.001),
///     excluding FineTune itself and system audio daemons (svchost, audiodg, System Sounds);
///  2. the foreground app if it is a candidate (matched by app id or by its pid / ancestor pids) → remembered;
///  3. else the last targeted app if still audible; else the first audible candidate;
///  4. else nothing (reason NothingAudible, with the frontmost app for the "not playing audio" HUD).
/// </summary>
public sealed class TargetAppResolver
{
    public const double AudiblePeakThreshold = 0.001;

    /// <summary>Never targeted.</summary>
    public static IReadOnlySet<string> ExcludedAppIds { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "audiodg.exe", "svchost.exe", "systemsounds", "finetune.exe", "finetune.app.exe",
    };

    private readonly IForegroundAppProvider _foreground;
    private readonly uint _ownProcessId;

    public TargetAppResolver(IForegroundAppProvider foreground, uint? ownProcessId = null)
    {
        _foreground = foreground ?? throw new ArgumentNullException(nameof(foreground));
        _ownProcessId = ownProcessId ?? (uint)Environment.ProcessId;
    }

    public string? LastTargetedAppId { get; private set; }

    public static bool IsAudibleNow(AudioApp app)
        => app.IsActive && !app.IsIgnored && (app.IsAudible || app.PeakLevel > AudiblePeakThreshold);

    public bool IsCandidate(AudioApp app)
    {
        if (!IsAudibleNow(app)) return false;
        if (ExcludedAppIds.Contains(app.AppId)) return false;
        if (_ownProcessId != 0 && app.ProcessIds.Contains(_ownProcessId)) return false;
        return true;
    }

    public TargetResolution Resolve(IEnumerable<AudioApp> apps)
    {
        var candidates = apps.Where(IsCandidate).ToList();
        ForegroundAppInfo? fg = _foreground.GetForegroundApp();
        if (fg is not null && (fg.ProcessId == _ownProcessId || (fg.AppId is not null && ExcludedAppIds.Contains(fg.AppId))))
        {
            fg = null; // FineTune's own popup / HUD is never "the frontmost app"
        }

        if (fg is not null)
        {
            var match = candidates.FirstOrDefault(a => Matches(a, fg));
            if (match is not null)
            {
                LastTargetedAppId = match.AppId;
                return new TargetResolution(match, TargetResolutionReason.Foreground, fg);
            }
        }

        if (LastTargetedAppId is not null)
        {
            var last = candidates.FirstOrDefault(a => string.Equals(a.AppId, LastTargetedAppId, StringComparison.OrdinalIgnoreCase));
            if (last is not null) return new TargetResolution(last, TargetResolutionReason.LastTargeted, fg);
        }

        if (candidates.Count > 0)
        {
            LastTargetedAppId = candidates[0].AppId;
            return new TargetResolution(candidates[0], TargetResolutionReason.FirstAudible, fg);
        }

        return new TargetResolution(null, TargetResolutionReason.NothingAudible, fg);
    }

    public void Reset() => LastTargetedAppId = null;

    private static bool Matches(AudioApp app, ForegroundAppInfo fg)
    {
        if (fg.AppId is not null && string.Equals(app.AppId, fg.AppId, StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var pid in fg.ProcessChain)
        {
            if (pid != 0 && app.ProcessIds.Contains(pid)) return true;
        }
        return fg.ProcessId != 0 && app.ProcessIds.Contains(fg.ProcessId);
    }
}
