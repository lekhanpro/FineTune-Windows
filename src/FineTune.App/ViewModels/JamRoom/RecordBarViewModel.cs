// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.ViewModels.JamRoom;

/// <summary>
/// Record bar part of the Jam Room (<c>RecordBar</c>): record / stop (engine-side count-in when the metronome is on),
/// elapsed time, the looping wavy progress, the source selector (Input / Backing / Mix → settings.jamRoom.recordSource),
/// "Open folder" (<c>%USERPROFILE%\Music\FineTune Jams</c> by default) and "Open last recording". One shared instance per
/// room: <see cref="For"/> (= <see cref="JamRoomViewModel.GetPart{T}"/>; disposed with the room).
/// Explorer / default-app launches go through the injectable <c>openFolder</c> / <c>openFile</c> delegates
/// (default: shell execute). WinUI-free.
/// </summary>
public sealed class RecordBarViewModel : ObservableObject, IDisposable
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static readonly string[] RecordingNames =
    [
        nameof(IsLive), nameof(IsRecording), nameof(CanRecord), nameof(CanToggleRecord), nameof(CanChangeSource),
        nameof(ElapsedText), nameof(ElapsedAutomationText), nameof(Progress), nameof(IsProgressWavy), nameof(RecordButtonLabel),
        nameof(StatusText), nameof(IsCountingIn), nameof(CountInBeatsRemaining), nameof(CountInBadgeText),
    ];

    private readonly JamRoomViewModel _room;
    private readonly JamRoomService _service;
    private readonly RecordingService _recorder;
    private readonly Action<string> _openFolder;
    private readonly Action<string> _openFile;
    private readonly RelayCommand _toggle;
    private readonly RelayCommand _openLast;
    private RecordingSession? _session;
    private string? _lastPath;
    private string? _lastName;
    private string? _openError;
    private bool _disposed;

    /// <param name="room">Shared room view model.</param>
    /// <param name="openFolder">Opens a folder in Explorer (default: shell execute).</param>
    /// <param name="openFile">Opens a file with its default app (default: shell execute).</param>
    public RecordBarViewModel(JamRoomViewModel room, Action<string>? openFolder = null, Action<string>? openFile = null)
    {
        _room = room ?? throw new ArgumentNullException(nameof(room));
        _service = room.Service;
        _recorder = room.Recorder;
        _openFolder = openFolder ?? ShellOpen;
        _openFile = openFile ?? ShellOpen;
        SourceLabels = new[] { JamRecordSource.Input, JamRecordSource.Backing, JamRecordSource.Mix }.Select(SourceLabel).ToArray();
        _toggle = new RelayCommand(ToggleRecord, () => CanToggleRecord);
        OpenFolderCommand = new RelayCommand(OpenFolder);
        _openLast = new RelayCommand(OpenLastRecording, () => HasLastRecording);
        _room.PropertyChanged += OnRoomPropertyChanged;
        _room.SettingsChanged += OnSettingsChanged;
        _service.PropertyChanged += OnServicePropertyChanged;
        _recorder.RecordingFinished += OnRecordingFinished;
        AttachSession(_service.ActiveRecording);
    }

    /// <summary>The shared record bar part of <paramref name="room"/>.</summary>
    public static RecordBarViewModel For(JamRoomViewModel room)
    {
        ArgumentNullException.ThrowIfNull(room);
        return room.GetPart(r => new RecordBarViewModel(r));
    }

    public JamRoomViewModel Room => _room;

    // ------------------------------------------------------------------ record / stop

    /// <summary>Live → start a recording (count-in when the metronome is on); Recording → stop and save.</summary>
    public IRelayCommand ToggleRecordCommand => _toggle;

    public bool IsLive => _room.IsLive;

    public bool IsRecording => _service.State == JamRoomState.Recording;

    public bool CanRecord => _service.CanRecord;

    public bool CanToggleRecord => CanRecord || IsRecording;

    /// <summary>"Record" / "Stop recording" (button label and Narrator name).</summary>
    public string RecordButtonLabel => IsRecording ? "Stop recording" : "Record";

    public bool IsCountingIn => _service.IsCountingIn;

    /// <summary>Beats left in the count-in (0 when not counting in).</summary>
    public int CountInBeatsRemaining => _service.IsCountingIn ? Math.Max(1, _service.CountInBeatsRemaining) : 0;

    /// <summary>Count-in number shown in the record button ("3"), empty otherwise.</summary>
    public string CountInBadgeText => _service.IsCountingIn ? CountInBeatsRemaining.ToString(Inv) : string.Empty;

    /// <summary>"Start the room to record", "Ready · Mix", "Count-in · 3", "Recording · Input", "Saved FineTune Jam … .wav".</summary>
    public string StatusText
    {
        get
        {
            if (IsRecording)
            {
                return _service.IsCountingIn
                    ? "Count-in · " + CountInBeatsRemaining.ToString(Inv)
                    : "Recording · " + SourceLabel(_room.Settings.RecordSource);
            }
            if (_lastName is not null) return "Saved " + _lastName;
            return _room.IsLive ? "Ready · " + SourceLabel(_room.Settings.RecordSource) : "Start the room to record";
        }
    }

    /// <summary>"01:23".</summary>
    public string ElapsedText => _session is { IsCountingIn: false } s ? s.ElapsedLabel : "00:00";

    /// <summary>"Elapsed 01:23" (Narrator).</summary>
    public string ElapsedAutomationText => "Elapsed " + ElapsedText;

    /// <summary>Wavy progress 0…1: position within the current minute (loops while recording).</summary>
    public double Progress
    {
        get
        {
            if (_session is null || _session.IsCountingIn || !IsRecording) return 0;
            double seconds = Math.Max(0, _session.Elapsed.TotalSeconds);
            return seconds % 60.0 / 60.0;
        }
    }

    /// <summary>The progress waves while a file is being written (flat while idle or counting in).</summary>
    public bool IsProgressWavy => IsRecording && !_service.IsCountingIn;

    /// <summary>Starts (Live) or stops (Recording) a recording.</summary>
    public void ToggleRecord()
    {
        if (_disposed) return;
        if (IsRecording)
        {
            var info = _service.StopRecording();
            if (info is not null) SetLastRecording(info.FilePath);
        }
        else if (_service.CanRecord)
        {
            _service.StartRecording();
        }
        RaiseRecording();
    }

    // ------------------------------------------------------------------ source

    /// <summary>"Input", "Backing", "Mix" (index = <see cref="JamRecordSource"/>).</summary>
    public IReadOnlyList<string> SourceLabels { get; }

    public int SourceIndex
    {
        get => (int)_room.Settings.RecordSource;
        set
        {
            if (value < 0 || value >= SourceLabels.Count || value == (int)_room.Settings.RecordSource || !CanChangeSource) return;
            _room.UpdateSettings(s => s.RecordSource = (JamRecordSource)value);
        }
    }

    public string SourceText => SourceLabel(_room.Settings.RecordSource);

    /// <summary>The source is fixed while a file is being written.</summary>
    public bool CanChangeSource => !IsRecording;

    public static string SourceLabel(JamRecordSource source) => source switch
    {
        JamRecordSource.Input => "Input",
        JamRecordSource.Backing => "Backing",
        _ => "Mix",
    };

    // ------------------------------------------------------------------ files

    public IRelayCommand OpenFolderCommand { get; }

    public IRelayCommand OpenLastRecordingCommand => _openLast;

    /// <summary>Recordings folder (default <c>%USERPROFILE%\Music\FineTune Jams</c>).</summary>
    public string OutputFolder => _recorder.OutputFolder;

    public bool HasLastRecording => _lastPath is not null;

    public string? LastRecordingName => _lastName;

    public string? LastRecordingPath => _lastPath;

    /// <summary>Why the last "Open folder" / "Open recording" failed (null = no error).</summary>
    public string? OpenError
    {
        get => _openError;
        private set
        {
            if (SetProperty(ref _openError, value)) OnPropertyChanged(nameof(StatusText));
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _room.PropertyChanged -= OnRoomPropertyChanged;
        _room.SettingsChanged -= OnSettingsChanged;
        _service.PropertyChanged -= OnServicePropertyChanged;
        _recorder.RecordingFinished -= OnRecordingFinished;
        AttachSession(null);
    }

    private void OpenFolder()
    {
        string folder = _recorder.OutputFolder;
        try
        {
            Directory.CreateDirectory(folder);
            _openFolder(folder);
            OpenError = null;
        }
        catch (Exception ex) when (IsLaunchFailure(ex))
        {
            OpenError = "Couldn't open the recordings folder: " + ex.Message;
        }
    }

    private void OpenLastRecording()
    {
        if (_lastPath is not { } path) return;
        try
        {
            if (!File.Exists(path)) throw new FileNotFoundException("The recording was moved or deleted.", path);
            _openFile(path);
            OpenError = null;
        }
        catch (Exception ex) when (IsLaunchFailure(ex))
        {
            OpenError = "Couldn't open " + Path.GetFileName(path) + ": " + ex.Message;
        }
    }

    private static bool IsLaunchFailure(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException
            or Win32Exception or NotSupportedException;

    private static void ShellOpen(string path)
    {
        using var process = Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true, Verb = "open" });
    }

    // ------------------------------------------------------------------ plumbing

    private void OnRoomPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(JamRoomViewModel.State):
            case nameof(JamRoomViewModel.IsLive):
            case nameof(JamRoomViewModel.IsRecording):
                RaiseRecording();
                break;
            case "":
            case null:
                OnPropertyChanged(string.Empty);
                _toggle.NotifyCanExecuteChanged();
                _openLast.NotifyCanExecuteChanged();
                break;
        }
    }

    private void OnServicePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(JamRoomService.ActiveRecording):
                AttachSession(_service.ActiveRecording);
                RaiseRecording();
                break;
            case nameof(JamRoomService.IsCountingIn):
                RaiseRecording();
                break;
            case nameof(JamRoomService.CountInBeatsRemaining):
                if (_service.IsCountingIn)
                {
                    OnPropertyChanged(nameof(CountInBeatsRemaining));
                    OnPropertyChanged(nameof(CountInBadgeText));
                    OnPropertyChanged(nameof(StatusText));
                }
                break;
            case nameof(JamRoomService.CanRecord):
                OnPropertyChanged(nameof(CanRecord));
                OnPropertyChanged(nameof(CanToggleRecord));
                _toggle.NotifyCanExecuteChanged();
                break;
        }
    }

    private void OnSettingsChanged(object? sender, JamSettingsChangedEventArgs e)
    {
        if (e.OldSettings.RecordSource == e.NewSettings.RecordSource) return;
        OnPropertyChanged(nameof(SourceIndex));
        OnPropertyChanged(nameof(SourceText));
        OnPropertyChanged(nameof(StatusText));
    }

    private void OnRecordingFinished(object? sender, RecordingInfo info)
    {
        if (info.Source is { } source && source.IsJam()) SetLastRecording(info.FilePath);
    }

    private void AttachSession(RecordingSession? session)
    {
        if (ReferenceEquals(_session, session)) return;
        if (_session is not null) _session.PropertyChanged -= OnSessionPropertyChanged;
        _session = session;
        if (_session is not null) _session.PropertyChanged += OnSessionPropertyChanged;
    }

    private void OnSessionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(RecordingSession.Elapsed):
            case nameof(RecordingSession.ElapsedLabel):
                OnPropertyChanged(nameof(ElapsedText));
                OnPropertyChanged(nameof(ElapsedAutomationText));
                OnPropertyChanged(nameof(Progress));
                break;
            case nameof(RecordingSession.State):
            case nameof(RecordingSession.IsCountingIn):
                RaiseRecording();
                break;
        }
    }

    private void SetLastRecording(string path)
    {
        if (string.Equals(path, _lastPath, StringComparison.OrdinalIgnoreCase)) return;
        _lastPath = path;
        _lastName = Path.GetFileName(path);
        OnPropertyChanged(nameof(HasLastRecording));
        OnPropertyChanged(nameof(LastRecordingPath));
        OnPropertyChanged(nameof(LastRecordingName));
        OnPropertyChanged(nameof(StatusText));
        _openLast.NotifyCanExecuteChanged();
    }

    private void RaiseRecording()
    {
        foreach (string name in RecordingNames) OnPropertyChanged(name);
        _toggle.NotifyCanExecuteChanged();
    }
}
