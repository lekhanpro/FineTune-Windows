// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using FineTune.Models;

namespace FineTune.Services;

/// <summary>A recording in progress (header chip / Jam Room timer).</summary>
public sealed class RecordingSession : ObservableObject
{
    private TimeSpan _elapsed;
    private long _bytesWritten;
    private RecordingState _state;
    private float _peak;

    public RecordingSession(int id, RecordingSource source, string? appId, string displayName, string filePath, DateTimeOffset startedAt, bool countingIn = false)
    {
        Id = id;
        Source = source;
        AppId = appId;
        DisplayName = displayName;
        FilePath = filePath;
        StartedAt = startedAt;
        _state = countingIn ? RecordingState.CountIn : RecordingState.Recording;
    }

    public RecordingState State
    {
        get => _state;
        internal set
        {
            if (SetProperty(ref _state, value)) OnPropertyChanged(nameof(IsCountingIn));
        }
    }

    /// <summary>Waiting for the metronome count-in (engine-side, sample accurate).</summary>
    public bool IsCountingIn => _state == RecordingState.CountIn;

    /// <summary>Level of what is written, 0..1 (recording indicator pulse).</summary>
    public float Peak
    {
        get => _peak;
        internal set => SetProperty(ref _peak, value);
    }

    public int Id { get; }
    public RecordingSource Source { get; }
    public string? AppId { get; }
    public string DisplayName { get; }
    public string FilePath { get; }
    public DateTimeOffset StartedAt { get; }

    public TimeSpan Elapsed
    {
        get => _elapsed;
        internal set
        {
            if (SetProperty(ref _elapsed, value)) OnPropertyChanged(nameof(ElapsedLabel));
        }
    }

    public long BytesWritten
    {
        get => _bytesWritten;
        internal set => SetProperty(ref _bytesWritten, value);
    }

    /// <summary>"01:23" or "1:02:03".</summary>
    public string ElapsedLabel
    {
        get
        {
            var e = _elapsed < TimeSpan.Zero ? TimeSpan.Zero : _elapsed;
            return e.TotalHours >= 1
                ? $"{(int)e.TotalHours}:{e.Minutes:00}:{e.Seconds:00}"
                : $"{e.Minutes:00}:{e.Seconds:00}";
        }
    }
}

/// <summary>
/// Per-app and Jam Room recorder front-end: picks timestamped file names in the output folder
/// (settings.recorder.outputFolder, default %USERPROFILE%\Music\FineTune Jams), drives FT_StartRecording /
/// FT_StopRecording, tracks elapsed time while recording, and lists recent WAV files. UI-thread affine.
/// </summary>
public sealed class RecordingService : ObservableObject, IDisposable
{
    public static readonly TimeSpan StatusInterval = TimeSpan.FromMilliseconds(250);
    public const string Extension = ".wav";

    private readonly IAudioEngine _engine;
    private readonly SettingsManager _settings;
    private readonly IClock _clock;
    private readonly ClockTicker _ticker;
    private bool _disposed;

    public RecordingService(IAudioEngine engine, SettingsManager settings, IClock? clock = null, IDispatcher? dispatcher = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _clock = clock ?? SystemClock.Instance;
        _ticker = new ClockTicker(_clock, dispatcher ?? ImmediateDispatcher.Instance, StatusInterval, PollStatus);
    }

    public string OutputFolder => _settings.Data.Recorder.EffectiveOutputFolder;

    public ObservableCollection<RecordingSession> ActiveRecordings { get; } = new();

    public bool IsRecording => ActiveRecordings.Count > 0;

    public event EventHandler<RecordingSession>? RecordingStarted;

    public event EventHandler<RecordingInfo>? RecordingFinished;

    /// <summary>Human-readable failure (engine error, folder not writable, writer error).</summary>
    public event EventHandler<string>? RecordingFailed;

    /// <summary>Sets settings.recorder.outputFolder (null / blank = default folder).</summary>
    public void SetOutputFolder(string? folder)
    {
        string? value = string.IsNullOrWhiteSpace(folder) ? null : folder.Trim();
        _settings.Update(s => s.Recorder.OutputFolder = value);
        OnPropertyChanged(nameof(OutputFolder));
    }

    /// <summary>Records one app via process loopback. Only one recording per app at a time.</summary>
    public EngineResult TryStartAppRecording(string appId, string? displayName, out RecordingSession? session)
    {
        session = null;
        if (string.IsNullOrWhiteSpace(appId)) return EngineResult.InvalidArg;
        if (FindForApp(appId) is { } existing)
        {
            session = existing;
            return EngineResult.Ok;
        }
        string label = string.IsNullOrWhiteSpace(displayName) ? AppIdentity.DisplayNameFromId(appId) : displayName.Trim();
        return Start(RecordingSource.App, appId.Trim(), label, 0, out session);
    }

    /// <summary>Records the Jam Room input, backing track or mix (the Jam Room must be live).
    /// <paramref name="countInBars"/> (0..4) makes the engine wait for a metronome count-in before writing.</summary>
    public EngineResult TryStartJamRecording(JamRecordSource source, out RecordingSession? session)
        => TryStartJamRecording(source, 0, out session);

    public EngineResult TryStartJamRecording(JamRecordSource source, int countInBars, out RecordingSession? session)
    {
        var existing = ActiveRecordings.FirstOrDefault(r => r.Source.IsJam());
        if (existing is not null)
        {
            session = existing;
            return EngineResult.Ok;
        }
        return Start(RecordingSourceExtensions.FromJam(source), null, JamLabel(source), Math.Clamp(countInBars, 0, 4), out session);
    }

    public RecordingSession? FindForApp(string appId)
        => ActiveRecordings.FirstOrDefault(r => r.Source == RecordingSource.App && string.Equals(r.AppId, appId?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Stops and finalizes a recording; returns the file info (null when unknown id).</summary>
    public RecordingInfo? Stop(int recordingId)
    {
        var session = ActiveRecordings.FirstOrDefault(r => r.Id == recordingId);
        if (session is null) return null;
        UpdateSession(session);
        var result = _engine.StopRecording(recordingId);
        ActiveRecordings.Remove(session);
        if (ActiveRecordings.Count == 0) _ticker.Stop();
        OnPropertyChanged(nameof(IsRecording));
        if (!result.IsSuccess() && result != EngineResult.NotFound)
        {
            RecordingFailed?.Invoke(this, $"Stopping the recording failed: {result.Describe()}");
        }

        var info = ReadWavInfo(session.FilePath) ?? new RecordingInfo { FilePath = session.FilePath };
        info = info with
        {
            Source = session.Source,
            AppId = session.AppId,
            StartedAt = session.StartedAt,
            Duration = info.Duration > TimeSpan.Zero ? info.Duration : session.Elapsed,
        };
        RecordingFinished?.Invoke(this, info);
        return info;
    }

    public IReadOnlyList<RecordingInfo> StopAll()
    {
        var results = new List<RecordingInfo>();
        foreach (var s in ActiveRecordings.ToList())
        {
            var info = Stop(s.Id);
            if (info is not null) results.Add(info);
        }
        return results;
    }

    /// <summary>Refreshes elapsed / bytes from FT_GetRecordingStatus (runs every 250 ms while recording).</summary>
    public void PollStatus()
    {
        foreach (var s in ActiveRecordings.ToList()) UpdateSession(s);
    }

    /// <summary>Most recent *.wav files in the output folder, newest first.</summary>
    public IReadOnlyList<RecordingInfo> ListRecent(int? max = null)
    {
        int count = Math.Max(1, max ?? _settings.Data.Recorder.RecentCount);
        string folder = OutputFolder;
        if (!Directory.Exists(folder)) return Array.Empty<RecordingInfo>();
        var active = new HashSet<string>(ActiveRecordings.Select(r => r.FilePath), StringComparer.OrdinalIgnoreCase);
        try
        {
            return new DirectoryInfo(folder)
                .EnumerateFiles("*" + Extension, SearchOption.TopDirectoryOnly)
                .Where(f => !active.Contains(f.FullName))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Take(count)
                .Select(f => ReadWavInfo(f.FullName) ?? new RecordingInfo
                {
                    FilePath = f.FullName,
                    SizeBytes = f.Length,
                    StartedAt = StartedAtFor(f),
                })
                .ToList();
        }
        catch (IOException)
        {
            return Array.Empty<RecordingInfo>();
        }
        catch (UnauthorizedAccessException)
        {
            return Array.Empty<RecordingInfo>();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        StopAll();
        _ticker.Dispose();
        _disposed = true;
    }

    // ------------------------------------------------------------------ naming

    /// <summary>"&lt;label&gt; yyyy-MM-dd HH-mm-ss.wav" (local time; no characters Windows rejects).</summary>
    public static string BuildFileName(string label, DateTimeOffset localTime)
    {
        string safe = SanitizeFileName(string.IsNullOrWhiteSpace(label) ? "Recording" : label);
        return safe + " " + localTime.ToString(TimestampFormat, CultureInfo.InvariantCulture) + Extension;
    }

    public static string JamLabel(JamRecordSource source) => source switch
    {
        JamRecordSource.Input => "FineTune Jam (input)",
        JamRecordSource.Backing => "FineTune Jam (backing)",
        _ => "FineTune Jam",
    };

    /// <summary>Replaces invalid file-name characters with '_', trims dots/spaces, caps at 80 chars, avoids reserved names.</summary>
    public static string SanitizeFileName(string name)
    {
        var invalid = new HashSet<char>(Path.GetInvalidFileNameChars()) { '<', '>', ':', '"', '/', '\\', '|', '?', '*' };
        var chars = (name ?? string.Empty).Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray();
        string s = new string(chars).Trim().Trim('.').Trim();
        if (s.Length > 80) s = s[..80].TrimEnd();
        if (s.Length == 0) s = "Recording";
        string upper = s.ToUpperInvariant();
        string[] reserved = { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };
        if (reserved.Contains(upper)) s = "_" + s;
        return s;
    }

    /// <summary>folder\fileName, or "name (2).wav", "name (3).wav" … when taken.</summary>
    public static string UniquePath(string folder, string fileName)
    {
        string path = Path.Combine(folder, fileName);
        if (!File.Exists(path)) return path;
        string stem = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        for (int n = 2; ; n++)
        {
            path = Path.Combine(folder, $"{stem} ({n}){ext}");
            if (!File.Exists(path)) return path;
        }
    }

    /// <summary>
    /// Recovers the local start time from a name produced by <see cref="BuildFileName"/> (optionally followed by a
    /// <see cref="UniquePath"/> counter such as " (2)"). Returns false for names in any other format.
    /// </summary>
    public static bool TryParseFileNameTimestamp(string fileName, out DateTime localTime)
    {
        localTime = default;
        if (string.IsNullOrEmpty(fileName)) return false;
        var m = FileNameTimestamp.Match(Path.GetFileNameWithoutExtension(fileName));
        return m.Success && DateTime.TryParseExact(m.Groups[1].Value, TimestampFormat, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeLocal, out localTime);
    }

    public static RecordingInfo? ReadWavInfo(string path)
    {
        if (!WavFile.TryReadInfo(path, out var wav)) return null;
        var fi = new FileInfo(path);
        return new RecordingInfo
        {
            FilePath = fi.FullName,
            SizeBytes = fi.Exists ? fi.Length : 0,
            StartedAt = StartedAtFor(fi),
            Duration = wav.Duration,
            SampleRate = wav.SampleRate,
            Channels = wav.Channels,
        };
    }

    // ------------------------------------------------------------------ internals

    private const string TimestampFormat = "yyyy-MM-dd HH-mm-ss";

    private static readonly Regex FileNameTimestamp =
        new(@"(\d{4}-\d{2}-\d{2} \d{2}-\d{2}-\d{2})(?: \(\d+\))?$", RegexOptions.CultureInvariant);

    /// <summary>Start time from the file name when it carries our timestamp, else the file creation time.</summary>
    private static DateTimeOffset StartedAtFor(FileInfo fi)
    {
        if (TryParseFileNameTimestamp(fi.Name, out var local)) return new DateTimeOffset(local);
        return fi.Exists ? new DateTimeOffset(fi.CreationTimeUtc, TimeSpan.Zero) : default;
    }

    private EngineResult Start(RecordingSource source, string? appId, string label, int countInBars, out RecordingSession? session)
    {
        session = null;
        if (_disposed) return EngineResult.NotInitialized;
        string folder = OutputFolder;
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            RecordingFailed?.Invoke(this, $"Cannot create the recordings folder \"{folder}\": {ex.Message}");
            return EngineResult.Fail;
        }

        var now = _clock.UtcNow;
        string path = UniquePath(folder, BuildFileName(label, now.ToLocalTime()));
        var request = new RecordingRequest(source, appId, path) { CountInBars = countInBars };
        var result = _engine.StartRecording(request, out int id);
        if (!result.IsSuccess())
        {
            RecordingFailed?.Invoke(this, $"Recording could not start: {result.Describe()}");
            return result;
        }

        session = new RecordingSession(id, source, appId, label, path, now, countingIn: countInBars > 0);
        ActiveRecordings.Add(session);
        _ticker.Start();
        OnPropertyChanged(nameof(IsRecording));
        RecordingStarted?.Invoke(this, session);
        return result;
    }

    /// <summary>Returns false when the session ended because of a writer error.</summary>
    private bool UpdateSession(RecordingSession s)
    {
        if (_engine.TryGetRecordingStatus(s.Id, out var status))
        {
            s.Elapsed = TimeSpan.FromSeconds(Math.Max(0, status.Seconds));
            s.BytesWritten = status.BytesWritten;
            s.Peak = status.Peak;
            if (status.State is RecordingState.CountIn or RecordingState.Recording) s.State = status.State;
            if (status.State == RecordingState.Failed || !status.Error.IsSuccess())
            {
                s.State = RecordingState.Failed;
                var error = status.Error.IsSuccess() ? EngineResult.Fail : status.Error;
                _engine.StopRecording(s.Id);
                // Remove before notifying so listeners (Jam Room) observe the session as ended.
                ActiveRecordings.Remove(s);
                if (ActiveRecordings.Count == 0) _ticker.Stop();
                OnPropertyChanged(nameof(IsRecording));
                RecordingFailed?.Invoke(this, $"Recording \"{Path.GetFileName(s.FilePath)}\" stopped: {error.Describe()}");
                return false;
            }
        }
        else
        {
            s.Elapsed = _clock.UtcNow - s.StartedAt;
        }
        return true;
    }
}
