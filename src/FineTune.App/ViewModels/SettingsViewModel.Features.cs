// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.ViewModels;

/// <summary>
/// Settings → Jam Room (room defaults + Recordings folder) and Settings → Audio → Sleep Timer defaults.
/// Values are persisted in settings.json v13 (<c>jamRoom</c>, <c>recorder</c>, <c>sleepTimer</c>). When the
/// <see cref="JamRoomService"/> exists its <see cref="JamRoomService.UpdateSettings"/> is used, so a running room
/// is reconfigured live; otherwise the values are written directly.
/// </summary>
public sealed partial class SettingsViewModel
{
    /// <summary>Order of the input-channel segments.</summary>
    public static IReadOnlyList<JamInputChannel> JamInputChannels { get; } =
        new[] { JamInputChannel.MonoSum, JamInputChannel.Left, JamInputChannel.Right, JamInputChannel.Stereo };

    public static IReadOnlyList<string> JamInputChannelLabels { get; } = new[] { "Mono", "Left", "Right", "Stereo" };

    public static IReadOnlyList<JamRecordSource> JamRecordSources { get; } =
        new[] { JamRecordSource.Mix, JamRecordSource.Input, JamRecordSource.Backing };

    public static IReadOnlyList<string> JamRecordSourceLabels { get; } = new[] { "Mix", "Input", "Backing" };

    public static IReadOnlyList<string> JamCountInLabels { get; } = new[] { "Off", "1 bar", "2 bars" };

    /// <summary>Sleep timer presets (minutes), same as the header overflow menu.</summary>
    public static IReadOnlyList<int> SleepPresetMinutes => SleepTimerService.PresetMinutes;

    public static IReadOnlyList<string> SleepPresetLabels { get; } = SleepTimerService.PresetMinutes.Select(FormatMinutes).ToList();

    private JamRoomSettings Jam => _settings.Data.JamRoom;

    private void UpdateJam(Action<JamRoomSettings> mutate)
    {
        if (_jam is not null)
        {
            _jam.UpdateSettings(mutate);
        }
        else
        {
            _settings.Update(d =>
            {
                mutate(d.JamRoom);
                d.JamRoom.Normalize();
            });
        }
        RaiseJam();
    }

    // ------------------------------------------------------------------ Jam Room: input / monitor

    public string JamInputDeviceName => Jam.InputDeviceUid is { } uid
        ? DeviceName(uid) + (_coordinator.FindDevice(DataFlow.Capture, uid) is null ? " (not connected)" : string.Empty)
        : "Windows default" + (_coordinator.DefaultInputDevice is { } d ? $" ({d.Name})" : string.Empty);

    public string? JamInputDeviceUid => Jam.InputDeviceUid;

    /// <summary>"Windows default" first, then every visible capture device (+ the remembered one if disconnected).</summary>
    public IReadOnlyList<DeviceChoice> GetJamInputDeviceChoices()
    {
        var list = new List<DeviceChoice> { new(null, "Windows default" + (_coordinator.DefaultInputDevice is { } d ? $" ({d.Name})" : string.Empty)) };
        list.AddRange(InputDeviceChoices());
        AppendRemembered(list, Jam.InputDeviceUid);
        return list;
    }

    public void SetJamInputDevice(string? uid) => UpdateJam(j => j.InputDeviceUid = uid);

    public int JamInputChannelIndex
    {
        get => Math.Max(0, IndexOfList(JamInputChannels, Jam.InputChannel));
        set
        {
            if (value < 0 || value >= JamInputChannels.Count) { RestoreSelection(nameof(JamInputChannelIndex)); return; }
            var channel = JamInputChannels[value];
            if (channel != Jam.InputChannel) UpdateJam(j => j.InputChannel = channel);
        }
    }

    public bool JamMonitorEnabled
    {
        get => Jam.MonitorEnabled;
        set
        {
            if (value != Jam.MonitorEnabled) UpdateJam(j => j.MonitorEnabled = value);
        }
    }

    public string JamMonitorDeviceName => Jam.MonitorDeviceUid is { } uid
        ? DeviceName(uid) + (_coordinator.FindDevice(DataFlow.Render, uid) is null ? " (not connected)" : string.Empty)
        : "Windows default" + (_coordinator.DefaultOutputDevice is { } d ? $" ({d.Name})" : string.Empty);

    public string? JamMonitorDeviceUid => Jam.MonitorDeviceUid;

    public IReadOnlyList<DeviceChoice> GetJamMonitorDeviceChoices()
    {
        var list = new List<DeviceChoice> { new(null, "Windows default" + (_coordinator.DefaultOutputDevice is { } d ? $" ({d.Name})" : string.Empty)) };
        list.AddRange(OutputDeviceChoices());
        AppendRemembered(list, Jam.MonitorDeviceUid);
        return list;
    }

    public void SetJamMonitorDevice(string? uid) => UpdateJam(j => j.MonitorDeviceUid = uid);

    private void AppendRemembered(List<DeviceChoice> list, string? uid)
    {
        if (uid is not null && list.All(c => !string.Equals(c.Uid, uid, StringComparison.OrdinalIgnoreCase)))
            list.Add(new DeviceChoice(uid, DeviceName(uid) + " (not connected)", IsAvailable: false));
    }

    // ------------------------------------------------------------------ Jam Room: metronome / tuner / recording

    /// <summary>Default metronome tempo 30…300 BPM (slider value).</summary>
    public double JamBpm
    {
        get => Jam.MetronomeBpm;
        set
        {
            if (double.IsNaN(value)) return;
            int bpm = (int)Math.Clamp(Math.Round(value), JamRoomSettings.MinBpm, JamRoomSettings.MaxBpm);
            if (bpm != Jam.MetronomeBpm) UpdateJam(j => j.MetronomeBpm = bpm);
        }
    }

    public string JamBpmText => Jam.MetronomeBpm.ToString(CultureInfo.CurrentCulture) + " BPM";

    public int JamTimeSignatureIndex
    {
        get => Math.Max(0, IndexOfList(TimeSignatureExtensions.All, Jam.TimeSignature));
        set
        {
            if (value < 0 || value >= TimeSignatureExtensions.All.Count) { RestoreSelection(nameof(JamTimeSignatureIndex)); return; }
            var ts = TimeSignatureExtensions.All[value];
            if (ts != Jam.TimeSignature) UpdateJam(j => j.TimeSignature = ts);
        }
    }

    public static IReadOnlyList<string> JamTimeSignatureLabels { get; } = TimeSignatureExtensions.All.Select(t => t.Label()).ToList();

    public bool JamAccentFirstBeat
    {
        get => Jam.AccentFirstBeat;
        set
        {
            if (value != Jam.AccentFirstBeat) UpdateJam(j => j.AccentFirstBeat = value);
        }
    }

    public int JamCountInIndex
    {
        get => Math.Clamp(Jam.CountInBars, 0, JamRoomSettings.MaxCountInBars);
        set
        {
            if (value < 0 || value > JamRoomSettings.MaxCountInBars) { RestoreSelection(nameof(JamCountInIndex)); return; }
            if (value != Jam.CountInBars) UpdateJam(j => j.CountInBars = value);
        }
    }

    /// <summary>Tuner reference A4 = 415…466 Hz.</summary>
    public double JamTunerA4Hz
    {
        get => Jam.TunerA4Hz;
        set
        {
            if (double.IsNaN(value)) return;
            double hz = Math.Clamp(Math.Round(value), JamRoomSettings.MinA4Hz, JamRoomSettings.MaxA4Hz);
            if (Math.Abs(hz - Jam.TunerA4Hz) >= 0.5) UpdateJam(j => j.TunerA4Hz = hz);
        }
    }

    public string JamTunerA4Text => "A4 = " + Jam.TunerA4Hz.ToString("0", CultureInfo.CurrentCulture) + " Hz";

    public int JamRecordSourceIndex
    {
        get => Math.Max(0, IndexOfList(JamRecordSources, Jam.RecordSource));
        set
        {
            if (value < 0 || value >= JamRecordSources.Count) { RestoreSelection(nameof(JamRecordSourceIndex)); return; }
            var source = JamRecordSources[value];
            if (source != Jam.RecordSource) UpdateJam(j => j.RecordSource = source);
        }
    }

    /// <summary>Restores the Jam Room defaults (keeps the selected devices and the backing app).</summary>
    [RelayCommand]
    private void ResetJamRoomDefaults()
    {
        var defaults = new JamRoomSettings();
        UpdateJam(j =>
        {
            j.InputChannel = defaults.InputChannel;
            j.MonitorEnabled = defaults.MonitorEnabled;
            j.MetronomeBpm = defaults.MetronomeBpm;
            j.TimeSignature = defaults.TimeSignature;
            j.AccentFirstBeat = defaults.AccentFirstBeat;
            j.CountInBars = defaults.CountInBars;
            j.TunerA4Hz = defaults.TunerA4Hz;
            j.RecordSource = defaults.RecordSource;
        });
    }

    /// <summary>"Live" / "Not running" line for the Jam Room page header.</summary>
    public string JamRoomStatusText => _jam is null
        ? "The Jam Room is not available in this build."
        : _jam.State switch
        {
            JamRoomState.Live => "The Jam Room is live — changes apply immediately.",
            JamRoomState.Recording => "The Jam Room is recording — changes apply immediately.",
            JamRoomState.Starting => "The Jam Room is starting…",
            JamRoomState.Error => "The Jam Room stopped with an error. Open it from the popup to try again.",
            _ => "These defaults are used the next time you open the Jam Room.",
        };

    // ------------------------------------------------------------------ Recordings

    public string RecordingsFolder => _recorder?.OutputFolder ?? _settings.Data.Recorder.EffectiveOutputFolder;

    public bool IsDefaultRecordingsFolder => string.IsNullOrWhiteSpace(_settings.Data.Recorder.OutputFolder);

    public bool IsCustomRecordingsFolder => !IsDefaultRecordingsFolder;

    public string DefaultRecordingsFolder => RecorderSettings.DefaultOutputFolder;

    /// <summary>Stores a folder chosen in the folder picker (validated: must exist and be writable).</summary>
    public bool SetRecordingsFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            ApplyRecordingsFolder(null);
            return true;
        }
        string full;
        try
        {
            full = Path.GetFullPath(folder.Trim());
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        {
            ReportError("That folder cannot be used for recordings: " + ex.Message);
            return false;
        }
        if (!Directory.Exists(full))
        {
            ReportError("The recordings folder does not exist: " + full);
            return false;
        }
        if (!IsFolderWritable(full))
        {
            ReportError("FineTune cannot write to “" + full + "”. Choose another folder.");
            return false;
        }
        string? value = string.Equals(full.TrimEnd('\\'), RecorderSettings.DefaultOutputFolder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ? null : full;
        ApplyRecordingsFolder(value);
        return true;
    }

    [RelayCommand]
    private void ResetRecordingsFolder() => ApplyRecordingsFolder(null);

    /// <summary>Opens the recordings folder in File Explorer (creating it if needed).</summary>
    [RelayCommand]
    private void OpenRecordingsFolder()
    {
        string folder = RecordingsFolder;
        try
        {
            Directory.CreateDirectory(folder);
            using var _ = Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { folder }, UseShellExecute = false });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException)
        {
            ReportError("The recordings folder could not be opened: " + ex.Message);
        }
    }

    public bool NotifyOnRecordingFinished
    {
        get => _settings.Data.Recorder.NotifyOnFinish;
        set
        {
            if (value == _settings.Data.Recorder.NotifyOnFinish) return;
            _settings.Update(d => d.Recorder.NotifyOnFinish = value);
            OnPropertyChanged();
        }
    }

    private void ApplyRecordingsFolder(string? folder)
    {
        if (_recorder is not null) _recorder.SetOutputFolder(folder);
        else _settings.Update(d => d.Recorder.OutputFolder = folder);
        RaiseRecorder();
    }

    private static bool IsFolderWritable(string folder)
    {
        string probe = Path.Combine(folder, ".finetune-write-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
        finally
        {
            try { if (File.Exists(probe)) File.Delete(probe); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    // ------------------------------------------------------------------ Sleep timer defaults

    /// <summary>Index into <see cref="SleepPresetMinutes"/> for the default duration; −1 when a custom default is stored.</summary>
    public int SleepDefaultMinutesIndex
    {
        get => IndexOfList(SleepTimerService.PresetMinutes, _settings.Data.SleepTimer.DefaultMinutes);
        set
        {
            if (value < 0 || value >= SleepTimerService.PresetMinutes.Count) { RestoreSelection(nameof(SleepDefaultMinutesIndex)); return; }
            int minutes = SleepTimerService.PresetMinutes[value];
            if (minutes == _settings.Data.SleepTimer.DefaultMinutes) return;
            _settings.Update(d => { d.SleepTimer.DefaultMinutes = minutes; d.SleepTimer.Normalize(); });
            RaiseSleep();
        }
    }

    public string SleepDefaultText => FormatMinutes(_settings.Data.SleepTimer.DefaultMinutes);

    /// <summary>Length of the final fade, 5…300 s (slider value, 5 s steps).</summary>
    public double SleepFadeSeconds
    {
        get => _settings.Data.SleepTimer.FadeSeconds;
        set
        {
            if (double.IsNaN(value)) return;
            int seconds = (int)Math.Clamp(Math.Round(value / 5.0) * 5.0, 5, 300);
            if (seconds == _settings.Data.SleepTimer.FadeSeconds) return;
            _settings.Update(d => { d.SleepTimer.FadeSeconds = seconds; d.SleepTimer.Normalize(); });
            RaiseSleep();
        }
    }

    public string SleepFadeText => FormatSeconds(_settings.Data.SleepTimer.FadeSeconds);

    public bool SleepMuteOnExpiry
    {
        get => _settings.Data.SleepTimer.MuteOnExpiry;
        set
        {
            if (value == _settings.Data.SleepTimer.MuteOnExpiry) return;
            _settings.Update(d => d.SleepTimer.MuteOnExpiry = value);
            OnPropertyChanged();
        }
    }

    public bool IsSleepTimerActive => _sleep?.IsActive ?? false;

    /// <summary>"Sleep timer running — 12:34 left".</summary>
    public string SleepTimerStatusText => _sleep?.State is { IsActive: true } s
        ? $"Sleep timer running — {s.RemainingLabel} left" + (s.IsFading ? " (fading out)" : string.Empty)
        : "No sleep timer running. Start one from the popup header menu.";

    [RelayCommand]
    private void CancelSleepTimer()
    {
        _sleep?.Cancel();
        RaiseSleepState();
    }

    // ------------------------------------------------------------------ plumbing

    private void InitializeFeatures()
    {
        if (_jam is not null) _jam.PropertyChanged += OnJamPropertyChanged;
        if (_recorder is not null) _recorder.PropertyChanged += OnRecorderPropertyChanged;
        if (_sleep is not null) _sleep.PropertyChanged += OnSleepPropertyChanged;
        _coordinator.InputDevices.CollectionChanged += OnInputDevicesChanged;
    }

    private void DisposeFeatures()
    {
        if (_jam is not null) _jam.PropertyChanged -= OnJamPropertyChanged;
        if (_recorder is not null) _recorder.PropertyChanged -= OnRecorderPropertyChanged;
        if (_sleep is not null) _sleep.PropertyChanged -= OnSleepPropertyChanged;
        _coordinator.InputDevices.CollectionChanged -= OnInputDevicesChanged;
    }

    private void OnInputDevicesChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => _dispatcher.Run(() =>
    {
        if (!_disposed) RaiseDeviceNames();
    });

    private void OnJamPropertyChanged(object? sender, PropertyChangedEventArgs e) => _dispatcher.Run(() =>
    {
        if (_disposed) return;
        switch (e.PropertyName)
        {
            case nameof(JamRoomService.Settings):
                RaiseJam();
                break;
            case nameof(JamRoomService.State):
            case null:
            case "":
                OnPropertyChanged(nameof(JamRoomStatusText));
                break;
        }
    });

    private void OnRecorderPropertyChanged(object? sender, PropertyChangedEventArgs e) => _dispatcher.Run(() =>
    {
        if (!_disposed && e.PropertyName is nameof(RecordingService.OutputFolder) or null or "") RaiseRecorder();
    });

    private void OnSleepPropertyChanged(object? sender, PropertyChangedEventArgs e) => _dispatcher.Run(() =>
    {
        if (!_disposed) RaiseSleepState();
    });

    /// <summary>Settings.json changed (any source): re-read every v13 default.</summary>
    private void RaiseFeatureSettings()
    {
        RaiseJam();
        RaiseRecorder();
        RaiseSleep();
    }

    private void RaiseDeviceNames()
    {
        OnPropertyChanged(nameof(JamInputDeviceName));
        OnPropertyChanged(nameof(JamMonitorDeviceName));
    }

    private void RaiseJam()
    {
        OnPropertyChanged(nameof(JamInputDeviceUid));
        OnPropertyChanged(nameof(JamInputDeviceName));
        OnPropertyChanged(nameof(JamInputChannelIndex));
        OnPropertyChanged(nameof(JamMonitorEnabled));
        OnPropertyChanged(nameof(JamMonitorDeviceUid));
        OnPropertyChanged(nameof(JamMonitorDeviceName));
        OnPropertyChanged(nameof(JamBpm));
        OnPropertyChanged(nameof(JamBpmText));
        OnPropertyChanged(nameof(JamTimeSignatureIndex));
        OnPropertyChanged(nameof(JamAccentFirstBeat));
        OnPropertyChanged(nameof(JamCountInIndex));
        OnPropertyChanged(nameof(JamTunerA4Hz));
        OnPropertyChanged(nameof(JamTunerA4Text));
        OnPropertyChanged(nameof(JamRecordSourceIndex));
        OnPropertyChanged(nameof(JamRoomStatusText));
    }

    private void RaiseRecorder()
    {
        OnPropertyChanged(nameof(RecordingsFolder));
        OnPropertyChanged(nameof(IsDefaultRecordingsFolder));
        OnPropertyChanged(nameof(IsCustomRecordingsFolder));
        OnPropertyChanged(nameof(NotifyOnRecordingFinished));
    }

    private void RaiseSleep()
    {
        OnPropertyChanged(nameof(SleepDefaultMinutesIndex));
        OnPropertyChanged(nameof(SleepDefaultText));
        OnPropertyChanged(nameof(SleepFadeSeconds));
        OnPropertyChanged(nameof(SleepFadeText));
        OnPropertyChanged(nameof(SleepMuteOnExpiry));
    }

    private void RaiseSleepState()
    {
        OnPropertyChanged(nameof(IsSleepTimerActive));
        OnPropertyChanged(nameof(SleepTimerStatusText));
    }

    private static string FormatMinutes(int minutes)
    {
        if (minutes < 60) return minutes.ToString(CultureInfo.CurrentCulture) + " min";
        int h = minutes / 60, m = minutes % 60;
        return m == 0
            ? h.ToString(CultureInfo.CurrentCulture) + " h"
            : h.ToString(CultureInfo.CurrentCulture) + " h " + m.ToString(CultureInfo.CurrentCulture) + " min";
    }

    private static string FormatSeconds(int seconds)
    {
        if (seconds < 60) return seconds.ToString(CultureInfo.CurrentCulture) + " s";
        int m = seconds / 60, s = seconds % 60;
        return s == 0
            ? m.ToString(CultureInfo.CurrentCulture) + " min"
            : m.ToString(CultureInfo.CurrentCulture) + " min " + s.ToString(CultureInfo.CurrentCulture) + " s";
    }

    /// <summary>Index of <paramref name="value"/> or −1 (unlike <see cref="IndexOf{T}"/>, which falls back to 0).</summary>
    private static int IndexOfList<T>(IReadOnlyList<T> list, T value)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (EqualityComparer<T>.Default.Equals(list[i], value)) return i;
        }
        return -1;
    }
}
