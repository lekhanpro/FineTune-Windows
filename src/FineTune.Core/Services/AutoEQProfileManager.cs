// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Text;
using FineTune.Models;

namespace FineTune.Services;

/// <summary>Resolves AutoEQ profile ids to parsed profiles (implemented by AutoEQProfileManager).</summary>
public interface IAutoEQProfileSource
{
    Task<AutoEQProfile?> GetProfileAsync(string profileId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Catalog + imported profiles + favorites (settings.favoriteAutoEQProfiles) + 3-tier search.
/// Imported ParametricEQ.txt files are copied to %LOCALAPPDATA%\FineTune\AutoEQ\Imported and get ids "imported/&lt;name&gt;".
/// Thread-safety: catalog / imports are swapped atomically; call mutating members from the UI thread.
/// </summary>
public sealed class AutoEQProfileManager : IAutoEQProfileSource
{
    private readonly AutoEQFetcher? _fetcher;
    private readonly SettingsManager? _settings;
    private readonly Dictionary<string, AutoEQProfile> _profileCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _cacheGate = new();
    private IReadOnlyList<AutoEQCatalogEntry> _catalog = Array.Empty<AutoEQCatalogEntry>();
    private IReadOnlyList<AutoEQCatalogEntry> _imported = Array.Empty<AutoEQCatalogEntry>();
    private readonly List<string> _favoritesWithoutSettings = new();

    public AutoEQProfileManager(AutoEQFetcher? fetcher, SettingsManager? settings, string? importDirectory = null)
    {
        _fetcher = fetcher;
        _settings = settings;
        ImportDirectory = importDirectory ?? AppPaths.AutoEQImportedDirectory;
        if (_fetcher is not null) _fetcher.CatalogUpdated += (_, entries) => SetCatalog(entries);
    }

    public string ImportDirectory { get; }

    /// <summary>De-duplicated catalog entries (empty until <see cref="LoadAsync"/>).</summary>
    public IReadOnlyList<AutoEQCatalogEntry> CatalogEntries => _catalog;

    public IReadOnlyList<AutoEQCatalogEntry> ImportedEntries => _imported;

    public bool IsCatalogLoaded => _catalog.Count > 0;

    /// <summary>Raised when the catalog or the imported list changes (may be raised off the UI thread).</summary>
    public event EventHandler? CatalogChanged;

    public event EventHandler? FavoritesChanged;

    /// <summary>Loads imported profiles from disk and the catalog (cache first, network if needed).</summary>
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        LoadImportedFromDisk();
        if (_fetcher is null) return;
        try
        {
            var entries = await _fetcher.GetCatalogAsync(false, cancellationToken).ConfigureAwait(false);
            SetCatalog(entries);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            // Offline with no cache: search still covers imported profiles.
        }
    }

    public void SetCatalog(IEnumerable<AutoEQCatalogEntry> entries)
    {
        _catalog = entries.ToList();
        CatalogChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>All searchable entries: imported first, then catalog.</summary>
    public IEnumerable<AutoEQCatalogEntry> AllEntries => _imported.Concat(_catalog);

    public IReadOnlyList<AutoEQSearchResult> Search(string? query, int limit = AutoEQSearch.DefaultLimit)
        => AutoEQSearch.Search(AllEntries, query, limit);

    public AutoEQCatalogEntry? FindEntry(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        return _imported.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase))
            ?? _catalog.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    // ------------------------------------------------------------------ favorites

    public IReadOnlyList<string> FavoriteIds => _settings?.Data.FavoriteAutoEQProfiles ?? (IReadOnlyList<string>)_favoritesWithoutSettings;

    /// <summary>Favorite entries that are currently resolvable, in the order they were starred.</summary>
    public IReadOnlyList<AutoEQCatalogEntry> Favorites
        => FavoriteIds.Select(FindEntry).Where(e => e is not null).Select(e => e!).ToList();

    public bool IsFavorite(string id) => FavoriteIds.Any(f => string.Equals(f, id, StringComparison.OrdinalIgnoreCase));

    public void SetFavorite(string id, bool favorite)
    {
        if (string.IsNullOrWhiteSpace(id) || IsFavorite(id) == favorite) return;
        if (_settings is not null)
        {
            _settings.Update(s =>
            {
                s.FavoriteAutoEQProfiles.RemoveAll(f => string.Equals(f, id, StringComparison.OrdinalIgnoreCase));
                if (favorite) s.FavoriteAutoEQProfiles.Add(id);
            });
        }
        else
        {
            _favoritesWithoutSettings.RemoveAll(f => string.Equals(f, id, StringComparison.OrdinalIgnoreCase));
            if (favorite) _favoritesWithoutSettings.Add(id);
        }
        FavoritesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Star toggle; returns the new state.</summary>
    public bool ToggleFavorite(string id)
    {
        bool next = !IsFavorite(id);
        SetFavorite(id, next);
        return next;
    }

    // ------------------------------------------------------------------ profiles

    public async Task<AutoEQProfile?> GetProfileAsync(string profileId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(profileId)) return null;
        lock (_cacheGate)
        {
            if (_profileCache.TryGetValue(profileId, out var cached)) return cached;
        }

        AutoEQProfile? profile = null;
        if (profileId.StartsWith(AutoEQCatalogEntry.ImportedPrefix, StringComparison.OrdinalIgnoreCase))
        {
            string name = profileId[AutoEQCatalogEntry.ImportedPrefix.Length..];
            string path = ImportedFilePath(name);
            if (File.Exists(path))
            {
                string text = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
                AutoEQParser.TryParseProfile(text, profileId, name, AutoEQCatalogEntry.ImportedSource, out profile, out _, isImported: true);
            }
        }
        else if (_fetcher is not null)
        {
            var entry = FindEntry(profileId);
            if (entry is null)
            {
                // Catalog not loaded yet (or offline): derive the entry from the id itself.
                string relative = profileId.Trim('/');
                int slash = relative.LastIndexOf('/');
                int first = relative.IndexOf('/');
                if (slash > 0)
                {
                    string name = relative[(slash + 1)..];
                    string source = first > 0 ? relative[..first] : "Unknown";
                    entry = new AutoEQCatalogEntry(name, source, relative);
                }
            }
            if (entry is not null) profile = await _fetcher.FetchProfileAsync(entry, cancellationToken).ConfigureAwait(false);
        }

        if (profile is not null)
        {
            lock (_cacheGate) _profileCache[profileId] = profile;
        }
        return profile;
    }

    /// <summary>Imports a ParametricEQ.txt (copied into the Imported folder). Throws FormatException if invalid.</summary>
    public AutoEQProfile ImportFile(string path)
    {
        string text = File.ReadAllText(path);
        string name = Path.GetFileNameWithoutExtension(path);
        if (name.EndsWith(" ParametricEQ", StringComparison.OrdinalIgnoreCase)) name = name[..^" ParametricEQ".Length];
        return ImportText(name, text);
    }

    /// <summary>Imports profile text under a display name (re-importing the same name replaces it).</summary>
    public AutoEQProfile ImportText(string name, string text)
    {
        string safeName = AppPaths.SanitizeFileName(string.IsNullOrWhiteSpace(name) ? "Imported Profile" : name.Trim());
        var entry = AutoEQCatalogEntry.Imported(safeName);
        var profile = AutoEQParser.ParseProfile(text, entry.Id, safeName, AutoEQCatalogEntry.ImportedSource, isImported: true);

        Directory.CreateDirectory(ImportDirectory);
        File.WriteAllText(ImportedFilePath(safeName), text, new UTF8Encoding(false));

        lock (_cacheGate) _profileCache[entry.Id] = profile;
        var list = _imported.Where(e => !string.Equals(e.Id, entry.Id, StringComparison.OrdinalIgnoreCase)).ToList();
        list.Add(entry);
        _imported = list.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
        CatalogChanged?.Invoke(this, EventArgs.Empty);
        return profile;
    }

    public bool RemoveImported(string id)
    {
        var entry = _imported.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
        if (entry is null) return false;
        try
        {
            string path = ImportedFilePath(entry.Name);
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        lock (_cacheGate) _profileCache.Remove(entry.Id);
        _imported = _imported.Where(e => !ReferenceEquals(e, entry)).ToList();
        SetFavorite(entry.Id, false);
        CatalogChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private string ImportedFilePath(string name) => Path.Combine(ImportDirectory, AppPaths.SanitizeFileName(name) + ".txt");

    private void LoadImportedFromDisk()
    {
        var list = new List<AutoEQCatalogEntry>();
        try
        {
            if (Directory.Exists(ImportDirectory))
            {
                foreach (var file in Directory.EnumerateFiles(ImportDirectory, "*.txt"))
                {
                    list.Add(AutoEQCatalogEntry.Imported(Path.GetFileNameWithoutExtension(file)));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Unreadable folder: no imports.
        }
        _imported = list.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
        CatalogChanged?.Invoke(this, EventArgs.Empty);
    }
}
