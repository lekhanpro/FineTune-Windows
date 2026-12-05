// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FineTune.Models;

namespace FineTune.Services;

/// <summary>
/// Downloads the AutoEq results catalog (INDEX.md) and ParametricEQ profiles from GitHub raw (spec §5):
///  * Catalog: https://raw.githubusercontent.com/jaakkopasanen/AutoEq/master/results/INDEX.md
///  * Profile: https://raw.githubusercontent.com/jaakkopasanen/AutoEq/master/results/&lt;url-encoded-relativePath&gt;/&lt;url-encoded-name&gt; ParametricEQ.txt
///  * Dedupe by headphone name keeping oratory1990 &gt; crinacle &gt; Rtings &gt; Innerfidelity &gt; Super Review &gt; Headphone.com Legacy (others last).
///  * Cache: %LOCALAPPDATA%\FineTune\AutoEQ\autoeq-catalog.json (7-day TTL; stale cache is returned immediately and
///    refreshed in the background) + downloaded .txt files under AutoEQ\Profiles.
/// </summary>
public sealed class AutoEQFetcher
{
    public const string CatalogUrl = "https://raw.githubusercontent.com/jaakkopasanen/AutoEq/master/results/INDEX.md";
    public const string ResultsBaseUrl = "https://raw.githubusercontent.com/jaakkopasanen/AutoEq/master/results/";
    public const string ProfileFileSuffix = " ParametricEQ.txt";

    public static readonly TimeSpan CatalogTimeToLive = TimeSpan.FromDays(7);

    /// <summary>Deduplication priority, best first (case-insensitive).</summary>
    public static IReadOnlyList<string> SourcePriority { get; } = new[]
    {
        "oratory1990", "crinacle", "Rtings", "Innerfidelity", "Super Review", "Headphone.com Legacy",
    };

    // "- [Name](./source/type/Name%20Encoded) by source" (optionally "by crinacle on GRAS 43AG-7").
    private static readonly Regex EntryRegex = new(
        @"^\s*[-*]\s+\[(?<name>.+)\]\((?<path>.+?)\)(?:\s+by\s+(?<source>.+?))?\s*$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private readonly HttpClient _http;
    private readonly IClock _clock;
    private readonly object _refreshGate = new();
    private Task<IReadOnlyList<AutoEQCatalogEntry>>? _refreshTask;
    private IReadOnlyList<AutoEQCatalogEntry>? _memoryCatalog;
    private DateTimeOffset _memoryFetchedAt;

    public AutoEQFetcher(HttpClient http, string? cacheDirectory = null, IClock? clock = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        CacheDirectory = cacheDirectory ?? AppPaths.AutoEQDirectory;
        _clock = clock ?? SystemClock.Instance;
    }

    public string CacheDirectory { get; }

    public string CatalogCachePath => Path.Combine(CacheDirectory, "autoeq-catalog.json");

    public string ProfilesDirectory => Path.Combine(CacheDirectory, "Profiles");

    /// <summary>When the catalog in use was downloaded (MinValue if never).</summary>
    public DateTimeOffset CatalogFetchedAt => _memoryFetchedAt;

    /// <summary>Raised (thread pool) when a background refresh produced a new catalog.</summary>
    public event EventHandler<IReadOnlyList<AutoEQCatalogEntry>>? CatalogUpdated;

    /// <summary>
    /// Returns the catalog: fresh cache → as-is; stale cache → returned now + background refresh;
    /// no cache (or <paramref name="forceRefresh"/>) → downloads (throws HttpRequestException when offline and no cache).
    /// </summary>
    public async Task<IReadOnlyList<AutoEQCatalogEntry>> GetCatalogAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        if (!forceRefresh)
        {
            if (_memoryCatalog is null) LoadCacheFromDisk();
            if (_memoryCatalog is not null)
            {
                if (IsStale(_memoryFetchedAt)) _ = RefreshInBackground();
                return _memoryCatalog;
            }
        }

        try
        {
            return await DownloadCatalogAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            if (_memoryCatalog is null) LoadCacheFromDisk();
            if (_memoryCatalog is not null) return _memoryCatalog;
            throw;
        }
    }

    public bool IsStale(DateTimeOffset fetchedAt) => _clock.UtcNow - fetchedAt > CatalogTimeToLive;

    /// <summary>Downloads (or loads from the profile cache) and parses a catalog profile.</summary>
    public async Task<AutoEQProfile> FetchProfileAsync(AutoEQCatalogEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        string cachePath = ProfileCachePath(entry);
        if (File.Exists(cachePath))
        {
            string cached = await File.ReadAllTextAsync(cachePath, cancellationToken).ConfigureAwait(false);
            if (AutoEQParser.TryParseProfile(cached, entry.Id, entry.Name, entry.Source, out var fromCache, out _) && fromCache is not null)
            {
                return fromCache;
            }
        }

        using var response = await _http.GetAsync(BuildProfileUri(entry), cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        string text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var profile = AutoEQParser.ParseProfile(text, entry.Id, entry.Name, entry.Source);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
            await File.WriteAllTextAsync(cachePath, text, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Cache failures are non-fatal.
        }
        return profile;
    }

    public string ProfileCachePath(AutoEQCatalogEntry entry)
        => Path.Combine(ProfilesDirectory, AppPaths.SanitizeFileName(entry.Source), AppPaths.SanitizeFileName(entry.Name) + ".txt");

    /// <summary>results/&lt;encoded relativePath&gt;/&lt;encoded "Name ParametricEQ.txt"&gt; — each path segment percent-encoded.</summary>
    public static Uri BuildProfileUri(AutoEQCatalogEntry entry)
    {
        var segments = entry.RelativePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(EncodePathSegment);
        string url = ResultsBaseUrl + string.Join("/", segments) + "/" + EncodePathSegment(entry.Name + ProfileFileSuffix);
        return new Uri(url, UriKind.Absolute);
    }

    /// <summary>
    /// Percent-encodes one URL path segment, leaving RFC 3986 pchar characters unescaped
    /// (ALPHA / DIGIT / "-._~" / "!$&amp;'()*+,;=" / ":" / "@") — identical to Foundation's urlPathAllowed minus "/".
    /// UTF-8 bytes of non-ASCII characters are escaped as %XX (uppercase hex).
    /// </summary>
    public static string EncodePathSegment(string segment)
    {
        var sb = new StringBuilder(segment.Length + 16);
        foreach (byte b in Encoding.UTF8.GetBytes(segment))
        {
            char c = (char)b;
            bool unreserved = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')
                || c is '-' or '.' or '_' or '~' or '!' or '$' or '&' or '\'' or '(' or ')' or '*' or '+' or ',' or ';' or '=' or ':' or '@';
            if (b < 0x80 && unreserved) sb.Append(c);
            else sb.Append('%').Append(b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    /// <summary>Parses INDEX.md and de-duplicates by name (see <see cref="SourcePriority"/>), sorted by name.</summary>
    public static IReadOnlyList<AutoEQCatalogEntry> ParseCatalog(string markdown) => Deduplicate(ParseCatalogEntries(markdown));

    /// <summary>All entries of INDEX.md in file order (no de-duplication).</summary>
    public static IReadOnlyList<AutoEQCatalogEntry> ParseCatalogEntries(string markdown)
    {
        var entries = new List<AutoEQCatalogEntry>();
        if (string.IsNullOrEmpty(markdown)) return entries;
        foreach (var raw in markdown.Split('\n'))
        {
            var m = EntryRegex.Match(raw.TrimEnd('\r'));
            if (!m.Success) continue;
            string name = m.Groups["name"].Value.Trim();
            string path = m.Groups["path"].Value.Trim();
            if (name.Length == 0 || path.Length == 0) continue;
            if (path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || path.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) continue;

            if (path.StartsWith("./", StringComparison.Ordinal)) path = path[2..];
            path = path.TrimStart('/').TrimEnd('/');
            string relative = Uri.UnescapeDataString(path);
            if (relative.Length == 0) continue;

            string source;
            if (m.Groups["source"].Success)
            {
                source = m.Groups["source"].Value.Trim();
                int on = source.IndexOf(" on ", StringComparison.OrdinalIgnoreCase);
                if (on > 0) source = source[..on].Trim();
            }
            else
            {
                int slash = relative.IndexOf('/');
                source = slash > 0 ? relative[..slash] : "Unknown";
            }
            entries.Add(new AutoEQCatalogEntry(name, source, relative));
        }
        return entries;
    }

    /// <summary>Keeps one entry per name (case-insensitive) — the best-ranked source; ties keep the first. Sorted by name.</summary>
    public static IReadOnlyList<AutoEQCatalogEntry> Deduplicate(IEnumerable<AutoEQCatalogEntry> entries)
    {
        var best = new Dictionary<string, AutoEQCatalogEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries)
        {
            string key = e.Name.Trim();
            if (!best.TryGetValue(key, out var current) || SourceRank(e.Source) < SourceRank(current.Source))
            {
                best[key] = e;
            }
        }
        return best.Values
            .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => SourceRank(e.Source))
            .ToList();
    }

    /// <summary>0 = oratory1990 … 5 = Headphone.com Legacy; unknown sources rank after all listed ones.</summary>
    public static int SourceRank(string? source)
    {
        if (string.IsNullOrWhiteSpace(source)) return SourcePriority.Count + 1;
        for (int i = 0; i < SourcePriority.Count; i++)
        {
            if (string.Equals(SourcePriority[i], source.Trim(), StringComparison.OrdinalIgnoreCase)) return i;
        }
        return SourcePriority.Count;
    }

    // ------------------------------------------------------------------ internals

    private async Task<IReadOnlyList<AutoEQCatalogEntry>> DownloadCatalogAsync(CancellationToken cancellationToken)
    {
        string markdown = await _http.GetStringAsync(CatalogUrl, cancellationToken).ConfigureAwait(false);
        var entries = ParseCatalog(markdown);
        if (entries.Count == 0) throw new HttpRequestException("AutoEq catalog was empty or unparseable.");
        var now = _clock.UtcNow;
        _memoryCatalog = entries;
        _memoryFetchedAt = now;
        SaveCacheToDisk(entries, now);
        return entries;
    }

    private Task<IReadOnlyList<AutoEQCatalogEntry>> RefreshInBackground()
    {
        lock (_refreshGate)
        {
            if (_refreshTask is not null && !_refreshTask.IsCompleted) return _refreshTask;
            _refreshTask = Task.Run(async () =>
            {
                try
                {
                    var entries = await DownloadCatalogAsync(CancellationToken.None).ConfigureAwait(false);
                    CatalogUpdated?.Invoke(this, entries);
                    return entries;
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
                {
                    return _memoryCatalog ?? (IReadOnlyList<AutoEQCatalogEntry>)Array.Empty<AutoEQCatalogEntry>();
                }
            });
            return _refreshTask;
        }
    }

    private void LoadCacheFromDisk()
    {
        try
        {
            if (!File.Exists(CatalogCachePath)) return;
            var cache = JsonSerializer.Deserialize<AutoEQCatalogCache>(File.ReadAllText(CatalogCachePath), FineTuneJson.Options);
            if (cache is null || cache.Entries.Count == 0) return;
            _memoryCatalog = cache.Entries
                .Where(e => e is not null && !string.IsNullOrWhiteSpace(e.Name) && !string.IsNullOrWhiteSpace(e.RelativePath))
                .ToList();
            _memoryFetchedAt = cache.FetchedAt;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _memoryCatalog = null;
        }
    }

    private void SaveCacheToDisk(IReadOnlyList<AutoEQCatalogEntry> entries, DateTimeOffset fetchedAt)
    {
        try
        {
            Directory.CreateDirectory(CacheDirectory);
            var cache = new AutoEQCatalogCache { FetchedAt = fetchedAt, Entries = entries.ToList() };
            string tmp = CatalogCachePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(cache, FineTuneJson.Compact), new UTF8Encoding(false));
            File.Move(tmp, CatalogCachePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Non-fatal: the in-memory catalog is still used.
        }
    }
}
