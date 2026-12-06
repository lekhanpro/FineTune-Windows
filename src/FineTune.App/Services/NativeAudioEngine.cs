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
///  * Struct layouts are self-checked (EngineNative.CheckLayouts): Debug builds throw in the constructor, every build
///    refuses to initialize on a mismatch.
///  * When the DLL is missing / incompatible (FT_GetAbiVersion() != 2), Initialize returns NotInitialized, sets
///    <see cref="InitializationError"/> and every call is a safe no-op.
///  * ABI-2 members (Jam Room, recorder, spectrum, sleep fade) pin managed strings for the duration of each call and
///    never block; a missing ABI-2 export disables only those members (they return Unsupported / false / 0).
/// Events fire on ENGINE WORKER THREADS.
/// </summary>
public sealed unsafe class NativeAudioEngine : IAudioEngine
{
    private readonly object _gate = new();
    private GCHandle _self;
    private FT_EngineCallbacks* _callbacks;
    private bool _initialized;
    private bool _available = true;
    private volatile bool _v2Available = true;
    private bool _disposed;
    private string? _initializationError;
    /// <summary>beatsPerBar of the last FT_JamConfigure (JamStatus.BeatIndex = bar × beatsPerBar + beat).</summary>
    private volatile int _jamBeatsPerBar = 4;

    /// <summary>Base added to <see cref="JamStatus.BeatIndex"/> while the engine counts in (metronomeBar &lt; 0), so
    /// count-in beats stay non-negative (negative = metronome off) and never collide with regular beat indices.</summary>
    internal const int CountInBeatIndexBase = 1 << 24;

    public NativeAudioEngine()
    {
        // Debug builds: break + throw immediately on a managed/native struct layout mismatch.
        // Release builds re-check in Initialize and fail gracefully (InitializationError) instead of corrupting memory.
        EngineNative.DebugValidateLayouts();
    }

    public int AbiVersion => EngineNative.FT_ENGINE_ABI_VERSION;

    /// <summary>Human-readable reason the last <see cref="Initialize"/> failed (DLL missing, ABI mismatch, FT_Initialize
    /// error); null after a successful initialization.</summary>
    public string? InitializationError
    {
        get { lock (_gate) return _initializationError; }
    }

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

            var layoutErrors = EngineNative.CheckLayouts();
            if (layoutErrors.Count > 0)
            {
                _available = false;
                _initializationError = "FineTune's engine interop structs do not match the C-ABI layout of FineTuneEngine.h:" +
                                       Environment.NewLine + string.Join(Environment.NewLine, layoutErrors);
                RaiseLog(EngineLogLevel.Error, _initializationError);
                return EngineResult.NotInitialized;
            }

            int abi;
            try
            {
                abi = EngineNative.FT_GetAbiVersion();
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                _available = false;
                _initializationError = $"FineTune.Engine.dll could not be loaded: {ex.Message}";
                RaiseLog(EngineLogLevel.Error, _initializationError);
                return EngineResult.NotInitialized;
            }
            if (abi != EngineNative.FT_ENGINE_ABI_VERSION)
            {
                // Exact match required: this build marshals ABI-2 structs (Jam Room, recorder, spectrum, sleep fade)
                // and an older or newer engine would silently misread them.
                _available = false;
                _initializationError =
                    $"FineTune.Engine.dll reports C-ABI version {abi}, but this FineTune build requires version {EngineNative.FT_ENGINE_ABI_VERSION} " +
                    "(Jam Room, recorder, spectrum analyser, sleep timer). The engine DLL and FineTune.exe come from different builds; " +
                    "reinstall FineTune or rebuild FineTune.Engine from the same source revision.";
                RaiseLog(EngineLogLevel.Error, _initializationError);
                return EngineResult.NotInitialized;
            }
            _available = true;
            _v2Available = true;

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
                _initializationError = $"FT_Initialize failed: {ToResult(rc).Describe()}";
                RaiseLog(EngineLogLevel.Error, _initializationError);
                return ToResult(rc);
            }
            _initialized = true;
            _initializationError = null;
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

    // ------------------------------------------------------------------ ABI v2: Jam Room

    public EngineResult JamConfigure(JamEngineConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (!CanCallV2()) return V2Unavailable();

        FT_JamConfig native = ToNativeJamConfig(config);
        string? capture = NullIfBlank(config.InputDeviceUid);
        string? monitor = NullIfBlank(config.MonitorDeviceUid);
        string? backing = NullIfBlank(config.BackingAppId);
        int rc;
        try
        {
            // Pinned for the duration of the call only; the engine copies the strings before returning.
            fixed (char* pCapture = capture)
            fixed (char* pMonitor = monitor)
            fixed (char* pBacking = backing)
            {
                native.captureDeviceUid = (IntPtr)pCapture;
                native.monitorDeviceUid = (IntPtr)pMonitor;
                native.backingAppId = (IntPtr)pBacking;
                rc = EngineNative.FT_JamConfigure(&native);
            }
        }
        catch (Exception ex) when (IsLoadFailure(ex))
        {
            return OnV2LoadFailure(ex, nameof(EngineNative.FT_JamConfigure));
        }
        if (rc >= 0) _jamBeatsPerBar = native.beatsPerBar;
        return ToResult(rc);
    }

    public EngineResult JamStart()
    {
        if (!CanCallV2()) return V2Unavailable();
        try
        {
            return ToResult(EngineNative.FT_JamStart());
        }
        catch (Exception ex) when (IsLoadFailure(ex))
        {
            return OnV2LoadFailure(ex, nameof(EngineNative.FT_JamStart));
        }
    }

    public EngineResult JamStop()
    {
        if (!CanCallV2()) return V2Unavailable();
        try
        {
            return ToResult(EngineNative.FT_JamStop());
        }
        catch (Exception ex) when (IsLoadFailure(ex))
        {
            return OnV2LoadFailure(ex, nameof(EngineNative.FT_JamStop));
        }
    }

    public bool TryGetJamStatus(out JamStatus status)
    {
        status = JamStatus.Stopped;
        if (!CanCallV2()) return false;
        FT_JamStatus native = default;
        int rc;
        try
        {
            rc = EngineNative.FT_JamGetStatus(&native);
        }
        catch (Exception ex) when (IsLoadFailure(ex))
        {
            OnV2LoadFailure(ex, nameof(EngineNative.FT_JamGetStatus));
            return false;
        }
        if (rc < 0) return false;
        status = ToJamStatus(native, _jamBeatsPerBar);
        return true;
    }

    // ------------------------------------------------------------------ ABI v2: recorder

    public EngineResult StartRecording(RecordingRequest request, out int recordingId)
    {
        ArgumentNullException.ThrowIfNull(request);
        recordingId = 0;
        if (!CanCallV2()) return V2Unavailable();
        if (!Enum.IsDefined(request.Source)) return EngineResult.InvalidArg;

        bool isApp = request.Source == RecordingSource.App;
        string? appId = isApp ? NullIfBlank(request.AppId) : null;
        if (isApp && appId is null) return EngineResult.InvalidArg;
        string? filePath = NullIfBlank(request.FilePath);   // null = engine default name under Music\FineTune Jams

        var native = new FT_RecordingRequest
        {
            source = (int)request.Source,
            countInBars = isApp ? 0 : Math.Clamp(request.CountInBars, 0, EngineNative.JamMaxCountInBars),
        };
        int id = 0;
        int rc;
        try
        {
            fixed (char* pAppId = appId)
            fixed (char* pPath = filePath)
            {
                native.appId = (IntPtr)pAppId;
                native.filePath = (IntPtr)pPath;
                rc = EngineNative.FT_StartRecording(&native, &id);
            }
        }
        catch (Exception ex) when (IsLoadFailure(ex))
        {
            return OnV2LoadFailure(ex, nameof(EngineNative.FT_StartRecording));
        }
        if (rc < 0) return ToResult(rc);
        if (id <= 0)
        {
            RaiseLog(EngineLogLevel.Error, $"FT_StartRecording succeeded but returned invalid recording id {id}.");
            return EngineResult.Fail;
        }
        recordingId = id;
        return EngineResult.Ok;
    }

    public EngineResult StopRecording(int recordingId)
    {
        if (!CanCallV2()) return V2Unavailable();
        try
        {
            return ToResult(EngineNative.FT_StopRecording(recordingId));
        }
        catch (Exception ex) when (IsLoadFailure(ex))
        {
            return OnV2LoadFailure(ex, nameof(EngineNative.FT_StopRecording));
        }
    }

    public bool TryGetRecordingStatus(int recordingId, out RecordingStatus status)
    {
        status = default;
        if (!CanCallV2()) return false;
        FT_RecordingStatus native = default;
        int rc;
        try
        {
            rc = EngineNative.FT_GetRecordingStatus(recordingId, &native);
        }
        catch (Exception ex) when (IsLoadFailure(ex))
        {
            OnV2LoadFailure(ex, nameof(EngineNative.FT_GetRecordingStatus));
            return false;
        }
        if (rc < 0) return false;
        status = ToRecordingStatus(ref native);
        return true;
    }

    // ------------------------------------------------------------------ ABI v2: spectrum / sleep fade

    public int GetAppSpectrum(string appId, Span<float> bins)
    {
        if (string.IsNullOrEmpty(appId) || bins.IsEmpty) return 0;
        if (!CanCallV2()) return 0;
        int count = Math.Min(bins.Length, EngineNative.FT_SPECTRUM_MAX_BINS);
        int rc;
        try
        {
            fixed (char* pAppId = appId)
            fixed (float* pBins = bins)
            {
                rc = EngineNative.FT_GetAppSpectrum(pAppId, pBins, count);
            }
        }
        catch (Exception ex) when (IsLoadFailure(ex))
        {
            OnV2LoadFailure(ex, nameof(EngineNative.FT_GetAppSpectrum));
            return 0;
        }
        if (rc < 0) return 0;
        for (int i = 0; i < count; i++)
        {
            float v = bins[i];
            bins[i] = float.IsFinite(v) ? Math.Clamp(v, 0f, 1f) : 0f;
        }
        return count;
    }

    public EngineResult SetSleepFade(float gain01)
    {
        if (!CanCallV2()) return V2Unavailable();
        float gain = float.IsFinite(gain01) ? Math.Clamp(gain01, 0f, 1f) : 1f;   // NaN never silences everything
        try
        {
            return ToResult(EngineNative.FT_SetSleepFade(gain));
        }
        catch (Exception ex) when (IsLoadFailure(ex))
        {
            return OnV2LoadFailure(ex, nameof(EngineNative.FT_SetSleepFade));
        }
    }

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

    /// <summary>JamEngineConfig → FT_JamConfig (string pointers left NULL; the caller pins and fills them).
    /// Values are clamped to the ranges documented in FineTuneEngine.h; non-finite values fall back to defaults.</summary>
    internal static FT_JamConfig ToNativeJamConfig(JamEngineConfig c)
    {
        var n = new FT_JamConfig
        {
            inputChannelMode = Enum.IsDefined(c.InputChannel) ? (int)c.InputChannel : EngineNative.FT_JAM_INPUT_MONO_SUM,
            inputGainDb = Clamp(c.InputGainDb, -24f, 24f, 0f),
            gateEnabled = c.GateEnabled ? 1 : 0,
            gateThresholdDb = Clamp(c.GateThresholdDb, -80f, 0f, -50f),
            reverbEnabled = c.ReverbEnabled ? 1 : 0,
            reverbMix = Clamp(c.ReverbMix, 0f, 1f, 0f),
            reverbRoomSize = Clamp(c.ReverbRoomSize, 0f, 1f, 0.5f),
            reverbDamping = Clamp(c.ReverbDamping, 0f, 1f, 0.5f),
            monitorEnabled = c.MonitorEnabled ? 1 : 0,
            monitorLevel = Clamp(c.MonitorLevel, 0f, 1f, 0.8f),
            backingLevel = Clamp(c.BackingLevel, 0f, 1f, 0.7f),
            backingMuted = c.BackingMuted ? 1 : 0,
            duckEnabled = c.DuckEnabled ? 1 : 0,
            duckDepthDb = Clamp(c.DuckAmountDb, 0f, 18f, 6f),
            metronomeEnabled = c.MetronomeEnabled ? 1 : 0,
            metronomeBpm = Math.Clamp(c.Bpm, JamRoomSettings.MinBpm, JamRoomSettings.MaxBpm),
            beatsPerBar = Math.Clamp(c.BeatsPerBar, EngineNative.JamMinBeatsPerBar, EngineNative.JamMaxBeatsPerBar),
            beatUnit = c.BeatUnit == 8 ? 8 : 4,
            accentFirstBeat = c.AccentFirstBeat ? 1 : 0,
            metronomeLevel = Clamp(c.MetronomeLevel, 0f, 1f, 0.6f),
            tunerEnabled = c.TunerEnabled ? 1 : 0,
            tunerA4Hz = Clamp(c.TunerA4Hz, (float)JamRoomSettings.MinA4Hz, (float)JamRoomSettings.MaxA4Hz, (float)JamRoomSettings.DefaultA4Hz),
            reserved = 0,
        };
        n.eq.enabled = c.EqEnabled ? 1 : 0;
        var gains = EQSettings.NormalizeGains(c.EqGainsDb);
        for (int i = 0; i < EngineNative.FT_EQ_BANDS; i++) n.eq.bandGainsDb[i] = gains[i];
        return n;
    }

    /// <summary>FT_JamStatus → JamStatus. <paramref name="beatsPerBar"/> is the last configured value
    /// (BeatIndex = metronomeBar × beatsPerBar + metronomeBeat, -1 when the metronome is off). During a recording
    /// count-in the engine reports metronomeBar &lt; 0; those beats map to
    /// <see cref="CountInBeatIndexBase"/> + (metronomeBar + 4) × beatsPerBar + metronomeBeat so the index stays
    /// non-negative, changes every beat and differs from the first regular beat (0).</summary>
    internal static JamStatus ToJamStatus(in FT_JamStatus s, int beatsPerBar)
    {
        int bpb = Math.Clamp(beatsPerBar, EngineNative.JamMinBeatsPerBar, EngineNative.JamMaxBeatsPerBar);
        bool metronomeOn = s.metronomeBeat >= 0;
        int beatIndex = -1;
        if (metronomeOn)
        {
            int beat = Math.Min(s.metronomeBeat, EngineNative.JamMaxBeatsPerBar - 1);
            beatIndex = s.metronomeBar >= 0
                ? (int)Math.Min((long)s.metronomeBar * bpb + beat, int.MaxValue)
                : CountInBeatIndexBase + Math.Max(0, s.metronomeBar + EngineNative.JamMaxCountInBars) * bpb + beat;
        }
        int note = s.tunerMidiNote is >= 0 and <= 127 ? s.tunerMidiNote : -1;
        return new JamStatus
        {
            IsRunning = s.state == EngineNative.FT_JAM_RUNNING,
            HasFailed = s.state == EngineNative.FT_JAM_ERROR,
            SampleRate = (int)Math.Min(s.sampleRate, (uint)int.MaxValue),
            InputPeak = Clamp(s.inputPeak, 0f, 1f, 0f),
            OutputPeak = Clamp(s.outputPeak, 0f, 1f, 0f),
            BackingPeak = Clamp(s.backingPeak, 0f, 1f, 0f),
            DuckGainDb = float.IsFinite(s.duckGainDb) ? Math.Min(s.duckGainDb, 0f) : 0f,
            CaptureLatencyMs = NonNegative(s.captureLatencyMs),
            RenderLatencyMs = NonNegative(s.renderLatencyMs),
            LatencyMs = NonNegative(s.totalLatencyMs),
            IsLowLatency = s.lowLatency != 0,
            MetronomeBeat = metronomeOn ? s.metronomeBeat : -1,
            MetronomeBar = metronomeOn ? s.metronomeBar : 0,
            BeatIndex = beatIndex,
            CountInBeatsRemaining = Math.Max(0, s.countInBeatsRemaining),
            BackingActive = s.backingActive != 0,
            LastError = s.lastError,
            TunerHz = note >= 0 ? NonNegative(s.tunerHz) : 0f,
            TunerNote = note,
            TunerCents = note >= 0 ? Clamp(s.tunerCents, -50f, 50f, 0f) : 0f,
            TunerConfidence = note >= 0 ? Clamp(s.tunerConfidence, 0f, 1f, 0f) : 0f,
        };
    }

    /// <summary>FT_RecordingStatus → RecordingStatus (Error = lastError mapped; a non-zero non-negative code ⇒ Fail).</summary>
    internal static RecordingStatus ToRecordingStatus(ref FT_RecordingStatus s)
    {
        var state = s.state is >= EngineNative.FT_REC_STATE_COUNT_IN and <= EngineNative.FT_REC_STATE_FAILED
            ? (RecordingState)s.state
            : RecordingState.Failed;
        var source = s.source is >= EngineNative.FT_REC_SOURCE_JAM_INPUT and <= EngineNative.FT_REC_SOURCE_APP
            ? (RecordingSource)s.source
            : RecordingSource.App;
        long frames = s.framesWritten > long.MaxValue ? long.MaxValue : (long)s.framesWritten;
        int rate = (int)Math.Min(s.sampleRate, (uint)int.MaxValue);
        double seconds = double.IsFinite(s.elapsedSeconds) && s.elapsedSeconds >= 0
            ? s.elapsedSeconds
            : rate > 0 ? (double)frames / rate : 0;
        string path = s.GetFilePath();
        return new RecordingStatus
        {
            State = state,
            Source = source,
            SampleRate = rate,
            Channels = Math.Max(0, s.channels),
            FramesWritten = frames,
            Seconds = seconds,
            Peak = Clamp(s.peak, 0f, 1f, 0f),
            DroppedFrames = s.droppedFrames,
            Error = s.lastError == 0 ? EngineResult.Ok : s.lastError < 0 ? (EngineResult)s.lastError : EngineResult.Fail,
            FilePath = path.Length == 0 ? null : path,
        };
    }

    private static float Clamp(float v, float min, float max, float fallback) => float.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;

    private static float NonNegative(float v) => float.IsFinite(v) && v > 0f ? v : 0f;

    private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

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

    private bool CanCallV2() => CanCall(requireInit: true) && _v2Available;

    /// <summary>Result for an ABI-2 call that cannot be made: Unsupported when the DLL lacks the v2 exports,
    /// NotInitialized when the engine is not running.</summary>
    private EngineResult V2Unavailable() => CanCall(requireInit: true) && !_v2Available ? EngineResult.Unsupported : EngineResult.NotInitialized;

    private static bool IsLoadFailure(Exception ex) => ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException;

    private EngineResult OnV2LoadFailure(Exception ex, string function)
    {
        if (ex is EntryPointNotFoundException)
        {
            // A DLL that reported ABI 2 but lacks an ABI-2 export: keep the v1 surface working, disable the v2 features.
            bool first = _v2Available;
            _v2Available = false;
            if (first) RaiseLog(EngineLogLevel.Error, $"FineTune.Engine.dll is missing the ABI-2 export {function}; Jam Room, recorder, spectrum and sleep fade are disabled.");
            return EngineResult.Unsupported;
        }
        _available = false;
        RaiseLog(EngineLogLevel.Error, $"FineTune.Engine.dll unavailable: {ex.Message}");
        return EngineResult.NotInitialized;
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
