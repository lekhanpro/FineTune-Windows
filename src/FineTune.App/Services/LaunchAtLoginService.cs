// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Interop;

namespace FineTune.Services;

/// <summary>
/// "Launch at Login" via HKCU\Software\Microsoft\Windows\CurrentVersion\Run\FineTune = "&lt;exe&gt;" --background.
/// Velopack installs keep a stable launcher path (the root FineTune.exe stub), so updates do not break the entry.
/// </summary>
public sealed class LaunchAtLoginService : ILaunchAtLoginService
{
    public const string ValueName = "FineTune";

    /// <summary>Argument telling the app it was started by Windows at sign-in (start hidden in the tray).</summary>
    public const string BackgroundArgument = "--background";

    private readonly string _executablePath;

    public LaunchAtLoginService(string? executablePath = null)
    {
        _executablePath = executablePath ?? ResolveLauncherPath();
    }

    /// <summary>The command written to the Run key.</summary>
    public string Command => Win32.Quote(_executablePath) + " " + BackgroundArgument;

    public bool IsEnabled
    {
        get
        {
            string? value = Win32.GetRunKeyValue(ValueName);
            return !string.IsNullOrWhiteSpace(value);
        }
    }

    /// <summary>True when the Run entry exists but points at another executable (e.g. moved portable copy).</summary>
    public bool IsStale
    {
        get
        {
            string? value = Win32.GetRunKeyValue(ValueName);
            return !string.IsNullOrWhiteSpace(value) && !string.Equals(value.Trim(), Command, StringComparison.OrdinalIgnoreCase);
        }
    }

    public bool SetEnabled(bool enabled) => Win32.SetRunKeyValue(ValueName, enabled ? Command : null);

    /// <summary>Re-writes a stale entry so it points at the running executable (call at startup when enabled).</summary>
    public bool RepairIfStale() => !IsStale || SetEnabled(true);

    /// <summary>
    /// Velopack layout: %LOCALAPPDATA%\FineTune\current\FineTune.exe with the stable stub at %LOCALAPPDATA%\FineTune\FineTune.exe.
    /// Prefer the stub when it exists; otherwise the running executable.
    /// </summary>
    private static string ResolveLauncherPath()
    {
        string exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "FineTune.exe");
        try
        {
            string? dir = Path.GetDirectoryName(exe);
            if (dir is not null && string.Equals(Path.GetFileName(dir), "current", StringComparison.OrdinalIgnoreCase))
            {
                string? root = Path.GetDirectoryName(dir);
                if (root is not null)
                {
                    string stub = Path.Combine(root, Path.GetFileName(exe));
                    if (File.Exists(stub)) return stub;
                }
            }
        }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException)
        {
            // Fall through to the running executable.
        }
        return exe;
    }
}
