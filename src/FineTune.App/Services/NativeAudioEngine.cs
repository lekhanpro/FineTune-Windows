// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using FineTune.Interop;
using FineTune.Models;

namespace FineTune.Services;

/// <summary>
/// <see cref="IAudioEngine"/> over FineTune.Engine.dll (Interop/EngineNative.cs).
///  * Callbacks are static [UnmanagedCallersOnly] functions (stable function pointers — nothing for the GC to
///    collect or move); the instance is reached through a GCHandle passed as the native <c>user</c> pointer and kept
///    alive until FT_Shutdown returned. The FT_EngineCallbacks table itself lives in native memory.
///  * Engine strings are copied inside the callback (they are only valid during the call).
///  * Strings passed to the engine inside structs are HGlobal UTF-16 copies freed right after the call.
///  * Managed exceptions never cross into native code (callbacks catch everything and report via <see cref="Log"/>).
///  * When the DLL is missing / incompatible, Initialize returns NotInitialized and every call is a safe no-op.
/// Events fire on ENGINE WORKER THREADS.
/// </summary>
public sealed unsafe class NativeAudioEngine : IAudioEngine
{
    private readonly object _gate = new();
    private GCHandle _self;
    private FT_EngineCallbacks* _callbacks;
    private bool _initialized;
    private bool _available = true;
    private bool _disposed;

    public NativeAudioEngine()
    {
        EngineNative.ValidateLayouts();
    }

    public int AbiVersion => EngineNative.FT_ENGINE_ABI_VERSION;

    public bool IsInitialized
    {
        get { lock (_gate) return _initialized; }
    }

    /// <summary>False after Initialize failed because FineTune.Engine.dll could not be loaded.</summary>
    public bool IsEngineAvailable => _available;

    public EngineTier Tier => Guard(() => ToTier(EngineNative.FT_GetEngineTier()), EngineTier.Driverless);

    public bool IsVirtualSinkInstalled => Guard(() => EngineNative.FT_IsVirtualSinkInstalled() != 0, false, requireInit: false);

    public bool IsMediaKeyHookActive => Guard(() => EngineNative.FT_IsMediaKeyHookActive() != 0, false);

    public event EventHandler<DeviceChangedEventArgs>? DeviceChanged;
    public event EventHandler<SessionChangedEventArgs>? SessionChanged;
    public event EventHandler<MediaKeyEventArgs>? MediaKey;
    public event EventHandler<EngineLogEventArgs>? Log;

    // ------------------------------------------------------------------ lifecycle

    public EngineResult Initialize(string journalPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(journalPath);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_initialized) return EngineResult.Ok;

            int abi;
            try
            {
                abi = EngineNative.FT_GetAbiVersion();
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                _available = false;
                RaiseLog(EngineLogLevel.Error, $"FineTune.Engine.dll could not be loaded: {ex.Message}");
                return EngineResult.NotInitialized;
            }
            if (abi != EngineNative.FT_ENGINE_ABI_VERSION)
            {
                _available = false;
                RaiseLog(EngineLogLevel.Error, $"FineTune.Engine.dll ABI {abi} does not match the app (expected {EngineNative.FT_ENGINE_ABI_VERSION}).");
                return EngineResult.NotInitialized;
            }

            try
            {
                string? dir = Path.GetDirectoryName(Path.GetFullPath(journalPath));
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                RaiseLog(EngineLogLevel.Warning, $"CrashGuard journal folder unavailable: {ex.Message}");
            }

            _self = GCHandle.Alloc(this, GCHandleType.Normal);
            _callbacks = (FT_EngineCallbacks*)NativeMemory.AllocZeroed((nuint)sizeof(FT_EngineCallbacks));
            _callbacks->onDevice = &OnDeviceCallback;
            _callbacks->onSession = &OnSessionCallback;
            _callbacks->onMediaKey = &OnMediaKeyCallback;
            _callbacks->onLog = &OnLogCallback;
            _callbacks->user = (void*)GCHandle.ToIntPtr(_self);

            int rc = EngineNative.FT_Initialize(_callbacks, journalPath);
            if (rc < 0)
            {
                ReleaseCallbacks();
                RaiseLog(EngineLogLevel.Error, $"FT_Initialize failed: {ToResult(rc).Describe()}");
                return ToResult(rc);
            }
            _initialized = true;
            return ToResult(rc);
        }
    }

    public EngineResult Shutdown()
    {
        lock (_gate)
        {
            if (!_initialized) return EngineResult.Ok;
            int rc;
            try
            {
                rc = EngineNative.FT_Shutdown();
            }
            finally
            {
                _initialized = false;
                ReleaseCallbacks();
            }
            return ToResult(rc);
        }
    }

    public EngineResult RunOrphanCleanup() => Call(() => EngineNative.FT_RunOrphanCleanup(), requireInit: false);

    public void Dispose()
    {
        if (_disposed) return;
        Shutdown();
        _disposed = true;
    }

    // ------------------------------------------------------------------ devices

    public IReadOnlyList<AudioDeviceInfo> EnumerateDevices(DataFlow flow)
    {
        var list = new List<AudioDeviceInfo>();
        if (!CanCall(requireInit: true)) return list;
        var handle = GCHandle.Alloc(list);
        try
        {
            int rc = EngineNative.FT_EnumerateDevices((int)flow, &OnEnumerateDevice, (void*)GCHandle.ToIntPtr(handle));
            if (rc < 0) RaiseLog(EngineLogLevel.Warning, $"FT_EnumerateDevices failed: {ToResult(rc).Describe()}");
        }
        finally
        {
            handle.Free();
        }
        return list;
    }

    public EngineResult SetDefaultDevice(string uid, DataFlow flow)
        => Call(() => EngineNative.FT_SetDefaultDevice(uid, (int)flow));

    public bool TryGetDeviceVolume(string uid, out float volume01, out bool muted)
    {
        volume01 = 0;
        muted = false;
        if (!CanCall(requireInit: true)) return false;
        float v;
        int m;
        int rc = EngineNative.FT_GetDeviceVolume(uid, &v, &m);
        if (rc < 0) return false;
        volume01 = float.IsFinite(v) ? Math.Clamp(v, 0f, 1f) : 0f;
        muted = m != 0;
        return true;
    }

    public EngineResult SetDeviceVolume(string uid, float volume01)
        => Call(() => EngineNative.FT_SetDeviceVolume(uid, Math.Clamp(float.IsFinite(volume01) ? volume01 : 0f, 0f, 1f)));

    public EngineResult SetDeviceMute(string uid, bool muted)
        => Call(() => EngineNative.FT_SetDeviceMute(uid, muted ? 1 : 0));

    public EngineResult SetDeviceVolumeTierOverride(string uid, VolumeTier? tier)
        => Call(() => EngineNative.FT_SetDeviceVolumeTierOverride(uid, tier is null ? -1 : (int)tier.Value));

    public VolumeTier GetEffectiveVolumeTier(string uid)
        => Guard(() =>
        {
            int t = EngineNative.FT_GetEffectiveVolumeTier(uid);
            return t is >= 0 and <= 2 ? (VolumeTier)t : VolumeTier.Software;
        }, VolumeTier.Software);

    public EngineResult FlushDdc() => Call(() => EngineNative.FT_FlushDdc());

    public IReadOnlyList<uint> GetSupportedSampleRates(string uid)
    {
        if (!CanCall(requireInit: true)) return Array.Empty<uint>();
        uint* rates = stackalloc uint[EngineNative.MaxSampleRates];
        int count = EngineNative.MaxSampleRates;
        int rc = EngineNative.FT_GetSupportedSampleRates(uid, rates, &count);
        if (rc < 0 || count <= 0) return Array.Empty<uint>();
        count = Math.Min(count, EngineNative.MaxSampleRates);
        var result = new uint[count];
        for (int i = 0; i < count; i++) result[i] = rates[i];
        Array.Sort(result);
        return result;
    }

    public EngineResult SetDeviceSampleRate(string uid, uint sampleRate)
        => Call(() => EngineNative.FT_SetDeviceSampleRate(uid, sampleRate));

    public EngineResult SetDeviceAutoEQ(string uid, AutoEQProfile? profile, bool enabled, bool preampEnabled)
    {
        if (!CanCall(requireInit: true)) return EngineResult.NotInitialized;
        if (profile is null) return ToResult(EngineNative.FT_SetDeviceAutoEQ(uid, null));

        var native = new FT_AutoEQProfile
        {
            enabled = enabled ? 1 : 0,
            preampEnabled = preampEnabled ? 1 : 0,
            preampDb = (float)Math.Clamp(profile.PreampDb, -AutoEQProfile.MaxPreampDb, AutoEQProfile.MaxPreampDb),
            optimizedSampleRate = (float)(profile.OptimizedSampleRate > 0 ? profile.OptimizedSampleRate : AutoEQProfile.DefaultOptimizedSampleRate),
        };
        int n = 0;
        foreach (var f in profile.Filters)
        {
            if (n >= EngineNative.FT_AUTOEQ_MAX_FILTERS) break;
            if (!(f.Frequency > 0) || !(f.Q > 0) || Math.Abs(f.GainDb) > AutoEQProfile.MaxFilterGainDb) continue;
            native.filters[n++] = new FT_AutoEQFilter
            {
                type = (int)f.Type,
                frequency = (float)f.Frequency,
                gainDb = (float)f.GainDb,
                q = (float)f.Q,
            };
        }
        native.filterCount = n;
        return ToResult(EngineNative.FT_SetDeviceAutoEQ(uid, &native));
    }

    // ------------------------------------------------------------------ sessions / apps

    public IReadOnlyList<AudioSessionInfo> EnumerateSessions()
    {
        var list = new List<AudioSessionInfo>();
        if (!CanCall(requireInit: true)) return list;
        var handle = GCHandle.Alloc(list);
        try
        {
            int rc = EngineNative.FT_EnumerateSessions(&OnEnumerateSession, (void*)GCHandle.ToIntPtr(handle));
            if (rc < 0) RaiseLog(EngineLogLevel.Warning, $"FT_EnumerateSessions failed: {ToResult(rc).Describe()}");
        }
        finally
        {
            handle.Free();
        }
        return list;
    }

    public EngineResult SetAppState(AppAudioState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!CanCall(requireInit: true)) return EngineResult.NotInitialized;

        var allocations = new List<IntPtr>(2 + EngineNative.FT_MAX_MULTI_DEVICES);
        try
        {
            IntPtr Alloc(string? s)
            {
                if (s is null) return IntPtr.Zero;
                IntPtr p = Marshal.StringToHGlobalUni(s);
                allocations.Add(p);
                return p;
            }

            var native = new FT_AppState
            {
                appId = Alloc(state.AppId),
                sliderVolume = (float)VolumeMapping.Clamp01(state.SliderVolume),
                muted = state.Muted ? 1 : 0,
                boost = (float)state.Boost.Multiplier(),
                routingMode = (int)state.RoutingMode,
                followsDefault = state.FollowsDefault ? 1 : 0,
                deviceUid = state.FollowsDefault ? IntPtr.Zero : Alloc(state.DeviceUid),
            };
            int count = 0;
            if (state.RoutingMode == DeviceSelectionMode.Multi)
            {
                foreach (var uid in state.MultiDeviceUids)
                {
                    if (count >= EngineNative.FT_MAX_MULTI_DEVICES) break;
                    if (string.IsNullOrEmpty(uid)) continue;
                    native.multiDeviceUids[count++] = Alloc(uid);
                }
            }
            native.multiDeviceCount = count;

            var eq = state.EQ ?? EQSettings.Flat;
            native.eq.enabled = eq.IsEnabled ? 1 : 0;
            var gains = EQSettings.NormalizeGains(eq.BandGains);
            for (int i = 0; i < EngineNative.FT_EQ_BANDS; i++) native.eq.bandGainsDb[i] = gains[i];

            return ToResult(EngineNative.FT_SetAppState(&native));
        }
        finally
        {
            foreach (var p in allocations) Marshal.FreeHGlobal(p);
        }
    }

    public EngineResult SetAppIgnored(string appId, bool ignored)
        => Call(() => EngineNative.FT_SetAppIgnored(appId, ignored ? 1 : 0));

    public float GetAppPeak(string appId)
    {
        if (!CanCall(requireInit: true)) return 0f;
        float p;
        return EngineNative.FT_GetAppPeak(appId, &p) >= 0 && float.IsFinite(p) ? Math.Clamp(p, 0f, 1f) : 0f;
    }

    public float GetDevicePeak(string uid)
    {
        if (!CanCall(requireInit: true)) return 0f;
        float p;
        return EngineNative.FT_GetDevicePeak(uid, &p) >= 0 && float.IsFinite(p) ? Math.Clamp(p, 0f, 1f) : 0f;
    }

    public EngineResult SetGlobalDspSettings(bool loudnessCompensationEnabled, bool loudnessEqualizationEnabled)
    {
        if (!CanCall(requireInit: true)) return EngineResult.NotInitialized;
        var s = new FT_GlobalDspSettings
        {
            loudnessCompensationEnabled = loudnessCompensationEnabled ? 1 : 0,
            loudnessEqualizationEnabled = loudnessEqualizationEnabled ? 1 : 0,
        };
        return ToResult(EngineNative.FT_SetGlobalDspSettings(&s));
    }

    public EngineResult SetSystemSoundsVolume(float volume01)
        => Call(() => EngineNative.FT_SetSystemSoundsVolume(Math.Clamp(float.IsFinite(volume01) ? volume01 : 0f, 0f, 1f)));

    public float? GetSystemSoundsVolume()
    {
        if (!CanCall(requireInit: true)) return null;
        float v;
        return EngineNative.FT_GetSystemSoundsVolume(&v) >= 0 && float.IsFinite(v) ? Math.Clamp(v, 0f, 1f) : null;
    }

    // ------------------------------------------------------------------ media keys

    public EngineResult EnableMediaKeyHook(bool enabled)
        => Call(() => EngineNative.FT_EnableMediaKeyHook(enabled ? 1 : 0));

    public EngineResult PlayVolumeFeedback(float volume01)
        => Call(() => EngineNative.FT_PlayVolumeFeedback(Math.Clamp(float.IsFinite(volume01) ? volume01 : 0f, 0f, 1f)));

    // ------------------------------------------------------------------ callbacks (engine worker threads)

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnDeviceCallback(int evt, FT_DeviceInfo* device, void* user)
    {
        try
        {
            if (device is null || user is null) return;
            if (GCHandle.FromIntPtr((IntPtr)user).Target is not NativeAudioEngine self) return;
            var info = ToDeviceInfo(device);
            if (info is null) return;
            var kind = evt is >= 0 and <= 6 ? (DeviceEventKind)evt : DeviceEventKind.PropertyChanged;
            self.DeviceChanged?.Invoke(self, new DeviceChangedEventArgs(kind, info));
        }
        catch (Exception ex)
        {
            ReportCallbackException(user, ex);
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnSessionCallback(int evt, FT_SessionInfo* session, void* user)
    {
        try
        {
            if (session is null || user is null) return;
            if (GCHandle.FromIntPtr((IntPtr)user).Target is not NativeAudioEngine self) return;
            var info = ToSessionInfo(session);
            if (info is null) return;
            var kind = evt is >= 0 and <= 3 ? (SessionEventKind)evt : SessionEventKind.StateChanged;
            self.SessionChanged?.Invoke(self, new SessionChangedEventArgs(kind, info));
        }
        catch (Exception ex)
        {
            ReportCallbackException(user, ex);
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnMediaKeyCallback(int key, int isRepeat, void* user)
    {
        try
        {
            if (user is null || key is < 0 or > 2) return;
            if (GCHandle.FromIntPtr((IntPtr)user).Target is not NativeAudioEngine self) return;
            self.MediaKey?.Invoke(self, new MediaKeyEventArgs((MediaKey)key, isRepeat != 0));
        }
        catch (Exception ex)
        {
            ReportCallbackException(user, ex);
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnLogCallback(int level, char* message, void* user)
    {
        try
        {
            if (user is null) return;
            if (GCHandle.FromIntPtr((IntPtr)user).Target is not NativeAudioEngine self) return;
            string text = message is null ? string.Empty : new string(message);
            var lvl = level is >= 0 and <= 3 ? (EngineLogLevel)level : EngineLogLevel.Info;
            self.Log?.Invoke(self, new EngineLogEventArgs(lvl, text));
        }
        catch
        {
            // Never let an exception unwind into native code; logging failures are dropped.
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnEnumerateDevice(int evt, FT_DeviceInfo* device, void* user)
    {
        try
        {
            if (device is null || user is null) return;
            if (GCHandle.FromIntPtr((IntPtr)user).Target is not List<AudioDeviceInfo> list) return;
            var info = ToDeviceInfo(device);
            if (info is not null) list.Add(info);
        }
        catch
        {
            // Enumeration continues; a malformed entry is skipped.
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnEnumerateSession(int evt, FT_SessionInfo* session, void* user)
    {
        try
        {
            if (session is null || user is null) return;
            if (GCHandle.FromIntPtr((IntPtr)user).Target is not List<AudioSessionInfo> list) return;
            var info = ToSessionInfo(session);
            if (info is not null) list.Add(info);
        }
        catch
        {
            // Enumeration continues; a malformed entry is skipped.
        }
    }

    private static void ReportCallbackException(void* user, Exception ex)
    {
        try
        {
            if (user is not null && GCHandle.FromIntPtr((IntPtr)user).Target is NativeAudioEngine self)
            {
                self.Log?.Invoke(self, new EngineLogEventArgs(EngineLogLevel.Error, "Engine callback handler failed: " + ex));
            }
        }
        catch
        {
            // Swallow: must not unwind into native code.
        }
    }

    // ------------------------------------------------------------------ conversion

    internal static AudioDeviceInfo? ToDeviceInfo(FT_DeviceInfo* d)
    {
        string? uid = Str(d->uid);
        if (string.IsNullOrEmpty(uid)) return null;
        return new AudioDeviceInfo
        {
            Uid = uid,
            Name = Str(d->name) ?? string.Empty,
            IconPath = Str(d->iconPath),
            Flow = d->flow == 1 ? DataFlow.Capture : DataFlow.Render,
            Transport = d->transport is >= 0 and <= 8 ? (DeviceTransport)d->transport : DeviceTransport.Unknown,
            FormFactor = d->formFactor is >= 0 and <= 10 ? (DeviceFormFactor)d->formFactor : DeviceFormFactor.Unknown,
            IsDefault = d->isDefault != 0,
            IsDefaultComms = d->isDefaultComms != 0,
            SupportsAutoEQ = d->supportsAutoEQ != 0,
            VolumeTier = d->volumeTier is >= 0 and <= 2 ? (VolumeTier)d->volumeTier : VolumeTier.Software,
            SampleRate = d->sampleRate,
            BitsPerSample = d->bitsPerSample,
            Channels = d->channels,
            IsFloat = d->isFloat != 0,
            ExclusiveInUse = d->exclusiveInUse != 0,
        };
    }

    internal static AudioSessionInfo? ToSessionInfo(FT_SessionInfo* s)
    {
        string? appId = Str(s->appId);
        if (string.IsNullOrEmpty(appId)) return null;
        return new AudioSessionInfo
        {
            ProcessId = s->pid,
            AppId = AppIdentity.Normalize(appId),
            DisplayName = Str(s->displayName) ?? string.Empty,
            ExePath = Str(s->exePath),
            DeviceUid = Str(s->deviceUid),
            Volume = float.IsFinite(s->volume) ? Math.Clamp(s->volume, 0f, 1f) : 1f,
            Muted = s->muted != 0,
            IsActive = s->isActive != 0,
            IsSystemSounds = s->isSystemSounds != 0,
        };
    }

    private static string? Str(IntPtr p) => p == IntPtr.Zero ? null : Marshal.PtrToStringUni(p);

    private static EngineTier ToTier(int t) => t == 1 ? EngineTier.FullDsp : EngineTier.Driverless;

    private static EngineResult ToResult(int rc) => rc >= 0 ? EngineResult.Ok : (EngineResult)rc;

    // ------------------------------------------------------------------ guards

    private bool CanCall(bool requireInit)
    {
        if (_disposed || !_available) return false;
        return !requireInit || _initialized;
    }

    private EngineResult Call(Func<int> call, bool requireInit = true)
    {
        if (!CanCall(requireInit)) return EngineResult.NotInitialized;
        try
        {
            return ToResult(call());
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _available = false;
            RaiseLog(EngineLogLevel.Error, $"FineTune.Engine.dll unavailable: {ex.Message}");
            return EngineResult.NotInitialized;
        }
    }

    private T Guard<T>(Func<T> call, T fallback, bool requireInit = true)
    {
        if (!CanCall(requireInit)) return fallback;
        try
        {
            return call();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _available = false;
            RaiseLog(EngineLogLevel.Error, $"FineTune.Engine.dll unavailable: {ex.Message}");
            return fallback;
        }
    }

    private void ReleaseCallbacks()
    {
        if (_callbacks is not null)
        {
            NativeMemory.Free(_callbacks);
            _callbacks = null;
        }
        if (_self.IsAllocated) _self.Free();
    }

    private void RaiseLog(EngineLogLevel level, string message) => Log?.Invoke(this, new EngineLogEventArgs(level, message));
}
