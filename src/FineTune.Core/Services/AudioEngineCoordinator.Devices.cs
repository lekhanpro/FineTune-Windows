// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.ObjectModel;
using FineTune.Models;

namespace FineTune.Services;

/// <summary>Devices: enumeration, priority auto-switch, fallback, input lock, device volume, AutoEQ.</summary>
public sealed partial class AudioEngineCoordinator
{
    private sealed class FlowState
    {
        public FlowState(DataFlow flow) => Flow = flow;

        public DataFlow Flow { get; }
        public string? ConfirmedDefault;
        public string? PreviousConfirmed;
        public DateTimeOffset ConfirmedAt = DateTimeOffset.MinValue;
        public PendingAutoSwitch? Pending;
        public IDisposable? PendingTimer;
        public DateTimeOffset LastTopologyChange = DateTimeOffset.MinValue;
    }

    private sealed class DdcWriteState
    {
        public DateTimeOffset LastWrite = DateTimeOffset.MinValue;
        public double? PendingValue;
        public IDisposable? Timer;
    }

    private readonly FlowState _outputState = new(DataFlow.Render);
    private readonly FlowState _inputState = new(DataFlow.Capture);
    private readonly Dictionary<string, DdcWriteState> _ddcWrites = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _autoEqGeneration = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The active pending auto-switch for a flow, if any (diagnostics / tests).</summary>
    public PendingAutoSwitch? GetPendingAutoSwitch(DataFlow flow)
    {
        var p = State(flow).Pending;
        return p is not null && p.IsActive(_clock.UtcNow) ? p : null;
    }

    public ObservableCollection<AudioDevice> Devices(DataFlow flow) => flow == DataFlow.Render ? OutputDevices : InputDevices;

    public AudioDevice? FindDevice(string? uid)
        => FindDevice(DataFlow.Render, uid) ?? FindDevice(DataFlow.Capture, uid);

    public AudioDevice? FindDevice(DataFlow flow, string? uid)
    {
        if (string.IsNullOrEmpty(uid)) return null;
        foreach (var d in Devices(flow))
        {
            if (Eq(d.Uid, uid)) return d;
        }
        return null;
    }

    /// <summary>Devices shown in Normal Mode: non-hidden + the default (always visible), priority order.</summary>
    public IReadOnlyList<AudioDevice> GetVisibleDevices(DataFlow flow)
    {
        string? def = State(flow).ConfirmedDefault;
        return Devices(flow).Where(d => !d.IsHidden || Eq(d.Uid, def)).ToList();
    }

    /// <summary>Active input lock target (settings.lockedInputDeviceUID).</summary>
    public string? LockedInputDeviceUid => _settings.Data.LockedInputDeviceUID;

    /// <summary>User's explicit input choice (settings.preferredInputDeviceUID).</summary>
    public string? PreferredInputDeviceUid => _settings.Data.PreferredInputDeviceUID;

    // ------------------------------------------------------------------ user actions

    /// <summary>User picked a default device (popup row click / Enter). Input choices also become the lock.</summary>
    public EngineResult SetDefaultDevice(string uid, DataFlow flow)
    {
        var device = FindDevice(flow, uid);
        if (device is null) return EngineResult.NotFound;
        var fs = State(flow);
        if (fs.Pending is not null && Eq(fs.Pending.DeviceUid, device.Uid)) ClearPending(fs);
        var r = RequestDefault(flow, device.Uid, automatic: false);
        if (r.IsSuccess() && flow == DataFlow.Capture)
        {
            string chosen = device.Uid;
            _settings.Update(s =>
            {
                s.PreferredInputDeviceUID = chosen;
                s.LockedInputDeviceUID = chosen;
            });
        }
        return r;
    }

    /// <summary>Hide / unhide (Eye toggle). The default device cannot be hidden.</summary>
    public bool SetDeviceHidden(string uid, bool hidden)
    {
        var device = FindDevice(uid);
        if (device is null) return false;
        if (hidden && (device.IsDefault || Eq(State(device.Flow).ConfirmedDefault, device.Uid))) return false;
        var flow = device.Flow;
        string id = device.Uid;
        _settings.Update(s =>
        {
            var list = s.HiddenList(flow);
            list.RemoveAll(x => Eq(x, id));
            if (hidden) list.Add(id);
        });
        device.IsHidden = hidden;
        return true;
    }

    /// <summary>DeviceIconPicker: glyph name, or null to restore the automatic icon.</summary>
    public void SetDeviceIconOverride(string uid, string? glyph)
    {
        var device = FindDevice(uid);
        string id = device?.Uid ?? uid;
        string? value = string.IsNullOrWhiteSpace(glyph) ? null : glyph;
        _settings.Update(s =>
        {
            if (value is null) s.DeviceIconOverrides.Remove(id);
            else s.DeviceIconOverrides[id] = value;
        });
        if (device is not null) device.IconOverride = value;
    }

    /// <summary>Moves a device to <paramref name="newIndex"/> within the list of currently connected devices
    /// (0-based, as displayed). Disconnected devices keep their slots in the persisted priority list.</summary>
    public void MoveDevicePriority(DataFlow flow, string uid, int newIndex)
    {
        var order = Devices(flow).Select(d => d.Uid).ToList();
        int old = order.FindIndex(x => Eq(x, uid));
        if (old < 0) return;
        string id = order[old];
        order.RemoveAt(old);
        newIndex = Math.Clamp(newIndex, 0, order.Count);
        order.Insert(newIndex, id);
        SetDevicePriorityOrder(flow, order);
    }

    /// <summary>Sets the relative order of connected devices (drag-and-drop result).</summary>
    public void SetDevicePriorityOrder(DataFlow flow, IReadOnlyList<string> connectedOrder)
    {
        var alive = new HashSet<string>(Devices(flow).Select(d => d.Uid), StringComparer.OrdinalIgnoreCase);
        var wanted = new List<string>();
        foreach (var u in connectedOrder)
        {
            var d = FindDevice(flow, u);
            if (d is not null && !wanted.Any(x => Eq(x, d.Uid))) wanted.Add(d.Uid);
        }
        foreach (var d in Devices(flow))
        {
            if (!wanted.Any(x => Eq(x, d.Uid))) wanted.Add(d.Uid);
        }

        _settings.Update(s =>
        {
            var list = s.PriorityList(flow);
            foreach (var uidAlive in wanted)
            {
                if (!list.Any(x => Eq(x, uidAlive))) list.Add(uidAlive);
            }
            int next = 0;
            for (int i = 0; i < list.Count && next < wanted.Count; i++)
            {
                if (alive.Contains(list[i])) list[i] = wanted[next++];
            }
        });
        SortDevices(flow);
    }

    /// <summary>Sets a device volume 0..1 (tier-aware; DDC writes are rate limited to one per 80 ms).</summary>
    public void SetDeviceVolume(string uid, double volume)
    {
        var device = FindDevice(uid);
        if (device is null) return;
        double v = VolumeMapping.Clamp01(volume);
        device.Volume = v;
        string id = device.Uid;
        switch (device.EffectiveVolumeTier)
        {
            case VolumeTier.Ddc:
                WriteDdcVolume(id, v);
                _settings.Update(s => s.DdcVolumes[id] = (int)Math.Round(v * 100.0));
                break;
            case VolumeTier.Software:
                ReportFailure("SetDeviceVolume", _engine.SetDeviceVolume(id, (float)v));
                _settings.Update(s => s.SoftwareDeviceVolumes[id] = v);
                break;
            default:
                ReportFailure("SetDeviceVolume", _engine.SetDeviceVolume(id, (float)v));
                break;
        }
    }

    public void SetDeviceMuted(string uid, bool muted)
    {
        var device = FindDevice(uid);
        if (device is null) return;
        string id = device.Uid;
        var tier = device.EffectiveVolumeTier;

        if (tier == VolumeTier.Ddc)
        {
            if (muted)
            {
                FlushDdcWrite(id);
                int saved = (int)Math.Round(device.Volume * 100.0);
                _settings.Update(s =>
                {
                    s.DdcSavedVolumes[id] = saved;
                    s.DdcMuteStates[id] = true;
                }, flushImmediately: true);
                ReportFailure("SetDeviceMute", _engine.SetDeviceMute(id, true));
                _engine.FlushDdc();
            }
            else
            {
                int saved = _settings.Data.DdcSavedVolumes.TryGetValue(id, out int sv) ? sv : (int)Math.Round(device.Volume * 100.0);
                ReportFailure("SetDeviceMute", _engine.SetDeviceMute(id, false));
                device.Volume = saved / 100.0;
                _settings.Update(s =>
                {
                    s.DdcMuteStates[id] = false;
                    s.DdcVolumes[id] = saved;
                }, flushImmediately: true);
            }
        }
        else if (tier == VolumeTier.Software)
        {
            ReportFailure("SetDeviceMute", _engine.SetDeviceMute(id, muted));
            double current = device.Volume;
            _settings.Update(s =>
            {
                s.SoftwareDeviceMuteStates[id] = muted;
                if (muted) s.SoftwareDeviceSavedVolumes[id] = current;
            }, flushImmediately: muted);
        }
        else
        {
            ReportFailure("SetDeviceMute", _engine.SetDeviceMute(id, muted));
        }
        device.IsMuted = muted;
    }

    public void ToggleDeviceMute(string uid)
    {
        var device = FindDevice(uid);
        if (device is not null) SetDeviceMuted(device.Uid, !device.IsMuted);
    }

    /// <summary>Popup ←/→ on a device row (Shift = 2× step). Applies auto-unmute / auto-mute.</summary>
    public void StepDeviceVolume(string uid, int direction, bool largeStep = false)
    {
        var device = FindDevice(uid);
        if (device is null || direction == 0) return;
        double step = VolumeStep * (largeStep ? 2.0 : 1.0);
        var before = new VolumeState(device.Volume, device.IsMuted);
        ApplyDeviceVolumeState(device, before, before.Stepped(direction, step));
    }

    /// <summary>Device Inspector "Use FineTune's software volume".</summary>
    public void SetDeviceSoftwareVolumeOverride(string uid, bool useSoftware)
    {
        var device = FindDevice(uid);
        if (device is null) return;
        string id = device.Uid;
        _settings.Update(s =>
        {
            if (useSoftware) s.DeviceVolumeTierOverride[id] = VolumeTier.Software;
            else s.DeviceVolumeTierOverride.Remove(id);
        });
        ReportFailure("SetDeviceVolumeTierOverride", _engine.SetDeviceVolumeTierOverride(id, useSoftware ? VolumeTier.Software : null));
        device.HasSoftwareVolumeOverride = useSoftware;
        device.EffectiveVolumeTier = _engine.GetEffectiveVolumeTier(id);
        RestorePersistedVolume(device);
    }

    public EngineResult SetDeviceSampleRate(string uid, uint sampleRate)
    {
        var device = FindDevice(uid);
        if (device is null) return EngineResult.NotFound;
        var r = _engine.SetDeviceSampleRate(device.Uid, sampleRate);
        if (r.IsSuccess()) device.SampleRate = sampleRate;
        ReportFailure("SetDeviceSampleRate", r);
        return r;
    }

    // ------------------------------------------------------------------ AutoEQ

    public bool AutoEQPreampEnabled => _settings.Data.AutoEQPreampEnabled;

    /// <summary>Selects an AutoEQ profile for an output device (null = "No correction").</summary>
    public Task SetDeviceAutoEQProfileAsync(string uid, AutoEQCatalogEntry? entry)
    {
        var device = FindDevice(DataFlow.Render, uid);
        string id = device?.Uid ?? uid;
        if (entry is null)
        {
            _settings.Update(s => s.DeviceAutoEQ.Remove(id));
            if (device is not null)
            {
                device.AutoEQProfileId = null;
                device.AutoEQProfileName = null;
                device.AutoEQSource = null;
                device.AutoEQEnabled = false;
            }
        }
        else
        {
            var setting = new DeviceAutoEQSetting { ProfileId = entry.Id, ProfileName = entry.Name, Source = entry.Source, Enabled = true };
            _settings.Update(s => s.DeviceAutoEQ[id] = setting);
            if (device is not null)
            {
                device.AutoEQProfileId = entry.Id;
                device.AutoEQProfileName = entry.Name;
                device.AutoEQSource = entry.Source;
                device.AutoEQEnabled = true;
            }
        }
        return ApplyDeviceAutoEQAsync(id);
    }

    /// <summary>"Correction" toggle in the AutoEQ popover.</summary>
    public Task SetDeviceAutoEQEnabledAsync(string uid, bool enabled)
    {
        var device = FindDevice(DataFlow.Render, uid);
        string id = device?.Uid ?? uid;
        if (!_settings.Data.DeviceAutoEQ.ContainsKey(id)) return Task.CompletedTask;
        _settings.Update(s =>
        {
            if (s.DeviceAutoEQ.TryGetValue(id, out var setting)) setting.Enabled = enabled;
        });
        if (device is not null) device.AutoEQEnabled = enabled;
        return ApplyDeviceAutoEQAsync(id);
    }

    /// <summary>"Preamp" toggle (global autoEQPreampEnabled).</summary>
    public Task SetAutoEQPreampEnabledAsync(bool enabled)
    {
        _settings.Update(s => s.AutoEQPreampEnabled = enabled);
        OnPropertyChanged(nameof(AutoEQPreampEnabled));
        return Task.WhenAll(OutputDevices.Select(d => ApplyDeviceAutoEQAsync(d.Uid)).ToList());
    }

    /// <summary>Resolves the device's persisted profile (via IAutoEQProfileSource) and pushes it to the engine.
    /// Must be started on the dispatcher thread; completes after the engine call was made.</summary>
    public async Task ApplyDeviceAutoEQAsync(string uid)
    {
        int generation = _autoEqGeneration.TryGetValue(uid, out int g) ? g + 1 : 1;
        _autoEqGeneration[uid] = generation;
        bool preamp = _settings.Data.AutoEQPreampEnabled;

        if (!_settings.Data.DeviceAutoEQ.TryGetValue(uid, out var setting))
        {
            if (FindDevice(DataFlow.Render, uid) is not null)
                ReportFailure("SetDeviceAutoEQ", _engine.SetDeviceAutoEQ(uid, null, false, preamp));
            return;
        }
        if (_autoEQSource is null) return;

        var copy = setting.Clone();
        AutoEQProfile? profile = null;
        try
        {
            profile = await _autoEQSource.GetProfileAsync(copy.ProfileId).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or FormatException or OperationCanceledException or InvalidOperationException)
        {
            string message = ex.Message;
            _dispatcher.Post(() => Diagnostic?.Invoke(this, new EngineLogEventArgs(EngineLogLevel.Warning, $"AutoEQ profile '{copy.ProfileId}' unavailable: {message}")));
        }

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _dispatcher.Post(() =>
        {
            try
            {
                if (_disposed || !_autoEqGeneration.TryGetValue(uid, out int current) || current != generation) return;
                var device = FindDevice(DataFlow.Render, uid);
                if (device is null) return;
                bool pre = _settings.Data.AutoEQPreampEnabled;
                ReportFailure("SetDeviceAutoEQ", _engine.SetDeviceAutoEQ(device.Uid, profile, copy.Enabled && profile is not null, pre));
                if (profile is not null && string.IsNullOrEmpty(device.AutoEQProfileName)) device.AutoEQProfileName = profile.Name;
            }
            finally
            {
                tcs.TrySetResult();
            }
        });
        await tcs.Task.ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ engine events

    private FlowState State(DataFlow flow) => flow == DataFlow.Render ? _outputState : _inputState;

    private void HandleDeviceEvent(DeviceChangedEventArgs e)
    {
        var info = e.Device;
        switch (e.Kind)
        {
            case DeviceEventKind.Added:
            case DeviceEventKind.Removed:
            case DeviceEventKind.StateChanged:
                ReconcileDevices(DataFlow.Render, initial: false);
                ReconcileDevices(DataFlow.Capture, initial: false);
                break;
            case DeviceEventKind.DefaultChanged:
                HandleDefaultChanged(info);
                break;
            case DeviceEventKind.PropertyChanged:
            {
                var d = FindDevice(info.Flow, info.Uid);
                if (d is not null) d.UpdateFrom(info with { IsDefault = d.IsDefault, IsDefaultComms = d.IsDefaultComms });
                break;
            }
            case DeviceEventKind.FormatChanged:
            {
                // A2DP <-> HFP transitions can make drivers switch defaults: counts as a topology change.
                State(info.Flow).LastTopologyChange = _clock.UtcNow;
                var d = FindDevice(info.Flow, info.Uid);
                if (d is not null)
                {
                    d.UpdateFrom(info with { IsDefault = d.IsDefault, IsDefaultComms = d.IsDefaultComms });
                    d.SupportedSampleRates = _engine.GetSupportedSampleRates(d.Uid);
                }
                break;
            }
            case DeviceEventKind.VolumeChanged:
                RefreshDeviceVolume(info.Uid);
                break;
        }
    }

    private void ReconcileDevices(DataFlow flow, bool initial)
    {
        var infos = _engine.EnumerateDevices(flow);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var added = new List<AudioDeviceInfo>();
        foreach (var info in infos)
        {
            if (string.IsNullOrEmpty(info.Uid) || !seen.Add(info.Uid)) continue;
            var existing = FindDevice(flow, info.Uid);
            if (existing is not null) existing.UpdateFrom(info);
            else added.Add(info);
        }
        var removed = Devices(flow).Where(d => !seen.Contains(d.Uid)).ToList();
        foreach (var r in removed) OnDeviceDisconnected(r, initial);
        foreach (var a in added)
        {
            if (FindDevice(flow, a.Uid) is null) OnDeviceConnected(a, initial);
        }
    }

    private void OnDeviceConnected(AudioDeviceInfo info, bool initial)
    {
        var device = new AudioDevice(info.Uid, info.Flow, info.Name);
        device.UpdateFrom(info);
        RegisterPriority(device);
        ApplyPersistedDeviceState(device);
        Devices(info.Flow).Add(device);
        SortDevices(info.Flow);

        if (initial) return;

        State(info.Flow).LastTopologyChange = _clock.UtcNow;

        if (info.Flow == DataFlow.Render)
        {
            EvaluateConnectedOutput(device);
            // Auto-restore: apps routed to this device go back to it with their saved state.
            RepushAppsReferencing(device.Uid);
            RefreshRoutingSubtitles();
            _ = ApplyDeviceAutoEQAsync(device.Uid);
        }
        else
        {
            EvaluateConnectedInput(device);
        }
    }

    private void OnDeviceDisconnected(AudioDevice device, bool initial)
    {
        var flow = device.Flow;
        var fs = State(flow);
        var now = _clock.UtcNow;
        bool wasConfirmed = Eq(fs.ConfirmedDefault, device.Uid);
        bool wasRecentDefault = wasConfirmed || (Eq(fs.PreviousConfirmed, device.Uid) && now - fs.ConfirmedAt <= SettlingWindow);
        int affected = flow == DataFlow.Render && !initial ? CountAffectedApps(device.Uid, wasRecentDefault) : 0;

        Devices(flow).Remove(device);
        CancelDdcWrite(device.Uid);
        if (fs.Pending is not null && Eq(fs.Pending.DeviceUid, device.Uid)) ClearPending(fs);
        SortDevices(flow);

        if (initial)
        {
            if (wasConfirmed) fs.ConfirmedDefault = null;
            return;
        }
        fs.LastTopologyChange = now;

        string? fallback = null;
        if (flow == DataFlow.Capture && _settings.AppSettings.LockInputDevice && Eq(_settings.Data.LockedInputDeviceUID, device.Uid))
        {
            // Locked mic vanished: lock to the built-in mic (or best alive); preferred stays for re-lock.
            fallback = BuiltInMicrophone() ?? BestAliveDevice(DataFlow.Capture);
            string? lockTarget = fallback;
            _settings.Update(s => s.LockedInputDeviceUID = lockTarget);
            if (fallback is not null) RequestDefault(DataFlow.Capture, fallback, automatic: true);
            else if (wasConfirmed) ClearConfirmed(fs);
        }
        else if (wasRecentDefault)
        {
            fallback = BestAliveDevice(flow);
            if (fallback is not null) RequestDefault(flow, fallback, automatic: true);
            else if (wasConfirmed) ClearConfirmed(fs);
        }

        if (flow == DataFlow.Render)
        {
            RepushAppsReferencing(device.Uid);
            RefreshRoutingSubtitles();
            if ((wasRecentDefault || affected > 0) && _settings.AppSettings.ShowDeviceDisconnectAlerts)
            {
                var fb = FindDevice(flow, fallback);
                DeviceDisconnected?.Invoke(this, new DeviceDisconnectedEventArgs(flow, device.Uid, device.Name, fb?.Uid, fb?.Name, affected));
            }
        }
    }

    private void HandleDefaultChanged(AudioDeviceInfo info)
    {
        var flow = info.Flow;
        var fs = State(flow);
        string uid = info.Uid;
        if (string.IsNullOrEmpty(uid)) return;

        // Pure communications-role change: only reflect the flag.
        if (!info.IsDefault && info.IsDefaultComms)
        {
            foreach (var d in Devices(flow)) d.IsDefaultComms = Eq(d.Uid, uid);
            return;
        }

        if (FindDevice(flow, uid) is null)
        {
            // The default notification raced ahead of the Added notification.
            ReconcileDevices(flow, initial: false);
            if (FindDevice(flow, uid) is null) return;
        }

        MarkOsDefault(flow, uid);
        if (Eq(uid, fs.ConfirmedDefault)) return;

        var now = _clock.UtcNow;
        if (_echo.TryMatch(flow, uid, now, out var token))
        {
            Confirm(fs, uid, token?.IsAutomatic ?? true);
            return;
        }

        string? revertTarget = GetRevertTarget(fs);
        if (revertTarget is not null && !Eq(revertTarget, uid) && IsDriverInitiated(fs, uid, revertTarget, now))
        {
            RequestDefault(flow, revertTarget, automatic: true);
            return;
        }

        // Deliberate user change (Windows Settings / Sound control panel): accept it.
        Confirm(fs, uid, automatic: false);
        if (flow == DataFlow.Capture && _settings.AppSettings.LockInputDevice)
        {
            string chosen = FindDevice(flow, uid)?.Uid ?? uid;
            _settings.Update(s =>
            {
                s.PreferredInputDeviceUID = chosen;
                s.LockedInputDeviceUID = chosen;
            });
        }
    }

    private string? GetRevertTarget(FlowState fs)
    {
        if (fs.Flow == DataFlow.Capture && _settings.AppSettings.LockInputDevice)
        {
            var locked = FindDevice(DataFlow.Capture, _settings.Data.LockedInputDeviceUID);
            if (locked is not null) return locked.Uid;
        }
        return FindDevice(fs.Flow, fs.ConfirmedDefault)?.Uid;
    }

    /// <summary>
    /// Driver/OS-initiated switch heuristics:
    ///  (a) the new default is the pending auto-switch device and its grace window (2 s wired / 5 s BT) is open;
    ///  (b) 1.0 s settling: a topology change (add / remove / format) happened ≤ 1.0 s ago and the new default ranks
    ///      below the revert target (input lock: any switch away from the locked mic inside the window).
    /// Anything else is a deliberate user change.
    /// </summary>
    private bool IsDriverInitiated(FlowState fs, string uid, string revertTarget, DateTimeOffset now)
    {
        if (fs.Pending is { } p && Eq(p.DeviceUid, uid) && p.IsActive(now)) return true;
        if (now - fs.LastTopologyChange <= SettlingWindow)
        {
            if (fs.Flow == DataFlow.Capture && _settings.AppSettings.LockInputDevice) return true;
            return Rank(fs.Flow, uid) > Rank(fs.Flow, revertTarget);
        }
        return false;
    }

    private void EvaluateConnectedOutput(AudioDevice device)
    {
        var fs = _outputState;
        var current = FindDevice(DataFlow.Render, fs.ConfirmedDefault);
        bool currentAlive = current is not null && !Eq(current.Uid, device.Uid);
        bool higher = currentAlive && !device.IsHidden && Rank(DataFlow.Render, device.Uid) < Rank(DataFlow.Render, current!.Uid);

        if (!currentAlive || higher)
        {
            if (!Eq(fs.ConfirmedDefault, device.Uid)) RequestDefault(DataFlow.Render, device.Uid, automatic: true);
        }
        else
        {
            StartPending(fs, device);
        }
    }

    private void EvaluateConnectedInput(AudioDevice device)
    {
        var fs = _inputState;
        if (_settings.AppSettings.LockInputDevice)
        {
            string? preferred = _settings.Data.PreferredInputDeviceUID;
            var locked = FindDevice(DataFlow.Capture, _settings.Data.LockedInputDeviceUID);
            bool lockAlive = locked is not null && !Eq(locked.Uid, device.Uid);
            if (Eq(device.Uid, preferred) && (locked is null || !Eq(locked.Uid, device.Uid)))
            {
                // Preferred mic reconnected: re-lock to it automatically.
                string id = device.Uid;
                _settings.Update(s => s.LockedInputDeviceUID = id);
                RequestDefault(DataFlow.Capture, id, automatic: true);
            }
            else if (!lockAlive && FindDevice(DataFlow.Capture, fs.ConfirmedDefault) is null)
            {
                // Nothing to protect (no mic was available): take the new one.
                string id = device.Uid;
                _settings.Update(s => s.LockedInputDeviceUID = id);
                RequestDefault(DataFlow.Capture, id, automatic: true);
            }
            else
            {
                StartPending(fs, device);
            }
            return;
        }

        var current = FindDevice(DataFlow.Capture, fs.ConfirmedDefault);
        bool currentAlive = current is not null && !Eq(current.Uid, device.Uid);
        bool higher = currentAlive && !device.IsHidden && Rank(DataFlow.Capture, device.Uid) < Rank(DataFlow.Capture, current!.Uid);
        if (!currentAlive || higher)
        {
            if (!Eq(fs.ConfirmedDefault, device.Uid)) RequestDefault(DataFlow.Capture, device.Uid, automatic: true);
        }
        else
        {
            StartPending(fs, device);
        }
    }

    private void StartPending(FlowState fs, AudioDevice device)
    {
        ClearPending(fs);
        var grace = device.IsBluetooth ? BluetoothGracePeriod : WiredGracePeriod;
        var now = _clock.UtcNow;
        var pending = new PendingAutoSwitch(fs.Flow, device.Uid, now, now + grace);
        fs.Pending = pending;
        fs.PendingTimer = _clock.Schedule(grace, () => _dispatcher.Post(() =>
        {
            if (ReferenceEquals(fs.Pending, pending))
            {
                fs.Pending = null;
                fs.PendingTimer = null;
            }
        }));
    }

    private static void ClearPending(FlowState fs)
    {
        fs.PendingTimer?.Dispose();
        fs.PendingTimer = null;
        fs.Pending = null;
    }

    private EngineResult RequestDefault(DataFlow flow, string uid, bool automatic)
    {
        _echo.Record(flow, uid, _clock.UtcNow, automatic);
        var r = _engine.SetDefaultDevice(uid, flow);
        if (r.IsSuccess())
        {
            MarkOsDefault(flow, uid);
            Confirm(State(flow), uid, automatic);
        }
        else
        {
            ReportFailure("SetDefaultDevice", r);
        }
        return r;
    }

    private void Confirm(FlowState fs, string uid, bool automatic)
    {
        var device = FindDevice(fs.Flow, uid);
        string canonical = device?.Uid ?? uid;
        if (Eq(fs.ConfirmedDefault, canonical)) return;
        fs.PreviousConfirmed = fs.ConfirmedDefault;
        fs.ConfirmedDefault = canonical;
        fs.ConfirmedAt = _clock.UtcNow;
        if (device is not null && device.IsHidden)
        {
            // The default is always visible.
            string id = canonical;
            var flow = fs.Flow;
            _settings.Update(s => s.HiddenList(flow).RemoveAll(x => Eq(x, id)));
            device.IsHidden = false;
        }
        RaiseDefaultsChanged();
        if (fs.Flow == DataFlow.Render) RefreshRoutingSubtitles();
        DefaultDeviceChanged?.Invoke(this, new DefaultDeviceChangedEventArgs(fs.Flow, canonical, automatic));
    }

    private void ClearConfirmed(FlowState fs)
    {
        if (fs.ConfirmedDefault is null) return;
        fs.PreviousConfirmed = fs.ConfirmedDefault;
        fs.ConfirmedDefault = null;
        fs.ConfirmedAt = _clock.UtcNow;
        RaiseDefaultsChanged();
    }

    private void MarkOsDefault(DataFlow flow, string uid)
    {
        foreach (var d in Devices(flow))
        {
            bool isTarget = Eq(d.Uid, uid);
            d.IsDefault = isTarget;
            d.IsDefaultComms = isTarget;
        }
    }

    private void ApplyInputLockAtStartup()
    {
        if (!_settings.AppSettings.LockInputDevice) return;
        string? current = _inputState.ConfirmedDefault;
        string? preferred = _settings.Data.PreferredInputDeviceUID;
        if (preferred is null)
        {
            if (current is null) return;
            _settings.Update(s =>
            {
                s.PreferredInputDeviceUID = current;
                s.LockedInputDeviceUID = current;
            });
            return;
        }

        string? target = FindDevice(DataFlow.Capture, preferred)?.Uid ?? BuiltInMicrophone() ?? current;
        if (!Eq(_settings.Data.LockedInputDeviceUID, target)) _settings.Update(s => s.LockedInputDeviceUID = target);
        if (target is not null && !Eq(target, current)) RequestDefault(DataFlow.Capture, target, automatic: true);
    }

    private string? BuiltInMicrophone()
        => InputDevices.FirstOrDefault(d => d.Transport == DeviceTransport.BuiltIn)?.Uid;

    /// <summary>Highest-priority connected, non-hidden device (falls back to hidden ones).</summary>
    private string? BestAliveDevice(DataFlow flow)
    {
        var devices = Devices(flow);
        return devices.Where(d => !d.IsHidden).OrderBy(d => Rank(flow, d.Uid)).FirstOrDefault()?.Uid
            ?? devices.OrderBy(d => Rank(flow, d.Uid)).FirstOrDefault()?.Uid;
    }

    private int Rank(DataFlow flow, string uid)
    {
        int i = _settings.Data.PriorityList(flow).FindIndex(x => Eq(x, uid));
        return i < 0 ? int.MaxValue : i;
    }

    private void RegisterPriority(AudioDevice device)
    {
        var flow = device.Flow;
        string id = device.Uid;
        if (_settings.Data.PriorityList(flow).Any(x => Eq(x, id))) return;
        _settings.Update(s =>
        {
            var list = s.PriorityList(flow);
            if (!list.Any(x => Eq(x, id))) list.Add(id);
        });
    }

    private void SortDevices(DataFlow flow)
    {
        var devices = Devices(flow);
        SortInPlace(devices, Comparer<AudioDevice>.Create((a, b) =>
        {
            int c = Rank(flow, a.Uid).CompareTo(Rank(flow, b.Uid));
            return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        }));
        for (int i = 0; i < devices.Count; i++) devices[i].PriorityIndex = i;
    }

    private void ApplyPersistedDeviceState(AudioDevice device)
    {
        var s = _settings.Data;
        string id = device.Uid;
        device.IsHidden = s.HiddenList(device.Flow).Any(x => Eq(x, id)) && !device.IsDefault;
        device.IconOverride = s.DeviceIconOverrides.TryGetValue(id, out var glyph) ? glyph : null;

        bool hasOverride = s.DeviceVolumeTierOverride.TryGetValue(id, out var tierOverride);
        device.HasSoftwareVolumeOverride = hasOverride && tierOverride == VolumeTier.Software;
        ReportFailure("SetDeviceVolumeTierOverride", _engine.SetDeviceVolumeTierOverride(id, hasOverride ? tierOverride : null));
        device.EffectiveVolumeTier = _engine.GetEffectiveVolumeTier(id);

        if (device.Flow == DataFlow.Render && s.DeviceAutoEQ.TryGetValue(id, out var aeq))
        {
            device.AutoEQProfileId = aeq.ProfileId;
            device.AutoEQProfileName = aeq.ProfileName;
            device.AutoEQSource = aeq.Source;
            device.AutoEQEnabled = aeq.Enabled;
        }
        else
        {
            device.AutoEQProfileId = null;
            device.AutoEQProfileName = null;
            device.AutoEQSource = null;
            device.AutoEQEnabled = false;
        }

        device.SupportedSampleRates = _engine.GetSupportedSampleRates(id);
        RestorePersistedVolume(device);
    }

    /// <summary>Software / DDC tiers: push the persisted volume + mute to the engine. Hardware: read Windows' value.</summary>
    private void RestorePersistedVolume(AudioDevice device)
    {
        var s = _settings.Data;
        string id = device.Uid;
        if (device.EffectiveVolumeTier == VolumeTier.Ddc && s.DdcVolumes.TryGetValue(id, out int ddc))
        {
            bool muted = s.DdcMuteStates.TryGetValue(id, out bool m) && m;
            int level = muted && s.DdcSavedVolumes.TryGetValue(id, out int saved) ? saved : ddc;
            _engine.SetDeviceVolume(id, level / 100f);
            if (muted) _engine.SetDeviceMute(id, true);
            device.Volume = level / 100.0;
            device.IsMuted = muted;
            return;
        }
        if (device.EffectiveVolumeTier == VolumeTier.Software)
        {
            bool muted = s.SoftwareDeviceMuteStates.TryGetValue(id, out bool m) && m;
            double level = s.SoftwareDeviceVolumes.TryGetValue(id, out double v) ? v : 1.0;
            if (muted && s.SoftwareDeviceSavedVolumes.TryGetValue(id, out double saved)) level = saved;
            _engine.SetDeviceVolume(id, (float)level);
            _engine.SetDeviceMute(id, muted);
            device.Volume = level;
            device.IsMuted = muted;
            return;
        }
        if (_engine.TryGetDeviceVolume(id, out float vol, out bool mute))
        {
            device.Volume = vol;
            device.IsMuted = mute;
        }
    }

    private void RefreshDeviceVolume(string uid)
    {
        var device = FindDevice(uid);
        if (device is null) return;
        if (_ddcWrites.TryGetValue(device.Uid, out var w) && w.Timer is not null) return; // our own write is still pending
        if (!_engine.TryGetDeviceVolume(device.Uid, out float vol, out bool muted)) return;
        if (muted && device.EffectiveVolumeTier != VolumeTier.Hardware)
        {
            device.IsMuted = true; // keep the pre-mute level visible for DDC / software
            return;
        }
        device.Volume = vol;
        device.IsMuted = muted;
        if (device.EffectiveVolumeTier == VolumeTier.Ddc)
        {
            string id = device.Uid;
            int level = (int)Math.Round(vol * 100.0);
            if (!_settings.Data.DdcVolumes.TryGetValue(id, out int stored) || stored != level)
                _settings.Update(s => s.DdcVolumes[id] = level);
        }
    }

    private void ApplyDeviceVolumeState(AudioDevice device, VolumeState before, VolumeState after)
    {
        if (before.Muted && !after.Muted) SetDeviceMuted(device.Uid, false);
        if (Math.Abs(after.Volume - device.Volume) > 1e-9) SetDeviceVolume(device.Uid, after.Volume);
        if (!before.Muted && after.Muted) SetDeviceMuted(device.Uid, true);
    }

    // ------------------------------------------------------------------ DDC rate limiting (80 ms floor)

    private void WriteDdcVolume(string uid, double volume)
    {
        if (!_ddcWrites.TryGetValue(uid, out var st))
        {
            st = new DdcWriteState();
            _ddcWrites[uid] = st;
        }
        var now = _clock.UtcNow;
        var elapsed = now - st.LastWrite;
        if (st.Timer is null && elapsed >= DdcMinWriteInterval)
        {
            st.LastWrite = now;
            st.PendingValue = null;
            ReportFailure("SetDeviceVolume", _engine.SetDeviceVolume(uid, (float)volume));
            return;
        }
        st.PendingValue = volume;
        if (st.Timer is not null) return;
        var wait = DdcMinWriteInterval - elapsed;
        if (wait < TimeSpan.Zero) wait = TimeSpan.Zero;
        var state = st;
        state.Timer = _clock.Schedule(wait, () => _dispatcher.Post(() =>
        {
            state.Timer = null;
            if (state.PendingValue is double pendingValue && _ddcWrites.TryGetValue(uid, out var cur) && ReferenceEquals(cur, state))
            {
                state.PendingValue = null;
                state.LastWrite = _clock.UtcNow;
                ReportFailure("SetDeviceVolume", _engine.SetDeviceVolume(uid, (float)pendingValue));
            }
        }));
    }

    private void FlushDdcWrite(string uid)
    {
        if (!_ddcWrites.TryGetValue(uid, out var st)) return;
        st.Timer?.Dispose();
        st.Timer = null;
        if (st.PendingValue is double v)
        {
            st.PendingValue = null;
            st.LastWrite = _clock.UtcNow;
            _engine.SetDeviceVolume(uid, (float)v);
        }
    }

    private void CancelDdcWrite(string uid)
    {
        if (!_ddcWrites.TryGetValue(uid, out var st)) return;
        st.Timer?.Dispose();
        _ddcWrites.Remove(uid);
    }
}
