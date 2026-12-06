// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.ViewModels.JamRoom;

/// <summary>A metronome beat sounded (drives the shape-morphing beat dots).</summary>
public sealed class MetronomeBeatEventArgs : EventArgs
{
    public MetronomeBeatEventArgs(int beatInBar, int beatsPerBar, bool isAccent, bool isCountIn)
    {
        BeatInBar = beatInBar;
        BeatsPerBar = beatsPerBar;
        IsAccent = isAccent;
        IsCountIn = isCountIn;
    }

    /// <summary>0-based beat within the bar.</summary>
    public int BeatInBar { get; }

    public int BeatsPerBar { get; }

    /// <summary>First beat of the bar with "Accent first beat" on.</summary>
    public bool IsAccent { get; }

    /// <summary>The beat belongs to a recording count-in.</summary>
    public bool IsCountIn { get; }
}

/// <summary>
/// Metronome part of the Jam Room (<c>MetronomeCard</c>): on/off, 30…300 BPM with ±1 / ±10 steps and tap tempo,
/// time signature (2/4 3/4 4/4 6/8), accent first beat, click level, recording count-in, and the beat clock derived
/// from the engine status (<see cref="Beat"/>, <see cref="CurrentBeat"/>). One shared instance per room:
/// <see cref="For"/> (= <see cref="JamRoomViewModel.GetPart{T}"/>; disposed with the room). Reads
/// <see cref="JamRoomViewModel.Settings"/> / <see cref="JamRoomViewModel.Status"/>, writes through
/// <see cref="JamRoomViewModel.UpdateSettings"/>. WinUI-free.
/// </summary>
public sealed class MetronomeViewModel : ObservableObject, IDisposable
{
    /// <summary>PageUp / PageDown step of the tempo readout.</summary>
    public const int LargeBpmStep = 10;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly JamRoomViewModel _room;
    private readonly JamRoomService _service;
    private readonly RelayCommand _increase;
    private readonly RelayCommand _decrease;
    private int _lastBeatIndex = -1;
    private int _currentBeat = -1;
    private bool _disposed;

    public MetronomeViewModel(JamRoomViewModel room)
    {
        _room = room ?? throw new ArgumentNullException(nameof(room));
        _service = room.Service;
        _increase = new RelayCommand(() => StepBpm(+1), () => CanIncreaseBpm);
        _decrease = new RelayCommand(() => StepBpm(-1), () => CanDecreaseBpm);
        TapTempoCommand = new RelayCommand(() => TapTempo());
        TimeSignatureLabels = TimeSignatureExtensions.All.Select(t => t.Label()).ToArray();
        var countIn = new List<string> { "Off" };
        for (int bars = 1; bars <= JamRoomSettings.MaxCountInBars; bars++)
        {
            countIn.Add(bars.ToString(Inv) + (bars == 1 ? " bar" : " bars"));
        }
        CountInLabels = countIn;
        _room.SettingsChanged += OnSettingsChanged;
        _room.StatusUpdated += OnStatusUpdated;
        _room.PropertyChanged += OnRoomPropertyChanged;
        _service.PropertyChanged += OnServicePropertyChanged;
    }

    /// <summary>The shared metronome part of <paramref name="room"/>.</summary>
    public static MetronomeViewModel For(JamRoomViewModel room)
    {
        ArgumentNullException.ThrowIfNull(room);
        return room.GetPart(r => new MetronomeViewModel(r));
    }

    public JamRoomViewModel Room => _room;

    /// <summary>A metronome beat sounded (only while a Jam view is attached and the room is live).</summary>
    public event EventHandler<MetronomeBeatEventArgs>? Beat;

    private JamRoomSettings S => _room.Settings;

    // ------------------------------------------------------------------ on / off

    public bool IsEnabled
    {
        get => S.MetronomeEnabled;
        set
        {
            if (value != S.MetronomeEnabled) _room.UpdateSettings(s => s.MetronomeEnabled = value);
        }
    }

    /// <summary>Audio flows (live or recording); beats only arrive then.</summary>
    public bool IsLive => _room.IsLive;

    // ------------------------------------------------------------------ tempo

    public IRelayCommand IncreaseBpmCommand => _increase;

    public IRelayCommand DecreaseBpmCommand => _decrease;

    public IRelayCommand TapTempoCommand { get; }

    public int MinBpm => JamRoomSettings.MinBpm;

    public int MaxBpm => JamRoomSettings.MaxBpm;

    public int Bpm
    {
        get => S.MetronomeBpm;
        set
        {
            int v = Math.Clamp(value, JamRoomSettings.MinBpm, JamRoomSettings.MaxBpm);
            if (v != S.MetronomeBpm) _room.UpdateSettings(s => s.MetronomeBpm = v);
        }
    }

    /// <summary>"120".</summary>
    public string BpmText => S.MetronomeBpm.ToString(Inv);

    public bool CanIncreaseBpm => S.MetronomeBpm < JamRoomSettings.MaxBpm;

    public bool CanDecreaseBpm => S.MetronomeBpm > JamRoomSettings.MinBpm;

    /// <summary>Classical tempo marking of <see cref="Bpm"/> ("Andante", "Allegro" …).</summary>
    public string TempoMarking => MarkingFor(S.MetronomeBpm);

    /// <summary>Narrator value of the tempo readout: "120 BPM, Allegro".</summary>
    public string BpmAutomationText => BpmText + " BPM, " + TempoMarking;

    /// <summary>Taps registered in the current tap-tempo run.</summary>
    public int TapCount => _service.TapTempo.TapCount;

    /// <summary>Tap button caption: "Tap" or "Tap · 3" while a run is in progress.</summary>
    public string TapCaption => TapCount > 1 ? "Tap · " + TapCount.ToString(Inv) : "Tap";

    /// <summary>Adds <paramref name="delta"/> BPM (clamped 30…300).</summary>
    public void StepBpm(int delta)
    {
        if (delta != 0) Bpm = S.MetronomeBpm + delta;
    }

    /// <summary>Registers a tap; returns the new BPM once two taps fall within 2 s (the service stores it).</summary>
    public double? TapTempo()
    {
        if (_disposed) return null;
        double? bpm = _service.Tap();
        OnPropertyChanged(nameof(TapCount));
        OnPropertyChanged(nameof(TapCaption));
        return bpm;
    }

    // ------------------------------------------------------------------ bar

    /// <summary>"2/4", "3/4", "4/4", "6/8" (indices match <see cref="TimeSignatureIndex"/>).</summary>
    public IReadOnlyList<string> TimeSignatureLabels { get; }

    public int TimeSignatureIndex
    {
        get => IndexOf(S.TimeSignature);
        set
        {
            var all = TimeSignatureExtensions.All;
            if (value < 0 || value >= all.Count) return;
            var ts = all[value];
            if (ts != S.TimeSignature) _room.UpdateSettings(s => s.TimeSignature = ts);
        }
    }

    public int BeatsPerBar => S.TimeSignature.BeatsPerBar();

    public string TimeSignatureText => S.TimeSignature.Label();

    public bool AccentFirstBeat
    {
        get => S.AccentFirstBeat;
        set
        {
            if (value != S.AccentFirstBeat) _room.UpdateSettings(s => s.AccentFirstBeat = value);
        }
    }

    /// <summary>Click level 0…100 %.</summary>
    public double LevelPercent
    {
        get => Math.Round(S.MetronomeLevel * 100);
        set
        {
            if (!double.IsFinite(value)) return;
            double v = Math.Round(Math.Clamp(value, 0, 100)) / 100.0;
            if (Math.Abs(v - S.MetronomeLevel) > 1e-6) _room.UpdateSettings(s => s.MetronomeLevel = v);
        }
    }

    /// <summary>"60%".</summary>
    public string LevelText => JamFormat.Percent(S.MetronomeLevel);

    // ------------------------------------------------------------------ count-in

    /// <summary>"Off", "1 bar", "2 bars" (index = bars).</summary>
    public IReadOnlyList<string> CountInLabels { get; }

    /// <summary>Count-in bars before a recording starts (0 = off).</summary>
    public int CountInBars
    {
        get => S.CountInBars;
        set
        {
            int v = Math.Clamp(value, 0, JamRoomSettings.MaxCountInBars);
            if (v != S.CountInBars) _room.UpdateSettings(s => s.CountInBars = v);
        }
    }

    public bool IsCountingIn => _service.IsCountingIn;

    /// <summary>"Count-in · 3" while the engine counts in (empty otherwise).</summary>
    public string CountInText => _service.IsCountingIn
        ? "Count-in · " + Math.Max(1, _service.CountInBeatsRemaining).ToString(Inv)
        : string.Empty;

    // ------------------------------------------------------------------ beat

    /// <summary>0-based beat sounding now (−1 = none).</summary>
    public int CurrentBeat
    {
        get => _currentBeat;
        private set
        {
            if (SetProperty(ref _currentBeat, value)) OnPropertyChanged(nameof(StatusText));
        }
    }

    /// <summary>"Metronome off", "Clicks when the room is live", "Count-in · 3", "Beat 2 of 4".</summary>
    public string StatusText
    {
        get
        {
            if (!S.MetronomeEnabled) return "Metronome off";
            if (!_room.IsLive) return "Clicks when the room is live";
            if (_service.IsCountingIn) return CountInText;
            return _currentBeat < 0
                ? "Waiting for the first beat"
                : string.Format(Inv, "Beat {0} of {1}", _currentBeat + 1, BeatsPerBar);
        }
    }

    /// <summary>Tempo marking for a BPM value (Grave … Prestissimo).</summary>
    public static string MarkingFor(int bpm) => bpm switch
    {
        < 40 => "Grave",
        < 60 => "Largo",
        < 66 => "Larghetto",
        < 76 => "Adagio",
        < 108 => "Andante",
        < 120 => "Moderato",
        < 156 => "Allegro",
        < 176 => "Vivace",
        < 200 => "Presto",
        _ => "Prestissimo",
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _room.SettingsChanged -= OnSettingsChanged;
        _room.StatusUpdated -= OnStatusUpdated;
        _room.PropertyChanged -= OnRoomPropertyChanged;
        _service.PropertyChanged -= OnServicePropertyChanged;
    }

    // ------------------------------------------------------------------ plumbing

    private void OnSettingsChanged(object? sender, JamSettingsChangedEventArgs e)
    {
        var o = e.OldSettings;
        var n = e.NewSettings;
        if (o.MetronomeEnabled != n.MetronomeEnabled)
        {
            OnPropertyChanged(nameof(IsEnabled));
            if (!n.MetronomeEnabled) ResetBeat();
            OnPropertyChanged(nameof(StatusText));
        }
        if (o.MetronomeBpm != n.MetronomeBpm)
        {
            OnPropertyChanged(nameof(Bpm));
            OnPropertyChanged(nameof(BpmText));
            OnPropertyChanged(nameof(TempoMarking));
            OnPropertyChanged(nameof(BpmAutomationText));
            OnPropertyChanged(nameof(CanIncreaseBpm));
            OnPropertyChanged(nameof(CanDecreaseBpm));
            _increase.NotifyCanExecuteChanged();
            _decrease.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(TapCount));
            OnPropertyChanged(nameof(TapCaption));
        }
        if (o.TimeSignature != n.TimeSignature)
        {
            OnPropertyChanged(nameof(TimeSignatureIndex));
            OnPropertyChanged(nameof(BeatsPerBar));
            OnPropertyChanged(nameof(TimeSignatureText));
            OnPropertyChanged(nameof(StatusText));
        }
        if (o.AccentFirstBeat != n.AccentFirstBeat) OnPropertyChanged(nameof(AccentFirstBeat));
        if (o.MetronomeLevel != n.MetronomeLevel)
        {
            OnPropertyChanged(nameof(LevelPercent));
            OnPropertyChanged(nameof(LevelText));
        }
        if (o.CountInBars != n.CountInBars) OnPropertyChanged(nameof(CountInBars));
    }

    private void OnStatusUpdated(object? sender, JamStatus st)
    {
        if (_disposed) return;
        if (!st.IsRunning || st.BeatIndex < 0 || !S.MetronomeEnabled)
        {
            ResetBeat();
            return;
        }
        int beat = st.BeatInBar(S.TimeSignature);
        if (st.BeatIndex == _lastBeatIndex && beat == _currentBeat) return;
        bool isNewBeat = st.BeatIndex != _lastBeatIndex;
        _lastBeatIndex = st.BeatIndex;
        CurrentBeat = beat;
        if (isNewBeat && beat >= 0)
        {
            bool countIn = st.MetronomeBar < 0 || st.CountInBeatsRemaining > 0;
            Beat?.Invoke(this, new MetronomeBeatEventArgs(beat, BeatsPerBar, beat == 0 && S.AccentFirstBeat, countIn));
        }
    }

    private void OnRoomPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(JamRoomViewModel.IsLive):
            case nameof(JamRoomViewModel.State):
                if (!_room.IsLive) ResetBeat();
                OnPropertyChanged(nameof(IsLive));
                OnPropertyChanged(nameof(StatusText));
                break;
            case "":
            case null:
                OnPropertyChanged(string.Empty);
                _increase.NotifyCanExecuteChanged();
                _decrease.NotifyCanExecuteChanged();
                break;
        }
    }

    private void OnServicePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(JamRoomService.IsCountingIn) or nameof(JamRoomService.CountInBeatsRemaining))
        {
            OnPropertyChanged(nameof(IsCountingIn));
            OnPropertyChanged(nameof(CountInText));
            OnPropertyChanged(nameof(StatusText));
        }
    }

    private void ResetBeat()
    {
        _lastBeatIndex = -1;
        CurrentBeat = -1;
    }

    private static int IndexOf(TimeSignature ts)
    {
        var all = TimeSignatureExtensions.All;
        for (int i = 0; i < all.Count; i++)
        {
            if (all[i] == ts) return i;
        }
        return 2;
    }
}
