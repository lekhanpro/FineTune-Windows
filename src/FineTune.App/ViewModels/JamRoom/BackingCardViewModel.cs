// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FineTune.Models;

namespace FineTune.ViewModels.JamRoom;

/// <summary>
/// Jam Room backing-track card (spec "Backing track"): pick any app that is playing, its level and mute inside the
/// room, and "Duck backing while I play" (sidechain from the input, 0…−18 dB, 50 ms attack / 400 ms release in the
/// engine) with a live readout of the current gain reduction. Created by <see cref="JamRoomViewModel"/>
/// (<see cref="JamRoomViewModel.Backing"/>).
/// </summary>
public sealed partial class BackingCardViewModel : ObservableObject, IDisposable
{
    public const string NoBackingLabel = "No backing track";

    /// <summary>Duck depth slider step (dB).</summary>
    public const double DuckStep = 1.0;

    private readonly JamRoomViewModel _room;
    private readonly HashSet<AudioApp> _watchedApps = new();
    private bool _disposed;

    internal BackingCardViewModel(JamRoomViewModel room)
    {
        _room = room;
        ToggleMuteCommand = new RelayCommand(() => BackingMuted = !BackingMuted, () => HasBackingApp);
        ClearBackingAppCommand = new RelayCommand(() => SelectBackingApp(null), () => HasBackingApp);
        _room.Coordinator.Apps.CollectionChanged += OnAppsChanged;
        WatchApps();
    }

    private JamRoomSettings S => _room.Settings;

    public JamRoomViewModel Room => _room;

    // ================================================================== app picker

    /// <summary>
    /// Backing app menu: "No backing track", then apps playing right now, then apps with an open but silent audio
    /// session ("Not playing", so a player can be picked before pressing play), plus the stored app when it has gone.
    /// </summary>
    public IReadOnlyList<JamChoice> GetBackingAppChoices()
    {
        var list = new List<JamChoice> { new(null, NoBackingLabel, null, S.BackingAppId is null) };
        bool storedListed = S.BackingAppId is null;
        var candidates = _room.Coordinator.Apps
            .Where(a => a.IsActive && !a.IsIgnored && !IsSystemSounds(a))
            .OrderByDescending(a => a.IsAudible)
            .ThenBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase);
        foreach (var app in candidates)
        {
            bool sel = JamFormat.Same(app.AppId, S.BackingAppId);
            storedListed |= sel;
            list.Add(new JamChoice(app.AppId, app.DisplayName, app.IsAudible ? "Playing" : "Not playing", sel));
        }
        if (!storedListed) list.Add(new JamChoice(S.BackingAppId, BackingAppDisplayName(S.BackingAppId!), "Not running", true));
        return list;
    }

    public void SelectBackingApp(string? appId)
    {
        if (JamFormat.Same(appId, S.BackingAppId)) return;
        _room.UpdateSettings(s => s.BackingAppId = appId);
    }

    public IRelayCommand ClearBackingAppCommand { get; }

    public bool HasBackingApp => S.BackingAppId is not null;

    /// <summary>Picker value: the app's display name or "No backing track".</summary>
    public string BackingLabel => S.BackingAppId is null ? NoBackingLabel : BackingAppDisplayName(S.BackingAppId);

    /// <summary>The picked app is running (has an active audio session).</summary>
    public bool IsBackingAppRunning => S.BackingAppId is { } id && FindApp(id) is { IsActive: true };

    /// <summary>Audio from the backing app reaches the room right now.</summary>
    public bool IsBackingPlaying => _room.IsLive && HasBackingApp && !S.BackingMuted && _room.Status.BackingActive;

    /// <summary>"Pick an app that is playing", "Muted in the room", "Not running", "Ready", "Waiting for audio", "Ducking −4.5 dB", "Playing".</summary>
    public string BackingStatusText
    {
        get
        {
            if (S.BackingAppId is null) return "Pick an app that is playing";
            if (S.BackingMuted) return "Muted in the room";
            if (!IsBackingAppRunning) return "Not running";
            if (!_room.IsLive) return "Ready";
            if (!_room.Status.BackingActive) return "Waiting for audio";
            if (IsDucking) return "Ducking " + JamFormat.SignedDb(_room.Status.DuckGainDb, "0.0");
            return "Playing";
        }
    }

    // ================================================================== level / mute

    public IRelayCommand ToggleMuteCommand { get; }

    public double BackingLevelPercent
    {
        get => Math.Round(S.BackingLevel * 100);
        set
        {
            if (!double.IsFinite(value)) return;
            double v = Math.Round(Math.Clamp(value, 0, 100)) / 100.0;
            if (Math.Abs(v - S.BackingLevel) < 1e-6) return;
            _room.UpdateSettings(s => s.BackingLevel = v);
        }
    }

    public string BackingLevelText => JamFormat.Percent(S.BackingLevel);

    public bool BackingMuted
    {
        get => S.BackingMuted;
        set { if (value != S.BackingMuted) _room.UpdateSettings(s => s.BackingMuted = value); }
    }

    /// <summary>Mute button tooltip / Narrator name.</summary>
    public string MuteLabel => S.BackingMuted ? "Unmute backing track" : "Mute backing track";

    /// <summary>Speaker glyph of the mute button.</summary>
    public string MuteGlyph => S.BackingMuted ? JamGlyphs.VolumeOff : JamGlyphs.VolumeUp;

    /// <summary>Backing level after level / mute / duck.</summary>
    public VUMeterBallistics BackingMeter { get; } = new();

    public string BackingMeterText => _room.IsLive && HasBackingApp ? JamFormat.MeterDb(BackingMeter.DisplayDb) : JamFormat.MeterDb(double.NegativeInfinity);

    public string BackingMeterAutomationText => "Backing level " + JamFormat.Spoken(BackingMeterText);

    // ================================================================== ducking

    public bool DuckEnabled
    {
        get => S.DuckEnabled;
        set { if (value != S.DuckEnabled) _room.UpdateSettings(s => s.DuckEnabled = value); }
    }

    public double MaxDuckAmountDb => JamRoomSettings.MaxDuckAmountDb;

    /// <summary>Duck depth 0…18 dB (positive number; shown as "−6 dB").</summary>
    public double DuckAmountDb
    {
        get => S.DuckAmountDb;
        set
        {
            if (!double.IsFinite(value)) return;
            double v = Math.Round(Math.Clamp(value, 0, MaxDuckAmountDb) / DuckStep) * DuckStep;
            if (Math.Abs(v - S.DuckAmountDb) < 1e-6) return;
            _room.UpdateSettings(s => s.DuckAmountDb = v);
        }
    }

    public string DuckAmountText => FormatDuck(S.DuckAmountDb);

    /// <summary>"0 dB" / "−6 dB".</summary>
    public static string FormatDuck(double amountDb) => amountDb < 0.5 ? "0 dB" : JamFormat.SignedDb(-amountDb, "0");

    /// <summary>The ducker currently reduces the backing by more than 0.5 dB.</summary>
    public bool IsDucking => _room.IsLive && S.DuckEnabled && HasBackingApp && !S.BackingMuted && _room.Status.DuckGainDb < -0.5f;

    /// <summary>Current gain reduction 0..1 of the configured depth (drives a small "ducking" bar).</summary>
    public double DuckFraction => IsDucking && S.DuckAmountDb > 0
        ? Math.Clamp(-_room.Status.DuckGainDb / S.DuckAmountDb, 0, 1)
        : 0;

    /// <summary>Controls that only make sense with a backing app.</summary>
    public bool AreControlsEnabled => HasBackingApp;

    // ================================================================== room plumbing (called by JamRoomViewModel)

    internal void OnSettingsChanged(JamRoomSettings old, JamRoomSettings n)
    {
        if (!JamFormat.Same(old.BackingAppId, n.BackingAppId))
        {
            RaiseAppLabels();
            Raise(nameof(HasBackingApp), nameof(AreControlsEnabled));
            ToggleMuteCommand.NotifyCanExecuteChanged();
            ClearBackingAppCommand.NotifyCanExecuteChanged();
            if (n.BackingAppId is null) ResetMeters();
        }
        if (old.BackingLevel != n.BackingLevel) Raise(nameof(BackingLevelPercent), nameof(BackingLevelText));
        if (old.BackingMuted != n.BackingMuted) Raise(nameof(BackingMuted), nameof(MuteLabel), nameof(MuteGlyph));
        if (old.DuckEnabled != n.DuckEnabled) OnPropertyChanged(nameof(DuckEnabled));
        if (old.DuckAmountDb != n.DuckAmountDb) Raise(nameof(DuckAmountDb), nameof(DuckAmountText));
        if (old.BackingMuted != n.BackingMuted || old.DuckEnabled != n.DuckEnabled || old.DuckAmountDb != n.DuckAmountDb) RaiseLive();
    }

    internal void OnStatus(JamStatus st, TimeSpan now)
    {
        if (st.IsRunning && HasBackingApp) BackingMeter.Update(st.BackingPeak, now);
        else BackingMeter.Reset();
        string meterText = BackingMeterText;
        if (!string.Equals(meterText, _lastMeterText, StringComparison.Ordinal))
        {
            _lastMeterText = meterText;
            Raise(nameof(BackingMeterText), nameof(BackingMeterAutomationText));
        }
        RaiseLive();
    }

    internal void OnRoomStateChanged() => RaiseLive();

    internal void ResetMeters()
    {
        BackingMeter.Reset();
        _lastMeterText = BackingMeterText;
        Raise(nameof(BackingMeterText), nameof(BackingMeterAutomationText));
    }

    internal void RaiseAppLabels() => Raise(nameof(BackingLabel), nameof(IsBackingAppRunning), nameof(BackingStatusText), nameof(IsBackingPlaying));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _room.Coordinator.Apps.CollectionChanged -= OnAppsChanged;
        foreach (var app in _watchedApps) app.PropertyChanged -= OnAppPropertyChanged;
        _watchedApps.Clear();
    }

    // ================================================================== internals

    private string? _lastMeterText;
    private string _lastStatusText = string.Empty;
    private bool _lastDucking;
    private bool _lastPlaying;
    private double _lastDuckFraction = -1;

    /// <summary>Raises the live (status-dependent) values only when they change (status arrives at 30 Hz).</summary>
    private void RaiseLive()
    {
        string text = BackingStatusText;
        if (!string.Equals(text, _lastStatusText, StringComparison.Ordinal))
        {
            _lastStatusText = text;
            OnPropertyChanged(nameof(BackingStatusText));
        }
        bool ducking = IsDucking;
        if (ducking != _lastDucking)
        {
            _lastDucking = ducking;
            OnPropertyChanged(nameof(IsDucking));
        }
        bool playing = IsBackingPlaying;
        if (playing != _lastPlaying)
        {
            _lastPlaying = playing;
            OnPropertyChanged(nameof(IsBackingPlaying));
        }
        double frac = Math.Round(DuckFraction, 2);
        if (Math.Abs(frac - _lastDuckFraction) > 1e-9)
        {
            _lastDuckFraction = frac;
            OnPropertyChanged(nameof(DuckFraction));
        }
    }

    private void OnAppsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        WatchApps();
        RaiseAppLabels();
    }

    private void OnAppPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not AudioApp app) return;
        if ((e.PropertyName is nameof(AudioApp.IsActive) or nameof(AudioApp.DisplayName) or nameof(AudioApp.IsAudible))
            && JamFormat.Same(app.AppId, S.BackingAppId))
        {
            RaiseAppLabels();
            RaiseLive();
        }
    }

    private void WatchApps()
    {
        var current = new HashSet<AudioApp>(_room.Coordinator.Apps);
        foreach (var gone in _watchedApps.Where(a => !current.Contains(a)).ToList())
        {
            gone.PropertyChanged -= OnAppPropertyChanged;
            _watchedApps.Remove(gone);
        }
        foreach (var app in current)
        {
            if (_watchedApps.Add(app)) app.PropertyChanged += OnAppPropertyChanged;
        }
    }

    private void Raise(params string[] names)
    {
        foreach (var name in names) OnPropertyChanged(name);
    }

    private AudioApp? FindApp(string appId) => _room.Coordinator.Apps.FirstOrDefault(a => JamFormat.Same(a.AppId, appId));

    private static bool IsSystemSounds(AudioApp app) => app.AppId.StartsWith('@');

    private string BackingAppDisplayName(string appId)
    {
        var app = FindApp(appId);
        if (app is not null && !string.IsNullOrWhiteSpace(app.DisplayName)) return app.DisplayName;
        string name = appId.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? appId[..^4] : appId;
        int slash = Math.Max(name.LastIndexOf('\\'), name.LastIndexOf('!'));
        if (slash >= 0 && slash < name.Length - 1) name = name[(slash + 1)..];
        return name.Length > 0 ? char.ToUpperInvariant(name[0]) + name[1..] : appId;
    }
}
