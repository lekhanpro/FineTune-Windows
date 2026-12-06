// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.ViewModels;

/// <summary>An output device choice (scene auto-apply, Jam Room input / monitor). <see cref="Uid"/> null = Windows default / none.</summary>
/// <param name="Uid">Endpoint uid, or null for the "none" / "Windows default" entry.</param>
/// <param name="Name">Display name.</param>
/// <param name="IsAvailable">False for a remembered device that is not connected now.</param>
public sealed record DeviceChoice(string? Uid, string Name, bool IsAvailable = true);

/// <summary>One row of Settings → Scenes (immutable snapshot of a <see cref="Scene"/>; rebuilt when the scene changes).</summary>
public sealed class SceneRowViewModel : ObservableObject
{
    internal SceneRowViewModel(Scene scene, int index, int count, bool isActive, string? deviceName, DateTimeOffset now)
    {
        Id = scene.Id;
        Name = scene.Name;
        IconName = SceneIconCatalog.Normalize(scene.Icon);
        Glyph = SceneIconCatalog.GlyphFor(scene.Icon);
        IconLabel = SceneIconCatalog.LabelFor(scene.Icon);
        AutoApplyDeviceUid = scene.AutoApplyOutputDeviceUid;
        AutoApplyDeviceName = deviceName;
        UpdatedAt = scene.UpdatedAt == default ? scene.CreatedAt : scene.UpdatedAt;
        Index = index;
        CanMoveUp = index > 0;
        CanMoveDown = index < count - 1;
        _isActive = isActive;
        int apps = scene.Snapshot?.Apps?.Count ?? 0;
        int devices = scene.Snapshot?.Devices?.Count ?? 0;
        Summary = $"{Plural(apps, "app")} · {Plural(devices, "device")}";
        _updatedText = FormatUpdated(now);
    }

    public string Id { get; }

    public string Name { get; }

    /// <summary>Normalized Material Symbols name ("tune").</summary>
    public string IconName { get; }

    /// <summary>Material Symbols code point for <see cref="IconName"/>.</summary>
    public string Glyph { get; }

    public string IconLabel { get; }

    public string? AutoApplyDeviceUid { get; }

    /// <summary>Display name of the auto-apply device (null when none; "Unknown device" when it is not known).</summary>
    public string? AutoApplyDeviceName { get; }

    public bool HasAutoApplyDevice => AutoApplyDeviceUid is not null;

    /// <summary>"Applies when “Headphones” becomes the default output" / "Not linked to a device".</summary>
    public string AutoApplyText => AutoApplyDeviceUid is null
        ? "Not linked to a device"
        : $"Applies when “{AutoApplyDeviceName ?? "Unknown device"}” becomes the default output";

    public DateTimeOffset UpdatedAt { get; }

    public int Index { get; }

    public bool CanMoveUp { get; }

    public bool CanMoveDown { get; }

    /// <summary>"5 apps · 2 devices".</summary>
    public string Summary { get; }

    private bool _isActive;
    private string _updatedText;

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (!SetProperty(ref _isActive, value)) return;
            OnPropertyChanged(nameof(Detail));
            OnPropertyChanged(nameof(AccessibleName));
        }
    }

    /// <summary>"Saved 3 days ago".</summary>
    public string UpdatedText
    {
        get => _updatedText;
        private set
        {
            if (SetProperty(ref _updatedText, value)) OnPropertyChanged(nameof(Detail));
        }
    }

    /// <summary>Second line: "Active · 5 apps · 2 devices · Updated 3 days ago".</summary>
    public string Detail => (IsActive ? "Active · " : string.Empty) + Summary + " · " + UpdatedText;

    /// <summary>Narrator name of the row: "Movie night, active scene".</summary>
    public string AccessibleName => IsActive ? $"{Name}, active scene" : Name;

    internal void RefreshRelativeTime(DateTimeOffset now) => UpdatedText = FormatUpdated(now);

    private string FormatUpdated(DateTimeOffset now)
    {
        if (UpdatedAt == default) return "Saved";
        string relative = RelativeTimeFormatter.Format(UpdatedAt, now);
        return relative == "Just now" ? "Saved just now" : "Saved " + relative.ToLower(CultureInfo.CurrentCulture);
    }

    private static string Plural(int n, string unit)
        => n.ToString(CultureInfo.CurrentCulture) + " " + unit + (n == 1 ? string.Empty : "s");
}

public sealed partial class SettingsViewModel
{
    public const int MaxSceneNameLength = 40;

    /// <summary>Rows of the Scenes page, in <see cref="SceneManager.Scenes"/> order.</summary>
    public ObservableCollection<SceneRowViewModel> SceneRows { get; } = new();

    /// <summary>False when this build runs without a <see cref="SceneManager"/> (the page shows an explanation).</summary>
    public bool IsScenesAvailable => _scenes is not null;

    public bool IsScenesUnavailable => _scenes is null;

    public bool HasScenes => SceneRows.Count > 0;

    public bool HasNoScenes => _scenes is not null && SceneRows.Count == 0;

    public string ScenesCountText => SceneRows.Count switch
    {
        0 => "No scenes yet",
        1 => "1 scene",
        var n => n.ToString(CultureInfo.CurrentCulture) + " scenes",
    };

    /// <summary>Name of the active scene, or empty.</summary>
    public string ActiveSceneText => _scenes?.ActiveScene is { } s ? $"Active: {s.Name}" : "No scene active";

    /// <summary>Icons offered by the scene icon menu.</summary>
    public IReadOnlyList<SceneIconOption> SceneIconOptions => SceneIconCatalog.Options;

    /// <summary>Suggested name for "Save current mix as a scene": "Scene 1", "Scene 2", …</summary>
    public string SuggestSceneName()
    {
        if (_scenes is null) return "Scene";
        for (int n = _scenes.Scenes.Count + 1; n < 10_000; n++)
        {
            string candidate = "Scene " + n.ToString(CultureInfo.CurrentCulture);
            if (_scenes.FindScene(candidate) is null) return candidate;
        }
        return "Scene";
    }

    /// <summary>
    /// Validation message for a scene name (null = valid). <paramref name="excludingId"/> is the scene being renamed.
    /// Saving under an existing name overwrites that scene (SceneManager semantics), so only renames reject clashes.
    /// </summary>
    public string? ValidateSceneName(string? name, string? excludingId = null)
    {
        string trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0) return "Enter a name.";
        if (trimmed.Length > MaxSceneNameLength) return $"Use at most {MaxSceneNameLength} characters.";
        if (excludingId is not null && _scenes?.FindScene(trimmed) is { } clash && clash.Id != excludingId
            && string.Equals(clash.Name, trimmed, StringComparison.OrdinalIgnoreCase))
        {
            return $"A scene named “{clash.Name}” already exists.";
        }
        return null;
    }

    /// <summary>True when saving <paramref name="name"/> would overwrite an existing scene.</summary>
    public bool SceneNameExists(string? name)
    {
        string trimmed = (name ?? string.Empty).Trim();
        return trimmed.Length > 0 && _scenes?.FindScene(trimmed) is { } s && string.Equals(s.Name, trimmed, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>"Save current mix": captures app / device state as a scene (same name = overwrite). Returns the scene id.</summary>
    public string? SaveCurrentMixAsScene(string name, string? iconName = null, string? autoApplyDeviceUid = null)
    {
        if (_scenes is null) { ReportError("Scenes are not available in this build."); return null; }
        string? error = ValidateSceneName(name);
        if (error is not null) { ReportError(error); return null; }
        try
        {
            var scene = _scenes.SaveScene(name.Trim(), iconName is null ? null : SceneIconCatalog.Normalize(iconName), autoApplyDeviceUid);
            if (autoApplyDeviceUid is not null) _scenes.SetSceneAutoApplyDevice(scene.Id, autoApplyDeviceUid);
            return scene.Id;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            ReportError("The scene could not be saved: " + ex.Message);
            return null;
        }
    }

    public bool RenameScene(string id, string newName)
    {
        if (_scenes is null) return false;
        string? error = ValidateSceneName(newName, id);
        if (error is not null) { ReportError(error); return false; }
        if (_scenes.RenameScene(id, newName.Trim())) return true;
        ReportError("The scene could not be renamed.");
        return false;
    }

    public bool DeleteScene(string id) => _scenes?.DeleteScene(id) ?? false;

    /// <summary>Applies the scene now (volumes ramp over 400 ms).</summary>
    public bool ApplyScene(string id)
    {
        if (_scenes is null) return false;
        if (_scenes.ApplyScene(id)) return true;
        ReportError("The scene could not be applied.");
        return false;
    }

    /// <summary>"Update with current mix": re-captures the current mix into the scene.</summary>
    public bool UpdateSceneWithCurrentMix(string id) => _scenes?.UpdateSceneSnapshot(id) ?? false;

    public bool SetSceneIcon(string id, string iconName) => _scenes?.SetSceneIcon(id, SceneIconCatalog.Normalize(iconName)) ?? false;

    /// <summary>Links the scene to an output device (null clears). Another scene linked to that device loses the link.</summary>
    public bool SetSceneAutoApplyDevice(string id, string? outputDeviceUid) => _scenes?.SetSceneAutoApplyDevice(id, outputDeviceUid) ?? false;

    /// <summary>Moves the scene up (−1) or down (+1).</summary>
    public bool MoveScene(string id, int delta)
    {
        if (_scenes is null || delta == 0) return false;
        int index = -1;
        for (int i = 0; i < _scenes.Scenes.Count; i++)
        {
            if (_scenes.Scenes[i].Id == id) { index = i; break; }
        }
        if (index < 0) return false;
        int target = Math.Clamp(index + delta, 0, _scenes.Scenes.Count - 1);
        return target != index && _scenes.MoveScene(id, target);
    }

    public SceneRowViewModel? FindSceneRow(string id) => SceneRows.FirstOrDefault(r => r.Id == id);

    /// <summary>
    /// Choices for a scene's auto-apply device: "Don't apply automatically", every visible output device, and the
    /// scene's current device when it is not connected (marked unavailable).
    /// </summary>
    public IReadOnlyList<DeviceChoice> GetSceneAutoApplyChoices(string? currentUid)
    {
        var list = new List<DeviceChoice> { new(null, "Don't apply automatically") };
        list.AddRange(OutputDeviceChoices());
        if (currentUid is not null && list.All(c => !string.Equals(c.Uid, currentUid, StringComparison.OrdinalIgnoreCase)))
            list.Add(new DeviceChoice(currentUid, DeviceName(currentUid) + " (not connected)", IsAvailable: false));
        return list;
    }

    private IEnumerable<DeviceChoice> OutputDeviceChoices()
        => _coordinator.OutputDevices.Where(d => !d.IsHidden).Select(d => new DeviceChoice(d.Uid, d.Name));

    private IEnumerable<DeviceChoice> InputDeviceChoices()
        => _coordinator.InputDevices.Where(d => !d.IsHidden).Select(d => new DeviceChoice(d.Uid, d.Name));

    private string DeviceName(string? uid)
    {
        if (uid is null) return string.Empty;
        return _coordinator.FindDevice(uid)?.Name ?? "Unknown device";
    }

    // ------------------------------------------------------------------ sync with SceneManager

    private void InitializeScenes()
    {
        if (_scenes is null) return;
        _scenes.Scenes.CollectionChanged += OnScenesCollectionChanged;
        _scenes.PropertyChanged += OnSceneManagerPropertyChanged;
        _coordinator.OutputDevices.CollectionChanged += OnOutputDevicesChanged;
        RebuildSceneRows();
    }

    private void DisposeScenes()
    {
        if (_scenes is null) return;
        _scenes.Scenes.CollectionChanged -= OnScenesCollectionChanged;
        _scenes.PropertyChanged -= OnSceneManagerPropertyChanged;
        _coordinator.OutputDevices.CollectionChanged -= OnOutputDevicesChanged;
    }

    private void OnScenesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => _dispatcher.Run(() =>
    {
        if (!_disposed) RebuildSceneRows();
    });

    private void OnOutputDevicesChanged(object? sender, NotifyCollectionChangedEventArgs e) => _dispatcher.Run(() =>
    {
        if (_disposed) return;
        if (SceneRows.Any(r => r.HasAutoApplyDevice)) RebuildSceneRows();
        RaiseDeviceNames();
    });

    private void OnSceneManagerPropertyChanged(object? sender, PropertyChangedEventArgs e) => _dispatcher.Run(() =>
    {
        if (_disposed) return;
        if (e.PropertyName is nameof(SceneManager.ActiveScene) or nameof(SceneManager.ActiveSceneId) or null or "")
        {
            string? activeId = _scenes?.ActiveSceneId;
            foreach (var row in SceneRows) row.IsActive = row.Id == activeId;
            OnPropertyChanged(nameof(ActiveSceneText));
        }
    });

    private void RefreshSceneRows() => RebuildSceneRows();

    /// <summary>Rebuilds <see cref="SceneRows"/> from the manager (rows are small; scenes change rarely).</summary>
    private void RebuildSceneRows()
    {
        if (_scenes is null) return;
        var now = DateTimeOffset.UtcNow;
        string? activeId = _scenes.ActiveSceneId;
        int count = _scenes.Scenes.Count;
        var rows = new List<SceneRowViewModel>(count);
        for (int i = 0; i < count; i++)
        {
            var scene = _scenes.Scenes[i];
            string? deviceName = scene.AutoApplyOutputDeviceUid is { } uid ? DeviceName(uid) : null;
            rows.Add(new SceneRowViewModel(scene, i, count, scene.Id == activeId, deviceName, now));
        }

        SceneRows.Clear();
        foreach (var row in rows) SceneRows.Add(row);
        OnPropertyChanged(nameof(HasScenes));
        OnPropertyChanged(nameof(HasNoScenes));
        OnPropertyChanged(nameof(ScenesCountText));
        OnPropertyChanged(nameof(ActiveSceneText));
    }

    private void RefreshSceneRelativeTimes()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var row in SceneRows) row.RefreshRelativeTime(now);
    }
}
