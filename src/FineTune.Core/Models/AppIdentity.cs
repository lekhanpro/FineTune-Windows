// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

namespace FineTune.Models;

/// <summary>
/// App identifier rules: normalized lowercase exe name ("spotify.exe") or an AUMID
/// ("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic"). Compare with OrdinalIgnoreCase.
/// </summary>
public static class AppIdentity
{
    public static StringComparer Comparer => StringComparer.OrdinalIgnoreCase;

    public static bool IsAumid(string id) => id.Contains('!');

    /// <summary>Trims; strips a directory part; lowercases exe names (AUMIDs keep their casing).</summary>
    public static string Normalize(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return string.Empty;
        string s = id.Trim().Trim('"');
        if (IsAumid(s)) return s;
        int slash = Math.Max(s.LastIndexOf('\\'), s.LastIndexOf('/'));
        if (slash >= 0 && slash < s.Length - 1) s = s[(slash + 1)..];
        return s.ToLowerInvariant();
    }

    public static bool AreEqual(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Human-friendly fallback name: "spotify.exe" → "Spotify"; AUMID → part after '!'.</summary>
    public static string DisplayNameFromId(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return "Unknown";
        string s = id;
        if (IsAumid(s))
        {
            s = s[(s.IndexOf('!') + 1)..];
            int dot = s.LastIndexOf('.');
            if (dot >= 0 && dot < s.Length - 1) s = s[(dot + 1)..];
        }
        else if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            s = s[..^4];
        }
        if (s.Length == 0) return id;
        return char.ToUpperInvariant(s[0]) + s[1..];
    }
}
