// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FineTune.DesignSystem;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.ViewModels;

/// <summary>One AutoEQ catalog entry (search result or favorite).</summary>
public sealed partial class AutoEQEntryViewModel : ObservableObject
{
    private readonly AutoEQPickerViewModel _owner;
    private bool _isFavorite;
    private bool _isSelected;

    internal AutoEQEntryViewModel(AutoEQPickerViewModel owner, AutoEQCatalogEntry entry, bool isFavorite, bool isSelected)
    {
        _owner = owner;
        Entry = entry;
        _isFavorite = isFavorite;
        _isSelected = isSelected;
    }

    public AutoEQCatalogEntry Entry { get; }

    public string Id => Entry.Id;

    public string Name => Entry.Name;

    /// <summary>measuredBy subtitle (e.g. "oratory1990", "Imported").</summary>
    public string MeasuredBy => Entry.Source;

    public bool IsFavorite
    {
        get => _isFavorite;
        internal set
        {
            if (SetProperty(ref _isFavorite, value))
            {
                OnPropertyChanged(nameof(FavoriteGlyph));
                OnPropertyChanged(nameof(FavoriteToolTip));
            }
        }
    }

    public string FavoriteGlyph => _isFavorite ? Glyphs.StarFill : Glyphs.Star;

    public string FavoriteToolTip => _isFavorite ? "Remove from favorites" : "Add to favorites";

    public bool IsSelected
    {
        get => _isSelected;
        internal set => SetProperty(ref _isSelected, value);
    }

    [RelayCommand]
    private Task SelectAsync() => _owner.SelectEntryAsync(Entry);

    [RelayCommand]
    private void ToggleFavorite() => _owner.ToggleFavorite(Entry);
}

/// <summary>
/// AutoEQ popover of an output device (spec §6 <c>AutoEQPicker</c> / <c>AutoEQSearchPanel</c>): search input,
/// "No correction", "Correction" toggle, "Preamp" toggle, "Favorites" star list, search results with measuredBy
/// subtitle and "Import ParametricEQ.txt..." (the view owns the FileOpenPicker and calls <see cref="ImportFileAsync"/>).
/// </summary>
public sealed partial class AutoEQPickerViewModel : ObservableObject
{
    public const int ResultLimit = 50;

    private readonly AudioDevice _device;
    private readonly AudioEngineCoordinator _coordinator;
    private readonly AutoEQProfileManager _autoEq;
    private readonly TrayPopupViewModel _owner;
    private string _searchText = string.Empty;
    private bool _isBusy;
    private string? _errorMessage;
    private bool _attached;
    private bool _importDialogOpen;

    public AutoEQPickerViewModel(AudioDevice device, AudioEngineCoordinator coordinator, AutoEQProfileManager autoEq, TrayPopupViewModel owner)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _autoEq = autoEq ?? throw new ArgumentNullException(nameof(autoEq));
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _device.PropertyChanged += OnDevicePropertyChanged;
        _coordinator.PropertyChanged += OnCoordinatorPropertyChanged;
        _autoEq.CatalogChanged += OnCatalogChanged;
        _autoEq.FavoritesChanged += OnFavoritesChanged;
        _attached = true;
        RefreshFavorites();
        RunSearch();
    }

    public AudioDevice Device => _device;

    public string SearchPlaceholder => "Search headphones";

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? string.Empty)) RunSearch();
        }
    }

    public ObservableCollection<AutoEQEntryViewModel> Results { get; } = new();

    public ObservableCollection<AutoEQEntryViewModel> Favorites { get; } = new();

    public string FavoritesTitle => "Favorites";

    private bool HasQuery => !string.IsNullOrWhiteSpace(_searchText);

    public bool ShowFavorites => !HasQuery && Favorites.Count > 0;

    public bool ShowResults => HasQuery && Results.Count > 0;

    public bool ShowNoResults => HasQuery && Results.Count == 0 && _autoEq.IsCatalogLoaded;

    public string NoResultsText => $"No profiles match “{_searchText.Trim()}”";

    public bool IsCatalogLoaded => _autoEq.IsCatalogLoaded;

    public string? StatusText => _autoEq.IsCatalogLoaded ? null : "Loading catalog…";

    public bool HasStatusText => !_autoEq.IsCatalogLoaded;

    // ------------------------------------------------------------------ current state

    public string? CurrentProfileName => string.IsNullOrEmpty(_device.AutoEQProfileId) ? null : (_device.AutoEQProfileName ?? _device.AutoEQProfileId);

    public bool HasProfile => !string.IsNullOrEmpty(_device.AutoEQProfileId);

    public bool IsNoCorrectionSelected => !HasProfile;

    public bool CanToggleCorrection => HasProfile;

    /// <summary>"Correction" switch.</summary>
    public bool IsCorrectionEnabled
    {
        get => HasProfile && _device.AutoEQEnabled;
        set
        {
            if (!HasProfile || value == _device.AutoEQEnabled) return;
            _ = RunAsync(() => _coordinator.SetDeviceAutoEQEnabledAsync(_device.Uid, value));
        }
    }

    /// <summary>"Preamp" switch (global).</summary>
    public bool IsPreampEnabled
    {
        get => _coordinator.AutoEQPreampEnabled;
        set
        {
            if (value == _coordinator.AutoEQPreampEnabled) return;
            _ = RunAsync(() => _coordinator.SetAutoEQPreampEnabledAsync(value));
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value)) OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => !string.IsNullOrEmpty(_errorMessage);

    // ------------------------------------------------------------------ import

    public string ImportButtonText => "Import ParametricEQ.txt...";

    public IReadOnlyList<string> ImportFileTypes { get; } = new[] { ".txt" };

    /// <summary>Call right before showing the FileOpenPicker (suppresses the popup's light dismiss).</summary>
    public void BeginImportDialog()
    {
        if (_importDialogOpen) return;
        _importDialogOpen = true;
        _owner.BeginExternalDialog();
    }

    /// <summary>Call after the FileOpenPicker returned (also on cancel / exception).</summary>
    public void EndImportDialog()
    {
        if (!_importDialogOpen) return;
        _importDialogOpen = false;
        _owner.EndExternalDialog();
    }

    /// <summary>Imports a ParametricEQ.txt, then selects and enables it for this device.</summary>
    public async Task<bool> ImportFileAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        ErrorMessage = null;
        AutoEQProfile profile;
        try
        {
            profile = _autoEq.ImportFile(path);
        }
        catch (FormatException ex)
        {
            ErrorMessage = "Not a valid ParametricEQ file: " + ex.Message;
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ErrorMessage = "Couldn't read the file: " + ex.Message;
            return false;
        }

        var entry = _autoEq.FindEntry(profile.Id) ?? AutoEQCatalogEntry.Imported(profile.Name);
        bool ok = await RunAsync(() => _coordinator.SetDeviceAutoEQProfileAsync(_device.Uid, entry)).ConfigureAwait(true);
        SearchText = string.Empty;
        RefreshSelection();
        return ok;
    }

    // ------------------------------------------------------------------ Tier B

    public bool ShowTierBCallout => !_owner.IsFullDspAvailable;

    public string TierBCalloutText => DesignTokens.TierBCalloutText;

    public string TierBCalloutDetail => DesignTokens.TierBCalloutDetail;

    [RelayCommand]
    private void InstallFullDsp() => _owner.RequestInstallFullDsp();

    // ------------------------------------------------------------------ commands

    [RelayCommand]
    private Task SelectNoCorrectionAsync() => RunAsync(() => _coordinator.SetDeviceAutoEQProfileAsync(_device.Uid, null));

    internal async Task SelectEntryAsync(AutoEQCatalogEntry entry)
    {
        await RunAsync(() => _coordinator.SetDeviceAutoEQProfileAsync(_device.Uid, entry)).ConfigureAwait(true);
        RefreshSelection();
    }

    internal void ToggleFavorite(AutoEQCatalogEntry entry)
    {
        _autoEq.ToggleFavorite(entry.Id);
        RefreshFavorites();
        RefreshFavoriteFlags();
    }

    internal void NotifyTierChanged() => OnPropertyChanged(nameof(ShowTierBCallout));

    public void Detach()
    {
        EndImportDialog();
        if (!_attached) return;
        _attached = false;
        _device.PropertyChanged -= OnDevicePropertyChanged;
        _coordinator.PropertyChanged -= OnCoordinatorPropertyChanged;
        _autoEq.CatalogChanged -= OnCatalogChanged;
        _autoEq.FavoritesChanged -= OnFavoritesChanged;
    }

    // ------------------------------------------------------------------ internals

    private async Task<bool> RunAsync(Func<Task> action)
    {
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            await action().ConfigureAwait(true);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorMessage = ex is HttpRequestException ? "Couldn't download the profile. Check your connection." : ex.Message;
            return false;
        }
        finally
        {
            IsBusy = false;
            RaiseStateChanged();
        }
    }

    private void RunSearch()
    {
        Results.Clear();
        if (HasQuery)
        {
            string? selected = _device.AutoEQProfileId;
            foreach (var r in _autoEq.Search(_searchText, ResultLimit))
            {
                Results.Add(new AutoEQEntryViewModel(this, r.Entry, _autoEq.IsFavorite(r.Entry.Id), SameId(r.Entry.Id, selected)));
            }
        }
        RaiseListsChanged();
    }

    private void RefreshFavorites()
    {
        Favorites.Clear();
        string? selected = _device.AutoEQProfileId;
        foreach (var e in _autoEq.Favorites)
        {
            Favorites.Add(new AutoEQEntryViewModel(this, e, true, SameId(e.Id, selected)));
        }
        RaiseListsChanged();
    }

    private void RefreshFavoriteFlags()
    {
        foreach (var r in Results) r.IsFavorite = _autoEq.IsFavorite(r.Id);
    }

    private void RefreshSelection()
    {
        string? selected = _device.AutoEQProfileId;
        foreach (var r in Results) r.IsSelected = SameId(r.Id, selected);
        foreach (var f in Favorites) f.IsSelected = SameId(f.Id, selected);
    }

    private static bool SameId(string? a, string? b) => a is not null && b is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private void RaiseListsChanged()
    {
        OnPropertyChanged(nameof(ShowFavorites));
        OnPropertyChanged(nameof(ShowResults));
        OnPropertyChanged(nameof(ShowNoResults));
        OnPropertyChanged(nameof(NoResultsText));
    }

    private void RaiseStateChanged()
    {
        OnPropertyChanged(nameof(CurrentProfileName));
        OnPropertyChanged(nameof(HasProfile));
        OnPropertyChanged(nameof(IsNoCorrectionSelected));
        OnPropertyChanged(nameof(CanToggleCorrection));
        OnPropertyChanged(nameof(IsCorrectionEnabled));
        OnPropertyChanged(nameof(IsPreampEnabled));
    }

    private void OnDevicePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AudioDevice.AutoEQProfileId):
            case nameof(AudioDevice.AutoEQProfileName):
            case nameof(AudioDevice.AutoEQEnabled):
                RaiseStateChanged();
                RefreshSelection();
                break;
        }
    }

    private void OnCoordinatorPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AudioEngineCoordinator.AutoEQPreampEnabled)) OnPropertyChanged(nameof(IsPreampEnabled));
    }

    private void OnCatalogChanged(object? sender, EventArgs e) => _owner.Dispatcher.Run(() =>
    {
        if (!_attached) return;
        OnPropertyChanged(nameof(IsCatalogLoaded));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(HasStatusText));
        RefreshFavorites();
        RunSearch();
    });

    private void OnFavoritesChanged(object? sender, EventArgs e) => _owner.Dispatcher.Run(() =>
    {
        if (!_attached) return;
        RefreshFavorites();
        RefreshFavoriteFlags();
    });
}
