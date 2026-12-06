// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FineTune.Material;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.ViewModels;

/// <summary>
/// View model of the header <c>RecorderChip</c> (recording indicator with elapsed time + stop) and of the AppRow
/// overflow command "Record this app" / "Stop recording" (<see cref="ToggleAppRecordingCommand"/>).
/// Wraps <see cref="RecordingService"/>; WinUI-free; UI-thread affine.
/// </summary>
public sealed partial class RecorderViewModel : ObservableObject, IDisposable
{
    public const string RecordAppText = "Record this app";
    public const string StopAppText = "Stop recording";

    private readonly RecordingService _service;
    private RecordingSession? _primary;
    private string? _lastError;
    private RecordingInfo? _lastFinished;
    private bool _disposed;

    public RecorderViewModel(RecordingService service)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _service.ActiveRecordings.CollectionChanged += OnRecordingsChanged;
        _service.RecordingFailed += OnRecordingFailed;
        _service.RecordingFinished += OnRecordingFinished;
        SelectPrimary();
    }

    /// <summary>
    /// Ambient instance used by <c>RecorderChip</c>, <c>RecorderAppMenuItem</c> and <c>RecorderMenu</c> when no explicit
    /// view model is given. The composition root assigns it once after creating the <see cref="RecordingService"/>.
    /// </summary>
    public static RecorderViewModel? Shared { get; set; }

    public RecordingService Service => _service;

    public ObservableCollection<RecordingSession> ActiveRecordings => _service.ActiveRecordings;

    public bool IsRecording => _service.ActiveRecordings.Count > 0;

    public int RecordingCount => _service.ActiveRecordings.Count;

    /// <summary>The most recently started active recording (the one the chip shows and stops).</summary>
    public RecordingSession? Primary => _primary;

    public bool IsCountingIn => _primary?.IsCountingIn ?? false;

    /// <summary>"01:23" of the primary recording ("Count-in" while counting in).</summary>
    public string ElapsedLabel => _primary is null ? "00:00" : _primary.IsCountingIn ? "Count-in" : _primary.ElapsedLabel;

    /// <summary>Level of what is written (indicator dot pulse), 0..1.</summary>
    public float Peak => _primary?.Peak ?? 0f;

    /// <summary>Chip title: "Spotify" or "2 recordings".</summary>
    public string ChipTitle => RecordingCount switch
    {
        0 => string.Empty,
        1 => _primary?.DisplayName ?? "Recording",
        _ => $"{RecordingCount} recordings",
    };

    public string ChipToolTip => _primary is null
        ? string.Empty
        : RecordingCount > 1
            ? $"Recording {RecordingCount} sources — click for details"
            : $"Recording {_primary.DisplayName} to {Path.GetFileName(_primary.FilePath)}";

    public string ChipAutomationName => _primary is null
        ? "Not recording"
        : $"Recording {ChipTitle}, {(IsCountingIn ? "counting in" : ElapsedLabel)}";

    public string StopToolTip => RecordingCount > 1 ? "Stop all recordings" : "Stop recording";

    public string OutputFolder => _service.OutputFolder;

    /// <summary>Last failure message from the recorder (null after a successful start).</summary>
    public string? LastError
    {
        get => _lastError;
        private set
        {
            if (SetProperty(ref _lastError, value)) OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => _lastError is not null;

    /// <summary>The recording that finished most recently (chip menu "Show last recording").</summary>
    public RecordingInfo? LastFinished
    {
        get => _lastFinished;
        private set
        {
            if (SetProperty(ref _lastFinished, value)) OnPropertyChanged(nameof(HasLastFinished));
        }
    }

    public bool HasLastFinished => _lastFinished is not null;

    /// <summary>An app recording started or stopped (argument = app id).</summary>
    public event EventHandler<string>? AppRecordingChanged;

    // ------------------------------------------------------------------ app hook

    /// <summary>True while <paramref name="appId"/> is being recorded.</summary>
    public bool IsRecordingApp(string? appId)
        => !string.IsNullOrWhiteSpace(appId) && _service.FindForApp(appId) is not null;

    /// <summary>Menu text for the AppRow overflow item.</summary>
    public string MenuTextFor(string? appId) => IsRecordingApp(appId) ? StopAppText : RecordAppText;

    /// <summary>Material Symbols glyph for the AppRow overflow item (record dot / stop square).</summary>
    public string MenuGlyphFor(string? appId) => IsRecordingApp(appId) ? MaterialSymbols.Stop : MaterialSymbols.FiberManualRecord;

    /// <summary>Starts recording the app, or stops its recording when one is running.</summary>
    public EngineResult ToggleAppRecordingFor(string appId, string? displayName)
    {
        if (string.IsNullOrWhiteSpace(appId)) return EngineResult.InvalidArg;
        if (_service.FindForApp(appId) is { } running)
        {
            _service.Stop(running.Id);
            return EngineResult.Ok;
        }
        string? previousError = _lastError;
        var result = _service.TryStartAppRecording(appId, displayName, out _);
        if (result.IsSuccess())
        {
            LastError = null;
        }
        else if (ReferenceEquals(_lastError, previousError))
        {
            // The service did not report the failure itself: surface it in the chip menu.
            LastError = $"Recording {displayName ?? appId} could not start: {result.Describe()}";
        }
        return result;
    }

    /// <summary>
    /// AppRow overflow command. Parameter: an <see cref="AppRowViewModel"/>, an <see cref="AudioApp"/> or an app id
    /// string. Bind it with <c>CommandParameter="{x:Bind ViewModel}"</c> in AppRow.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanToggleAppRecording))]
    private void ToggleAppRecording(object? parameter)
    {
        if (TryResolveApp(parameter, out string appId, out string? name)) ToggleAppRecordingFor(appId, name);
    }

    // Instance member: the MVVM Toolkit generator binds CanExecute to instance methods.
    private bool CanToggleAppRecording(object? parameter) => !_disposed && TryResolveApp(parameter, out _, out _);

    /// <summary>Extracts (appId, displayName) from the command parameter forms accepted by the app hook.</summary>
    public static bool TryResolveApp(object? parameter, out string appId, out string? displayName)
    {
        switch (parameter)
        {
            case AppRowViewModel row:
                appId = row.AppId;
                displayName = row.DisplayName;
                return !string.IsNullOrWhiteSpace(appId);
            case AudioApp app:
                appId = app.AppId;
                displayName = app.DisplayName;
                return !string.IsNullOrWhiteSpace(appId);
            case string s when !string.IsNullOrWhiteSpace(s):
                appId = s.Trim();
                displayName = null;
                return true;
            default:
                appId = string.Empty;
                displayName = null;
                return false;
        }
    }

    // ------------------------------------------------------------------ chip commands

    /// <summary>Chip stop button: stops every active recording (normally just one).</summary>
    [RelayCommand]
    private void Stop() => _service.StopAll();

    [RelayCommand]
    private void StopRecording(RecordingSession? session)
    {
        if (session is not null) _service.Stop(session.Id);
    }

    /// <summary>Opens the recordings folder in Explorer (creates it when missing).</summary>
    [RelayCommand]
    private void OpenFolder()
    {
        string folder = _service.OutputFolder;
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { folder }, UseShellExecute = false })?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            LastError = $"Cannot open \"{folder}\": {ex.Message}";
        }
    }

    /// <summary>Selects the last finished recording in Explorer.</summary>
    [RelayCommand]
    private void RevealLastRecording()
    {
        if (_lastFinished is null) return;
        string path = _lastFinished.FilePath;
        try
        {
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false })?.Dispose();
            }
            else
            {
                OpenFolder();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            LastError = $"Cannot show \"{path}\": {ex.Message}";
        }
    }

    [RelayCommand]
    private void DismissError() => LastError = null;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _service.ActiveRecordings.CollectionChanged -= OnRecordingsChanged;
        _service.RecordingFailed -= OnRecordingFailed;
        _service.RecordingFinished -= OnRecordingFinished;
        Attach(null);
        if (ReferenceEquals(Shared, this)) Shared = null;
    }

    // ------------------------------------------------------------------ internals

    private void OnRecordingsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        SelectPrimary();
        OnPropertyChanged(nameof(IsRecording));
        OnPropertyChanged(nameof(RecordingCount));
        RaiseChipChanged();
        foreach (var s in Enumerate(e.NewItems).Concat(Enumerate(e.OldItems)))
        {
            if (s.Source == RecordingSource.App && s.AppId is { } id) AppRecordingChanged?.Invoke(this, id);
        }
        if (e.Action == NotifyCollectionChangedAction.Reset) AppRecordingChanged?.Invoke(this, string.Empty);
    }

    private static IEnumerable<RecordingSession> Enumerate(System.Collections.IList? list)
        => list is null ? Enumerable.Empty<RecordingSession>() : list.OfType<RecordingSession>();

    private void OnRecordingFailed(object? sender, string message) => LastError = message;

    private void OnRecordingFinished(object? sender, RecordingInfo info) => LastFinished = info;

    private void SelectPrimary()
    {
        var recordings = _service.ActiveRecordings;
        Attach(recordings.Count == 0 ? null : recordings[^1]);
    }

    private void Attach(RecordingSession? session)
    {
        if (ReferenceEquals(_primary, session)) return;
        if (_primary is not null) _primary.PropertyChanged -= OnPrimaryChanged;
        _primary = session;
        if (_primary is not null) _primary.PropertyChanged += OnPrimaryChanged;
        OnPropertyChanged(nameof(Primary));
    }

    private void OnPrimaryChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(RecordingSession.Elapsed):
            case nameof(RecordingSession.ElapsedLabel):
            case nameof(RecordingSession.State):
            case nameof(RecordingSession.IsCountingIn):
                RaiseChipChanged();
                break;
            case nameof(RecordingSession.Peak):
                OnPropertyChanged(nameof(Peak));
                break;
        }
    }

    private void RaiseChipChanged()
    {
        OnPropertyChanged(nameof(IsCountingIn));
        OnPropertyChanged(nameof(ElapsedLabel));
        OnPropertyChanged(nameof(Peak));
        OnPropertyChanged(nameof(ChipTitle));
        OnPropertyChanged(nameof(ChipToolTip));
        OnPropertyChanged(nameof(ChipAutomationName));
        OnPropertyChanged(nameof(StopToolTip));
    }
}
