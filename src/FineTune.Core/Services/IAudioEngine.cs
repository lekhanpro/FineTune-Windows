// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;

namespace FineTune.Services;

/// <summary>Device notification (FT_DeviceCallback). Raised on an ENGINE WORKER THREAD.</summary>
public sealed class DeviceChangedEventArgs : EventArgs
{
    public DeviceChangedEventArgs(DeviceEventKind kind, AudioDeviceInfo device)
    {
        Kind = kind;
        Device = device;
    }

    public DeviceEventKind Kind { get; }
    public AudioDeviceInfo Device { get; }
}

/// <summary>Session notification (FT_SessionCallback). Raised on an ENGINE WORKER THREAD.</summary>
public sealed class SessionChangedEventArgs : EventArgs
{
    public SessionChangedEventArgs(SessionEventKind kind, AudioSessionInfo session)
    {
        Kind = kind;
        Session = session;
    }

    public SessionEventKind Kind { get; }
    public AudioSessionInfo Session { get; }
}

/// <summary>Swallowed media key (FT_MediaKeyCallback). Raised on an ENGINE WORKER THREAD.</summary>
public sealed class MediaKeyEventArgs : EventArgs
{
    public MediaKeyEventArgs(MediaKey key, bool isRepeat)
    {
        Key = key;
        IsRepeat = isRepeat;
    }

    public MediaKey Key { get; }
    public bool IsRepeat { get; }
}

public enum EngineLogLevel
{
    Debug = 0,
    Info = 1,
    Warning = 2,
    Error = 3,
}

/// <summary>Engine log line (FT_LogCallback). Raised on an ENGINE WORKER THREAD.</summary>
public sealed class EngineLogEventArgs : EventArgs
{
    public EngineLogEventArgs(EngineLogLevel level, string message)
    {
        Level = level;
        Message = message;
    }

    public EngineLogLevel Level { get; }
    public string Message { get; }
}

/// <summary>
/// Managed mirror of src/FineTune.Engine/include/FineTuneEngine.h. The ONLY way app code talks to the engine.
/// Implementations: NativeAudioEngine (App, P/Invoke) and <see cref="FakeAudioEngine"/> (tests / design-time).
/// Events fire on engine worker threads — consumers must marshal (AudioEngineCoordinator does via IDispatcher).
/// </summary>
public interface IAudioEngine : IDisposable
{
    /// <summary>FT_ENGINE_ABI_VERSION the implementation talks to.</summary>
    int AbiVersion { get; }

    bool IsInitialized { get; }

    /// <summary>FT_GetEngineTier (Driverless until initialized).</summary>
    EngineTier Tier { get; }

    /// <summary>FT_IsVirtualSinkInstalled.</summary>
    bool IsVirtualSinkInstalled { get; }

    event EventHandler<DeviceChangedEventArgs>? DeviceChanged;
    event EventHandler<SessionChangedEventArgs>? SessionChanged;
    event EventHandler<MediaKeyEventArgs>? MediaKey;
    event EventHandler<EngineLogEventArgs>? Log;

    // ---- Lifecycle ----
    /// <summary>FT_Initialize (runs OrphanedTapCleanup before any tap). journalPath = CrashGuard journal.</summary>
    EngineResult Initialize(string journalPath);

    /// <summary>FT_Shutdown: synchronously restores every redirected app's endpoint, then tears down.</summary>
    EngineResult Shutdown();

    EngineResult RunOrphanCleanup();

    // ---- Devices ----
    IReadOnlyList<AudioDeviceInfo> EnumerateDevices(DataFlow flow);
    EngineResult SetDefaultDevice(string uid, DataFlow flow);
    bool TryGetDeviceVolume(string uid, out float volume01, out bool muted);
    EngineResult SetDeviceVolume(string uid, float volume01);
    EngineResult SetDeviceMute(string uid, bool muted);
    /// <summary>null = automatic.</summary>
    EngineResult SetDeviceVolumeTierOverride(string uid, VolumeTier? tier);
    VolumeTier GetEffectiveVolumeTier(string uid);
    EngineResult FlushDdc();
    IReadOnlyList<uint> GetSupportedSampleRates(string uid);
    EngineResult SetDeviceSampleRate(string uid, uint sampleRate);
    /// <summary>profile null = no correction.</summary>
    EngineResult SetDeviceAutoEQ(string uid, AutoEQProfile? profile, bool enabled, bool preampEnabled);

    // ---- Sessions / apps ----
    IReadOnlyList<AudioSessionInfo> EnumerateSessions();
    EngineResult SetAppState(AppAudioState state);
    EngineResult SetAppIgnored(string appId, bool ignored);
    /// <summary>Smoothed VU peak 0..1 (0 when unknown).</summary>
    float GetAppPeak(string appId);
    float GetDevicePeak(string uid);
    EngineResult SetGlobalDspSettings(bool loudnessCompensationEnabled, bool loudnessEqualizationEnabled);
    EngineResult SetSystemSoundsVolume(float volume01);
    float? GetSystemSoundsVolume();

    // ---- Media keys ----
    EngineResult EnableMediaKeyHook(bool enabled);
    bool IsMediaKeyHookActive { get; }
    /// <summary>Throttled 0.15 s inside the engine.</summary>
    EngineResult PlayVolumeFeedback(float volume01);
}
