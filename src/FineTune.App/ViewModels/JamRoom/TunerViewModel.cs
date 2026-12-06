// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FineTune.Models;

namespace FineTune.ViewModels.JamRoom;

/// <summary>
/// Tuner part of the Jam Room (<c>TunerCard</c>): note / octave / cents of the engine's YIN pitch detector
/// (<see cref="JamStatus"/>) and the A4 reference (415…466 Hz, default 440). One shared instance per room:
/// <see cref="For"/> (= <see cref="JamRoomViewModel.GetPart{T}"/>; disposed with the room). WinUI-free.
/// <see cref="Announcement"/> changes only when the spoken reading changes (note or in-tune state), so a view can
/// notify Narrator without flooding it at the 30 Hz status rate.
/// </summary>
public sealed class TunerViewModel : ObservableObject, IDisposable
{
    /// <summary>Default concert pitch.</summary>
    public const double StandardA4Hz = JamRoomSettings.DefaultA4Hz;

    /// <summary>Needle range of the gauge (± cents).</summary>
    public const double GaugeRangeCents = 50;

    /// <summary>A4 stepper step (Hz).</summary>
    public const double A4Step = 1;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static readonly string[] ReadingNames =
    [
        nameof(HasPitch), nameof(NoteName), nameof(OctaveText), nameof(Cents), nameof(CentsText), nameof(IsInTune),
        nameof(IsFlat), nameof(IsSharp), nameof(Direction), nameof(FrequencyText), nameof(Hint), nameof(AutomationText),
    ];

    private readonly JamRoomViewModel _room;
    private readonly RelayCommand _increase;
    private readonly RelayCommand _decrease;
    private readonly RelayCommand _reset;
    private JamStatus _status;
    private string _announcement;
    private bool _disposed;

    public TunerViewModel(JamRoomViewModel room)
    {
        _room = room ?? throw new ArgumentNullException(nameof(room));
        _status = room.Status;
        _increase = new RelayCommand(() => StepA4(+1), () => CanIncreaseA4);
        _decrease = new RelayCommand(() => StepA4(-1), () => CanDecreaseA4);
        _reset = new RelayCommand(() => A4Hz = StandardA4Hz, () => !IsStandardA4);
        _announcement = BuildAnnouncement();
        _room.SettingsChanged += OnSettingsChanged;
        _room.StatusUpdated += OnStatusUpdated;
        _room.PropertyChanged += OnRoomPropertyChanged;
    }

    /// <summary>The shared tuner part of <paramref name="room"/>.</summary>
    public static TunerViewModel For(JamRoomViewModel room)
    {
        ArgumentNullException.ThrowIfNull(room);
        return room.GetPart(r => new TunerViewModel(r));
    }

    public JamRoomViewModel Room => _room;

    private JamRoomSettings S => _room.Settings;

    // ------------------------------------------------------------------ state

    public bool IsEnabled
    {
        get => S.TunerEnabled;
        set
        {
            if (value != S.TunerEnabled) _room.UpdateSettings(s => s.TunerEnabled = value);
        }
    }

    public bool IsLive => _room.IsLive;

    /// <summary>A pitch with enough confidence is detected.</summary>
    public bool HasPitch => _room.IsLive && S.TunerEnabled && _status.IsRunning && _status.HasPitch;

    /// <summary>"C♯" (or "–" without pitch).</summary>
    public string NoteName => HasPitch ? TunerMath.NoteName(_status.TunerNote) : "–";

    /// <summary>"4" (empty without pitch).</summary>
    public string OctaveText => HasPitch ? TunerMath.Octave(_status.TunerNote).ToString(Inv) : string.Empty;

    /// <summary>Needle position −50…+50 cents (0 without pitch, so the needle springs back to the centre).</summary>
    public double Cents => HasPitch ? Math.Clamp(_status.TunerCents, -GaugeRangeCents, GaugeRangeCents) : 0;

    /// <summary>"+12 ¢", "−3 ¢", "0 ¢" (empty without pitch).</summary>
    public string CentsText
    {
        get
        {
            if (!HasPitch) return string.Empty;
            double c = Math.Round(Cents);
            if (Math.Abs(c) < 0.5) return "0 ¢";
            return (c > 0 ? "+" : "−") + Math.Abs(c).ToString("0", Inv) + " ¢";
        }
    }

    public bool IsInTune => HasPitch && TunerMath.IsInTune(_status.TunerCents);

    public bool IsFlat => HasPitch && !IsInTune && _status.TunerCents < 0;

    public bool IsSharp => HasPitch && !IsInTune && _status.TunerCents > 0;

    /// <summary>−1 flat, 0 in tune / no pitch, +1 sharp.</summary>
    public int Direction => IsFlat ? -1 : IsSharp ? 1 : 0;

    /// <summary>"110.0 Hz" (empty without pitch).</summary>
    public string FrequencyText => HasPitch ? _status.TunerHz.ToString("0.0", Inv) + " Hz" : string.Empty;

    /// <summary>"In tune", "Flat", "Sharp", "Play a note", "Tuner off", "Start the room to tune".</summary>
    public string Hint
    {
        get
        {
            if (!S.TunerEnabled) return "Tuner off";
            if (!_room.IsLive) return "Start the room to tune";
            if (!HasPitch) return "Play a note";
            return IsInTune ? "In tune" : IsFlat ? "Flat" : "Sharp";
        }
    }

    /// <summary>Full Narrator reading: "A2, +12 cents, Sharp".</summary>
    public string AutomationText => HasPitch
        ? string.Format(Inv, "{0}{1}, {2}, {3}", NoteName, OctaveText, CentsText.Replace("¢", "cents", StringComparison.Ordinal), Hint)
        : Hint;

    /// <summary>Coarse spoken reading ("A2 sharp", "E4 in tune", "Play a note"); changes only when it differs.</summary>
    public string Announcement => _announcement;

    // ------------------------------------------------------------------ A4 reference

    public IRelayCommand IncreaseA4Command => _increase;

    public IRelayCommand DecreaseA4Command => _decrease;

    /// <summary>Back to 440 Hz.</summary>
    public IRelayCommand ResetA4Command => _reset;

    public double MinA4Hz => JamRoomSettings.MinA4Hz;

    public double MaxA4Hz => JamRoomSettings.MaxA4Hz;

    public double A4Hz
    {
        get => S.TunerA4Hz;
        set
        {
            if (!double.IsFinite(value)) return;
            double v = Math.Round(Math.Clamp(value, JamRoomSettings.MinA4Hz, JamRoomSettings.MaxA4Hz));
            if (Math.Abs(v - S.TunerA4Hz) > 1e-6) _room.UpdateSettings(s => s.TunerA4Hz = v);
        }
    }

    /// <summary>"A4 = 440 Hz".</summary>
    public string A4Text => "A4 = " + A4ValueText;

    /// <summary>"440 Hz".</summary>
    public string A4ValueText => S.TunerA4Hz.ToString("0", Inv) + " Hz";

    /// <summary>"Reference A4, 440 hertz".</summary>
    public string A4AutomationText => "Reference A4, " + S.TunerA4Hz.ToString("0", Inv) + " hertz";

    public bool IsStandardA4 => Math.Abs(S.TunerA4Hz - StandardA4Hz) < 0.5;

    public bool CanIncreaseA4 => S.TunerA4Hz < JamRoomSettings.MaxA4Hz;

    public bool CanDecreaseA4 => S.TunerA4Hz > JamRoomSettings.MinA4Hz;

    /// <summary>Moves the reference by <paramref name="steps"/> Hz (clamped 415…466).</summary>
    public void StepA4(int steps)
    {
        if (steps != 0) A4Hz = S.TunerA4Hz + steps * A4Step;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _room.SettingsChanged -= OnSettingsChanged;
        _room.StatusUpdated -= OnStatusUpdated;
        _room.PropertyChanged -= OnRoomPropertyChanged;
    }

    // ------------------------------------------------------------------ plumbing

    private void OnSettingsChanged(object? sender, JamSettingsChangedEventArgs e)
    {
        if (e.OldSettings.TunerEnabled != e.NewSettings.TunerEnabled)
        {
            OnPropertyChanged(nameof(IsEnabled));
            RaiseReading();
        }
        if (e.OldSettings.TunerA4Hz != e.NewSettings.TunerA4Hz)
        {
            OnPropertyChanged(nameof(A4Hz));
            OnPropertyChanged(nameof(A4Text));
            OnPropertyChanged(nameof(A4ValueText));
            OnPropertyChanged(nameof(A4AutomationText));
            OnPropertyChanged(nameof(IsStandardA4));
            OnPropertyChanged(nameof(CanIncreaseA4));
            OnPropertyChanged(nameof(CanDecreaseA4));
            _increase.NotifyCanExecuteChanged();
            _decrease.NotifyCanExecuteChanged();
            _reset.NotifyCanExecuteChanged();
        }
    }

    private void OnStatusUpdated(object? sender, JamStatus st)
    {
        if (_disposed) return;
        bool hadPitch = HasPitch;
        _status = st;
        if (hadPitch || HasPitch) RaiseReading();
    }

    private void OnRoomPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(JamRoomViewModel.IsLive):
            case nameof(JamRoomViewModel.State):
                if (!_room.IsLive) _status = JamStatus.Stopped;
                OnPropertyChanged(nameof(IsLive));
                RaiseReading();
                break;
            case "":
            case null:
                OnPropertyChanged(string.Empty);
                UpdateAnnouncement();
                break;
        }
    }

    private void RaiseReading()
    {
        foreach (string name in ReadingNames) OnPropertyChanged(name);
        UpdateAnnouncement();
    }

    private string BuildAnnouncement()
    {
        if (!HasPitch) return Hint;
        string state = IsInTune ? "in tune" : IsFlat ? "flat" : "sharp";
        return NoteName + OctaveText + " " + state;
    }

    private void UpdateAnnouncement()
    {
        string next = BuildAnnouncement();
        if (string.Equals(next, _announcement, StringComparison.Ordinal)) return;
        _announcement = next;
        OnPropertyChanged(nameof(Announcement));
    }
}
