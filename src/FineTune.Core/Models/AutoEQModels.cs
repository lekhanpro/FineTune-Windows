// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Text.Json.Serialization;

namespace FineTune.Models;

/// <summary>FT_AutoEQFilterType.</summary>
public enum AutoEQFilterType
{
    Peaking = 0,
    LowShelf = 1,
    HighShelf = 2,
}

/// <summary>One parametric filter of an AutoEQ profile.</summary>
public sealed record AutoEQFilter(AutoEQFilterType Type, double Frequency, double GainDb, double Q);

/// <summary>A parsed AutoEQ / EqualizerAPO ParametricEQ profile.</summary>
public sealed class AutoEQProfile
{
    public const int MaxFilters = 10;
    public const double MaxPreampDb = 30.0;
    public const double MaxFilterGainDb = 30.0;
    public const double DefaultOptimizedSampleRate = 48000.0;

    public AutoEQProfile(string id, string name, string source, double preampDb, IReadOnlyList<AutoEQFilter> filters, bool isImported = false)
    {
        Id = id;
        Name = name;
        Source = source;
        PreampDb = Math.Clamp(double.IsFinite(preampDb) ? preampDb : 0.0, -MaxPreampDb, MaxPreampDb);
        Filters = filters.Take(MaxFilters).ToArray();
        IsImported = isImported;
    }

    /// <summary>Catalog entry id (relative path) or "imported/&lt;name&gt;".</summary>
    public string Id { get; }
    public string Name { get; }
    /// <summary>"measuredBy" (oratory1990, crinacle, …, or "Imported").</summary>
    public string Source { get; }
    public double PreampDb { get; }
    public IReadOnlyList<AutoEQFilter> Filters { get; }
    public double OptimizedSampleRate { get; init; } = DefaultOptimizedSampleRate;
    public bool IsImported { get; }
}

/// <summary>One entry of the AutoEq results INDEX.md catalog (or an imported profile).</summary>
public sealed record AutoEQCatalogEntry
{
    public const string ImportedSource = "Imported";
    public const string ImportedPrefix = "imported/";

    [JsonConstructor]
    public AutoEQCatalogEntry(string name, string source, string relativePath)
    {
        Name = name;
        Source = source;
        RelativePath = relativePath;
    }

    [JsonPropertyName("name")]
    public string Name { get; init; }

    /// <summary>Measurement source ("measuredBy").</summary>
    [JsonPropertyName("source")]
    public string Source { get; init; }

    /// <summary>Path relative to results/ (decoded, '/' separated), e.g. "oratory1990/over-ear/Sennheiser HD 650".</summary>
    [JsonPropertyName("relativePath")]
    public string RelativePath { get; init; }

    /// <summary>Stable id (the relative path).</summary>
    [JsonIgnore]
    public string Id => RelativePath;

    [JsonIgnore]
    public bool IsImported => RelativePath.StartsWith(ImportedPrefix, StringComparison.OrdinalIgnoreCase);

    public static AutoEQCatalogEntry Imported(string name) => new(name, ImportedSource, ImportedPrefix + name);
}

/// <summary>On-disk catalog cache (autoeq-catalog.json).</summary>
public sealed class AutoEQCatalogCache
{
    [JsonPropertyName("fetchedAt")]
    public DateTimeOffset FetchedAt { get; set; }

    [JsonPropertyName("entries")]
    public List<AutoEQCatalogEntry> Entries { get; set; } = new();
}

/// <summary>Per-device AutoEQ selection persisted in settings.deviceAutoEQ[uid].</summary>
public sealed class DeviceAutoEQSetting
{
    [JsonPropertyName("profileId")]
    public string ProfileId { get; set; } = string.Empty;

    [JsonPropertyName("profileName")]
    public string? ProfileName { get; set; }

    [JsonPropertyName("source")]
    public string? Source { get; set; }

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    public DeviceAutoEQSetting Clone() => new() { ProfileId = ProfileId, ProfileName = ProfileName, Source = Source, Enabled = Enabled };
}

/// <summary>Search hit. Tier 1 = exact substring, 2 = normalized substring, 3 = token Levenshtein.</summary>
public sealed record AutoEQSearchResult(AutoEQCatalogEntry Entry, int Score, int Tier);
