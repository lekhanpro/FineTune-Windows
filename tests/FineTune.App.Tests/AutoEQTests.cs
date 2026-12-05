// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Net;
using System.Text.Json;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.Tests;

public class AutoEQParserTests
{
    [Fact]
    public void Parses_RealAutoEqProfile()
    {
        var r = AutoEQParser.Parse(TestData.Read("HD650.ParametricEQ.txt"));
        Assert.True(r.IsValid);
        Assert.True(r.HasPreamp);
        Assert.Equal(-6.4, r.PreampDb, 9);
        Assert.Equal(10, r.Filters.Count);
        Assert.Equal(new AutoEQFilter(AutoEQFilterType.LowShelf, 105, 5.5, 0.70), r.Filters[0]);
        Assert.Equal(new AutoEQFilter(AutoEQFilterType.Peaking, 165, -2.4, 0.36), r.Filters[1]);
        Assert.Equal(AutoEQFilterType.HighShelf, r.Filters[8].Type);
        Assert.Equal(0, r.SkippedLineCount);
    }

    [Theory]
    [InlineData("PK", AutoEQFilterType.Peaking)]
    [InlineData("PEQ", AutoEQFilterType.Peaking)]
    [InlineData("LS", AutoEQFilterType.LowShelf)]
    [InlineData("lsc", AutoEQFilterType.LowShelf)]
    [InlineData("HS", AutoEQFilterType.HighShelf)]
    [InlineData("HSC", AutoEQFilterType.HighShelf)]
    public void MapsFilterTypes(string token, AutoEQFilterType type) => Assert.Equal(type, AutoEQParser.MapType(token));

    [Fact]
    public void UnsupportedTypes_AreSkipped()
    {
        Assert.Null(AutoEQParser.MapType("LP"));
        var r = AutoEQParser.Parse("Filter 1: ON LP Fc 100 Hz\nFilter 2: ON PK Fc 1000 Hz Gain 1 dB Q 1");
        Assert.Single(r.Filters);
        Assert.Equal(1, r.SkippedLineCount);
    }

    [Fact]
    public void Preamp_IsClampedTo30dB()
    {
        var r = AutoEQParser.Parse("Preamp: -45 dB\nFilter: ON PK Fc 1000 Hz Gain 1 dB Q 1");
        Assert.Equal(-30, r.PreampDb);
        Assert.True(r.PreampWasClamped);
    }

    [Fact]
    public void MultiplePreampLines_Accumulate()
        => Assert.Equal(-5.0, AutoEQParser.Parse("Preamp: -3 dB\nPreamp: -2 dB\nFilter: ON PK Fc 1000 Hz Gain 1 dB Q 1").PreampDb, 9);

    [Fact]
    public void KeepsAtMostTenFilters()
    {
        var lines = Enumerable.Range(1, 14).Select(i => $"Filter {i}: ON PK Fc {i * 100} Hz Gain 1.0 dB Q 1.0");
        var r = AutoEQParser.Parse(string.Join("\r\n", lines));
        Assert.Equal(10, r.Filters.Count);
        Assert.Equal(4, r.DroppedFilterCount);
        Assert.Equal(1000, r.Filters[9].Frequency);
    }

    [Theory]
    [InlineData("Filter 1: ON PK Fc 0 Hz Gain 1 dB Q 1")]
    [InlineData("Filter 1: ON PK Fc -10 Hz Gain 1 dB Q 1")]
    [InlineData("Filter 1: ON PK Fc 100 Hz Gain 31 dB Q 1")]
    [InlineData("Filter 1: ON PK Fc 100 Hz Gain 1 dB Q 0")]
    [InlineData("Filter 1: ON PK Fc 100 Hz Gain 1 dB")]
    public void InvalidFilters_AreRejected(string line)
    {
        var r = AutoEQParser.Parse(line);
        Assert.Empty(r.Filters);
        Assert.False(r.IsValid);
        Assert.Throws<FormatException>(() => AutoEQParser.ParseProfile(line, "x", "x", "x"));
    }

    [Fact]
    public void ShelfWithoutQ_UsesButterworthQ()
    {
        var r = AutoEQParser.Parse("Filter 1: ON LSC Fc 105 Hz Gain 5.5 dB");
        Assert.Equal(AutoEQParser.DefaultShelfQ, r.Filters[0].Q, 9);
    }

    [Fact]
    public void OffFilters_CommentsAndBlankLines_AreIgnored()
    {
        var r = AutoEQParser.Parse("# comment\n\n; another\nFilter 1: OFF PK Fc 100 Hz Gain 3 dB Q 1\nFilter 2: ON PK Fc 200 Hz Gain 3 dB Q 1\n");
        Assert.Single(r.Filters);
        Assert.Equal(200, r.Filters[0].Frequency);
        Assert.Equal(0, r.SkippedLineCount);
    }

    [Fact]
    public void ParsesInvariantCultureNumbers_AndBom()
    {
        var r = AutoEQParser.Parse("﻿Preamp: -1.5 dB\nFilter 1: ON PK Fc 1.2e3 Hz Gain +2.25 dB Q .7");
        Assert.Equal(-1.5, r.PreampDb, 9);
        Assert.Equal(1200, r.Filters[0].Frequency, 9);
        Assert.Equal(2.25, r.Filters[0].GainDb, 9);
        Assert.Equal(0.7, r.Filters[0].Q, 9);
    }

    [Fact]
    public void Format_RoundTrips()
    {
        var profile = AutoEQParser.ParseProfile(TestData.Read("HD650.ParametricEQ.txt"), "id", "HD 650", "oratory1990");
        var again = AutoEQParser.ParseProfile(AutoEQParser.Format(profile), "id", "HD 650", "oratory1990");
        Assert.Equal(profile.PreampDb, again.PreampDb, 6);
        Assert.Equal(profile.Filters.Count, again.Filters.Count);
        for (int i = 0; i < profile.Filters.Count; i++)
        {
            Assert.Equal(profile.Filters[i].Type, again.Filters[i].Type);
            Assert.Equal(profile.Filters[i].Frequency, again.Filters[i].Frequency, 2);
            Assert.Equal(profile.Filters[i].GainDb, again.Filters[i].GainDb, 2);
            Assert.Equal(profile.Filters[i].Q, again.Filters[i].Q, 3);
        }
    }
}

public class AutoEQCatalogTests
{
    [Fact]
    public void ParsesAllListEntries_SkippingExternalLinks()
    {
        var entries = AutoEQFetcher.ParseCatalogEntries(TestData.Read("INDEX.sample.md"));
        Assert.Equal(12, entries.Count);
        var first = entries[0];
        Assert.Equal("1MORE Dual Driver EVO", first.Name);
        Assert.Equal("crinacle", first.Source);
        Assert.Equal("crinacle/GRAS 43AG-7 over-ear/1MORE Dual Driver EVO", first.RelativePath);
        Assert.DoesNotContain(entries, e => e.Name == "External link");
    }

    [Fact]
    public void Deduplicates_ByPriority()
    {
        var catalog = AutoEQFetcher.ParseCatalog(TestData.Read("INDEX.sample.md"));
        Assert.Equal(7, catalog.Count);
        Assert.Equal("oratory1990", catalog.Single(e => e.Name == "Sennheiser HD 650").Source);
        Assert.Equal("Innerfidelity", catalog.Single(e => e.Name == "Sennheiser HD 600").Source);
        Assert.Equal("Rtings", catalog.Single(e => e.Name == "Sony WH-1000XM4").Source);
        Assert.Equal("crinacle", catalog.Single(e => e.Name == "Moondrop Blessing 2").Source);
        Assert.Equal(catalog.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).Select(e => e.Name), catalog.Select(e => e.Name));
    }

    [Fact]
    public void SourcePriority_Order()
    {
        string[] order = { "oratory1990", "crinacle", "Rtings", "Innerfidelity", "Super Review", "Headphone.com Legacy" };
        for (int i = 0; i < order.Length; i++) Assert.Equal(i, AutoEQFetcher.SourceRank(order[i]));
        Assert.Equal(0, AutoEQFetcher.SourceRank("ORATORY1990"));
        Assert.True(AutoEQFetcher.SourceRank("Unknown Lab") > AutoEQFetcher.SourceRank("Headphone.com Legacy"));
    }

    [Fact]
    public void ProfileUri_EncodesEachSegment()
    {
        var entry = new AutoEQCatalogEntry("AKG K371 (Bluetooth)", "oratory1990", "oratory1990/over-ear/AKG K371 (Bluetooth)");
        Assert.Equal(
            "https://raw.githubusercontent.com/jaakkopasanen/AutoEq/master/results/oratory1990/over-ear/AKG%20K371%20(Bluetooth)/AKG%20K371%20(Bluetooth)%20ParametricEQ.txt",
            AutoEQFetcher.BuildProfileUri(entry).AbsoluteUri);
        Assert.Equal("Caf%C3%A9%2Fx", AutoEQFetcher.EncodePathSegment("Café/x"));
    }

    [Fact]
    public async Task Fetcher_DownloadsCachesAndRespectsTtl()
    {
        using var dir = new TempDir();
        var clock = new ManualClock();
        var handler = new FakeHttpHandler(req => req.RequestUri!.AbsoluteUri == AutoEQFetcher.CatalogUrl
            ? FakeHttpHandler.Text(TestData.Read("INDEX.sample.md"))
            : FakeHttpHandler.Text(TestData.Read("HD650.ParametricEQ.txt")));
        using var http = new HttpClient(handler);

        var fetcher = new AutoEQFetcher(http, dir.Path, clock);
        var catalog = await fetcher.GetCatalogAsync();
        Assert.Equal(7, catalog.Count);
        Assert.True(File.Exists(fetcher.CatalogCachePath));
        var cache = JsonSerializer.Deserialize<AutoEQCatalogCache>(File.ReadAllText(fetcher.CatalogCachePath), FineTuneJson.Options)!;
        Assert.Equal(7, cache.Entries.Count);
        Assert.Equal(clock.UtcNow, cache.FetchedAt);

        // A new fetcher (app restart) inside the TTL uses the disk cache without HTTP.
        int before = handler.Requests.Count;
        var fresh = new AutoEQFetcher(http, dir.Path, clock);
        Assert.Equal(7, (await fresh.GetCatalogAsync()).Count);
        Assert.Equal(before, handler.Requests.Count);
        Assert.False(fresh.IsStale(fresh.CatalogFetchedAt));
        clock.Advance(TimeSpan.FromDays(7.1));
        Assert.True(fresh.IsStale(fresh.CatalogFetchedAt));

        // Profiles are downloaded once and then served from the cache.
        var entry = catalog.Single(e => e.Name == "Sennheiser HD 650");
        var p1 = await fetcher.FetchProfileAsync(entry);
        int afterFirst = handler.Requests.Count;
        var p2 = await fetcher.FetchProfileAsync(entry);
        Assert.Equal(afterFirst, handler.Requests.Count);
        Assert.Equal(10, p1.Filters.Count);
        Assert.Equal(p1.PreampDb, p2.PreampDb);
        Assert.True(File.Exists(fetcher.ProfileCachePath(entry)));
    }

    [Fact]
    public async Task Fetcher_Offline_WithoutCache_Throws()
    {
        using var dir = new TempDir();
        using var http = new HttpClient(new FakeHttpHandler(_ => FakeHttpHandler.Text("nope", HttpStatusCode.ServiceUnavailable)));
        var fetcher = new AutoEQFetcher(http, dir.Path, new ManualClock());
        await Assert.ThrowsAsync<HttpRequestException>(() => fetcher.GetCatalogAsync());
    }

    [Fact]
    public async Task ProfileManager_ImportsFavoritesAndResolves()
    {
        using var dir = new TempDir();
        var settings = new SettingsManager(dir.File("settings.json"), new ManualClock());
        settings.Load();
        var manager = new AutoEQProfileManager(null, settings, dir.File("Imported"));
        manager.SetCatalog(AutoEQFetcher.ParseCatalog(TestData.Read("INDEX.sample.md")));

        var imported = manager.ImportText("My IEM", TestData.Read("HD650.ParametricEQ.txt"));
        Assert.True(imported.IsImported);
        Assert.Equal("imported/My IEM", imported.Id);
        Assert.Contains(manager.ImportedEntries, e => e.Id == "imported/My IEM");
        Assert.Throws<FormatException>(() => manager.ImportText("Broken", "garbage"));

        Assert.True(manager.ToggleFavorite("imported/My IEM"));
        Assert.True(manager.IsFavorite("IMPORTED/my iem"));
        Assert.Contains("imported/My IEM", settings.Data.FavoriteAutoEQProfiles);
        Assert.Single(manager.Favorites);

        var resolved = await manager.GetProfileAsync("imported/My IEM");
        Assert.NotNull(resolved);
        Assert.Equal(10, resolved!.Filters.Count);

        // A fresh manager finds the imported file on disk.
        var reloaded = new AutoEQProfileManager(null, settings, dir.File("Imported"));
        await reloaded.LoadAsync();
        Assert.Contains(reloaded.ImportedEntries, e => e.Name == "My IEM");
        Assert.Equal("imported/My IEM", reloaded.Search("my iem")[0].Entry.Id);

        Assert.True(manager.RemoveImported("imported/My IEM"));
        Assert.Empty(settings.Data.FavoriteAutoEQProfiles);
        settings.Dispose();
    }
}

public class AutoEQSearchTests
{
    private static readonly IReadOnlyList<AutoEQCatalogEntry> Catalog = new[]
    {
        new AutoEQCatalogEntry("Sennheiser HD 650", "oratory1990", "oratory1990/over-ear/Sennheiser HD 650"),
        new AutoEQCatalogEntry("Sennheiser HD 600", "oratory1990", "oratory1990/over-ear/Sennheiser HD 600"),
        new AutoEQCatalogEntry("HD 650", "crinacle", "crinacle/x/HD 650"),
        new AutoEQCatalogEntry("HD 650 Custom Pads", "Rtings", "Rtings/over-ear/HD 650 Custom Pads"),
        new AutoEQCatalogEntry("Sony WH-1000XM4", "Rtings", "Rtings/over-ear/Sony WH-1000XM4"),
        new AutoEQCatalogEntry("Apple AirPods Pro 2", "Rtings", "Rtings/in-ear/Apple AirPods Pro 2"),
    };

    [Fact]
    public void Tier1_ExactBeatsPrefixBeatsSubstring()
    {
        var results = AutoEQSearch.Search(Catalog, "hd 650");
        Assert.Equal(new[] { "HD 650", "HD 650 Custom Pads", "Sennheiser HD 650" }, results.Take(3).Select(r => r.Entry.Name).ToArray());
        Assert.All(results.Take(3), r => Assert.Equal(1, r.Tier));
        // "Sennheiser HD 600" still matches through tier 3 ("650" vs "600" is one edit) but ranks last.
        Assert.Equal(3, results[3].Tier);
        Assert.Equal("Sennheiser HD 600", results[3].Entry.Name);
        Assert.Equal(270, results[0].Score);   // 100 + 50 prefix + 100 exact + 20 length bonus
        Assert.Equal(158, results[1].Score);   // 100 + 50 + (20 - 12)
        Assert.Equal(109, results[2].Score);   // 100 + (20 - 11)
    }

    [Fact]
    public void Tier2_NormalizedAlphanumeric()
    {
        var results = AutoEQSearch.Search(Catalog, "wh1000xm4");
        var hit = Assert.Single(results);
        Assert.Equal("Sony WH-1000XM4", hit.Entry.Name);
        Assert.Equal(2, hit.Tier);
        Assert.Equal(50, hit.Score);

        var prefix = AutoEQSearch.Search(Catalog, "sonywh");
        Assert.Equal(75, Assert.Single(prefix).Score);
    }

    [Fact]
    public void Tier3_TokenLevenshtein_ScoresBelow50()
    {
        var results = AutoEQSearch.Search(Catalog, "sennhieser hd650");
        Assert.NotEmpty(results);
        Assert.All(results, r =>
        {
            Assert.Equal(3, r.Tier);
            Assert.InRange(r.Score, 1, 49);
        });
        Assert.Equal("Sennheiser HD 650", results[0].Entry.Name);
    }

    [Theory]
    [InlineData("airpod", "Apple AirPods Pro 2")]   // tier 1 substring
    [InlineData("aple", "Apple AirPods Pro 2")]     // tier 3: distance 1 on a 4-char token
    public void FindsExpected(string query, string expected)
        => Assert.Contains(AutoEQSearch.Search(Catalog, query), r => r.Entry.Name == expected);

    [Fact]
    public void ShortTokens_AllowOnlyOneEdit()
    {
        Assert.Empty(AutoEQSearch.Search(Catalog, "xqzv"));
        Assert.Null(AutoEQSearch.Score("Sony", "sxxy"));
    }

    [Fact]
    public void EmptyQuery_ReturnsNothing_AndLimitApplies()
    {
        Assert.Empty(AutoEQSearch.Search(Catalog, "   "));
        Assert.Equal(2, AutoEQSearch.Search(Catalog, "sennheiser", limit: 2).Count);
    }

    [Theory]
    [InlineData("kitten", "sitting", 3)]
    [InlineData("hd", "hd", 0)]
    [InlineData("", "abc", 3)]
    [InlineData("flaw", "lawn", 2)]
    public void Levenshtein(string a, string b, int d) => Assert.Equal(d, AutoEQSearch.Levenshtein(a, b));
}
