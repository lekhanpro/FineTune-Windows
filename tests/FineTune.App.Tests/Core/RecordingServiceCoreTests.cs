// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;
using FineTune.Services;

namespace FineTune.Tests.Core;

/// <summary>Recorder on a ScriptedEngine + ManualClock with a temp output folder.</summary>
internal sealed class ScriptedRecorder : IDisposable
{
    private readonly TempDir _dir = new();

    public ScriptedRecorder(Action<RecorderSettings>? seed = null)
    {
        Settings = new SettingsManager(_dir.File("settings.json"), Clock);
        Settings.Load();
        Folder = _dir.File("Recordings");
        Settings.Update(s =>
        {
            s.Recorder.OutputFolder = Folder;
            seed?.Invoke(s.Recorder);
        });
        Recorder = new RecordingService(Engine, Settings, Clock);
    }

    public ManualClock Clock { get; } = new(new DateTimeOffset(2026, 12, 6, 20, 5, 33, TimeSpan.Zero));
    public ScriptedEngine Engine { get; } = new();
    public SettingsManager Settings { get; }
    public RecordingService Recorder { get; }
    public string Folder { get; }
    public string Root => _dir.Path;

    public void Dispose()
    {
        Recorder.Dispose();
        Settings.Dispose();
        _dir.Dispose();
    }
}

public class RecordingServiceNamingTests
{
    [Fact]
    public void BuildFileName_LabelPlusLocalTimestamp()
    {
        var t = new DateTimeOffset(2026, 12, 6, 21, 5, 33, TimeSpan.FromHours(1));
        Assert.Equal("Spotify 2026-12-06 21-05-33.wav", RecordingService.BuildFileName("Spotify", t));
        Assert.Equal("Recording 2026-12-06 21-05-33.wav", RecordingService.BuildFileName("  ", t));
        Assert.Equal("a_b 2026-12-06 21-05-33.wav", RecordingService.BuildFileName("a/b", t));
    }

    [Fact]
    public void JamLabels_MatchSpec()
    {
        Assert.Equal("FineTune Jam", RecordingService.JamLabel(JamRecordSource.Mix));
        Assert.Equal("FineTune Jam (input)", RecordingService.JamLabel(JamRecordSource.Input));
        Assert.Equal("FineTune Jam (backing)", RecordingService.JamLabel(JamRecordSource.Backing));
    }

    [Theory]
    [InlineData("CON", "_CON")]
    [InlineData("lpt1", "_lpt1")]
    [InlineData("...", "Recording")]
    [InlineData("a\tb", "a_b")]
    [InlineData("What?*", "What__")]
    public void Sanitize_HandlesReservedAndInvalid(string input, string expected)
        => Assert.Equal(expected, RecordingService.SanitizeFileName(input));

    [Fact]
    public void Sanitize_CapsLength()
        => Assert.Equal(80, RecordingService.SanitizeFileName(new string('x', 200)).Length);

    [Fact]
    public void UniquePath_CountsUpFromTwo()
    {
        using var dir = new TempDir();
        const string name = "Jam 2026-12-06 21-05-33.wav";
        Assert.Equal(dir.File(name), RecordingService.UniquePath(dir.Path, name));
        File.WriteAllText(dir.File(name), "");
        File.WriteAllText(dir.File("Jam 2026-12-06 21-05-33 (2).wav"), "");
        Assert.Equal(dir.File("Jam 2026-12-06 21-05-33 (3).wav"), RecordingService.UniquePath(dir.Path, name));
    }

    [Theory]
    [InlineData("Spotify 2026-12-06 21-05-33.wav", true)]
    [InlineData("FineTune Jam (input) 2026-12-06 21-05-33 (2).wav", true)]
    [InlineData("random take.wav", false)]
    [InlineData("Spotify 2026-13-45 99-99-99.wav", false)]
    public void TryParseFileNameTimestamp_RoundTripsBuildFileName(string fileName, bool ok)
    {
        Assert.Equal(ok, RecordingService.TryParseFileNameTimestamp(fileName, out var local));
        if (ok) Assert.Equal(new DateTime(2026, 12, 6, 21, 5, 33), local);
    }
}

public class RecordingServiceSessionTests
{
    [Fact]
    public void AppRecording_UsesDisplayNameAndLocalTimestamp_InOutputFolder()
    {
        using var h = new ScriptedRecorder();
        RecordingSession? started = null;
        h.Recorder.RecordingStarted += (_, s) => started = s;

        Assert.Equal(EngineResult.Ok, h.Recorder.TryStartAppRecording(" spotify.exe ", "Spotify", out var session));

        Assert.NotNull(session);
        Assert.Same(session, started);
        Assert.True(Directory.Exists(h.Folder));
        var req = Assert.Single(h.Engine.RecordingRequests);
        Assert.Equal(RecordingSource.App, req.Source);
        Assert.Equal("spotify.exe", req.AppId);
        Assert.Equal(0, req.CountInBars);
        string expected = RecordingService.BuildFileName("Spotify", h.Clock.UtcNow.ToLocalTime());
        Assert.Equal(Path.Combine(h.Folder, expected), req.FilePath);
        Assert.Equal(req.FilePath, session!.FilePath);
        Assert.Equal(h.Clock.UtcNow, session.StartedAt);
        Assert.True(h.Recorder.IsRecording);
        Assert.Same(session, h.Recorder.FindForApp("SPOTIFY.EXE"));
    }

    [Fact]
    public void AppRecording_OnePerApp()
    {
        using var h = new ScriptedRecorder();
        h.Recorder.TryStartAppRecording("spotify.exe", "Spotify", out var a);
        Assert.Equal(EngineResult.Ok, h.Recorder.TryStartAppRecording("Spotify.exe", "Spotify", out var b));
        Assert.Same(a, b);
        Assert.Single(h.Engine.RecordingRequests);

        h.Recorder.TryStartAppRecording("chrome.exe", null, out var c);
        Assert.NotSame(a, c);
        Assert.Equal(2, h.Recorder.ActiveRecordings.Count);
    }

    [Fact]
    public void SameSecondCollision_GetsCounterSuffix()
    {
        using var h = new ScriptedRecorder();
        Directory.CreateDirectory(h.Folder);
        string first = Path.Combine(h.Folder, RecordingService.BuildFileName("Spotify", h.Clock.UtcNow.ToLocalTime()));
        File.WriteAllText(first, "");

        h.Recorder.TryStartAppRecording("spotify.exe", "Spotify", out var s);
        Assert.EndsWith(" (2).wav", s!.FilePath);
    }

    [Fact]
    public void JamRecording_ClampsCountIn_AndIsSingleton()
    {
        using var h = new ScriptedRecorder();
        Assert.Equal(EngineResult.Ok, h.Recorder.TryStartJamRecording(JamRecordSource.Input, 9, out var s));
        Assert.Equal(4, h.Engine.RecordingRequests.Single().CountInBars);
        Assert.Equal(RecordingSource.JamInput, s!.Source);
        Assert.True(s.IsCountingIn);
        Assert.StartsWith("FineTune Jam (input) ", Path.GetFileName(s.FilePath));

        h.Recorder.TryStartJamRecording(JamRecordSource.Mix, out var again);
        Assert.Same(s, again);
    }

    [Fact]
    public void StatusPolling_UpdatesElapsedEvery250ms_UntilLastStops()
    {
        using var h = new ScriptedRecorder();
        h.Recorder.TryStartAppRecording("a.exe", "A", out var s);
        var id = s!.Id;
        h.Engine.RecordingStatuses[id] = h.Engine.RecordingStatuses[id] with { Seconds = 83.4, FramesWritten = 48000, Peak = 0.5f };

        h.Clock.Advance(RecordingService.StatusInterval);
        Assert.Equal(TimeSpan.FromSeconds(83.4), s.Elapsed);
        Assert.Equal("01:23", s.ElapsedLabel);
        Assert.Equal(48000L * 2 * 4 + 44, s.BytesWritten);
        Assert.Equal(0.5f, s.Peak);

        h.Engine.RecordingStatuses[id] = h.Engine.RecordingStatuses[id] with { Seconds = 3723 };
        h.Recorder.PollStatus();
        Assert.Equal("1:02:03", s.ElapsedLabel);

        h.Recorder.Stop(id);
        Assert.False(h.Recorder.IsRecording);
        h.Clock.Advance(1.0); // lets the settings debounce save fire
        Assert.Equal(0, h.Clock.PendingCount); // status ticker stopped (would reschedule otherwise)
    }

    [Fact]
    public void StatusUnavailable_FallsBackToClockElapsed()
    {
        using var h = new ScriptedRecorder();
        h.Recorder.TryStartAppRecording("a.exe", "A", out var s);
        h.Engine.RecordingStatuses.Clear();
        h.Clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(TimeSpan.FromSeconds(2), s!.Elapsed);
    }

    [Fact]
    public void WriterError_RemovesSession_ThenRaisesFailed()
    {
        using var h = new ScriptedRecorder();
        h.Recorder.TryStartAppRecording("a.exe", "A", out var s);
        bool removedBeforeEvent = false;
        string? message = null;
        h.Recorder.RecordingFailed += (_, m) =>
        {
            message = m;
            removedBeforeEvent = !h.Recorder.ActiveRecordings.Contains(s!);
        };
        h.Engine.RecordingStatuses[s!.Id] = h.Engine.RecordingStatuses[s.Id] with { Error = EngineResult.DeviceInUse };

        h.Recorder.PollStatus();

        Assert.True(removedBeforeEvent);
        Assert.Contains(Path.GetFileName(s.FilePath), message);
        Assert.Equal(RecordingState.Failed, s.State);
        Assert.Contains(s.Id, h.Engine.StoppedRecordings);
        Assert.False(h.Recorder.IsRecording);
    }

    [Fact]
    public void StartFailures_RaiseFailed_AndLeaveNothingActive()
    {
        using var h = new ScriptedRecorder();
        var messages = new List<string>();
        h.Recorder.RecordingFailed += (_, m) => messages.Add(m);

        Assert.Equal(EngineResult.InvalidArg, h.Recorder.TryStartAppRecording(" ", "x", out var none));
        Assert.Null(none);

        h.Engine.StartRecordingResult = EngineResult.Unsupported;
        Assert.Equal(EngineResult.Unsupported, h.Recorder.TryStartAppRecording("a.exe", "A", out none));
        Assert.Null(none);
        Assert.Single(messages);
        Assert.False(h.Recorder.IsRecording);
    }

    [Fact]
    public void UnwritableFolder_FailsBeforeEngine()
    {
        using var h = new ScriptedRecorder();
        string blocker = Path.Combine(h.Root, "blocker");
        File.WriteAllText(blocker, "");
        h.Recorder.SetOutputFolder(Path.Combine(blocker, "sub"));
        string? msg = null;
        h.Recorder.RecordingFailed += (_, m) => msg = m;

        Assert.Equal(EngineResult.Fail, h.Recorder.TryStartAppRecording("a.exe", "A", out _));
        Assert.Contains("Cannot create the recordings folder", msg);
        Assert.Empty(h.Engine.RecordingRequests);
    }

    [Fact]
    public void Stop_UnknownId_ReturnsNull_StopAllFinalizesEverything()
    {
        using var h = new ScriptedRecorder();
        Assert.Null(h.Recorder.Stop(42));
        h.Recorder.TryStartAppRecording("a.exe", "A", out _);
        h.Recorder.TryStartAppRecording("b.exe", "B", out _);
        var finished = new List<RecordingInfo>();
        h.Recorder.RecordingFinished += (_, i) => finished.Add(i);

        var infos = h.Recorder.StopAll();
        Assert.Equal(2, infos.Count);
        Assert.Equal(2, finished.Count);
        Assert.All(infos, i => Assert.Equal(RecordingSource.App, i.Source));
        Assert.Equal(new[] { "a.exe", "b.exe" }, infos.Select(i => i.AppId));
        Assert.False(h.Recorder.IsRecording);
    }

    [Fact]
    public void Stop_WithoutWav_UsesSessionElapsed()
    {
        using var h = new ScriptedRecorder();
        h.Recorder.TryStartAppRecording("a.exe", "A", out var s);
        h.Engine.RecordingStatuses[s!.Id] = h.Engine.RecordingStatuses[s.Id] with { Seconds = 4 };
        var info = h.Recorder.Stop(s.Id)!;
        Assert.Equal(TimeSpan.FromSeconds(4), info.Duration);
        Assert.Equal(s.FilePath, info.FilePath);
        Assert.Equal(s.StartedAt, info.StartedAt);
    }

    [Fact]
    public void Dispose_StopsAll_AndRejectsNewRecordings()
    {
        var h = new ScriptedRecorder();
        h.Recorder.TryStartAppRecording("a.exe", "A", out var s);
        h.Recorder.Dispose();
        Assert.Contains(s!.Id, h.Engine.StoppedRecordings);
        Assert.Equal(EngineResult.NotInitialized, h.Recorder.TryStartAppRecording("b.exe", "B", out var none));
        Assert.Null(none);
        h.Dispose();
    }
}

public class RecordingServiceRecentTests
{
    private static void WriteWav(string path, double seconds, DateTime lastWriteUtc)
    {
        const int rate = 8000;
        WavFile.WriteFloat32(path, rate, 1, new float[(int)(rate * seconds)]);
        File.SetLastWriteTimeUtc(path, lastWriteUtc);
    }

    [Fact]
    public void ListRecent_NewestFirst_HonoursCount_AndSkipsActive()
    {
        using var h = new ScriptedRecorder(r => r.RecentCount = 2);
        Directory.CreateDirectory(h.Folder);
        var baseTime = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        WriteWav(Path.Combine(h.Folder, "Old 2026-12-01 10-00-00.wav"), 0.5, baseTime);
        WriteWav(Path.Combine(h.Folder, "Mid 2026-12-02 10-00-00.wav"), 0.25, baseTime.AddDays(1));
        WriteWav(Path.Combine(h.Folder, "New 2026-12-03 10-00-00.wav"), 1.0, baseTime.AddDays(2));
        File.WriteAllText(Path.Combine(h.Folder, "notes.txt"), "ignored");

        var recent = h.Recorder.ListRecent();
        Assert.Equal(new[] { "New 2026-12-03 10-00-00", "Mid 2026-12-02 10-00-00" }, recent.Select(r => r.Title));
        Assert.Equal(TimeSpan.FromSeconds(1), recent[0].Duration);
        Assert.Equal(8000, recent[0].SampleRate);
        Assert.Equal(1, recent[0].Channels);
        Assert.True(recent[0].SizeBytes > 44);
        Assert.Equal(new DateTimeOffset(new DateTime(2026, 12, 3, 10, 0, 0, DateTimeKind.Local)), recent[0].StartedAt);

        Assert.Equal(3, h.Recorder.ListRecent(10).Count);

        // A file being written right now is not "recent".
        h.Recorder.TryStartAppRecording("a.exe", "A", out var s);
        WriteWav(s!.FilePath, 0.1, baseTime.AddDays(3));
        Assert.DoesNotContain(h.Recorder.ListRecent(10), r => r.FilePath == s.FilePath);
    }

    [Fact]
    public void ListRecent_MissingFolder_IsEmpty_AndCorruptFilesStillListed()
    {
        using var h = new ScriptedRecorder();
        Assert.Empty(h.Recorder.ListRecent());

        Directory.CreateDirectory(h.Folder);
        File.WriteAllBytes(Path.Combine(h.Folder, "broken 2026-12-05 08-09-10.wav"), new byte[] { 1, 2, 3 });
        var item = Assert.Single(h.Recorder.ListRecent());
        Assert.Equal(3, item.SizeBytes);
        Assert.Equal(TimeSpan.Zero, item.Duration);
        Assert.Equal(new DateTime(2026, 12, 5, 8, 9, 10), item.StartedAt.LocalDateTime);
    }

    [Fact]
    public void SetOutputFolder_PersistsAndBlankResetsToDefault()
    {
        using var h = new ScriptedRecorder();
        var changed = new List<string?>();
        h.Recorder.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        string custom = Path.Combine(h.Root, "Custom");
        h.Recorder.SetOutputFolder("  " + custom + "  ");
        Assert.Equal(custom, h.Recorder.OutputFolder);
        Assert.Equal(custom, h.Settings.Data.Recorder.OutputFolder);
        Assert.Contains(nameof(RecordingService.OutputFolder), changed);

        h.Recorder.SetOutputFolder("   ");
        Assert.Null(h.Settings.Data.Recorder.OutputFolder);
        Assert.Equal(RecorderSettings.DefaultOutputFolder, h.Recorder.OutputFolder);
        Assert.EndsWith(Path.Combine("Music", "FineTune Jams"), h.Recorder.OutputFolder);
    }
}
