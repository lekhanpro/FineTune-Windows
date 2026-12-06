// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FineTune.DesignSystem;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.ViewModels;

/// <summary>Built-in or user preset entry.</summary>
public enum EQPresetItemKind
{
    BuiltIn,
    User,
}

/// <summary>One entry of the EQ preset picker.</summary>
public sealed class EQPresetItem : ObservableObject
{
    private bool _isSelected;
    private string _displayName;

    private EQPresetItem(EQPresetItemKind kind, EQPreset? preset, UserEQPreset? userPreset, string id, string displayName)
    {
        Kind = kind;
        Preset = preset;
        UserPreset = userPreset;
        Id = id;
        _displayName = displayName;
    }

    public static EQPresetItem ForPreset(EQPreset preset) =>
        new(EQPresetItemKind.BuiltIn, preset, null, "builtin/" + preset, preset.DisplayName());

    public static EQPresetItem ForUser(UserEQPreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        return new(EQPresetItemKind.User, null, preset, preset.Id, preset.Name);
    }

    public EQPresetItemKind Kind { get; }

    public EQPreset? Preset { get; }

    public UserEQPreset? UserPreset { get; private set; }

    public string Id { get; }

    public bool IsUser => Kind == EQPresetItemKind.User;

    public string DisplayName
    {
        get => _displayName;
        private set => SetProperty(ref _displayName, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    /// <summary>Gains of the preset (copy).</summary>
    public float[] Gains => Kind == EQPresetItemKind.BuiltIn ? Preset!.Value.BandGains() : EQSettings.NormalizeGains(UserPreset!.BandGains);

    internal void UpdateUser(UserEQPreset preset)
    {
        UserPreset = preset;
        DisplayName = preset.Name;
    }

    public override string ToString() => DisplayName;
}

/// <summary>A preset picker group (5 built-in categories + "User Presets").</summary>
public sealed class EQPresetGroup
{
    public EQPresetGroup(string header, bool isUserGroup, ObservableCollection<EQPresetItem> items)
    {
        Header = header;
        IsUserGroup = isUserGroup;
        Items = items;
    }

    public string Header { get; }

    public bool IsUserGroup { get; }

    public ObservableCollection<EQPresetItem> Items { get; }
}

/// <summary>One vertical EQ band slider (−12…+12 dB, 0 dB centre tick, wheel + double-click reset).</summary>
public sealed partial class EQBandViewModel : ObservableObject
{
    public const double MinGainDb = EQSettings.MinGainDb;
    public const double MaxGainDb = EQSettings.MaxGainDb;
    public const double ResetGainDb = 0.0;
    public const double WheelStepDb = DesignTokens.EQWheelStepDb;

    private readonly EQPanelViewModel _owner;
    private double _gainDb;

    internal EQBandViewModel(EQPanelViewModel owner, int index)
    {
        _owner = owner;
        Index = index;
        Label = EQSettings.BandLabels[index];
        Frequency = EQSettings.Frequencies[index];
    }

    public int Index { get; }

    /// <summary>"32", "64", … "16k".</summary>
    public string Label { get; }

    public double Frequency { get; }

    public string ToolTip => $"{(Frequency >= 1000 ? (Frequency / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + " kHz" : Frequency.ToString("0.##", CultureInfo.InvariantCulture) + " Hz")}: {GainText}";

    /// <summary>Band gain in dB (TwoWay with the vertical slider).</summary>
    public double GainDb
    {
        get => _gainDb;
        set
        {
            double v = double.IsNaN(value) ? 0.0 : Math.Clamp(value, MinGainDb, MaxGainDb);
            v = Math.Round(v * 10.0) / 10.0;
            if (Math.Abs(v - _gainDb) < 1e-6) return;
            _gainDb = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(GainText));
            OnPropertyChanged(nameof(ToolTip));
            _owner.OnBandEdited(Index, (float)v);
        }
    }

    /// <summary>"+3.5 dB", "0 dB", "−2 dB".</summary>
    public string GainText
    {
        get
        {
            if (Math.Abs(_gainDb) < 0.05) return "0 dB";
            string number = Math.Abs(_gainDb).ToString("0.#", CultureInfo.InvariantCulture);
            return (_gainDb > 0 ? "+" : "−") + number + " dB";
        }
    }

    /// <summary>Double-click / reset: 0 dB.</summary>
    [RelayCommand]
    private void Reset() => GainDb = ResetGainDb;

    /// <summary>Sets the value from the model without writing back.</summary>
    internal void SetFromModel(double gainDb)
    {
        double v = Math.Clamp(gainDb, MinGainDb, MaxGainDb);
        if (Math.Abs(v - _gainDb) < 1e-6) return;
        _gainDb = v;
        OnPropertyChanged(nameof(GainDb));
        OnPropertyChanged(nameof(GainText));
        OnPropertyChanged(nameof(ToolTip));
    }
}

/// <summary>
/// Expanded inline EQ panel of an app (spec §6 <c>EQPanelView</c>): EQ enable switch, preset picker grouped by the 5
/// categories + "User Presets" (inline Save <c>+</c> for custom curves, Rename, Delete) and 10 vertical band sliders.
/// </summary>
public sealed partial class EQPanelViewModel : ObservableObject
{
    public const string CustomPresetName = "Custom";
    public const string UserPresetsHeader = "User Presets";

    private readonly IEQPanelBackend _backend;
    private readonly AudioEngineCoordinator _coordinator;
    private readonly List<EQBandViewModel> _bands = new();
    private readonly List<EQPresetGroup> _groups = new();
    private readonly List<EQPresetItem> _builtInItems = new();
    private bool _isEnabled;
    private bool _isNamingPreset;
    private string _presetNameDraft = string.Empty;
    private EQPresetItem? _namingTarget;
    private bool _syncing;
    private bool _attached;

    public EQPanelViewModel(AudioApp app, AudioEngineCoordinator coordinator, TrayPopupViewModel owner)
        : this(new AppEQPanelBackend(app, coordinator, owner))
    {
    }

    /// <summary>EQ panel over any curve store (app EQ, Jam Room input EQ …).</summary>
    public EQPanelViewModel(IEQPanelBackend backend)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _coordinator = backend.Coordinator ?? throw new ArgumentException("The backend has no coordinator.", nameof(backend));

        for (int i = 0; i < EQSettings.BandCount; i++) _bands.Add(new EQBandViewModel(this, i));

        foreach (var category in EQPresets.Categories)
        {
            var items = new ObservableCollection<EQPresetItem>();
            foreach (var preset in EQPresets.InCategory(category))
            {
                var item = EQPresetItem.ForPreset(preset);
                items.Add(item);
                _builtInItems.Add(item);
            }
            _groups.Add(new EQPresetGroup(category.DisplayName(), false, items));
        }
        UserPresets = new ObservableCollection<EQPresetItem>();
        _groups.Add(new EQPresetGroup(UserPresetsHeader, true, UserPresets));

        _backend.Changed += OnBackendChanged;
        _coordinator.UserEQPresets.CollectionChanged += OnUserPresetsChanged;
        _attached = true;
        SyncUserPresets();
        Refresh();
    }

    /// <summary>The app whose EQ this panel edits (null for non-app backends such as the Jam Room).</summary>
    public AudioApp? App => (_backend as AppEQPanelBackend)?.App;

    public IEQPanelBackend Backend => _backend;

    public IReadOnlyList<EQBandViewModel> Bands => _bands;

    public IReadOnlyList<EQPresetGroup> PresetGroups => _groups;

    public ObservableCollection<EQPresetItem> UserPresets { get; }

    public bool HasUserPresets => UserPresets.Count > 0;

    /// <summary>EQ switch.</summary>
    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (!SetProperty(ref _isEnabled, value)) return;
            if (!_syncing) _backend.SetEnabled(value);
        }
    }

    /// <summary>Matching built-in / user preset name, else "Custom".</summary>
    public string CurrentPresetName => SelectedItem?.DisplayName ?? CustomPresetName;

    /// <summary>The preset matching the current curve (null = custom curve).</summary>
    public EQPresetItem? SelectedItem
    {
        get
        {
            foreach (var item in _builtInItems) if (item.IsSelected) return item;
            foreach (var item in UserPresets) if (item.IsSelected) return item;
            return null;
        }
    }

    /// <summary>The curve matches no preset: show the inline Save <c>+</c>.</summary>
    public bool CanSaveUserPreset => SelectedItem is null;

    // ------------------------------------------------------------------ inline naming (save / rename)

    public bool IsNamingPreset
    {
        get => _isNamingPreset;
        private set => SetProperty(ref _isNamingPreset, value);
    }

    public string PresetNameDraft
    {
        get => _presetNameDraft;
        set
        {
            if (SetProperty(ref _presetNameDraft, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(CanCommitPresetName));
                CommitPresetNameCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Preset being renamed (null = saving a new preset).</summary>
    public EQPresetItem? NamingTarget
    {
        get => _namingTarget;
        private set
        {
            if (SetProperty(ref _namingTarget, value)) OnPropertyChanged(nameof(NamingTitle));
        }
    }

    public string NamingTitle => _namingTarget is null ? "Save Preset" : "Rename Preset";

    public bool CanCommitPresetName => !string.IsNullOrWhiteSpace(_presetNameDraft);

    // ------------------------------------------------------------------ Tier B

    public bool ShowTierBCallout => !_backend.IsFullDspAvailable;

    public string TierBCalloutText => DesignTokens.TierBCalloutText;

    public string TierBCalloutDetail => DesignTokens.TierBCalloutDetail;

    [RelayCommand]
    private void InstallFullDsp() => _backend.RequestInstallFullDsp();

    // ------------------------------------------------------------------ commands

    [RelayCommand]
    private void ApplyPresetItem(EQPresetItem? item)
    {
        if (item is not null) ApplyPreset(item);
    }

    /// <summary>Alias with the documented name (<c>ApplyPresetCommand</c>).</summary>
    public IRelayCommand<EQPresetItem?> ApplyPresetCommand => ApplyPresetItemCommand;

    [RelayCommand]
    private void ResetBands()
    {
        _backend.Apply(EQPreset.Flat.ToSettings(enabled: true));
        Refresh();
    }

    [RelayCommand]
    private void BeginSavePreset()
    {
        NamingTarget = null;
        PresetNameDraft = NextCustomName();
        IsNamingPreset = true;
    }

    [RelayCommand]
    private void BeginRenamePreset(EQPresetItem? item)
    {
        if (item is null || !item.IsUser) return;
        NamingTarget = item;
        PresetNameDraft = item.DisplayName;
        IsNamingPreset = true;
    }

    [RelayCommand(CanExecute = nameof(CanCommitPresetName))]
    private void CommitPresetName()
    {
        string name = _presetNameDraft.Trim();
        if (name.Length == 0) return;
        if (_namingTarget is null) SaveUserPreset(name);
        else RenameUserPreset(_namingTarget, name);
        CancelPresetName();
    }

    [RelayCommand]
    private void CancelPresetNameEditing() => CancelPresetName();

    /// <summary>Alias with the documented name (<c>CancelPresetNameCommand</c>).</summary>
    public IRelayCommand CancelPresetNameCommand => CancelPresetNameEditingCommand;

    [RelayCommand]
    private void DeletePreset(EQPresetItem? item)
    {
        if (item is not null) DeleteUserPreset(item);
    }

    // ------------------------------------------------------------------ direct API

    public void ApplyPreset(EQPresetItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _backend.Apply(item.Kind == EQPresetItemKind.BuiltIn
            ? item.Preset!.Value.ToSettings(enabled: true)
            : item.UserPreset!.ToSettings(enabled: true));
        Refresh();
    }

    /// <summary>Saves the current curve as a user preset and selects it.</summary>
    public EQPresetItem? SaveUserPreset(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var gains = _bands.Select(b => (float)b.GainDb).ToArray();
        var preset = _coordinator.SaveUserEQPreset(name.Trim(), gains);
        SyncUserPresets();
        UpdateSelection();
        return UserPresets.FirstOrDefault(i => i.Id == preset.Id);
    }

    public bool RenameUserPreset(EQPresetItem item, string name)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!item.IsUser || string.IsNullOrWhiteSpace(name)) return false;
        bool ok = _coordinator.RenameUserEQPreset(item.Id, name.Trim());
        SyncUserPresets();
        OnPropertyChanged(nameof(CurrentPresetName));
        return ok;
    }

    public bool DeleteUserPreset(EQPresetItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!item.IsUser) return false;
        if (ReferenceEquals(_namingTarget, item)) CancelPresetName();
        bool ok = _coordinator.DeleteUserEQPreset(item.Id);
        SyncUserPresets();
        UpdateSelection();
        return ok;
    }

    public void CancelPresetName()
    {
        IsNamingPreset = false;
        NamingTarget = null;
        PresetNameDraft = string.Empty;
    }

    /// <summary>Re-reads the backend's EQ settings.</summary>
    public void Refresh()
    {
        var eq = _backend.Current ?? EQSettings.Flat;
        _syncing = true;
        try
        {
            IsEnabled = eq.IsEnabled;
            for (int i = 0; i < _bands.Count; i++) _bands[i].SetFromModel(eq.GainAt(i));
        }
        finally
        {
            _syncing = false;
        }
        UpdateSelection();
    }

    internal void OnBandEdited(int band, float gainDb)
    {
        if (_syncing) return;
        _backend.SetBand(band, gainDb);
        if (!_isEnabled)
        {
            // Dragging a band of a disabled EQ turns it on (otherwise the change would be inaudible).
            _syncing = true;
            try { IsEnabled = true; }
            finally { _syncing = false; }
            _backend.SetEnabled(true);
        }
        UpdateSelection();
    }

    internal void NotifyTierChanged() => OnPropertyChanged(nameof(ShowTierBCallout));

    public void Detach()
    {
        if (!_attached) return;
        _attached = false;
        _backend.Changed -= OnBackendChanged;
        _backend.Detach();
        _coordinator.UserEQPresets.CollectionChanged -= OnUserPresetsChanged;
    }

    private void UpdateSelection()
    {
        var gains = _bands.Select(b => (float)b.GainDb).ToArray();
        var builtIn = EQPresets.Match(gains);
        bool matched = false;
        foreach (var item in _builtInItems)
        {
            bool sel = builtIn.HasValue && item.Preset == builtIn.Value;
            item.IsSelected = sel;
            matched |= sel;
        }
        foreach (var item in UserPresets)
        {
            bool sel = !matched && GainsEqual(item.UserPreset!.BandGains, gains);
            item.IsSelected = sel;
            matched |= sel;
        }
        OnPropertyChanged(nameof(SelectedItem));
        OnPropertyChanged(nameof(CurrentPresetName));
        OnPropertyChanged(nameof(CanSaveUserPreset));
    }

    private static bool GainsEqual(IReadOnlyList<float> a, IReadOnlyList<float> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (Math.Abs(a[i] - b[i]) > 0.01f) return false;
        }
        return true;
    }

    private void SyncUserPresets()
    {
        var source = _coordinator.UserEQPresets;
        for (int i = 0; i < source.Count; i++)
        {
            var preset = source[i];
            int existing = -1;
            for (int j = i; j < UserPresets.Count; j++)
            {
                if (UserPresets[j].Id == preset.Id) { existing = j; break; }
            }
            if (existing < 0)
            {
                UserPresets.Insert(i, EQPresetItem.ForUser(preset));
            }
            else
            {
                if (existing != i) UserPresets.Move(existing, i);
                UserPresets[i].UpdateUser(preset);
            }
        }
        while (UserPresets.Count > source.Count) UserPresets.RemoveAt(UserPresets.Count - 1);
        OnPropertyChanged(nameof(HasUserPresets));
    }

    private string NextCustomName()
    {
        for (int n = 1; ; n++)
        {
            string candidate = n == 1 ? CustomPresetName : $"{CustomPresetName} {n}";
            if (!UserPresets.Any(p => string.Equals(p.DisplayName, candidate, StringComparison.OrdinalIgnoreCase))) return candidate;
        }
    }

    private void OnUserPresetsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        SyncUserPresets();
        UpdateSelection();
    }

    private void OnBackendChanged(object? sender, EventArgs e) => Refresh();
}
