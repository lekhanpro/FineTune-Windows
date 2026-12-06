// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FineTune.Models;

namespace FineTune.Services;

/// <summary>Scene operations used by <see cref="UrlHandler"/> (finetune://scene?name=).</summary>
public interface ISceneController
{
    IReadOnlyList<string> SceneNames { get; }

    /// <summary>Applies the scene whose name matches case-insensitively; false when unknown.</summary>
    bool TryApplySceneByName(string name);
}

public sealed class SceneAppliedEventArgs : EventArgs
{
    public SceneAppliedEventArgs(Scene scene, bool isAutomatic)
    {
        Scene = scene;
        IsAutomatic = isAutomatic;
    }

    public Scene Scene { get; }

    /// <summary>True when applied by the "auto-apply when this output becomes default" rule.</summary>
    public bool IsAutomatic { get; }
}

/// <summary>
/// Scenes (settings v13 "scenes" / "activeScene"): capture the current mix from the coordinator, recall it with smooth
/// volume ramps, auto-apply on default-output changes. UI-thread affine; ramp ticks are marshalled via IDispatcher.
/// </summary>
public sealed class SceneManager : ObservableObject, ISceneController, IDisposable
{
    public static readonly TimeSpan DefaultRampDuration = TimeSpan.FromMilliseconds(400);
    public static readonly TimeSpan RampTick = TimeSpan.FromMilliseconds(30);

    private readonly AudioEngineCoordinator _coordinator;
    private readonly SettingsManager _settings;
    private readonly IClock _clock;
    private readonly IDispatcher _dispatcher;
    private readonly ClockTicker _rampTicker;
    private Ramp? _ramp;
    private Scene? _activeScene;
    private bool _isApplying;
    private string? _applyingDefaultOutput;
    private bool _disposed;

    public SceneManager(AudioEngineCoordinator coordinator, IClock? clock = null, IDispatcher? dispatcher = null)
    {
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _settings = coordinator.Settings;
        _clock = clock ?? SystemClock.Instance;
        _dispatcher = dispatcher ?? ImmediateDispatcher.Instance;
        _rampTicker = new ClockTicker(_clock, _dispatcher, RampTick, OnRampTick);
        ReloadFromSettings();
        _coordinator.DefaultDeviceChanged += OnDefaultDeviceChanged;
        _settings.DataReplaced += OnSettingsReplaced;
    }

    public ObservableCollection<Scene> Scenes { get; } = new();

    public Scene? ActiveScene
    {
        get => _activeScene;
        private set
        {
            if (SetProperty(ref _activeScene, value)) OnPropertyChanged(nameof(ActiveSceneId));
        }
    }

    public string? ActiveSceneId => _activeScene?.Id;

    /// <summary>True while a volume ramp is running.</summary>
    public bool IsApplying
    {
        get => _isApplying;
        private set => SetProperty(ref _isApplying, value);
    }

    public TimeSpan RampDuration { get; set; } = DefaultRampDuration;

    public bool AutoApplyEnabled { get; set; } = true;

    public event EventHandler<SceneAppliedEventArgs>? SceneApplied;

    public IReadOnlyList<string> SceneNames => Scenes.Select(s => s.Name).ToList();

    // ------------------------------------------------------------------ capture

    /// <summary>Captures app volumes / mutes / boosts / EQ / routing, device volumes, defaults and loudness.</summary>
    public SceneSnapshot CaptureSnapshot()
    {
        var snap = new SceneSnapshot
        {
            DefaultOutputDeviceUid = _coordinator.DefaultOutputDeviceUid,
            DefaultInputDeviceUid = _coordinator.DefaultInputDeviceUid,
            LoudnessEnabled = _coordinator.IsLoudnessEnabled,
        };

        foreach (var app in _coordinator.Apps)
        {
            snap.Apps[app.AppId] = new SceneAppState
            {
                Volume = app.Volume,
                Muted = app.IsMuted,
                Boost = app.Boost,
                EQ = app.EQ.Clone(),
                SelectionMode = app.SelectionMode,
                DeviceUid = app.RoutedDeviceUid,
                SelectedDeviceUids = app.SelectedDeviceUids.ToList(),
            };
        }

        // Configured-but-not-listed apps (persisted state only).
        var s = _settings.Data;
        var configured = new HashSet<string>(s.AppVolumes.Keys, StringComparer.OrdinalIgnoreCase);
        configured.UnionWith(s.AppMutes.Keys);
        configured.UnionWith(s.AppBoosts.Keys);
        configured.UnionWith(s.AppEQSettings.Keys);
        configured.UnionWith(s.AppDeviceRouting.Keys);
        configured.UnionWith(s.AppDeviceSelectionMode.Keys);
        foreach (var id in configured)
        {
            if (snap.Apps.ContainsKey(id)) continue;
            snap.Apps[id] = new SceneAppState
            {
                Volume = s.AppVolumes.TryGetValue(id, out var v) ? v : s.AppSettings.DefaultNewAppVolume,
                Muted = s.AppMutes.TryGetValue(id, out var m) && m,
                Boost = s.AppBoosts.TryGetValue(id, out var b) ? b : BoostLevel.X1,
                EQ = s.AppEQSettings.TryGetValue(id, out var eq) ? eq.Clone() : EQSettings.Flat,
                SelectionMode = s.AppDeviceSelectionMode.TryGetValue(id, out var mode) ? mode : DeviceSelectionMode.Single,
                DeviceUid = s.AppDeviceRouting.TryGetValue(id, out var r) ? r : null,
                SelectedDeviceUids = s.AppSelectedDeviceUIDs.TryGetValue(id, out var sel) ? sel.ToList() : new List<string>(),
            };
        }

        foreach (var d in _coordinator.OutputDevices.Concat(_coordinator.InputDevices))
        {
            snap.Devices[d.Uid] = new SceneDeviceState { Volume = d.Volume, Muted = d.IsMuted };
        }
        snap.Normalize();
        return snap;
    }

    // ------------------------------------------------------------------ CRUD

    /// <summary>Saves the current mix. An existing scene with the same name (case-insensitive) is overwritten.</summary>
    public Scene SaveScene(string name, string? icon = null, string? autoApplyOutputDeviceUid = null)
    {
        string trimmed = string.IsNullOrWhiteSpace(name) ? NextDefaultName() : name.Trim();
        var now = _clock.UtcNow;
        var existing = FindByName(trimmed);
        Scene scene;
        if (existing is not null)
        {
            scene = existing.Clone();
            scene.Snapshot = CaptureSnapshot();
            scene.UpdatedAt = now;
            if (!string.IsNullOrWhiteSpace(icon)) scene.Icon = icon.Trim();
            if (autoApplyOutputDeviceUid is not null) scene.AutoApplyOutputDeviceUid = NullIfBlank(autoApplyOutputDeviceUid);
        }
        else
        {
            scene = new Scene
            {
                Name = trimmed,
                Icon = string.IsNullOrWhiteSpace(icon) ? Scene.DefaultIcon : icon.Trim(),
                CreatedAt = now,
                UpdatedAt = now,
                AutoApplyOutputDeviceUid = NullIfBlank(autoApplyOutputDeviceUid),
                Snapshot = CaptureSnapshot(),
            };
        }
        scene.Normalize();
        Upsert(scene);
        SetActive(scene);
        return scene;
    }

    /// <summary>Re-captures the current mix into an existing scene.</summary>
    public bool UpdateSceneSnapshot(string id) => Modify(id, s =>
    {
        s.Snapshot = CaptureSnapshot();
        s.UpdatedAt = _clock.UtcNow;
    });

    public bool RenameScene(string id, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) return false;
        string name = newName.Trim();
        var clash = FindByName(name);
        if (clash is not null && clash.Id != id) return false;
        return Modify(id, s => s.Name = name);
    }

    public bool SetSceneIcon(string id, string icon)
        => !string.IsNullOrWhiteSpace(icon) && Modify(id, s => s.Icon = icon.Trim());

    /// <summary>null clears the rule. Only one scene may own a device: other scenes lose that rule.</summary>
    public bool SetSceneAutoApplyDevice(string id, string? outputDeviceUid)
    {
        string? uid = NullIfBlank(outputDeviceUid);
        if (Scenes.All(s => s.Id != id)) return false;
        if (uid is not null)
        {
            foreach (var other in Scenes.Where(s => s.Id != id && Eq(s.AutoApplyOutputDeviceUid, uid)).ToList())
            {
                Modify(other.Id, s => s.AutoApplyOutputDeviceUid = null);
            }
        }
        return Modify(id, s => s.AutoApplyOutputDeviceUid = uid);
    }

    public bool DeleteScene(string id)
    {
        var scene = Scenes.FirstOrDefault(s => s.Id == id);
        if (scene is null) return false;
        Scenes.Remove(scene);
        _settings.Update(d =>
        {
            d.Scenes.RemoveAll(s => s.Id == id);
            if (d.ActiveScene == id) d.ActiveScene = null;
        });
        if (_activeScene?.Id == id) ActiveScene = null;
        OnPropertyChanged(nameof(SceneNames));
        return true;
    }

    public bool MoveScene(string id, int newIndex)
    {
        var scene = Scenes.FirstOrDefault(s => s.Id == id);
        if (scene is null) return false;
        int from = Scenes.IndexOf(scene);
        int to = Math.Clamp(newIndex, 0, Scenes.Count - 1);
        if (from == to) return true;
        Scenes.Move(from, to);
        var order = Scenes.Select(s => s.Id).ToList();
        _settings.Update(d => d.Scenes = d.Scenes.OrderBy(s => order.IndexOf(s.Id)).ToList());
        OnPropertyChanged(nameof(SceneNames));
        return true;
    }

    /// <summary>By id, then by name (case-insensitive).</summary>
    public Scene? FindScene(string idOrName)
    {
        if (string.IsNullOrWhiteSpace(idOrName)) return null;
        string key = idOrName.Trim();
        return Scenes.FirstOrDefault(s => Eq(s.Id, key)) ?? FindByName(key);
    }

    public void ClearActiveScene() => SetActive(null);

    // ------------------------------------------------------------------ apply

    public bool TryApplySceneByName(string name)
    {
        var scene = FindByName((name ?? string.Empty).Trim());
        if (scene is null) return false;
        ApplyScene(scene);
        return true;
    }

    public bool ApplyScene(string idOrName, bool animate = true)
    {
        var scene = FindScene(idOrName);
        if (scene is null) return false;
        ApplyScene(scene, animate);
        return true;
    }

    /// <summary>
    /// Applies a scene: default devices, routing, boost, EQ and loudness immediately; app and device volumes ramp
    /// linearly over <see cref="RampDuration"/> (or jump when <paramref name="animate"/> is false).
    /// </summary>
    public void ApplyScene(Scene scene, bool animate = true, bool automatic = false)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (_disposed) return;
        var snap = scene.Snapshot ?? new SceneSnapshot();
        // Interrupting a running ramp: items the new scene also controls continue smoothly from their current value
        // (no jump); everything else completes at the previous targets.
        if (_ramp is { } previous)
        {
            previous.Apps.RemoveAll(a => snap.Apps.Keys.Any(k => Eq(k, a.AppId)));
            previous.Devices.RemoveAll(d => snap.Devices.Keys.Any(k => Eq(k, d.Uid)));
        }
        FinishRamp();

        // 1. Default devices (guard: the resulting DefaultDeviceChanged must not trigger auto-apply).
        _applyingDefaultOutput = snap.DefaultOutputDeviceUid;
        try
        {
            // An automatic apply was triggered by the new default output: never move the default away from it.
            if (!automatic
                && snap.DefaultOutputDeviceUid is { } outUid
                && _coordinator.FindDevice(DataFlow.Render, outUid) is not null
                && !Eq(_coordinator.DefaultOutputDeviceUid, outUid))
            {
                _coordinator.SetDefaultDevice(outUid, DataFlow.Render);
            }
            if (snap.DefaultInputDeviceUid is { } inUid
                && _coordinator.FindDevice(DataFlow.Capture, inUid) is not null
                && !Eq(_coordinator.DefaultInputDeviceUid, inUid))
            {
                _coordinator.SetDefaultDevice(inUid, DataFlow.Capture);
            }
        }
        finally
        {
            _applyingDefaultOutput = null;
        }

        // 2. Loudness.
        if (_coordinator.IsLoudnessEnabled != snap.LoudnessEnabled) _coordinator.SetLoudnessEnabled(snap.LoudnessEnabled);

        // 3. Apps: non-volume state now, volumes into the ramp.
        var ramp = new Ramp(_clock.UtcNow, animate ? RampDuration : TimeSpan.Zero);
        foreach (var (appId, target) in snap.Apps)
        {
            var current = _coordinator.GetAppVolumeState(appId);
            ApplyRouting(appId, target);
            if (_coordinator.GetApp(appId)?.Boost != target.Boost) _coordinator.SetAppBoost(appId, target.Boost);
            if (!_coordinator.GetAppEQ(appId).Equals(target.EQ)) _coordinator.SetAppEQ(appId, target.EQ);

            if (current.Muted && !target.Muted) _coordinator.SetAppMuted(appId, false);
            ramp.Apps.Add(new AppRampItem(appId, current.Volume, target.Volume, target.Muted && !current.Muted));
        }

        // 4. Devices that are present now.
        foreach (var (uid, target) in snap.Devices)
        {
            var device = _coordinator.FindDevice(uid);
            if (device is null) continue;
            if (device.IsMuted && !target.Muted) _coordinator.SetDeviceMuted(device.Uid, false);
            ramp.Devices.Add(new DeviceRampItem(device.Uid, device.Volume, target.Volume, target.Muted && !device.IsMuted));
        }

        _ramp = ramp;
        SetActive(scene);
        if (ramp.Duration <= TimeSpan.Zero)
        {
            FinishRamp();
        }
        else
        {
            IsApplying = true;
            ApplyRampAt(0.0);
            _rampTicker.Start();
        }
        SceneApplied?.Invoke(this, new SceneAppliedEventArgs(scene, automatic));
    }

    private void ApplyRouting(string appId, SceneAppState target)
    {
        var app = _coordinator.GetApp(appId);
        var s = _settings.Data;
        if (target.SelectionMode == DeviceSelectionMode.Multi && target.SelectedDeviceUids.Count > 0)
        {
            var currentSet = app?.SelectedDeviceUids ?? (s.AppSelectedDeviceUIDs.TryGetValue(appId, out var l) ? l : new List<string>());
            var currentMode = app?.SelectionMode ?? (s.AppDeviceSelectionMode.TryGetValue(appId, out var m) ? m : DeviceSelectionMode.Single);
            bool same = currentMode == DeviceSelectionMode.Multi
                && currentSet.Count == target.SelectedDeviceUids.Count
                && currentSet.All(u => target.SelectedDeviceUids.Any(t => Eq(t, u)));
            if (!same) _coordinator.SetAppSelectedDevices(appId, target.SelectedDeviceUids);
        }
        else
        {
            var currentMode = app?.SelectionMode ?? (s.AppDeviceSelectionMode.TryGetValue(appId, out var m) ? m : DeviceSelectionMode.Single);
            string? currentUid = app?.RoutedDeviceUid ?? (s.AppDeviceRouting.TryGetValue(appId, out var r) ? r : null);
            if (currentMode != DeviceSelectionMode.Single || !Eq(currentUid, target.DeviceUid))
            {
                _coordinator.SetAppOutputDevice(appId, target.DeviceUid);
            }
        }
    }

    private void OnRampTick()
    {
        var ramp = _ramp;
        if (ramp is null)
        {
            _rampTicker.Stop();
            return;
        }
        double t = ramp.Duration <= TimeSpan.Zero ? 1.0 : (_clock.UtcNow - ramp.StartedAt).TotalMilliseconds / ramp.Duration.TotalMilliseconds;
        if (t >= 1.0) FinishRamp();
        else ApplyRampAt(t);
    }

    private void ApplyRampAt(double t)
    {
        var ramp = _ramp;
        if (ramp is null) return;
        double k = Math.Clamp(t, 0, 1);
        foreach (var a in ramp.Apps)
        {
            if (Math.Abs(a.From - a.To) < 1e-6) continue;
            _coordinator.SetAppVolume(a.AppId, a.From + (a.To - a.From) * k);
        }
        foreach (var d in ramp.Devices)
        {
            if (Math.Abs(d.From - d.To) < 1e-6) continue;
            _coordinator.SetDeviceVolume(d.Uid, d.From + (d.To - d.From) * k);
        }
    }

    private void FinishRamp()
    {
        var ramp = _ramp;
        _rampTicker.Stop();
        if (ramp is null)
        {
            IsApplying = false;
            return;
        }
        _ramp = null;
        foreach (var a in ramp.Apps)
        {
            if (Math.Abs(_coordinator.GetAppVolumeState(a.AppId).Volume - a.To) > 1e-9) _coordinator.SetAppVolume(a.AppId, a.To);
            if (a.MuteAtEnd) _coordinator.SetAppMuted(a.AppId, true);
        }
        foreach (var d in ramp.Devices)
        {
            var device = _coordinator.FindDevice(d.Uid);
            if (device is null) continue;
            if (Math.Abs(device.Volume - d.To) > 1e-9) _coordinator.SetDeviceVolume(d.Uid, d.To);
            if (d.MuteAtEnd) _coordinator.SetDeviceMuted(d.Uid, true);
        }
        IsApplying = false;
    }

    // ------------------------------------------------------------------ auto-apply

    private void OnDefaultDeviceChanged(object? sender, DefaultDeviceChangedEventArgs e)
    {
        if (_disposed || !AutoApplyEnabled || e.Flow != DataFlow.Render) return;
        if (_applyingDefaultOutput is not null && Eq(_applyingDefaultOutput, e.DeviceUid)) return;
        var scene = Scenes.FirstOrDefault(s => Eq(s.AutoApplyOutputDeviceUid, e.DeviceUid));
        if (scene is null) return;
        ApplyScene(scene, animate: true, automatic: true);
    }

    private void OnSettingsReplaced(object? sender, EventArgs e) => _dispatcher.Run(() =>
    {
        if (!_disposed) ReloadFromSettings();
    });

    private void ReloadFromSettings()
    {
        Scenes.Clear();
        foreach (var s in _settings.Data.Scenes) Scenes.Add(s.Clone());
        string? active = _settings.Data.ActiveScene;
        ActiveScene = active is null ? null : Scenes.FirstOrDefault(s => s.Id == active);
        OnPropertyChanged(nameof(SceneNames));
    }

    public void Dispose()
    {
        if (_disposed) return;
        FinishRamp();
        _disposed = true;
        _rampTicker.Dispose();
        _coordinator.DefaultDeviceChanged -= OnDefaultDeviceChanged;
        _settings.DataReplaced -= OnSettingsReplaced;
    }

    // ------------------------------------------------------------------ helpers

    private void Upsert(Scene scene)
    {
        var stored = scene.Clone();
        _settings.Update(d =>
        {
            int i = d.Scenes.FindIndex(s => s.Id == stored.Id);
            if (i >= 0) d.Scenes[i] = stored;
            else d.Scenes.Add(stored);
        });
        int index = IndexOf(scene.Id);
        if (index >= 0) Scenes[index] = scene;
        else Scenes.Add(scene);
        if (_activeScene?.Id == scene.Id) ActiveScene = scene;
        OnPropertyChanged(nameof(SceneNames));
    }

    private bool Modify(string id, Action<Scene> change)
    {
        int index = IndexOf(id);
        if (index < 0) return false;
        var updated = Scenes[index].Clone();
        change(updated);
        updated.Normalize();
        Upsert(updated);
        return true;
    }

    private void SetActive(Scene? scene)
    {
        string? id = scene?.Id;
        if (_settings.Data.ActiveScene != id) _settings.Update(d => d.ActiveScene = id);
        ActiveScene = scene;
    }

    private int IndexOf(string id)
    {
        for (int i = 0; i < Scenes.Count; i++)
        {
            if (Scenes[i].Id == id) return i;
        }
        return -1;
    }

    private Scene? FindByName(string name) => Scenes.FirstOrDefault(s => Eq(s.Name, name));

    private string NextDefaultName()
    {
        for (int n = Scenes.Count + 1; ; n++)
        {
            string candidate = $"Scene {n}";
            if (FindByName(candidate) is null) return candidate;
        }
    }

    private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static bool Eq(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private sealed record AppRampItem(string AppId, double From, double To, bool MuteAtEnd);

    private sealed record DeviceRampItem(string Uid, double From, double To, bool MuteAtEnd);

    private sealed class Ramp
    {
        public Ramp(DateTimeOffset startedAt, TimeSpan duration)
        {
            StartedAt = startedAt;
            Duration = duration;
        }

        public DateTimeOffset StartedAt { get; }
        public TimeSpan Duration { get; }
        public List<AppRampItem> Apps { get; } = new();
        public List<DeviceRampItem> Devices { get; } = new();
    }
}
