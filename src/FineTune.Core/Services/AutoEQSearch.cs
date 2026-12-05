// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Text;
using FineTune.Models;

namespace FineTune.Services;

/// <summary>
/// 3-tier fuzzy search over AutoEQ catalog names (spec §5). Scores (higher is better):
///
/// Tier 1 — case-insensitive substring of the name:
///     100 base, +50 if the name starts with the query, +100 if it equals the query,
///     + length bonus max(0, 20 − (nameLength − queryLength)).          → range [100, 270]
/// Tier 2 — substring after normalizing both to lowercase alphanumerics (only if tier 1 failed):
///     50 base, +25 if prefix.                                          → range [50, 75]
/// Tier 3 — token Levenshtein (only if tiers 1–2 failed): every query token must match some name token within
///     distance 1 (token ≤ 4 chars) or 2 (longer); score = clamp(40 + 2·tokens − 10·totalDistance, 1, 49) → always &lt; 50.
///
/// Ties: shorter name first, then name (ordinal, case-insensitive), then source priority.
/// </summary>
public static class AutoEQSearch
{
    public const int DefaultLimit = 50;

    public static IReadOnlyList<AutoEQSearchResult> Search(IEnumerable<AutoEQCatalogEntry> entries, string? query, int limit = DefaultLimit)
    {
        string q = (query ?? string.Empty).Trim();
        if (q.Length == 0 || limit <= 0) return Array.Empty<AutoEQSearchResult>();
        var prepared = new PreparedQuery(q);
        var results = new List<AutoEQSearchResult>();
        foreach (var e in entries)
        {
            var scored = Score(e.Name, prepared);
            if (scored is { } s) results.Add(new AutoEQSearchResult(e, s.Score, s.Tier));
        }
        return results
            .OrderByDescending(r => r.Score)
            .ThenBy(r => r.Entry.Name.Length)
            .ThenBy(r => r.Entry.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => AutoEQFetcher.SourceRank(r.Entry.Source))
            .Take(limit)
            .ToList();
    }

    /// <summary>(score, tier) or null when the name does not match.</summary>
    public static (int Score, int Tier)? Score(string name, string query) => Score(name, new PreparedQuery(query.Trim()));

    private static (int Score, int Tier)? Score(string name, PreparedQuery q)
    {
        if (string.IsNullOrEmpty(name) || q.Lower.Length == 0) return null;
        string lower = name.ToLowerInvariant();

        // Tier 1
        if (lower.Contains(q.Lower, StringComparison.Ordinal))
        {
            int score = 100;
            if (lower.StartsWith(q.Lower, StringComparison.Ordinal)) score += 50;
            if (lower.Length == q.Lower.Length) score += 100;
            score += Math.Max(0, 20 - (name.Length - q.Raw.Length));
            return (score, 1);
        }

        // Tier 2
        if (q.Normalized.Length > 0)
        {
            string normalized = Normalize(lower);
            if (normalized.Contains(q.Normalized, StringComparison.Ordinal))
            {
                int score = 50;
                if (normalized.StartsWith(q.Normalized, StringComparison.Ordinal)) score += 25;
                return (score, 2);
            }
        }

        // Tier 3
        if (q.Tokens.Length > 0)
        {
            var nameTokens = Tokenize(lower);
            if (nameTokens.Length == 0) return null;
            int total = 0;
            foreach (var qt in q.Tokens)
            {
                int maxDistance = qt.Length <= 4 ? 1 : 2;
                int best = int.MaxValue;
                foreach (var nt in nameTokens)
                {
                    int d = Levenshtein(qt, nt, maxDistance);
                    if (d < best) best = d;
                    if (best == 0) break;
                }
                if (best > maxDistance) return null;
                total += best;
            }
            int score = Math.Clamp(40 + 2 * q.Tokens.Length - 10 * total, 1, 49);
            return (score, 3);
        }
        return null;
    }

    /// <summary>Lowercase letters and digits only.</summary>
    public static string Normalize(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    public static string[] Tokenize(string s)
    {
        var tokens = new List<string>();
        var sb = new StringBuilder();
        foreach (char c in s)
        {
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            else if (sb.Length > 0)
            {
                tokens.Add(sb.ToString());
                sb.Clear();
            }
        }
        if (sb.Length > 0) tokens.Add(sb.ToString());
        return tokens.ToArray();
    }

    /// <summary>Levenshtein distance; returns max+1 as soon as the distance must exceed <paramref name="max"/>.</summary>
    public static int Levenshtein(string a, string b, int max = int.MaxValue)
    {
        if (a == b) return 0;
        if (Math.Abs(a.Length - b.Length) > max) return max == int.MaxValue ? Math.Max(a.Length, b.Length) : max + 1;
        if (a.Length == 0) return b.Length;
        if (b.Length == 0) return a.Length;

        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            int rowMin = cur[0];
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
                if (cur[j] < rowMin) rowMin = cur[j];
            }
            if (max != int.MaxValue && rowMin > max) return max + 1;
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    private sealed class PreparedQuery
    {
        public PreparedQuery(string raw)
        {
            Raw = raw;
            Lower = raw.ToLowerInvariant();
            Normalized = Normalize(Lower);
            Tokens = Tokenize(Lower);
        }

        public string Raw { get; }
        public string Lower { get; }
        public string Normalized { get; }
        public string[] Tokens { get; }
    }
}
