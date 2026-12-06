// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;

namespace FineTune.Services;

/// <summary>
/// Deterministic in-memory <see cref="IAudioEngine"/> for unit tests and design-time data.
/// Events are raised synchronously on the calling thread. SetDefaultDevice raises DefaultChanged
/// (like Windows echoing an IPolicyConfig change). Simulate* helpers model OS-side behaviour.
/// </summary>
public sealed partial class FakeAudioEngine : IAudioEngine
{
    private readonly object _gate = new();
    private readonly List<AudioDeviceInfo> _devices = new();
    private readonly List<AudioSessionInfo> _sessions = new();
    private readonly Dictionary<string, (float Volume, bool Muted)> _deviceVolumes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, VolumeTier> _tierOverrides = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, float> _appPeaks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, float> _devicePeaks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, uint[]> _sampleRates = new(StringComparer.OrdinalIgnoreCase);
    private float _systemSoundsVolume = 1f;

    public FakeAudioEngine(EngineTier tier = EngineTier.FullDsp)
    {
        ConfiguredTier = tier;
    }

    /// <summary>Tier reported after Initialize.</summary>
    public EngineTier ConfiguredTier { get; set; }

    public int AbiVersion => 2;
    public bool IsInitialized { get; private set; }
    public EngineTier Tier => IsInitialized ? ConfiguredTier : EngineTier.Driverless;
    public bool IsVirtualSinkInstalled => ConfiguredTier == EngineTier.FullDsp;
    public bool IsMediaKeyHookActive { get; private set; }

    /// <summary>When false, SetDefaultDevice does not raise DefaultChanged (tests of lost echoes).</summary>
    public bool EchoDefaultChanges { get; set; } = true;

    /// <summary>Every API call, e.g. "SetDefaultDevice(uid,Render)". Useful for assertions.</summary>
    public List<string> Calls { get; } = new();

    /// <summary>Last state pushed per app id.</summary>
    public Dictionary<string, AppAudioState> AppStates { get; } = new(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> IgnoredApps { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, (AutoEQProfile? Profile, bool Enabled, bool Preamp)> DeviceAutoEQ { get; } = new(StringComparer.OrdinalIgnoreCase);

    public (bool Compensation, bool Equalization) GlobalDsp { get; private set; }

    public List<float> FeedbackPlayed { get; } = new();

    public event EventHandler<DeviceChangedEventArgs>? DeviceChanged;
    public event EventHandler<SessionChangedEventArgs>? SessionChanged;
    public event EventHandler<MediaKeyEventArgs>? MediaKey;
    public event EventHandler<EngineLogEventArgs>? Log;

    // ------------------------------------------------------------------ lifecycle

    public EngineResult Initialize(string journalPath)
    {
        Record($"Initialize({journalPath})");
        IsInitialized = true;
        return EngineResult.Ok;
    }

    public EngineResult Shutdown()
    {
        Record("Shutdown()");
        IsInitialized = false;
        IsMediaKeyHookActive = false;
        return EngineResult.Ok;
    }

    public EngineResult RunOrphanCleanup()
    {
        Record("RunOrphanCleanup()");
        return EngineResult.Ok;
    }

    public void Dispose()
    {
        if (IsInitialized) Shutdown();
    }

    // ------------------------------------------------------------------ devices

    public IReadOnlyList<AudioDeviceInfo> EnumerateDevices(DataFlow flow)
    {
        lock (_gate) return _devices.Where(d => d.Flow == flow).ToArray();
    }

    public EngineResult SetDefaultDevice(string uid, DataFlow flow)
    {
        Record($"SetDefaultDevice({uid},{flow})");
        AudioDeviceInfo? device;
        lock (_gate)
        {
            device = _devices.FirstOrDefault(d => d.Flow == flow && Eq(d.Uid, uid));
            if (device is null) return EngineResult.NotFound;
            ApplyDefaultLocked(flow, uid);
            device = Find(uid);
        }
        if (EchoDefaultChanges && device is not null) RaiseDevice(DeviceEventKind.DefaultChanged, device);
        return EngineResult.Ok;
    }

    public bool TryGetDeviceVolume(string uid, out float volume01, out bool muted)
    {
        lock (_gate)
        {
            if (_deviceVolumes.TryGetValue(uid, out var v))
            {
                volume01 = v.Volume;
                muted = v.Muted;
                return true;
            }
        }
        volume01 = 0;
        muted = false;
        return false;
    }

    public EngineResult SetDeviceVolume(string uid, float volume01)
    {
        Record($"SetDeviceVolume({uid},{volume01:0.####})");
        lock (_gate)
        {
            if (Find(uid) is null) return EngineResult.NotFound;
            var cur = _deviceVolumes.TryGetValue(uid, out var v) ? v : (1f, false);
            _deviceVolumes[uid] = (Math.Clamp(volume01, 0f, 1f), cur.Item2);
        }
        return EngineResult.Ok;
    }

    public EngineResult SetDeviceMute(string uid, bool muted)
    {
        Record($"SetDeviceMute({uid},{muted})");
        lock (_gate)
        {
            if (Find(uid) is null) return EngineResult.NotFound;
            var cur = _deviceVolumes.TryGetValue(uid, out var v) ? v : (1f, false);
            _deviceVolumes[uid] = (cur.Item1, muted);
        }
        return EngineResult.Ok;
    }

    public EngineResult SetDeviceVolumeTierOverride(string uid, VolumeTier? tier)
    {
        Record($"SetDeviceVolumeTierOverride({uid},{(tier is null ? "auto" : tier.ToString())})");
        lock (_gate)
        {
            if (tier is null) _tierOverrides.Remove(uid);
            else _tierOverrides[uid] = tier.Value;
        }
        return EngineResult.Ok;
    }

    public VolumeTier GetEffectiveVolumeTier(string uid)
    {
        lock (_gate)
        {
            if (_tierOverrides.TryGetValue(uid, out var t)) return t;
            return Find(uid)?.VolumeTier ?? VolumeTier.Software;
        }
    }

    public EngineResult FlushDdc()
    {
        Record("FlushDdc()");
        return EngineResult.Ok;
    }

    public IReadOnlyList<uint> GetSupportedSampleRates(string uid)
    {
        lock (_gate)
        {
            if (_sampleRates.TryGetValue(uid, out var rates)) return rates;
            return Find(uid) is null ? Array.Empty<uint>() : new uint[] { 44100, 48000, 88200, 96000, 176400, 192000 };
        }
    }

    public EngineResult SetDeviceSampleRate(string uid, uint sampleRate)
    {
        Record($"SetDeviceSampleRate({uid},{sampleRate})");
        AudioDeviceInfo? updated;
        lock (_gate)
        {
            int i = IndexOf(uid);
            if (i < 0) return EngineResult.NotFound;
            _devices[i] = _devices[i] with { SampleRate = sampleRate };
            updated = _devices[i];
        }
        RaiseDevice(DeviceEventKind.FormatChanged, updated);
        return EngineResult.Ok;
    }

    public EngineResult SetDeviceAutoEQ(string uid, AutoEQProfile? profile, bool enabled, bool preampEnabled)
    {
        Record($"SetDeviceAutoEQ({uid},{profile?.Id ?? "none"},{enabled},{preampEnabled})");
        DeviceAutoEQ[uid] = (profile, enabled, preampEnabled);
        return EngineResult.Ok;
    }

    // ------------------------------------------------------------------ sessions

    public IReadOnlyList<AudioSessionInfo> EnumerateSessions()
    {
        lock (_gate) return _sessions.ToArray();
    }

    public EngineResult SetAppState(AppAudioState state)
    {
        Record($"SetAppState({state.AppId},{state.SliderVolume:0.####},{state.Muted},{state.Boost.Label()},{state.RoutingMode},{(state.FollowsDefault ? "default" : state.DeviceUid)})");
        AppStates[state.AppId] = state;
        if (ConfiguredTier == EngineTier.Driverless &&
            (state.Boost != BoostLevel.X1 || state.RoutingMode == DeviceSelectionMode.Multi || (state.EQ.IsEnabled && !state.EQ.IsFlat)))
        {
            return EngineResult.DriverRequired;
        }
        return EngineResult.Ok;
    }

    public EngineResult SetAppIgnored(string appId, bool ignored)
    {
        Record($"SetAppIgnored({appId},{ignored})");
        if (ignored) IgnoredApps.Add(appId);
        else IgnoredApps.Remove(appId);
        return EngineResult.Ok;
    }

    public float GetAppPeak(string appId)
    {
        lock (_gate) return _appPeaks.TryGetValue(appId, out var p) ? p : 0f;
    }

    public float GetDevicePeak(string uid)
    {
        lock (_gate) return _devicePeaks.TryGetValue(uid, out var p) ? p : 0f;
    }

    public EngineResult SetGlobalDspSettings(bool loudnessCompensationEnabled, bool loudnessEqualizationEnabled)
    {
        Record($"SetGlobalDspSettings({loudnessCompensationEnabled},{loudnessEqualizationEnabled})");
        GlobalDsp = (loudnessCompensationEnabled, loudnessEqualizationEnabled);
        return EngineResult.Ok;
    }

    public EngineResult SetSystemSoundsVolume(float volume01)
    {
        Record($"SetSystemSoundsVolume({volume01:0.####})");
        lock (_gate) _systemSoundsVolume = Math.Clamp(volume01, 0f, 1f);
        return EngineResult.Ok;
    }

    public float? GetSystemSoundsVolume()
    {
        lock (_gate) return _systemSoundsVolume;
    }

    // ------------------------------------------------------------------ media keys

    public EngineResult EnableMediaKeyHook(bool enabled)
    {
        Record($"EnableMediaKeyHook({enabled})");
        IsMediaKeyHookActive = enabled && IsInitialized;
        return EngineResult.Ok;
    }

    public EngineResult PlayVolumeFeedback(float volume01)
    {
        FeedbackPlayed.Add(volume01);
        return EngineResult.Ok;
    }

    // ------------------------------------------------------------------ simulation helpers

    /// <summary>Adds a device silently (no event) — use before the coordinator starts.</summary>
    public void SeedDevice(AudioDeviceInfo device, float volume = 1f, bool muted = false)
    {
        lock (_gate)
        {
            _devices.RemoveAll(d => Eq(d.Uid, device.Uid));
            _devices.Add(device);
            _deviceVolumes[device.Uid] = (volume, muted);
            if (device.IsDefault) ApplyDefaultLocked(device.Flow, device.Uid);
        }
    }

    /// <summary>Hot-plug: adds the device and raises Added (does NOT change the default).</summary>
    public void SimulateDeviceAdded(AudioDeviceInfo device, float volume = 1f)
    {
        var d = device with { IsDefault = false, IsDefaultComms = false };
        lock (_gate)
        {
            _devices.RemoveAll(x => Eq(x.Uid, d.Uid));
            _devices.Add(d);
            _deviceVolumes[d.Uid] = (volume, false);
        }
        RaiseDevice(DeviceEventKind.Added, d);
    }

    /// <summary>Unplug: removes the device and raises Removed. When it was the default and
    /// <paramref name="osFallbackUid"/> is given, the OS default moves there first (raising DefaultChanged).</summary>
    public void SimulateDeviceRemoved(string uid, string? osFallbackUid = null)
    {
        AudioDeviceInfo? removed;
        lock (_gate)
        {
            removed = Find(uid);
            if (removed is null) return;
            _devices.Remove(removed);
        }
        if (removed.IsDefault && osFallbackUid is not null) SimulateOsDefaultChange(osFallbackUid, removed.Flow);
        RaiseDevice(DeviceEventKind.Removed, removed with { IsDefault = false, IsDefaultComms = false });
    }

    /// <summary>The OS (driver or user in Windows Settings) changes the default — raises DefaultChanged.</summary>
    public void SimulateOsDefaultChange(string uid, DataFlow flow)
    {
        AudioDeviceInfo? device;
        lock (_gate)
        {
            if (Find(uid) is null) return;
            ApplyDefaultLocked(flow, uid);
            device = Find(uid);
        }
        if (device is not null) RaiseDevice(DeviceEventKind.DefaultChanged, device);
    }

    /// <summary>External volume change (e.g. headset buttons) — raises VolumeChanged.</summary>
    public void SimulateDeviceVolumeChange(string uid, float volume, bool muted)
    {
        AudioDeviceInfo? device;
        lock (_gate)
        {
            device = Find(uid);
            if (device is null) return;
            _deviceVolumes[uid] = (volume, muted);
        }
        RaiseDevice(DeviceEventKind.VolumeChanged, device);
    }

    public void SimulateFormatChange(string uid, uint sampleRate)
    {
        AudioDeviceInfo? updated;
        lock (_gate)
        {
            int i = IndexOf(uid);
            if (i < 0) return;
            _devices[i] = _devices[i] with { SampleRate = sampleRate };
            updated = _devices[i];
        }
        RaiseDevice(DeviceEventKind.FormatChanged, updated);
    }

    public void SeedSession(AudioSessionInfo session)
    {
        lock (_gate)
        {
            _sessions.RemoveAll(s => s.SessionKey == session.SessionKey && Eq(s.AppId, session.AppId));
            _sessions.Add(session);
        }
    }

    public void SimulateSessionAdded(AudioSessionInfo session)
    {
        SeedSession(session);
        RaiseSession(SessionEventKind.Added, session);
    }

    public void SimulateSessionRemoved(string appId, uint processId)
    {
        List<AudioSessionInfo> removed;
        lock (_gate)
        {
            removed = _sessions.Where(s => Eq(s.AppId, appId) && s.ProcessId == processId).ToList();
            foreach (var s in removed) _sessions.Remove(s);
        }
        foreach (var s in removed) RaiseSession(SessionEventKind.Removed, s);
    }

    public void SimulateSessionVolume(string appId, float volume, bool muted)
    {
        List<AudioSessionInfo> changed = new();
        lock (_gate)
        {
            for (int i = 0; i < _sessions.Count; i++)
            {
                if (!Eq(_sessions[i].AppId, appId)) continue;
                _sessions[i] = _sessions[i] with { Volume = volume, Muted = muted };
                changed.Add(_sessions[i]);
            }
        }
        foreach (var s in changed) RaiseSession(SessionEventKind.VolumeChanged, s);
    }

    public void SimulateSessionState(string appId, bool isActive)
    {
        List<AudioSessionInfo> changed = new();
        lock (_gate)
        {
            for (int i = 0; i < _sessions.Count; i++)
            {
                if (!Eq(_sessions[i].AppId, appId)) continue;
                _sessions[i] = _sessions[i] with { IsActive = isActive };
                changed.Add(_sessions[i]);
            }
        }
        foreach (var s in changed) RaiseSession(SessionEventKind.StateChanged, s);
    }

    public void SetAppPeak(string appId, float peak)
    {
        lock (_gate) _appPeaks[appId] = peak;
    }

    public void SetDevicePeak(string uid, float peak)
    {
        lock (_gate) _devicePeaks[uid] = peak;
    }

    public void SetSupportedSampleRates(string uid, params uint[] rates)
    {
        lock (_gate) _sampleRates[uid] = rates;
    }

    public void SimulateMediaKey(MediaKey key, bool isRepeat = false) => MediaKey?.Invoke(this, new MediaKeyEventArgs(key, isRepeat));

    public void SimulateLog(EngineLogLevel level, string message) => Log?.Invoke(this, new EngineLogEventArgs(level, message));

    /// <summary>Current OS default for a flow.</summary>
    public string? GetDefaultDeviceUid(DataFlow flow)
    {
        lock (_gate) return _devices.FirstOrDefault(d => d.Flow == flow && d.IsDefault)?.Uid;
    }

    /// <summary>A small realistic data set for design-time previews.</summary>
    public static FakeAudioEngine CreateSample()
    {
        var e = new FakeAudioEngine(EngineTier.FullDsp);
        e.SeedDevice(new AudioDeviceInfo
        {
            Uid = "{0.0.0.00000000}.{speakers}", Name = "Speakers (Realtek Audio)", Flow = DataFlow.Render,
            Transport = DeviceTransport.BuiltIn, FormFactor = DeviceFormFactor.Speakers, IsDefault = true, IsDefaultComms = true,
            VolumeTier = VolumeTier.Hardware, SampleRate = 48000, BitsPerSample = 24, Channels = 2, IsFloat = false,
        }, 0.62f);
        e.SeedDevice(new AudioDeviceInfo
        {
            Uid = "{0.0.0.00000000}.{headphones}", Name = "WH-1000XM5", Flow = DataFlow.Render,
            Transport = DeviceTransport.Bluetooth, FormFactor = DeviceFormFactor.Headphones, SupportsAutoEQ = true,
            VolumeTier = VolumeTier.Hardware, SampleRate = 48000, BitsPerSample = 16, Channels = 2,
        }, 0.45f);
        e.SeedDevice(new AudioDeviceInfo
        {
            Uid = "{0.0.0.00000000}.{monitor}", Name = "DELL U2723QE", Flow = DataFlow.Render,
            Transport = DeviceTransport.DisplayPort, FormFactor = DeviceFormFactor.DigitalDisplay,
            VolumeTier = VolumeTier.Ddc, SampleRate = 48000, BitsPerSample = 24, Channels = 2,
        }, 0.30f);
        e.SeedDevice(new AudioDeviceInfo
        {
            Uid = "{0.0.1.00000000}.{mic}", Name = "Microphone Array (Realtek)", Flow = DataFlow.Capture,
            Transport = DeviceTransport.BuiltIn, FormFactor = DeviceFormFactor.Microphone, IsDefault = true, IsDefaultComms = true,
            VolumeTier = VolumeTier.Hardware, SampleRate = 48000, BitsPerSample = 16, Channels = 2,
        }, 0.8f);
        e.SeedSession(new AudioSessionInfo { ProcessId = 1200, AppId = "spotify.exe", DisplayName = "Spotify", IsActive = true, DeviceUid = "{0.0.0.00000000}.{speakers}" });
        e.SeedSession(new AudioSessionInfo { ProcessId = 3400, AppId = "chrome.exe", DisplayName = "Google Chrome", IsActive = true, DeviceUid = "{0.0.0.00000000}.{speakers}" });
        e.SeedSession(new AudioSessionInfo { ProcessId = 5600, AppId = "discord.exe", DisplayName = "Discord", IsActive = false, DeviceUid = "{0.0.0.00000000}.{speakers}" });
        e.SetAppPeak("spotify.exe", 0.55f);
        e.SetAppPeak("chrome.exe", 0.2f);
        return e;
    }

    // ------------------------------------------------------------------ internals

    private void ApplyDefaultLocked(DataFlow flow, string uid)
    {
        for (int i = 0; i < _devices.Count; i++)
        {
            var d = _devices[i];
            if (d.Flow != flow) continue;
            bool isTarget = Eq(d.Uid, uid);
            _devices[i] = d with { IsDefault = isTarget, IsDefaultComms = isTarget };
        }
    }

    private AudioDeviceInfo? Find(string uid) => _devices.FirstOrDefault(d => Eq(d.Uid, uid));

    private int IndexOf(string uid) => _devices.FindIndex(d => Eq(d.Uid, uid));

    private void RaiseDevice(DeviceEventKind kind, AudioDeviceInfo device) => DeviceChanged?.Invoke(this, new DeviceChangedEventArgs(kind, device));

    private void RaiseSession(SessionEventKind kind, AudioSessionInfo session) => SessionChanged?.Invoke(this, new SessionChangedEventArgs(kind, session));

    private void Record(string call)
    {
        lock (_gate) Calls.Add(call);
    }

    private static bool Eq(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
