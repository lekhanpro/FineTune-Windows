// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FineTune.Models;

namespace FineTune.Services;

/// <summary>
/// The app-side brain (spec §4): device lists, priority auto-switch state machine (pendingAutoSwitch +
/// EchoTracker + 1.0 s settling heuristic), fallback on disconnect, auto-restore, input device lock,
/// per-app state (settings.json is the single source of truth, pushed via IAudioEngine.SetAppState),
/// device volume persistence (software / DDC), media keys and hotkey actions.
///
/// THREADING: all public members must be called on the dispatcher thread (UI thread). Engine callbacks and
/// timer callbacks are marshalled through <see cref="IDispatcher"/>.
/// </summary>
public sealed partial class AudioEngineCoordinator : ObservableObject, IAppVolumeController, IDisposable
{
    public static readonly TimeSpan WiredGracePeriod = TimeSpan.FromSeconds(2.0);
    public static readonly TimeSpan BluetoothGracePeriod = TimeSpan.FromSeconds(5.0);
    public static readonly TimeSpan SettlingWindow = TimeSpan.FromSeconds(1.0);
    public static readonly TimeSpan EchoWindow = TimeSpan.FromSeconds(2.0);
    public static readonly TimeSpan DdcMinWriteInterval = TimeSpan.FromMilliseconds(80);

    private readonly IAudioEngine _engine;
    private readonly SettingsManager _settings;
    private readonly IClock _clock;
    private readonly IDispatcher _dispatcher;
    private readonly IAutoEQProfileSource? _autoEQSource;
    private readonly TargetAppResolver _targetResolver;
    private readonly EchoTracker _echo = new(EchoWindow);
    private bool _subscribed;
    private bool _started;
    private bool _disposed;
    private EngineTier _tier;
    private double _alertVolume = 1.0;

    public AudioEngineCoordinator(
        IAudioEngine engine,
        SettingsManager settings,
        IClock? clock = null,
        IDispatcher? dispatcher = null,
        IAutoEQProfileSource? autoEQSource = null,
        TargetAppResolver? targetResolver = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _clock = clock ?? SystemClock.Instance;
        _dispatcher = dispatcher ?? ImmediateDispatcher.Instance;
        _autoEQSource = autoEQSource;
        _targetResolver = targetResolver ?? new TargetAppResolver(new NullForegroundAppProvider());
    }

    // ------------------------------------------------------------------ public state

    /// <summary>All active output devices, sorted by priority (UI filters hidden ones; default always visible).</summary>
    public ObservableCollection<AudioDevice> OutputDevices { get; } = new();

    /// <summary>All active input devices, sorted by priority.</summary>
    public ObservableCollection<AudioDevice> InputDevices { get; } = new();

    /// <summary>Active apps (incl. ignored ones) + pinned inactive + ignored inactive apps.
    /// Order: active non-ignored (A→Z), pinned inactive (A→Z), ignored (A→Z).
    /// Normal Mode shows !IsIgnored; Edit Mode grid shows all.</summary>
    public ObservableCollection<AudioApp> Apps { get; } = new();

    /// <summary>User EQ presets (mirrors settings.userEQPresets).</summary>
    public ObservableCollection<UserEQPreset> UserEQPresets { get; } = new();

    public IAudioEngine Engine => _engine;

    public SettingsManager Settings => _settings;

    public TargetAppResolver TargetResolver => _targetResolver;

    public bool IsStarted => _started;

    public EngineTier Tier
    {
        get => _tier;
        private set
        {
            if (SetProperty(ref _tier, value)) OnPropertyChanged(nameof(IsFullDspAvailable));
        }
    }

    /// <summary>False in Driverless (Tier B) mode: Boost / EQ / AutoEQ / Loudness / Multi show the install callout.</summary>
    public bool IsFullDspAvailable => _tier == EngineTier.FullDsp;

    public bool IsVirtualSinkInstalled => _engine.IsVirtualSinkInstalled;

    /// <summary>Confirmed default output uid (what FineTune considers the default).</summary>
    public string? DefaultOutputDeviceUid => _outputState.ConfirmedDefault;

    public string? DefaultInputDeviceUid => _inputState.ConfirmedDefault;

    public AudioDevice? DefaultOutputDevice => FindDevice(DataFlow.Render, _outputState.ConfirmedDefault);

    public AudioDevice? DefaultInputDevice => FindDevice(DataFlow.Capture, _inputState.ConfirmedDefault);

    /// <summary>Settings → Audio "Alert Volume" (Windows System Sounds session), 0..1.</summary>
    public double AlertVolume
    {
        get => _alertVolume;
        private set => SetProperty(ref _alertVolume, value);
    }

    public bool IsMediaKeyHookActive => _engine.IsMediaKeyHookActive;

    /// <summary>Play the subtle volume feedback pop on media-key steps (engine throttles at 0.15 s).</summary>
    public bool PlayVolumeFeedbackSound { get; set; }

    /// <summary>Current hotkey / media-key / arrow step (fraction of full scale).</summary>
    public double VolumeStep => _settings.AppSettings.VolumeHotkeyStep.Fraction();

    // ------------------------------------------------------------------ events

    /// <summary>Output device disconnected (only when showDeviceDisconnectAlerts) — show a toast.</summary>
    public event EventHandler<DeviceDisconnectedEventArgs>? DeviceDisconnected;

    /// <summary>Confirmed default changed — tray icon device flash.</summary>
    public event EventHandler<DefaultDeviceChangedEventArgs>? DefaultDeviceChanged;

    /// <summary>Show the volume HUD (media keys / hotkeys).</summary>
    public event EventHandler<VolumeHudEventArgs>? VolumeHudRequested;

    /// <summary>The togglePopup global shortcut fired.</summary>
    public event EventHandler? TogglePopupRequested;

    /// <summary>Diagnostics (engine log lines, non-fatal engine errors).</summary>
    public event EventHandler<EngineLogEventArgs>? Diagnostic;

    // ------------------------------------------------------------------ lifecycle

    /// <summary>
    /// Initializes the engine (if needed), enumerates devices and sessions, applies persisted state.
    /// Call <see cref="SettingsManager.Load"/> first. Returns the FT_Initialize result.
    /// </summary>
    public EngineResult Start(string? journalPath = null)
    {
        ThrowIfDisposed();
        if (_started) return EngineResult.Ok;

        EngineResult init = EngineResult.Ok;
        if (!_engine.IsInitialized) init = _engine.Initialize(journalPath ?? AppPaths.CrashGuardJournal);
        Tier = _engine.Tier;
        Subscribe();

        LoadUserPresets();
        ReconcileDevices(DataFlow.Render, initial: true);
        ReconcileDevices(DataFlow.Capture, initial: true);
        _outputState.ConfirmedDefault = OutputDevices.FirstOrDefault(d => d.IsDefault)?.Uid;
        _inputState.ConfirmedDefault = InputDevices.FirstOrDefault(d => d.IsDefault)?.Uid;
        _outputState.ConfirmedAt = _inputState.ConfirmedAt = _clock.UtcNow;

        ApplyInputLockAtStartup();
        ApplyGlobalDsp();
        if (_settings.AppSettings.MediaKeyControlEnabled) _engine.EnableMediaKeyHook(true);

        foreach (var session in _engine.EnumerateSessions()) AddOrUpdateSession(session, push: true);
        AddPersistedInactiveApps();
        RefreshAlertVolume();

        _started = true;
        foreach (var d in OutputDevices.ToList()) _ = ApplyDeviceAutoEQAsync(d.Uid);
        RefreshRoutingSubtitles();
        SortApps();
        RaiseDefaultsChanged();
        OnPropertyChanged(nameof(IsStarted));
        OnPropertyChanged(nameof(IsMediaKeyHookActive));
        return init;
    }

    /// <summary>Flushes DDC + settings and shuts the engine down (restores redirected apps).</summary>
    public void Stop()
    {
        if (!_started) return;
        _started = false;
        Unsubscribe();
        CancelAllTimers();
        _engine.FlushDdc();
        _settings.FlushSync();
        _engine.Shutdown();
        OnPropertyChanged(nameof(IsStarted));
    }

    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        Unsubscribe();
        CancelAllTimers();
        _disposed = true;
    }

    /// <summary>Re-applies everything from settings (after Reset All Settings or an external reload).</summary>
    public void ReloadFromSettings()
    {
        if (!_started) return;
        LoadUserPresets();

        foreach (var flow in new[] { DataFlow.Render, DataFlow.Capture })
        {
            foreach (var d in Devices(flow).ToList())
            {
                RegisterPriority(d);
                ApplyPersistedDeviceState(d);
            }
            SortDevices(flow);
        }

        foreach (var app in _apps.Values.ToList())
        {
            LoadAppStateFromSettings(app);
            if (app.IsActive)
            {
                _engine.SetAppIgnored(app.AppId, app.IsIgnored);
                if (!app.IsIgnored)
                {
                    EnsureInitialVolume(app);
                    PushAppState(app);
                }
            }
            else if (!app.IsPinned && !app.IsIgnored)
            {
                RemoveAppModel(app);
            }
        }
        AddPersistedInactiveApps();

        ApplyInputLockAtStartup();
        ApplyGlobalDsp();
        _engine.EnableMediaKeyHook(_settings.AppSettings.MediaKeyControlEnabled);
        foreach (var d in OutputDevices.ToList()) _ = ApplyDeviceAutoEQAsync(d.Uid);
        RefreshRoutingSubtitles();
        SortApps();
        OnPropertyChanged(nameof(IsMediaKeyHookActive));
    }

    // ------------------------------------------------------------------ global settings

    /// <summary>Settings → Audio "Loudness Compensation" unified toggle (sets both flags).</summary>
    public void SetLoudnessEnabled(bool enabled)
    {
        _settings.Update(s => s.AppSettings.SetUnifiedLoudnessEnabled(enabled));
        ApplyGlobalDsp();
    }

    public bool IsLoudnessEnabled => _settings.AppSettings.IsUnifiedLoudnessEnabled;

    public void SetDefaultNewAppVolume(double volume)
    {
        double v = Math.Clamp(double.IsNaN(volume) ? 1.0 : volume, AppSettings.MinDefaultNewAppVolume, AppSettings.MaxDefaultNewAppVolume);
        _settings.Update(s => s.AppSettings.DefaultNewAppVolume = v);
    }

    public void SetShowDeviceDisconnectAlerts(bool enabled) => _settings.Update(s => s.AppSettings.ShowDeviceDisconnectAlerts = enabled);

    public void SetVolumeHotkeyStep(VolumeHotkeyStep step)
    {
        _settings.Update(s => s.AppSettings.VolumeHotkeyStep = step);
        OnPropertyChanged(nameof(VolumeStep));
    }

    /// <summary>Settings → Shortcuts "Media Keys Control" (installs / removes the WH_KEYBOARD_LL hook).</summary>
    public EngineResult SetMediaKeyControlEnabled(bool enabled)
    {
        _settings.Update(s => s.AppSettings.MediaKeyControlEnabled = enabled);
        var r = _engine.EnableMediaKeyHook(enabled);
        OnPropertyChanged(nameof(IsMediaKeyHookActive));
        return r;
    }

    /// <summary>Settings → Audio "Lock Input Device".</summary>
    public void SetLockInputDevice(bool enabled)
    {
        _settings.Update(s => s.AppSettings.LockInputDevice = enabled);
        if (enabled)
        {
            string? current = _inputState.ConfirmedDefault;
            _settings.Update(s =>
            {
                s.PreferredInputDeviceUID ??= current;
                s.LockedInputDeviceUID = current;
            });
        }
    }

    public EngineResult SetAlertVolume(double volume)
    {
        double v = VolumeMapping.Clamp01(volume);
        var r = _engine.SetSystemSoundsVolume((float)v);
        if (r.IsSuccess()) AlertVolume = v;
        return r;
    }

    /// <summary>Polls VU peaks (call at ~30 fps only while the popup is visible).</summary>
    public void UpdatePeaks()
    {
        foreach (var app in Apps)
        {
            app.PeakLevel = app.IsActive && !app.IsIgnored ? Math.Clamp(_engine.GetAppPeak(app.AppId), 0f, 1f) : 0.0;
        }
        foreach (var d in OutputDevices) d.PeakLevel = Math.Clamp(_engine.GetDevicePeak(d.Uid), 0f, 1f);
        foreach (var d in InputDevices) d.PeakLevel = Math.Clamp(_engine.GetDevicePeak(d.Uid), 0f, 1f);
    }

    // ------------------------------------------------------------------ user EQ presets

    public UserEQPreset SaveUserEQPreset(string name, IEnumerable<float> gains)
    {
        var preset = new UserEQPreset(string.IsNullOrWhiteSpace(name) ? "Custom" : name.Trim(), gains);
        _settings.Update(s => s.UserEQPresets.Add(preset.Clone()));
        UserEQPresets.Add(preset);
        return preset;
    }

    public bool RenameUserEQPreset(string id, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) return false;
        var preset = UserEQPresets.FirstOrDefault(p => p.Id == id);
        if (preset is null) return false;
        string name = newName.Trim();
        _settings.Update(s =>
        {
            var stored = s.UserEQPresets.FirstOrDefault(p => p.Id == id);
            if (stored is not null) stored.Name = name;
        });
        int index = UserEQPresets.IndexOf(preset);
        var renamed = preset.Clone();
        renamed.Name = name;
        UserEQPresets[index] = renamed;
        return true;
    }

    public bool DeleteUserEQPreset(string id)
    {
        var preset = UserEQPresets.FirstOrDefault(p => p.Id == id);
        if (preset is null) return false;
        _settings.Update(s => s.UserEQPresets.RemoveAll(p => p.Id == id));
        UserEQPresets.Remove(preset);
        return true;
    }

    // ------------------------------------------------------------------ engine event plumbing

    private void Subscribe()
    {
        if (_subscribed) return;
        _engine.DeviceChanged += OnEngineDeviceChanged;
        _engine.SessionChanged += OnEngineSessionChanged;
        _engine.MediaKey += OnEngineMediaKey;
        _engine.Log += OnEngineLog;
        _settings.DataReplaced += OnSettingsDataReplaced;
        _subscribed = true;
    }

    private void Unsubscribe()
    {
        if (!_subscribed) return;
        _engine.DeviceChanged -= OnEngineDeviceChanged;
        _engine.SessionChanged -= OnEngineSessionChanged;
        _engine.MediaKey -= OnEngineMediaKey;
        _engine.Log -= OnEngineLog;
        _settings.DataReplaced -= OnSettingsDataReplaced;
        _subscribed = false;
    }

    private void OnEngineDeviceChanged(object? sender, DeviceChangedEventArgs e)
        => _dispatcher.Post(() => { if (_started && !_disposed) HandleDeviceEvent(e); });

    private void OnEngineSessionChanged(object? sender, SessionChangedEventArgs e)
        => _dispatcher.Post(() => { if (_started && !_disposed) HandleSessionEvent(e); });

    private void OnEngineMediaKey(object? sender, MediaKeyEventArgs e)
        => _dispatcher.Post(() => { if (_started && !_disposed) HandleMediaKey(e.Key, e.IsRepeat); });

    private void OnEngineLog(object? sender, EngineLogEventArgs e)
        => _dispatcher.Post(() => Diagnostic?.Invoke(this, e));

    private void OnSettingsDataReplaced(object? sender, EventArgs e)
        => _dispatcher.Post(() => { if (_started && !_disposed) ReloadFromSettings(); });

    private void ReportFailure(string operation, EngineResult result)
    {
        if (result.IsSuccess() || result == EngineResult.DriverRequired) return;
        Diagnostic?.Invoke(this, new EngineLogEventArgs(EngineLogLevel.Warning, $"{operation} failed: {result.Describe()}"));
    }

    private void ApplyGlobalDsp()
    {
        var a = _settings.AppSettings;
        ReportFailure("SetGlobalDspSettings", _engine.SetGlobalDspSettings(a.LoudnessCompensationEnabled, a.LoudnessEqualizationEnabled));
    }

    private void RefreshAlertVolume()
    {
        var v = _engine.GetSystemSoundsVolume();
        if (v.HasValue) AlertVolume = VolumeMapping.Clamp01(v.Value);
    }

    private void LoadUserPresets()
    {
        UserEQPresets.Clear();
        foreach (var p in _settings.Data.UserEQPresets) UserEQPresets.Add(p.Clone());
    }

    private void RaiseDefaultsChanged()
    {
        OnPropertyChanged(nameof(DefaultOutputDeviceUid));
        OnPropertyChanged(nameof(DefaultOutputDevice));
        OnPropertyChanged(nameof(DefaultInputDeviceUid));
        OnPropertyChanged(nameof(DefaultInputDevice));
    }

    private void CancelAllTimers()
    {
        foreach (var fs in new[] { _outputState, _inputState })
        {
            fs.PendingTimer?.Dispose();
            fs.PendingTimer = null;
            fs.Pending = null;
        }
        foreach (var w in _ddcWrites.Values)
        {
            w.Timer?.Dispose();
            w.Timer = null;
        }
        _ddcWrites.Clear();
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(AudioEngineCoordinator));
    }

    private static bool Eq(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static void SortInPlace<T>(ObservableCollection<T> collection, IComparer<T> comparer)
    {
        var sorted = collection.OrderBy(x => x, comparer).ToList();
        for (int i = 0; i < sorted.Count; i++)
        {
            int current = collection.IndexOf(sorted[i]);
            if (current != i) collection.Move(current, i);
        }
    }
}
