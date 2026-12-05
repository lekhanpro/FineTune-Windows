// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

namespace FineTune.Services;

/// <summary>Well-known per-user paths under %LOCALAPPDATA%\FineTune.</summary>
public static class AppPaths
{
    private static string? _rootOverride;

    /// <summary>%LOCALAPPDATA%\FineTune (or the override set by <see cref="OverrideRoot"/>).</summary>
    public static string Root => _rootOverride
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FineTune");

    /// <summary>Redirects every path (portable mode / tests). Pass null to restore the default.</summary>
    public static void OverrideRoot(string? root) => _rootOverride = string.IsNullOrWhiteSpace(root) ? null : root;

    public static string SettingsFile => Path.Combine(Root, "settings.json");

    public static string AutoEQDirectory => Path.Combine(Root, "AutoEQ");

    public static string AutoEQCatalogFile => Path.Combine(AutoEQDirectory, "autoeq-catalog.json");

    /// <summary>Downloaded ParametricEQ.txt files.</summary>
    public static string AutoEQProfilesDirectory => Path.Combine(AutoEQDirectory, "Profiles");

    /// <summary>User-imported ParametricEQ.txt files.</summary>
    public static string AutoEQImportedDirectory => Path.Combine(AutoEQDirectory, "Imported");

    /// <summary>CrashGuard journal passed to FT_Initialize.</summary>
    public static string CrashGuardJournal => Path.Combine(Root, "active_tapped_pids.json");

    public static string LogsDirectory => Path.Combine(Root, "Logs");

    public static string IconCacheDirectory => Path.Combine(Root, "IconCache");

    /// <summary>Creates the directory if needed and returns it.</summary>
    public static string EnsureDirectory(string directory)
    {
        Directory.CreateDirectory(directory);
        return directory;
    }

    /// <summary>Makes a string safe as a single file name component.</summary>
    public static string SanitizeFileName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "_";
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Trim().Select(c => invalid.Contains(c) || c == '/' || c == '\\' || c == ':' ? '_' : c).ToArray();
        string s = new string(chars).Trim('.', ' ');
        if (s.Length == 0) s = "_";
        return s.Length > 120 ? s[..120] : s;
    }
}
