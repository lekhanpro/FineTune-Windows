// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Interop;
using FineTune.Models;

namespace FineTune.Services;

/// <summary>
/// <see cref="IForegroundAppProvider"/> over GetForegroundWindow / GetWindowThreadProcessId.
/// UWP windows hosted by ApplicationFrameHost resolve to the hosted app process; the app id is the AUMID for
/// packaged apps, otherwise the lowercase exe name; the process chain (pid + ancestors) lets helper processes
/// (browser renderers, Electron, Discord) match the app that owns the audio session.
/// </summary>
public sealed class WindowsForegroundAppProvider : IForegroundAppProvider
{
    private readonly uint _ownProcessId = (uint)Environment.ProcessId;

    public ForegroundAppInfo? GetForegroundApp()
    {
        IntPtr hwnd = Win32.GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return null;
        IntPtr root = Win32.GetAncestor(hwnd, Win32.GA_ROOTOWNER);
        if (root != IntPtr.Zero) hwnd = root;
        if (hwnd == Win32.GetShellWindow() || hwnd == Win32.GetDesktopWindow()) return null;

        uint pid = Win32.ResolveHostedProcessId(hwnd);
        if (pid == 0) return null;
        if (pid == _ownProcessId) return new ForegroundAppInfo(pid, "finetune.exe", "FineTune", new[] { pid });

        var table = Win32.GetProcessTable();
        var chain = Win32.GetProcessAncestry(pid, table);
        string? aumid = Win32.GetProcessAumid(pid);
        string? imagePath = Win32.GetProcessImagePath(pid);
        string? exeName = imagePath is not null
            ? Path.GetFileName(imagePath)
            : (table.TryGetValue(pid, out var entry) ? entry.ExeName : null);

        string? appId = !string.IsNullOrEmpty(aumid) ? aumid : (exeName is null ? null : AppIdentity.Normalize(exeName));
        string? title = Win32.GetWindowTitle(hwnd);
        string? displayName = appId is not null ? AppIdentity.DisplayNameFromId(appId) : null;
        if (string.IsNullOrWhiteSpace(displayName) && !string.IsNullOrWhiteSpace(title)) displayName = title;
        return new ForegroundAppInfo(pid, appId, displayName, chain);
    }
}
