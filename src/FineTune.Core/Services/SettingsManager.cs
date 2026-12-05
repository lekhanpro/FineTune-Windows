// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FineTune.Models;

namespace FineTune.Services;

/// <summary>How the last <see cref="SettingsManager.Load"/> obtained its data.</summary>
public enum SettingsLoadOutcome
{
    /// <summary>Not loaded yet.</summary>
    None,
    /// <summary>No file existed; defaults were created and saved.</summary>
    CreatedDefaults,
    /// <summary>v12 file loaded as-is.</summary>
    Loaded,
    /// <summary>Older schema (v10/v11) loaded and migrated to v12 (file rewritten).</summary>
    Migrated,
    /// <summary>Main file unreadable; settings.json.bak was used.</summary>
    RecoveredFromBackup,
    /// <summary>Main file and backup unreadable; the corrupt file was moved aside and defaults were used.</summary>
    RecoveredWithDefaults,
}

/// <summary>
/// Persists <see cref="SettingsData"/> to %LOCALAPPDATA%\FineTune\settings.json.
///  * 300 ms debounce (every <see cref="Update"/> restarts the timer).
///  * Atomic write: settings.json.tmp (write-through + flush) → File.Replace(…, settings.json.bak).
///  * <see cref="FlushSync"/> writes immediately (shutdown, critical mute).
///  * v10/v11 → v12 migration (<see cref="SettingsMigrator"/>), corrupt-file recovery.
/// Thread-safe: mutations go through <see cref="Update"/> (serialized under a lock).
/// </summary>
public sealed class SettingsManager : IDisposable
{
    public static readonly TimeSpan DebounceInterval = TimeSpan.FromMilliseconds(300);

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly object _gate = new();
    private readonly object _ioGate = new();
    private readonly IClock _clock;
    private IDisposable? _pendingSave;
    private bool _dirty;
    private long _revision;
    private long _writtenRevision = -1;
    private bool _disposed;

    public SettingsManager(string? settingsPath = null, IClock? clock = null)
    {
        SettingsPath = settingsPath ?? AppPaths.SettingsFile;
        _clock = clock ?? SystemClock.Instance;
        Data = new SettingsData();
    }

    public string SettingsPath { get; }

    public string BackupPath => SettingsPath + ".bak";

    public string TempPath => SettingsPath + ".tmp";

    /// <summary>Current settings. Read freely on the UI thread; mutate ONLY via <see cref="Update"/>.</summary>
    public SettingsData Data { get; private set; }

    /// <summary>Shortcut for Data.AppSettings.</summary>
    public AppSettings AppSettings => Data.AppSettings;

    public SettingsLoadOutcome LoadOutcome { get; private set; } = SettingsLoadOutcome.None;

    /// <summary>Schema version found on disk before migration (0 when no file existed).</summary>
    public int LoadedFromVersion { get; private set; }

    /// <summary>Path the corrupt file was moved to (RecoveredWithDefaults only).</summary>
    public string? CorruptFileBackupPath { get; private set; }

    public bool IsDirty
    {
        get { lock (_gate) return _dirty; }
    }

    /// <summary>Raised (on the mutating thread) after every <see cref="Update"/>.</summary>
    public event EventHandler? Changed;

    /// <summary>Raised after <see cref="ResetToDefaults"/> or <see cref="Load"/> replaced <see cref="Data"/>.</summary>
    public event EventHandler? DataReplaced;

    /// <summary>Raised when a background save fails (message = exception text).</summary>
    public event EventHandler<string>? SaveFailed;

    /// <summary>Loads (and migrates / recovers) settings from disk. Never throws for bad content.</summary>
    public void Load()
    {
        SettingsData? data = null;
        int fromVersion = 0;
        var outcome = SettingsLoadOutcome.Loaded;
        CorruptFileBackupPath = null;

        if (File.Exists(SettingsPath))
        {
            if (TryReadFile(SettingsPath, out data, out fromVersion))
            {
                outcome = fromVersion < SettingsData.CurrentVersion ? SettingsLoadOutcome.Migrated : SettingsLoadOutcome.Loaded;
            }
            else
            {
                CorruptFileBackupPath = MoveCorruptFileAside(SettingsPath);
                if (File.Exists(BackupPath) && TryReadFile(BackupPath, out data, out fromVersion))
                {
                    outcome = SettingsLoadOutcome.RecoveredFromBackup;
                }
                else
                {
                    data = null;
                    outcome = SettingsLoadOutcome.RecoveredWithDefaults;
                }
            }
        }
        else if (File.Exists(BackupPath) && TryReadFile(BackupPath, out data, out fromVersion))
        {
            outcome = SettingsLoadOutcome.RecoveredFromBackup;
        }
        else
        {
            outcome = SettingsLoadOutcome.CreatedDefaults;
        }

        data ??= new SettingsData();
        data.Normalize();

        lock (_gate)
        {
            Data = data;
            LoadOutcome = outcome;
            LoadedFromVersion = fromVersion;
            _dirty = outcome != SettingsLoadOutcome.Loaded;
            _revision++;
        }

        if (outcome != SettingsLoadOutcome.Loaded) FlushSync();
        DataReplaced?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Applies a mutation under the settings lock and schedules a debounced save.</summary>
    public void Update(Action<SettingsData> mutate, bool flushImmediately = false)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        lock (_gate)
        {
            ThrowIfDisposed();
            mutate(Data);
            _dirty = true;
            _revision++;
        }
        Changed?.Invoke(this, EventArgs.Empty);
        if (flushImmediately) FlushSync();
        else ScheduleSave();
    }

    /// <summary>Reads under the settings lock (use from non-UI threads).</summary>
    public T Read<T>(Func<SettingsData, T> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        lock (_gate) return read(Data);
    }

    /// <summary>(Re)starts the 300 ms debounce timer.</summary>
    public void ScheduleSave()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _pendingSave?.Dispose();
            _pendingSave = _clock.Schedule(DebounceInterval, OnDebounceElapsed);
        }
    }

    /// <summary>Cancels any pending debounce and writes now if dirty (synchronous).</summary>
    public void FlushSync()
    {
        lock (_gate)
        {
            _pendingSave?.Dispose();
            _pendingSave = null;
        }
        SaveNow();
    }

    /// <summary>"Reset All Settings": replaces everything with defaults and writes immediately.</summary>
    public void ResetToDefaults()
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            var fresh = new SettingsData();
            fresh.Normalize();
            Data = fresh;
            _dirty = true;
            _revision++;
        }
        FlushSync();
        DataReplaced?.Invoke(this, EventArgs.Empty);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public static string Serialize(SettingsData data) => JsonSerializer.Serialize(data, FineTuneJson.Options);

    /// <summary>Parses + migrates JSON text. Throws <see cref="JsonException"/> on malformed content.</summary>
    public static SettingsData Deserialize(string json, out int migratedFromVersion)
    {
        var node = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
        });
        if (node is not JsonObject root) throw new JsonException("settings root is not a JSON object");
        migratedFromVersion = SettingsMigrator.Migrate(root);
        var data = root.Deserialize<SettingsData>(FineTuneJson.Options) ?? throw new JsonException("settings deserialized to null");
        data.Normalize();
        return data;
    }

    public void Dispose()
    {
        if (_disposed) return;
        FlushSync();
        lock (_gate) _disposed = true;
    }

    private void OnDebounceElapsed()
    {
        lock (_gate) _pendingSave = null;
        SaveNow();
    }

    private void SaveNow()
    {
        string json;
        long revision;
        lock (_gate)
        {
            if (!_dirty) return;
            json = Serialize(Data);
            revision = _revision;
            _dirty = false;
        }

        try
        {
            lock (_ioGate)
            {
                if (revision <= _writtenRevision) return;
                WriteAtomically(json);
                _writtenRevision = revision;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            lock (_gate) _dirty = true;
            SaveFailed?.Invoke(this, ex.Message);
        }
    }

    private void WriteAtomically(string json)
    {
        string? dir = Path.GetDirectoryName(Path.GetFullPath(SettingsPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        byte[] bytes = Utf8NoBom.GetBytes(json);
        using (var fs = new FileStream(TempPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            fs.Write(bytes, 0, bytes.Length);
            fs.Flush(flushToDisk: true);
        }

        if (File.Exists(SettingsPath))
        {
            try
            {
                File.Replace(TempPath, SettingsPath, BackupPath, ignoreMetadataErrors: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                // Fallback (e.g. file systems without ReplaceFile): keep a backup, then move over.
                File.Copy(SettingsPath, BackupPath, overwrite: true);
                File.Move(TempPath, SettingsPath, overwrite: true);
                return;
            }
        }
        File.Move(TempPath, SettingsPath, overwrite: true);
    }

    private static bool TryReadFile(string path, out SettingsData? data, out int fromVersion)
    {
        data = null;
        fromVersion = 0;
        try
        {
            string text = File.ReadAllText(path, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(text)) return false;
            data = Deserialize(text, out fromVersion);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException or FormatException or NotSupportedException)
        {
            data = null;
            return false;
        }
    }

    private static string? MoveCorruptFileAside(string path)
    {
        try
        {
            string stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string target = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".", $"settings.corrupt-{stamp}.json");
            File.Move(path, target, overwrite: true);
            return target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(SettingsManager));
    }
}
