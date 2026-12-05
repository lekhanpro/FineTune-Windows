// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Globalization;
using System.Text.RegularExpressions;
using FineTune.Models;

namespace FineTune.Services;

/// <summary>Result of parsing an EqualizerAPO ParametricEQ.txt.</summary>
public sealed class AutoEQParseResult
{
    public double PreampDb { get; init; }
    public bool HasPreamp { get; init; }
    public IReadOnlyList<AutoEQFilter> Filters { get; init; } = Array.Empty<AutoEQFilter>();
    /// <summary>Non-empty, non-comment lines that could not be parsed or were rejected by validation.</summary>
    public int SkippedLineCount { get; init; }
    /// <summary>Valid filters beyond the 10-filter limit that were dropped.</summary>
    public int DroppedFilterCount { get; init; }
    public bool PreampWasClamped { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    public bool IsValid => Filters.Count > 0;
}

/// <summary>
/// EqualizerAPO / AutoEq "ParametricEQ.txt" parser (spec §5):
///   Preamp: -6.2 dB                                   (clamped to ±30 dB; multiple lines accumulate like EqualizerAPO)
///   Filter 1: ON PK Fc 105 Hz Gain -2.3 dB Q 0.70     (PK|PEQ peaking, LS|LSC low shelf, HS|HSC high shelf)
/// Filters must satisfy frequency &gt; 0, Q &gt; 0, |gain| ≤ 30 dB; OFF filters and other types are skipped;
/// at most 10 filters are kept (first 10 in file order). Shelves without Q use 0.7071.
/// </summary>
public static class AutoEQParser
{
    public const int MaxFilters = AutoEQProfile.MaxFilters;
    public const double MaxPreampDb = AutoEQProfile.MaxPreampDb;
    public const double MaxFilterGainDb = AutoEQProfile.MaxFilterGainDb;
    public const double DefaultShelfQ = 0.7071;

    private const string Number = @"[-+]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][-+]?\d+)?";

    private static readonly Regex PreampRegex = new(
        @"^\s*Preamp\s*:\s*(?<db>" + Number + @")\s*dB\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex FilterRegex = new(
        @"^\s*Filter\s*\d*\s*:\s*(?<state>ON|OFF)\s+(?<type>[A-Za-z]+)" +
        @"(?:\s+Fc\s+(?<fc>" + Number + @")\s*Hz)?" +
        @"(?:\s+Gain\s+(?<gain>" + Number + @")\s*dB)?" +
        @"(?:\s+Q\s+(?<q>" + Number + @"))?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static AutoEQParseResult Parse(string? text)
    {
        var filters = new List<AutoEQFilter>();
        var warnings = new List<string>();
        double preamp = 0;
        bool hasPreamp = false;
        int skipped = 0;
        int dropped = 0;

        if (string.IsNullOrEmpty(text))
        {
            return new AutoEQParseResult { Warnings = new[] { "Empty file" } };
        }

        int lineNo = 0;
        foreach (var rawLine in text.Split('\n'))
        {
            lineNo++;
            string line = rawLine.Trim().TrimStart('﻿');
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';')) continue;

            var pm = PreampRegex.Match(line);
            if (pm.Success)
            {
                if (TryNumber(pm.Groups["db"].Value, out double db))
                {
                    preamp += db;
                    hasPreamp = true;
                }
                else
                {
                    skipped++;
                    warnings.Add($"Line {lineNo}: invalid preamp value");
                }
                continue;
            }

            var fm = FilterRegex.Match(line);
            if (!fm.Success)
            {
                skipped++;
                warnings.Add($"Line {lineNo}: unrecognized line");
                continue;
            }

            if (!string.Equals(fm.Groups["state"].Value, "ON", StringComparison.OrdinalIgnoreCase)) continue;

            AutoEQFilterType? type = MapType(fm.Groups["type"].Value);
            if (type is null)
            {
                skipped++;
                warnings.Add($"Line {lineNo}: unsupported filter type '{fm.Groups["type"].Value}'");
                continue;
            }

            if (!fm.Groups["fc"].Success || !TryNumber(fm.Groups["fc"].Value, out double fc) || !(fc > 0))
            {
                skipped++;
                warnings.Add($"Line {lineNo}: invalid frequency");
                continue;
            }
            if (!fm.Groups["gain"].Success || !TryNumber(fm.Groups["gain"].Value, out double gain) || Math.Abs(gain) > MaxFilterGainDb)
            {
                skipped++;
                warnings.Add($"Line {lineNo}: invalid or out-of-range gain");
                continue;
            }
            double q;
            if (fm.Groups["q"].Success)
            {
                if (!TryNumber(fm.Groups["q"].Value, out q) || !(q > 0))
                {
                    skipped++;
                    warnings.Add($"Line {lineNo}: invalid Q");
                    continue;
                }
            }
            else if (type == AutoEQFilterType.Peaking)
            {
                skipped++;
                warnings.Add($"Line {lineNo}: peaking filter without Q");
                continue;
            }
            else
            {
                q = DefaultShelfQ;
            }

            if (filters.Count >= MaxFilters)
            {
                dropped++;
                continue;
            }
            filters.Add(new AutoEQFilter(type.Value, fc, gain, q));
        }

        if (dropped > 0) warnings.Add($"{dropped} filter(s) beyond the {MaxFilters}-filter limit were ignored");
        bool clamped = Math.Abs(preamp) > MaxPreampDb;
        if (clamped) warnings.Add($"Preamp {preamp.ToString("0.##", CultureInfo.InvariantCulture)} dB clamped to ±{MaxPreampDb} dB");

        return new AutoEQParseResult
        {
            PreampDb = Math.Clamp(preamp, -MaxPreampDb, MaxPreampDb),
            HasPreamp = hasPreamp,
            Filters = filters,
            SkippedLineCount = skipped,
            DroppedFilterCount = dropped,
            PreampWasClamped = clamped,
            Warnings = warnings,
        };
    }

    /// <summary>Parses into a profile. Throws <see cref="FormatException"/> when no valid filter exists.</summary>
    public static AutoEQProfile ParseProfile(string? text, string id, string name, string source, bool isImported = false)
    {
        var result = Parse(text);
        if (!result.IsValid)
        {
            throw new FormatException("No valid ParametricEQ filters found" + (result.Warnings.Count > 0 ? ": " + result.Warnings[0] : "."));
        }
        return new AutoEQProfile(id, name, source, result.PreampDb, result.Filters, isImported);
    }

    public static bool TryParseProfile(string? text, string id, string name, string source, out AutoEQProfile? profile, out string? error, bool isImported = false)
    {
        try
        {
            profile = ParseProfile(text, id, name, source, isImported);
            error = null;
            return true;
        }
        catch (FormatException ex)
        {
            profile = null;
            error = ex.Message;
            return false;
        }
    }

    /// <summary>PK|PEQ → Peaking, LS|LSC → LowShelf, HS|HSC → HighShelf; anything else unsupported.</summary>
    public static AutoEQFilterType? MapType(string token) => token.ToUpperInvariant() switch
    {
        "PK" or "PEQ" => AutoEQFilterType.Peaking,
        "LS" or "LSC" => AutoEQFilterType.LowShelf,
        "HS" or "HSC" => AutoEQFilterType.HighShelf,
        _ => null,
    };

    /// <summary>Serializes a profile back to EqualizerAPO text (used for imports cache).</summary>
    public static string Format(AutoEQProfile profile)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("Preamp: ").Append(profile.PreampDb.ToString("0.0#", CultureInfo.InvariantCulture)).Append(" dB\n");
        int i = 1;
        foreach (var f in profile.Filters)
        {
            string t = f.Type switch { AutoEQFilterType.LowShelf => "LSC", AutoEQFilterType.HighShelf => "HSC", _ => "PK" };
            sb.Append("Filter ").Append(i++).Append(": ON ").Append(t)
              .Append(" Fc ").Append(f.Frequency.ToString("0.##", CultureInfo.InvariantCulture)).Append(" Hz")
              .Append(" Gain ").Append(f.GainDb.ToString("0.0#", CultureInfo.InvariantCulture)).Append(" dB")
              .Append(" Q ").Append(f.Q.ToString("0.0##", CultureInfo.InvariantCulture)).Append('\n');
        }
        return sb.ToString();
    }

    private static bool TryNumber(string s, out double value)
        => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
}
