// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.ViewModels;

/// <summary>One scene in the header chip menu.</summary>
public sealed partial class SceneItemViewModel : ObservableObject
{
    private bool _isActive;

    public SceneItemViewModel(Scene scene, bool isActive)
    {
        Scene = scene;
        _isActive = isActive;
    }

    public Scene Scene { get; }

    public string Id => Scene.Id;

    public string Name => Scene.Name;

    public string IconName => Scene.Icon;

    public string Glyph => SceneIconCatalog.GlyphFor(Scene.Icon);

    /// <summary>True when the scene has an "apply when this output becomes default" rule.</summary>
    public bool HasAutoApply => Scene.AutoApplyOutputDeviceUid is not null;

    public bool IsActive
    {
        get => _isActive;
        internal set => SetProperty(ref _isActive, value);
    }

    public string AutomationName => IsActive ? $"{Name}, active scene" : Name;
}

/// <summary>
/// View model of the popup header <c>SceneChip</c> / <c>SceneMenu</c>: lists scenes, applies one, saves the current
/// mix as a new scene (name + icon draft), re-captures the active scene and forwards "Manage scenes…" to the shell
/// (<see cref="ManageRequested"/> → Settings, Scenes page). WinUI-free; UI-thread affine like <see cref="SceneManager"/>.
/// </summary>
public sealed partial class SceneMenuViewModel : ObservableObject, IDisposable
{
    public const int MaxNameLength = 40;
    public const string ChipFallbackText = "Scenes";

    private readonly SceneManager _manager;
    private string _draftName = string.Empty;
    private string _draftIcon = Scene.DefaultIcon;
    private bool _disposed;

    public SceneMenuViewModel(SceneManager manager)
    {
        _manager = manager ?? throw new ArgumentNullException(nameof(manager));
        _manager.Scenes.CollectionChanged += OnScenesChanged;
        _manager.PropertyChanged += OnManagerPropertyChanged;
        RebuildItems();
    }

    /// <summary>
    /// Ambient instance used by <c>SceneChip</c> / <c>SceneMenu</c> when no explicit <c>ViewModel</c> is set.
    /// The composition root assigns it once after creating the <see cref="SceneManager"/>.
    /// </summary>
    public static SceneMenuViewModel? Shared
    {
        get => _shared;
        set
        {
            if (ReferenceEquals(_shared, value)) return;
            _shared = value;
            SharedChanged?.Invoke(null, EventArgs.Empty);
        }
    }

    /// <summary>Raised when <see cref="Shared"/> changes (chips placed before the composition root ran re-bind).</summary>
    public static event EventHandler? SharedChanged;

    private static SceneMenuViewModel? _shared;

    public SceneManager Manager => _manager;

    public ObservableCollection<SceneItemViewModel> Items { get; } = new();

    public bool HasScenes => Items.Count > 0;

    public SceneItemViewModel? ActiveItem => Items.FirstOrDefault(i => i.IsActive);

    public bool HasActiveScene => _manager.ActiveScene is not null;

    public string? ActiveSceneName => _manager.ActiveScene?.Name;

    /// <summary>Chip label: the active scene's name, else "Scenes".</summary>
    public string ChipText => _manager.ActiveScene?.Name ?? ChipFallbackText;

    /// <summary>Chip icon: the active scene's icon, else "tune".</summary>
    public string ChipGlyph => SceneIconCatalog.GlyphFor(_manager.ActiveScene?.Icon);

    public string ChipToolTip => _manager.ActiveScene is { } s ? $"Scene: {s.Name}" : "Scenes — save and recall mixes";

    public string ChipAutomationName => _manager.ActiveScene is { } s ? $"Scenes, active scene {s.Name}" : "Scenes";

    /// <summary>A volume ramp of a scene apply is running.</summary>
    public bool IsApplying => _manager.IsApplying;

    public string UpdateActiveText => _manager.ActiveScene is { } s ? $"Update “{s.Name}” with current mix" : "Update scene";

    // ------------------------------------------------------------------ save draft

    public IReadOnlyList<SceneIconOption> IconOptions => SceneIconCatalog.Options;

    /// <summary>Name typed in the save dialog (TwoWay).</summary>
    public string DraftName
    {
        get => _draftName;
        set
        {
            string v = value ?? string.Empty;
            if (v.Length > MaxNameLength) v = v[..MaxNameLength];
            if (SetProperty(ref _draftName, v)) RaiseDraftChanged();
        }
    }

    /// <summary>Icon name chosen in the picker (TwoWay).</summary>
    public string DraftIcon
    {
        get => _draftIcon;
        set
        {
            if (SetProperty(ref _draftIcon, SceneIconCatalog.Normalize(value))) OnPropertyChanged(nameof(DraftGlyph));
        }
    }

    public string DraftGlyph => SceneIconCatalog.GlyphFor(_draftIcon);

    public bool CanSave => !string.IsNullOrWhiteSpace(_draftName);

    /// <summary>The draft name matches an existing scene (case-insensitive): saving replaces its mix.</summary>
    public bool DraftOverwritesExisting => FindByName(_draftName) is not null;

    public string SaveButtonText => DraftOverwritesExisting ? "Replace" : "Save";

    public string DraftHint => DraftOverwritesExisting
        ? $"A scene named “{_draftName.Trim()}” exists; its mix will be replaced."
        : "Saves app volumes, mutes, boost, EQ, routing, device volumes and loudness.";

    /// <summary>Raised when the user picks "Manage scenes…" (open Settings → Scenes).</summary>
    public event EventHandler? ManageRequested;

    /// <summary>Someone handles <see cref="ManageRequested"/> (the menu hides "Manage scenes…" otherwise).</summary>
    public bool CanManage => ManageRequested is not null;

    /// <summary>Raised after a scene was saved from the menu.</summary>
    public event EventHandler<Scene>? SceneSaved;

    /// <summary>Resets the draft for a new scene: "Scene N" and the default "tune" icon.</summary>
    public void BeginSave()
    {
        DraftName = SuggestName();
        DraftIcon = Scene.DefaultIcon;
    }

    /// <summary>First free "Scene N" name.</summary>
    public string SuggestName()
    {
        for (int n = _manager.Scenes.Count + 1; ; n++)
        {
            string candidate = $"Scene {n}";
            if (FindByName(candidate) is null) return candidate;
        }
    }

    /// <summary>Saves the current mix under the draft name + icon; returns the scene (null when the name is blank).</summary>
    public Scene? CommitSave()
    {
        if (!CanSave) return null;
        var scene = _manager.SaveScene(_draftName.Trim(), _draftIcon);
        SceneSaved?.Invoke(this, scene);
        return scene;
    }

    // ------------------------------------------------------------------ commands

    [RelayCommand]
    private void Apply(SceneItemViewModel? item)
    {
        if (item is null) return;
        _manager.ApplyScene(item.Id);
    }

    /// <summary>Applies by id or name (used by menus built in code).</summary>
    public bool ApplyScene(string idOrName) => _manager.ApplyScene(idOrName);

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save() => CommitSave();

    [RelayCommand(CanExecute = nameof(HasActiveScene))]
    private void UpdateActive()
    {
        if (_manager.ActiveScene is { } s) _manager.UpdateSceneSnapshot(s.Id);
    }

    [RelayCommand(CanExecute = nameof(HasActiveScene))]
    private void ClearActive() => _manager.ClearActiveScene();

    [RelayCommand]
    private void Manage() => ManageRequested?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _manager.Scenes.CollectionChanged -= OnScenesChanged;
        _manager.PropertyChanged -= OnManagerPropertyChanged;
        if (ReferenceEquals(Shared, this)) Shared = null;
    }

    // ------------------------------------------------------------------ internals

    private Scene? FindByName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        string key = name.Trim();
        return _manager.Scenes.FirstOrDefault(s => string.Equals(s.Name, key, StringComparison.OrdinalIgnoreCase));
    }

    private void OnScenesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RebuildItems();
        RaiseDraftChanged();
    }

    private void OnManagerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(SceneManager.ActiveScene):
            case nameof(SceneManager.ActiveSceneId):
                SyncActive();
                break;
            case nameof(SceneManager.IsApplying):
                OnPropertyChanged(nameof(IsApplying));
                break;
        }
    }

    private void RebuildItems()
    {
        string? activeId = _manager.ActiveSceneId;
        Items.Clear();
        foreach (var s in _manager.Scenes) Items.Add(new SceneItemViewModel(s, s.Id == activeId));
        OnPropertyChanged(nameof(HasScenes));
        RaiseActiveChanged();
    }

    private void SyncActive()
    {
        string? activeId = _manager.ActiveSceneId;
        foreach (var item in Items) item.IsActive = item.Id == activeId;
        RaiseActiveChanged();
    }

    private void RaiseActiveChanged()
    {
        OnPropertyChanged(nameof(ActiveItem));
        OnPropertyChanged(nameof(HasActiveScene));
        OnPropertyChanged(nameof(ActiveSceneName));
        OnPropertyChanged(nameof(ChipText));
        OnPropertyChanged(nameof(ChipGlyph));
        OnPropertyChanged(nameof(ChipToolTip));
        OnPropertyChanged(nameof(ChipAutomationName));
        OnPropertyChanged(nameof(UpdateActiveText));
        UpdateActiveCommand.NotifyCanExecuteChanged();
        ClearActiveCommand.NotifyCanExecuteChanged();
    }

    private void RaiseDraftChanged()
    {
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(DraftOverwritesExisting));
        OnPropertyChanged(nameof(SaveButtonText));
        OnPropertyChanged(nameof(DraftHint));
        SaveCommand.NotifyCanExecuteChanged();
    }
}
