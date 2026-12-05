// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;

namespace FineTune.Services;

/// <summary>Apps: sessions → AudioApp models, per-app state persistence and engine pushes, pin / ignore.</summary>
public sealed partial class AudioEngineCoordinator
{
    private readonly Dictionary<string, AudioApp> _apps = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, AudioSessionInfo>> _sessions = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Finds a known app (active, pinned or ignored) by id, case-insensitively.</summary>
    public AudioApp? GetApp(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return null;
        return _apps.TryGetValue(appId.Trim(), out var app) ? app : _apps.TryGetValue(AppIdentity.Normalize(appId), out app) ? app : null;
    }

    // ------------------------------------------------------------------ IAppVolumeController

    public IReadOnlyCollection<string> KnownAppIds
    {
        get
        {
            var ids = new HashSet<string>(_apps.Keys, StringComparer.OrdinalIgnoreCase);
            var s = _settings.Data;
            foreach (var k in s.AppVolumes.Keys) ids.Add(k);
            foreach (var k in s.AppMutes.Keys) ids.Add(k);
            foreach (var k in s.PinnedApps) ids.Add(k);
            return ids;
        }
    }

    public string ResolveAppId(string requested)
    {
        if (string.IsNullOrWhiteSpace(requested)) return string.Empty;
        string trimmed = requested.Trim();
        var known = KnownAppIds;

        string? exact = known.FirstOrDefault(k => Eq(k, trimmed));
        if (exact is not null) return CanonicalKnownId(exact);

        string normalized = AppIdentity.Normalize(trimmed);
        exact = known.FirstOrDefault(k => Eq(k, normalized));
        if (exact is not null) return CanonicalKnownId(exact);

        if (!AppIdentity.IsAumid(normalized) && !normalized.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            string withExe = normalized + ".exe";
            exact = known.FirstOrDefault(k => Eq(k, withExe));
            if (exact is not null) return CanonicalKnownId(exact);
        }

        var byName = _apps.Values.FirstOrDefault(a => Eq(a.DisplayName, trimmed));
        if (byName is not null) return byName.AppId;

        var s = _settings.Data;
        foreach (var info in s.PinnedAppInfo.Concat(s.IgnoredAppInfo))
        {
            if (Eq(info.Value.DisplayName, trimmed)) return info.Key;
        }

        // Unknown (inactive, never seen) app: pre-configure it; bare names get ".exe".
        if (!AppIdentity.IsAumid(normalized) && !normalized.Contains('.')) normalized += ".exe";
        return normalized;
    }

    private string CanonicalKnownId(string id) => _apps.TryGetValue(id, out var app) ? app.AppId : id;

    public VolumeState GetAppVolumeState(string appId)
    {
        string id = ResolveAppId(appId);
        if (_apps.TryGetValue(id, out var app)) return app.VolumeState;
        var s = _settings.Data;
        double v = s.AppVolumes.TryGetValue(id, out var vol) ? vol : s.AppSettings.DefaultNewAppVolume;
        bool m = s.AppMutes.TryGetValue(id, out var muted) && muted;
        return new VolumeState(v, m);
    }

    public bool TrySetAppOutputDevice(string appId, string deviceUidOrName)
    {
        string key = (deviceUidOrName ?? string.Empty).Trim();
        if (key.Length == 0 || Eq(key, "default") || Eq(key, "system"))
        {
            SetAppOutputDevice(appId, null);
            return true;
        }
        var device = FindDevice(DataFlow.Render, key) ?? OutputDevices.FirstOrDefault(d => Eq(d.Name, key));
        if (device is null) return false;
        SetAppOutputDevice(appId, device.Uid);
        return true;
    }

    // ------------------------------------------------------------------ per-app setters

    /// <summary>Sets the slider (0..1). Works for active and inactive / not-yet-seen apps.</summary>
    public void SetAppVolume(string appId, double sliderVolume)
    {
        string id = ResolveAppId(appId);
        if (id.Length == 0) return;
        double v = VolumeMapping.Clamp01(sliderVolume);
        _settings.Update(s => s.AppVolumes[id] = v);
        if (_apps.TryGetValue(id, out var app))
        {
            app.Volume = v;
            PushAppState(app);
        }
    }

    /// <summary>Mute is persisted with flushSync (critical).</summary>
    public void SetAppMuted(string appId, bool muted)
    {
        string id = ResolveAppId(appId);
        if (id.Length == 0) return;
        _settings.Update(s => s.AppMutes[id] = muted, flushImmediately: muted);
        if (_apps.TryGetValue(id, out var app))
        {
            app.IsMuted = muted;
            PushAppState(app);
        }
    }

    public void ToggleAppMute(string appId) => SetAppMuted(appId, !GetAppVolumeState(appId).Muted);

    /// <summary>Popup ←/→ on an app row (Shift = 2× step) with auto-unmute / auto-mute.</summary>
    public void StepAppVolume(string appId, int direction, bool largeStep = false)
    {
        if (direction == 0) return;
        double step = VolumeStep * (largeStep ? 2.0 : 1.0);
        var before = GetAppVolumeState(appId);
        ApplyAppVolumeState(appId, before, before.Stepped(direction, step));
    }

    public void SetAppBoost(string appId, BoostLevel boost)
    {
        string id = ResolveAppId(appId);
        if (id.Length == 0) return;
        var b = boost.Normalize();
        _settings.Update(s =>
        {
            if (b == BoostLevel.X1) s.AppBoosts.Remove(id);
            else s.AppBoosts[id] = b;
        });
        if (_apps.TryGetValue(id, out var app))
        {
            app.Boost = b;
            PushAppState(app);
        }
    }

    /// <summary>BoostChevrons: 1x → 2x → 3x → 4x → 1x. Returns the new level.</summary>
    public BoostLevel CycleAppBoost(string appId)
    {
        string id = ResolveAppId(appId);
        var current = _apps.TryGetValue(id, out var app)
            ? app.Boost
            : (_settings.Data.AppBoosts.TryGetValue(id, out var b) ? b : BoostLevel.X1);
        var next = current.Next();
        SetAppBoost(id, next);
        return next;
    }

    public void SetAppEQ(string appId, EQSettings eq)
    {
        string id = ResolveAppId(appId);
        if (id.Length == 0 || eq is null) return;
        var normalized = eq.Normalized();
        _settings.Update(s => s.AppEQSettings[id] = normalized.Clone());
        if (_apps.TryGetValue(id, out var app))
        {
            app.EQ = normalized;
            PushAppState(app);
        }
    }

    public EQSettings GetAppEQ(string appId)
    {
        string id = ResolveAppId(appId);
        if (_apps.TryGetValue(id, out var app)) return app.EQ;
        return _settings.Data.AppEQSettings.TryGetValue(id, out var eq) ? eq.Clone() : EQSettings.Flat;
    }

    public void SetAppEQEnabled(string appId, bool enabled) => SetAppEQ(appId, GetAppEQ(appId).WithEnabled(enabled));

    /// <summary>Band slider drag (band 0..9, gain clamped to ±12 dB).</summary>
    public void SetAppEQBand(string appId, int band, float gainDb) => SetAppEQ(appId, GetAppEQ(appId).WithBand(band, gainDb));

    /// <summary>Applies a built-in preset (EQ is enabled).</summary>
    public void ApplyEQPreset(string appId, EQPreset preset) => SetAppEQ(appId, preset.ToSettings(enabled: true));

    public void ApplyUserEQPreset(string appId, UserEQPreset preset) => SetAppEQ(appId, preset.ToSettings(enabled: true));

    /// <summary>Single mode: null = "System Audio (Follows Windows default)", otherwise an explicit output uid.</summary>
    public void SetAppOutputDevice(string appId, string? deviceUid)
    {
        string id = ResolveAppId(appId);
        if (id.Length == 0) return;
        string? uid = deviceUid is null ? null : (FindDevice(DataFlow.Render, deviceUid)?.Uid ?? deviceUid);
        _settings.Update(s =>
        {
            if (uid is null) s.AppDeviceRouting.Remove(id);
            else s.AppDeviceRouting[id] = uid;
            s.AppDeviceSelectionMode[id] = DeviceSelectionMode.Single;
        });
        if (_apps.TryGetValue(id, out var app))
        {
            app.RoutedDeviceUid = uid;
            app.SelectionMode = DeviceSelectionMode.Single;
            UpdateRoutingSubtitle(app);
            PushAppState(app);
        }
    }

    /// <summary>DevicePicker segmented control (Single / Multi). Entering Multi seeds the set with the current device.</summary>
    public void SetAppDeviceSelectionMode(string appId, DeviceSelectionMode mode)
    {
        string id = ResolveAppId(appId);
        if (id.Length == 0) return;
        var s0 = _settings.Data;
        string? seed = s0.AppDeviceRouting.TryGetValue(id, out var r) ? r : _outputState.ConfirmedDefault;
        _settings.Update(s =>
        {
            s.AppDeviceSelectionMode[id] = mode;
            if (mode == DeviceSelectionMode.Multi)
            {
                if (!s.AppSelectedDeviceUIDs.TryGetValue(id, out var list) || list.Count == 0)
                {
                    s.AppSelectedDeviceUIDs[id] = seed is null ? new List<string>() : new List<string> { seed };
                }
            }
        });
        if (_apps.TryGetValue(id, out var app))
        {
            app.SelectionMode = mode;
            app.SelectedDeviceUids = _settings.Data.AppSelectedDeviceUIDs.TryGetValue(id, out var sel) ? sel.ToArray() : Array.Empty<string>();
            UpdateRoutingSubtitle(app);
            PushAppState(app);
        }
    }

    /// <summary>Multi mode checkbox (max 8 devices).</summary>
    public bool SetAppMultiDeviceSelected(string appId, string deviceUid, bool selected)
    {
        string id = ResolveAppId(appId);
        if (id.Length == 0 || string.IsNullOrWhiteSpace(deviceUid)) return false;
        string uid = FindDevice(DataFlow.Render, deviceUid)?.Uid ?? deviceUid;
        var current = _settings.Data.AppSelectedDeviceUIDs.TryGetValue(id, out var existing) ? existing.ToList() : new List<string>();
        bool has = current.Any(x => Eq(x, uid));
        if (selected == has) return true;
        if (selected && current.Count >= AppAudioState.MaxMultiDevices) return false;
        if (selected) current.Add(uid);
        else current.RemoveAll(x => Eq(x, uid));
        return SetAppSelectedDevices(id, current);
    }

    /// <summary>Replaces the Multi-mode device set (max 8; switches the app to Multi mode).</summary>
    public bool SetAppSelectedDevices(string appId, IEnumerable<string> deviceUids)
    {
        string id = ResolveAppId(appId);
        if (id.Length == 0) return false;
        var list = new List<string>();
        foreach (var u in deviceUids)
        {
            if (string.IsNullOrWhiteSpace(u)) continue;
            string uid = FindDevice(DataFlow.Render, u)?.Uid ?? u;
            if (!list.Any(x => Eq(x, uid))) list.Add(uid);
        }
        if (list.Count > AppAudioState.MaxMultiDevices) return false;
        _settings.Update(s =>
        {
            s.AppSelectedDeviceUIDs[id] = list;
            s.AppDeviceSelectionMode[id] = DeviceSelectionMode.Multi;
        });
        if (_apps.TryGetValue(id, out var app))
        {
            app.SelectionMode = DeviceSelectionMode.Multi;
            app.SelectedDeviceUids = list.ToArray();
            UpdateRoutingSubtitle(app);
            PushAppState(app);
        }
        return true;
    }

    /// <summary>Edit Mode pin toggle. Pinned apps stay listed (and configurable) while not running.</summary>
    public void SetAppPinned(string appId, bool pinned)
    {
        string id = ResolveAppId(appId);
        if (id.Length == 0) return;
        _apps.TryGetValue(id, out var app);
        var info = new PinnedAppInfo
        {
            PersistenceIdentifier = id,
            DisplayName = app?.DisplayName ?? AppIdentity.DisplayNameFromId(id),
            ExePath = app?.ExePath,
        };
        _settings.Update(s =>
        {
            s.PinnedApps.RemoveAll(x => Eq(x, id));
            s.PinnedAppInfo.Remove(id);
            if (pinned)
            {
                s.PinnedApps.Add(id);
                s.PinnedAppInfo[id] = info;
            }
        });
        if (app is not null)
        {
            app.IsPinned = pinned;
            if (!pinned && !app.IsActive && !app.IsIgnored) RemoveAppModel(app);
        }
        else if (pinned)
        {
            var created = GetOrCreateApp(id, info.DisplayName, null);
            created.IsPinned = true;
        }
        SortApps();
    }

    /// <summary>Edit Mode ignore toggle: ignored apps get their tap torn down + routing restored.</summary>
    public void SetAppIgnored(string appId, bool ignored)
    {
        string id = ResolveAppId(appId);
        if (id.Length == 0) return;
        _apps.TryGetValue(id, out var app);
        var info = new PinnedAppInfo
        {
            PersistenceIdentifier = id,
            DisplayName = app?.DisplayName ?? AppIdentity.DisplayNameFromId(id),
            ExePath = app?.ExePath,
        };
        _settings.Update(s =>
        {
            s.IgnoredApps.RemoveAll(x => Eq(x, id));
            s.IgnoredAppInfo.Remove(id);
            if (ignored)
            {
                s.IgnoredApps.Add(id);
                s.IgnoredAppInfo[id] = info;
            }
        });
        ReportFailure("SetAppIgnored", _engine.SetAppIgnored(app?.AppId ?? id, ignored));
        if (app is not null)
        {
            app.IsIgnored = ignored;
            if (!ignored)
            {
                if (app.IsActive)
                {
                    EnsureInitialVolume(app);
                    PushAppState(app);
                }
                else if (!app.IsPinned)
                {
                    RemoveAppModel(app);
                }
            }
            else
            {
                app.PeakLevel = 0;
            }
        }
        else if (ignored)
        {
            GetOrCreateApp(id, info.DisplayName, null).IsIgnored = true;
        }
        SortApps();
    }

    /// <summary>finetune://reset?app=… — 100 % and unmuted.</summary>
    public void ResetApp(string appId)
    {
        SetAppVolume(appId, 1.0);
        SetAppMuted(appId, false);
    }

    /// <summary>finetune://reset — every known app to 100 % and unmuted.</summary>
    public void ResetAllApps()
    {
        foreach (var id in KnownAppIds.ToList()) ResetApp(id);
    }

    // ------------------------------------------------------------------ sessions

    private void HandleSessionEvent(SessionChangedEventArgs e)
    {
        var info = e.Session;
        if (info.IsSystemSounds)
        {
            if (e.Kind is SessionEventKind.VolumeChanged or SessionEventKind.Added) RefreshAlertVolume();
            return;
        }
        switch (e.Kind)
        {
            case SessionEventKind.Added:
                AddOrUpdateSession(info, push: true);
                break;
            case SessionEventKind.Removed:
                RemoveSession(info);
                break;
            case SessionEventKind.VolumeChanged:
                if (HasSession(info)) UpdateSessionOnly(info);
                OnExternalSessionVolume(info);
                break;
            case SessionEventKind.StateChanged:
                if (HasSession(info)) UpdateSessionOnly(info);
                else AddOrUpdateSession(info, push: true);
                break;
        }
    }

    private bool HasSession(AudioSessionInfo info)
    {
        string id = AppIdentity.Normalize(info.AppId);
        return _sessions.TryGetValue(id, out var map) && map.ContainsKey(info.SessionKey);
    }

    private void UpdateSessionOnly(AudioSessionInfo info)
    {
        string id = AppIdentity.Normalize(info.AppId);
        if (!_sessions.TryGetValue(id, out var map)) return;
        map[info.SessionKey] = info;
        if (_apps.TryGetValue(id, out var app)) UpdateAppFromSessions(app, map);
    }

    private void AddOrUpdateSession(AudioSessionInfo info, bool push)
    {
        if (info.IsSystemSounds) return;
        string id = AppIdentity.Normalize(info.AppId);
        if (id.Length == 0) return;
        if (!_sessions.TryGetValue(id, out var map))
        {
            map = new Dictionary<string, AudioSessionInfo>(StringComparer.OrdinalIgnoreCase);
            _sessions[id] = map;
        }
        map[info.SessionKey] = info;

        var app = GetOrCreateApp(id, info.DisplayName, info.ExePath);
        bool wasActive = app.IsActive;
        UpdateAppFromSessions(app, map);

        if (app.IsIgnored)
        {
            if (!wasActive) ReportFailure("SetAppIgnored", _engine.SetAppIgnored(app.AppId, true));
        }
        else if (!wasActive)
        {
            EnsureInitialVolume(app);
            if (push) PushAppState(app);
        }
        UpdateRoutingSubtitle(app);
        if (_started) SortApps();
    }

    private void RemoveSession(AudioSessionInfo info)
    {
        string id = AppIdentity.Normalize(info.AppId);
        if (!_sessions.TryGetValue(id, out var map)) return;
        map.Remove(info.SessionKey);
        if (!_apps.TryGetValue(id, out var app)) return;
        if (map.Count > 0)
        {
            UpdateAppFromSessions(app, map);
            return;
        }
        _sessions.Remove(id);
        app.IsActive = false;
        app.IsAudible = false;
        app.ProcessIds = Array.Empty<uint>();
        app.PrimaryProcessId = 0;
        app.PeakLevel = 0;
        if (!app.IsPinned && !app.IsIgnored) RemoveAppModel(app);
        else SortApps();
    }

    /// <summary>Tier B only: Windows Volume Mixer changes flow back into the slider (gain → slider) and mute.</summary>
    private void OnExternalSessionVolume(AudioSessionInfo info)
    {
        if (_tier == EngineTier.FullDsp) return; // taps keep sessions at 1.0 in Tier A
        string id = AppIdentity.Normalize(info.AppId);
        if (!_apps.TryGetValue(id, out var app) || app.IsIgnored) return;

        if (app.Boost == BoostLevel.X1)
        {
            double slider = VolumeMapping.GainToSlider(info.Volume);
            if (Math.Abs(slider - app.Volume) > 0.01)
            {
                app.Volume = slider;
                _settings.Update(s => s.AppVolumes[app.AppId] = slider);
            }
        }
        if (info.Muted != app.IsMuted)
        {
            bool muted = info.Muted;
            app.IsMuted = muted;
            _settings.Update(s => s.AppMutes[app.AppId] = muted, flushImmediately: muted);
        }
    }

    private void UpdateAppFromSessions(AudioApp app, Dictionary<string, AudioSessionInfo> map)
    {
        var sessions = map.Values.ToList();
        app.IsActive = sessions.Count > 0;
        app.IsAudible = sessions.Any(s => s.IsActive);
        var pids = sessions.Select(s => s.ProcessId).Where(p => p != 0).Distinct().ToArray();
        if (!app.ProcessIds.SequenceEqual(pids)) app.ProcessIds = pids;
        app.PrimaryProcessId = pids.Length > 0 ? pids[0] : 0;

        var named = sessions.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.DisplayName));
        if (named is not null && !Eq(app.DisplayName, named.DisplayName)) app.DisplayName = named.DisplayName;
        var withPath = sessions.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.ExePath));
        if (withPath is not null && app.ExePath != withPath.ExePath) app.ExePath = withPath.ExePath;

        RefreshStoredAppInfo(app);
    }

    /// <summary>Keeps pinnedAppInfo / ignoredAppInfo display data fresh while the app runs.</summary>
    private void RefreshStoredAppInfo(AudioApp app)
    {
        var s = _settings.Data;
        string id = app.AppId;
        bool pinnedStale = app.IsPinned && (!s.PinnedAppInfo.TryGetValue(id, out var p) || p.DisplayName != app.DisplayName || p.ExePath != app.ExePath);
        bool ignoredStale = app.IsIgnored && (!s.IgnoredAppInfo.TryGetValue(id, out var ig) || ig.DisplayName != app.DisplayName || ig.ExePath != app.ExePath);
        if (!pinnedStale && !ignoredStale) return;
        var info = new PinnedAppInfo { PersistenceIdentifier = id, DisplayName = app.DisplayName, ExePath = app.ExePath };
        _settings.Update(st =>
        {
            if (pinnedStale) st.PinnedAppInfo[id] = info.Clone();
            if (ignoredStale) st.IgnoredAppInfo[id] = info.Clone();
        });
    }

    private AudioApp GetOrCreateApp(string id, string? displayName, string? exePath)
    {
        if (_apps.TryGetValue(id, out var existing)) return existing;
        var s = _settings.Data;
        string? name = !string.IsNullOrWhiteSpace(displayName)
            ? displayName
            : (s.PinnedAppInfo.TryGetValue(id, out var pi) ? pi.DisplayName : s.IgnoredAppInfo.TryGetValue(id, out var ii) ? ii.DisplayName : null);
        string? path = exePath
            ?? (s.PinnedAppInfo.TryGetValue(id, out var pp) ? pp.ExePath : s.IgnoredAppInfo.TryGetValue(id, out var ip) ? ip.ExePath : null);
        var app = new AudioApp(id, name) { ExePath = path };
        LoadAppStateFromSettings(app);
        _apps[id] = app;
        Apps.Add(app);
        return app;
    }

    private void RemoveAppModel(AudioApp app)
    {
        _apps.Remove(app.AppId);
        Apps.Remove(app);
    }

    private void LoadAppStateFromSettings(AudioApp app)
    {
        var s = _settings.Data;
        string id = app.AppId;
        app.Volume = s.AppVolumes.TryGetValue(id, out var v) ? v : s.AppSettings.DefaultNewAppVolume;
        app.IsMuted = s.AppMutes.TryGetValue(id, out var m) && m;
        app.Boost = s.AppBoosts.TryGetValue(id, out var b) ? b : BoostLevel.X1;
        app.EQ = s.AppEQSettings.TryGetValue(id, out var eq) ? eq.Clone() : EQSettings.Flat;
        app.SelectionMode = s.AppDeviceSelectionMode.TryGetValue(id, out var mode) ? mode : DeviceSelectionMode.Single;
        app.RoutedDeviceUid = s.AppDeviceRouting.TryGetValue(id, out var r) ? r : null;
        app.SelectedDeviceUids = s.AppSelectedDeviceUIDs.TryGetValue(id, out var list) ? list.ToArray() : Array.Empty<string>();
        app.IsPinned = s.PinnedApps.Any(x => Eq(x, id));
        app.IsIgnored = s.IgnoredApps.Any(x => Eq(x, id));
        UpdateRoutingSubtitle(app);
    }

    /// <summary>First sighting of an app: persist defaultNewAppVolume so the value is stable.</summary>
    private void EnsureInitialVolume(AudioApp app)
    {
        string id = app.AppId;
        if (_settings.Data.AppVolumes.ContainsKey(id)) return;
        double v = _settings.AppSettings.DefaultNewAppVolume;
        _settings.Update(s => s.AppVolumes[id] = v);
        app.Volume = v;
    }

    private void AddPersistedInactiveApps()
    {
        var s = _settings.Data;
        foreach (var id in s.PinnedApps.ToList())
        {
            var app = GetOrCreateApp(id, null, null);
            app.IsPinned = true;
        }
        foreach (var id in s.IgnoredApps.ToList())
        {
            var app = GetOrCreateApp(id, null, null);
            app.IsIgnored = true;
        }
    }

    /// <summary>Builds the engine state from the model, resolving routing against connected devices
    /// (a disconnected explicit device ⇒ temporarily follows the default; restored on reconnect).</summary>
    public AppAudioState BuildAppState(AudioApp app)
    {
        var mode = app.SelectionMode;
        bool followsDefault = true;
        string? deviceUid = null;
        IReadOnlyList<string> multi = Array.Empty<string>();

        if (mode == DeviceSelectionMode.Multi)
        {
            var alive = app.SelectedDeviceUids
                .Select(u => FindDevice(DataFlow.Render, u)?.Uid)
                .Where(u => u is not null)
                .Select(u => u!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(AppAudioState.MaxMultiDevices)
                .ToArray();
            if (alive.Length > 0)
            {
                multi = alive;
                followsDefault = false;
            }
            else
            {
                mode = DeviceSelectionMode.Single;
            }
        }
        else
        {
            var routed = FindDevice(DataFlow.Render, app.RoutedDeviceUid);
            if (routed is not null)
            {
                followsDefault = false;
                deviceUid = routed.Uid;
            }
        }

        return new AppAudioState
        {
            AppId = app.AppId,
            SliderVolume = app.Volume,
            Muted = app.IsMuted,
            Boost = app.Boost,
            RoutingMode = mode,
            FollowsDefault = followsDefault,
            DeviceUid = deviceUid,
            MultiDeviceUids = multi,
            EQ = app.EQ.Normalized(),
        };
    }

    private void PushAppState(AudioApp app)
    {
        if (!app.IsActive || app.IsIgnored) return;
        ReportFailure("SetAppState", _engine.SetAppState(BuildAppState(app)));
    }

    private void RepushAppsReferencing(string deviceUid)
    {
        foreach (var app in _apps.Values)
        {
            if (!app.IsActive || app.IsIgnored) continue;
            bool references = Eq(app.RoutedDeviceUid, deviceUid) || app.SelectedDeviceUids.Any(u => Eq(u, deviceUid));
            if (references) PushAppState(app);
        }
    }

    private int CountAffectedApps(string deviceUid, bool deviceWasDefault)
    {
        int count = 0;
        foreach (var app in _apps.Values)
        {
            if (!app.IsActive || app.IsIgnored) continue;
            var st = BuildAppState(app);
            bool affected = st.FollowsDefault
                ? deviceWasDefault
                : st.RoutingMode == DeviceSelectionMode.Multi
                    ? st.MultiDeviceUids.Any(u => Eq(u, deviceUid))
                    : Eq(st.DeviceUid, deviceUid);
            if (affected) count++;
        }
        return count;
    }

    private void RefreshRoutingSubtitles()
    {
        foreach (var app in _apps.Values) UpdateRoutingSubtitle(app);
    }

    private void UpdateRoutingSubtitle(AudioApp app)
    {
        string? subtitle = null;
        if (app.SelectionMode == DeviceSelectionMode.Multi)
        {
            int n = app.SelectedDeviceUids.Count;
            if (n == 1)
            {
                subtitle = FindDevice(DataFlow.Render, app.SelectedDeviceUids[0])?.Name ?? "Disconnected device";
            }
            else if (n > 1)
            {
                subtitle = $"{n} devices";
            }
        }
        else if (app.RoutedDeviceUid is not null)
        {
            var d = FindDevice(DataFlow.Render, app.RoutedDeviceUid);
            subtitle = d is not null ? d.Name : "Disconnected device · using default";
        }
        app.RoutingSubtitle = subtitle;
    }

    private void SortApps()
    {
        SortInPlace(Apps, Comparer<AudioApp>.Create((a, b) =>
        {
            int ga = AppGroup(a), gb = AppGroup(b);
            if (ga != gb) return ga.CompareTo(gb);
            int c = string.Compare(a.DisplayName, b.DisplayName, StringComparison.CurrentCultureIgnoreCase);
            return c != 0 ? c : string.Compare(a.AppId, b.AppId, StringComparison.OrdinalIgnoreCase);
        }));
    }

    private static int AppGroup(AudioApp a) => a.IsIgnored ? 2 : a.IsActive ? 0 : 1;

    private void ApplyAppVolumeState(string appId, VolumeState before, VolumeState after)
    {
        if (Math.Abs(after.Volume - before.Volume) > 1e-9) SetAppVolume(appId, after.Volume);
        if (after.Muted != before.Muted) SetAppMuted(appId, after.Muted);
    }
}
