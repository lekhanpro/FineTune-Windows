// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

namespace FineTune.Models;

/// <summary>Managed mirror of FT_JamStatus (ABI v2), polled at 30 Hz while the Jam Room is visible.</summary>
public readonly record struct JamStatus
{
    /// <summary>FT_JamStatus.state == FT_JAM_RUNNING.</summary>
    public bool IsRunning { get; init; }
    /// <summary>FT_JamStatus.state == FT_JAM_ERROR (stream failed; see <see cref="LastError"/>).</summary>
    public bool HasFailed { get; init; }
    /// <summary>Processing rate (0 when stopped).</summary>
    public int SampleRate { get; init; }
    /// <summary>Post-gain input peak 0..1.</summary>
    public float InputPeak { get; init; }
    /// <summary>Monitor output peak 0..1.</summary>
    public float OutputPeak { get; init; }
    /// <summary>Backing app level after level / duck, 0..1.</summary>
    public float BackingPeak { get; init; }
    /// <summary>Current ducking gain in dB (≤ 0).</summary>
    public float DuckGainDb { get; init; }
    public float CaptureLatencyMs { get; init; }
    public float RenderLatencyMs { get; init; }
    /// <summary>Input-to-monitor latency estimate (FT_JamStatus.totalLatencyMs).</summary>
    public float LatencyMs { get; init; }
    /// <summary>IAudioClient3 minimum periods are in use.</summary>
    public bool IsLowLatency { get; init; }
    /// <summary>Beat within the bar 0..beatsPerBar-1 (-1 = metronome off).</summary>
    public int MetronomeBeat { get; init; }
    /// <summary>Bars since the metronome started (negative during a count-in).</summary>
    public int MetronomeBar { get; init; }
    /// <summary>Absolute beat counter (bar × beatsPerBar + beat), -1 = metronome off. Drives the beat-pulse animation.</summary>
    public int BeatIndex { get; init; }
    /// <summary>&gt; 0 while a recording count-in runs.</summary>
    public int CountInBeatsRemaining { get; init; }
    public bool BackingActive { get; init; }
    /// <summary>HRESULT of the last stream failure (0 = none).</summary>
    public int LastError { get; init; }
    /// <summary>Detected pitch in Hz (0 = none).</summary>
    public float TunerHz { get; init; }
    /// <summary>MIDI note number of the nearest note (-1 = none).</summary>
    public int TunerNote { get; init; }
    /// <summary>Deviation from <see cref="TunerNote"/> in cents (−50..+50).</summary>
    public float TunerCents { get; init; }
    /// <summary>YIN confidence 0..1.</summary>
    public float TunerConfidence { get; init; }

    public static JamStatus Stopped => new() { BeatIndex = -1, MetronomeBeat = -1, TunerNote = -1 };

    /// <summary>Beat within the bar (0-based), or -1 when the metronome is off.</summary>
    public int BeatInBar(TimeSignature ts)
    {
        if (MetronomeBeat >= 0) return MetronomeBeat;
        if (BeatIndex < 0) return -1;
        int n = ts.BeatsPerBar();
        return ((BeatIndex % n) + n) % n;
    }

    public bool HasPitch => TunerNote >= 0 && TunerHz > 0 && TunerConfidence >= TunerMath.MinConfidence;
}

/// <summary>Note naming / cents maths shared by the tuner UI and the fake engine.</summary>
public static class TunerMath
{
    public const float MinConfidence = 0.5f;

    private static readonly string[] Names = { "C", "C♯", "D", "D♯", "E", "F", "F♯", "G", "G♯", "A", "A♯", "B" };

    /// <summary>Nearest MIDI note and cents offset for <paramref name="hz"/> with A4 = <paramref name="a4Hz"/>.</summary>
    public static (int Note, double Cents) FromFrequency(double hz, double a4Hz = JamRoomSettings.DefaultA4Hz)
    {
        if (!(hz > 0) || !(a4Hz > 0)) return (-1, 0);
        double midi = 69 + 12 * Math.Log2(hz / a4Hz);
        int note = (int)Math.Round(midi);
        return (note, (midi - note) * 100.0);
    }

    public static double Frequency(int midiNote, double a4Hz = JamRoomSettings.DefaultA4Hz)
        => a4Hz * Math.Pow(2, (midiNote - 69) / 12.0);

    /// <summary>"A", "C♯" … (empty for no note).</summary>
    public static string NoteName(int midiNote) => midiNote < 0 ? string.Empty : Names[midiNote % 12];

    /// <summary>Scientific pitch octave (A4 = 69 → 4).</summary>
    public static int Octave(int midiNote) => midiNote < 0 ? 0 : (midiNote / 12) - 1;

    /// <summary>"A4", "E2" … (empty for no note).</summary>
    public static string NoteLabel(int midiNote) => midiNote < 0 ? string.Empty : NoteName(midiNote) + Octave(midiNote).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>|cents| ≤ 5 counts as in tune.</summary>
    public static bool IsInTune(double cents) => Math.Abs(cents) <= 5.0;
}
