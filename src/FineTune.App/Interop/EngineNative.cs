// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace FineTune.Interop;

// Exact managed mirrors of src/FineTune.Engine/include/FineTuneEngine.h (FT_ENGINE_ABI_VERSION 2).
// All structs are blittable, LayoutKind.Sequential with natural alignment (identical on x64 and arm64).
// Strings inside structs are native UTF-16 pointers (IntPtr) owned by whoever allocated them:
//   * engine → app (callbacks): valid only during the callback, copy with Marshal.PtrToStringUni.
//   * app → engine (FT_AppState): allocated by NativeAudioEngine (Marshal.StringToHGlobalUni) and freed after the call.
//   * app → engine (FT_JamConfig, FT_RecordingRequest): pinned managed strings (`fixed`) for the duration of the call;
//     the engine copies them before returning.
//   * engine → app inline (FT_RecordingStatus.filePath): fixed wchar_t[260], NUL-terminated, read bounded.
// Sizes (bytes, 64-bit): FT_DeviceInfo 72, FT_SessionInfo 56, FT_EQSettings 44, FT_AutoEQFilter 16,
// FT_AutoEQProfile 180, FT_AppState 160, FT_GlobalDspSettings 8, FT_EngineCallbacks 40,
// ABI 2: FT_JamConfig 160, FT_JamStatus 80, FT_RecordingRequest 24, FT_RecordingStatus 568
// (sizes and field offsets verified by EngineNative.ValidateLayouts / CheckLayouts).

[StructLayout(LayoutKind.Sequential)]
public struct FT_DeviceInfo
{
    public IntPtr uid;            // const wchar_t*
    public IntPtr name;           // const wchar_t*
    public IntPtr iconPath;       // const wchar_t* (may be NULL)
    public int flow;              // FT_DataFlow
    public int transport;         // FT_Transport
    public int formFactor;        // FT_FormFactor
    public int isDefault;
    public int isDefaultComms;
    public int supportsAutoEQ;
    public int volumeTier;        // FT_VolumeTier
    public uint sampleRate;
    public ushort bitsPerSample;
    public ushort channels;
    public int isFloat;
    public int exclusiveInUse;
}

[StructLayout(LayoutKind.Sequential)]
public struct FT_SessionInfo
{
    public uint pid;
    public IntPtr appId;          // const wchar_t*
    public IntPtr displayName;    // const wchar_t*
    public IntPtr exePath;        // const wchar_t* (may be NULL)
    public IntPtr deviceUid;      // const wchar_t*
    public float volume;
    public int muted;
    public int isActive;
    public int isSystemSounds;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct FT_EQSettings
{
    public int enabled;
    public fixed float bandGainsDb[EngineNative.FT_EQ_BANDS];
}

[StructLayout(LayoutKind.Sequential)]
public struct FT_AutoEQFilter
{
    public int type;              // FT_AutoEQFilterType
    public float frequency;
    public float gainDb;
    public float q;
}

/// <summary>FT_AutoEQFilter[FT_AUTOEQ_MAX_FILTERS].</summary>
[InlineArray(EngineNative.FT_AUTOEQ_MAX_FILTERS)]
public struct FT_AutoEQFilterArray
{
    private FT_AutoEQFilter _element0;
}

[StructLayout(LayoutKind.Sequential)]
public struct FT_AutoEQProfile
{
    public int enabled;
    public int preampEnabled;
    public float preampDb;            // clamped [-30, +30]
    public float optimizedSampleRate; // default 48000
    public int filterCount;           // <= FT_AUTOEQ_MAX_FILTERS
    public FT_AutoEQFilterArray filters;
}

/// <summary>const wchar_t* multiDeviceUids[FT_MAX_MULTI_DEVICES].</summary>
[InlineArray(EngineNative.FT_MAX_MULTI_DEVICES)]
public struct FT_DeviceUidArray
{
    private IntPtr _element0;
}

[StructLayout(LayoutKind.Sequential)]
public struct FT_AppState
{
    public IntPtr appId;              // const wchar_t*
    public float sliderVolume;        // 0..1 slider; engine applies x^2
    public int muted;
    public float boost;               // 1, 2, 3, 4
    public int routingMode;           // FT_RoutingMode
    public int followsDefault;
    public IntPtr deviceUid;          // const wchar_t* (NULL if follows default)
    public int multiDeviceCount;
    public FT_DeviceUidArray multiDeviceUids;
    public FT_EQSettings eq;
}

[StructLayout(LayoutKind.Sequential)]
public struct FT_GlobalDspSettings
{
    public int loudnessCompensationEnabled;
    public int loudnessEqualizationEnabled;
}

/// <summary>Callback table. Function pointers are [UnmanagedCallersOnly] static methods (no delegate lifetime issues).</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct FT_EngineCallbacks
{
    /// <summary>void (__cdecl*)(int32_t evt, const FT_DeviceInfo*, void* user)</summary>
    public delegate* unmanaged[Cdecl]<int, FT_DeviceInfo*, void*, void> onDevice;
    /// <summary>void (__cdecl*)(int32_t evt, const FT_SessionInfo*, void* user)</summary>
    public delegate* unmanaged[Cdecl]<int, FT_SessionInfo*, void*, void> onSession;
    /// <summary>void (__cdecl*)(int32_t key, int32_t isRepeat, void* user)</summary>
    public delegate* unmanaged[Cdecl]<int, int, void*, void> onMediaKey;
    /// <summary>void (__cdecl*)(int32_t level, const wchar_t* msg, void* user)</summary>
    public delegate* unmanaged[Cdecl]<int, char*, void*, void> onLog;
    public void* user;
}

// =====================================================================================
// ABI version 2 structs (byte offsets for the 64-bit layout, as documented in the header).
// =====================================================================================

/// <summary>Complete Jam Room configuration (FT_JamConfig, 160 bytes). Out-of-range values are clamped by the engine.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct FT_JamConfig
{
    public IntPtr captureDeviceUid;   //   0 const wchar_t*, NULL/"" = default capture endpoint
    public IntPtr monitorDeviceUid;   //   8 const wchar_t*, NULL/"" = default render endpoint
    public IntPtr backingAppId;       //  16 const wchar_t*, NULL/"" = no backing track
    public int inputChannelMode;      //  24 FT_JamChannelMode
    public float inputGainDb;         //  28 [-24, +24]
    public int gateEnabled;           //  32
    public float gateThresholdDb;     //  36 [-80, 0] dBFS
    public FT_EQSettings eq;          //  40 (44 bytes, ends at 84)
    public int reverbEnabled;         //  84
    public float reverbMix;           //  88 0..1
    public float reverbRoomSize;      //  92 0..1
    public float reverbDamping;       //  96 0..1
    public int monitorEnabled;        // 100
    public float monitorLevel;        // 104 0..1 linear
    public float backingLevel;        // 108 0..1 linear
    public int backingMuted;          // 112
    public int duckEnabled;           // 116
    public float duckDepthDb;         // 120 [0, 18]
    public int metronomeEnabled;      // 124
    public float metronomeBpm;        // 128 [30, 300]
    public int beatsPerBar;           // 132 [1, 12]
    public int beatUnit;              // 136 4 or 8
    public int accentFirstBeat;       // 140
    public float metronomeLevel;      // 144 0..1 linear
    public int tunerEnabled;          // 148
    public float tunerA4Hz;           // 152 [415, 466]
    public int reserved;              // 156 must be 0
}

/// <summary>Jam Room status (FT_JamStatus, 80 bytes), polled by the UI.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct FT_JamStatus
{
    public int state;                 //   0 FT_JamState
    public uint sampleRate;           //   4 0 when stopped
    public float inputPeak;           //   8 0..1
    public float outputPeak;          //  12 0..1
    public float backingPeak;         //  16 0..1
    public float duckGainDb;          //  20 <= 0
    public float captureLatencyMs;    //  24
    public float renderLatencyMs;     //  28
    public float totalLatencyMs;      //  32
    public int lowLatency;            //  36
    public int metronomeBeat;         //  40 -1 = metronome off
    public int metronomeBar;          //  44 < 0 during count-in
    public int countInBeatsRemaining; //  48
    public float tunerHz;             //  52 0 = no pitch
    public int tunerMidiNote;         //  56 -1 = none
    public float tunerCents;          //  60 [-50, +50]
    public float tunerConfidence;     //  64 0..1
    public int backingActive;         //  68
    public int lastError;             //  72 HRESULT (0 = none)
    public int reserved;              //  76
}

/// <summary>Recording request (FT_RecordingRequest, 24 bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct FT_RecordingRequest
{
    public int source;                //   0 FT_RecordingSource
    public int countInBars;           //   4 jam sources [0, 4]
    public IntPtr appId;              //   8 const wchar_t* (FT_REC_SOURCE_APP)
    public IntPtr filePath;           //  16 const wchar_t*, NULL/"" = engine default name
}

/// <summary>Recording status (FT_RecordingStatus, 568 bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct FT_RecordingStatus
{
    public int state;                 //   0 FT_RecordingState
    public int source;                //   4 FT_RecordingSource
    public uint sampleRate;           //   8
    public int channels;              //  12
    public ulong framesWritten;       //  16
    public double elapsedSeconds;     //  24
    public float peak;                //  32 0..1
    public uint droppedFrames;        //  36
    public int lastError;             //  40
    public int reserved;              //  44
    public fixed char filePath[EngineNative.FT_RECORDING_PATH_CHARS]; // 48 wchar_t[260], NUL-terminated

    /// <summary>Copies <see cref="filePath"/> up to the first NUL (never reads past 260 chars).</summary>
    public string GetFilePath()
    {
        fixed (char* p = filePath)
        {
            var span = new ReadOnlySpan<char>(p, EngineNative.FT_RECORDING_PATH_CHARS);
            int len = span.IndexOf('\0');
            return new string(len < 0 ? span : span[..len]);
        }
    }
}

/// <summary>P/Invoke declarations for every exported FT_* function of FineTune.Engine.dll.</summary>
public static unsafe partial class EngineNative
{
    public const string DllName = "FineTune.Engine.dll";

    // FT_RESULT codes
    public const int FT_OK = 0;
    public const int FT_E_FAIL = -1;
    public const int FT_E_INVALIDARG = -2;
    public const int FT_E_NOT_INITIALIZED = -3;
    public const int FT_E_NOT_FOUND = -4;
    public const int FT_E_DRIVER_REQUIRED = -5;
    public const int FT_E_UNSUPPORTED = -6;
    public const int FT_E_DEVICE_IN_USE = -7;

    public const int FT_ENGINE_ABI_VERSION = 2;
    public const int FT_EQ_BANDS = 10;
    public const int FT_AUTOEQ_MAX_FILTERS = 10;
    public const int FT_MAX_MULTI_DEVICES = 8;

    // ---------- ABI 2 constants ----------
    public const int FT_JAM_BACKING_NONE = 0;

    // FT_JamChannelMode
    public const int FT_JAM_INPUT_MONO_LEFT = 0;
    public const int FT_JAM_INPUT_MONO_RIGHT = 1;
    public const int FT_JAM_INPUT_STEREO = 2;
    public const int FT_JAM_INPUT_MONO_SUM = 3;

    // FT_JamState
    public const int FT_JAM_STOPPED = 0;
    public const int FT_JAM_RUNNING = 1;
    public const int FT_JAM_ERROR = 2;

    public const int FT_RECORDING_PATH_CHARS = 260;

    // FT_RecordingSource
    public const int FT_REC_SOURCE_JAM_INPUT = 0;
    public const int FT_REC_SOURCE_JAM_BACKING = 1;
    public const int FT_REC_SOURCE_JAM_MIX = 2;
    public const int FT_REC_SOURCE_APP = 3;

    // FT_RecordingState
    public const int FT_REC_STATE_COUNT_IN = 0;
    public const int FT_REC_STATE_RECORDING = 1;
    public const int FT_REC_STATE_STOPPED = 2;
    public const int FT_REC_STATE_FAILED = 3;

    public const int FT_SPECTRUM_BINS = 48;
    public const int FT_SPECTRUM_MAX_BINS = 256;

    // Documented ranges (FineTuneEngine.h comments); the engine clamps too, the app clamps first.
    public const int JamMaxCountInBars = 4;
    public const int JamMinBeatsPerBar = 1;
    public const int JamMaxBeatsPerBar = 12;

    /// <summary>Upper bound for FT_GetSupportedSampleRates buffers (spec lists 6 standard rates).</summary>
    public const int MaxSampleRates = 32;

    // ---------- Lifecycle ----------
    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_GetAbiVersion();

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf16)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_Initialize(FT_EngineCallbacks* callbacks, string journalPath);

    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_Shutdown();

    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_GetEngineTier();

    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_RunOrphanCleanup();

    // ---------- Devices ----------
    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_EnumerateDevices(int flow, delegate* unmanaged[Cdecl]<int, FT_DeviceInfo*, void*, void> cb, void* user);

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf16)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_SetDefaultDevice(string uid, int flow);

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf16)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_GetDeviceVolume(string uid, float* volume01, int* muted);

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf16)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_SetDeviceVolume(string uid, float volume01);

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf16)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_SetDeviceMute(string uid, int muted);

    /// <summary>tier: FT_VolumeTier or -1 = automatic.</summary>
    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf16)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_SetDeviceVolumeTierOverride(string uid, int tier);

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf16)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_GetEffectiveVolumeTier(string uid);

    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_FlushDdc();

    /// <summary>In: *count = capacity of rates[]. Out: *count = number written.</summary>
    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf16)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_GetSupportedSampleRates(string uid, uint* rates, int* count);

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf16)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_SetDeviceSampleRate(string uid, uint sampleRate);

    /// <summary>profile NULL = no correction.</summary>
    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf16)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_SetDeviceAutoEQ(string uid, FT_AutoEQProfile* profile);

    // ---------- Sessions / Apps ----------
    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_EnumerateSessions(delegate* unmanaged[Cdecl]<int, FT_SessionInfo*, void*, void> cb, void* user);

    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_SetAppState(FT_AppState* state);

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf16)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_SetAppIgnored(string appId, int ignored);

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf16)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_GetAppPeak(string appId, float* peak01);

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf16)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_GetDevicePeak(string uid, float* peak01);

    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_SetGlobalDspSettings(FT_GlobalDspSettings* settings);

    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_SetSystemSoundsVolume(float volume01);

    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_GetSystemSoundsVolume(float* volume01);

    // ---------- Media keys ----------
    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_EnableMediaKeyHook(int enabled);

    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_IsMediaKeyHookActive();

    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_PlayVolumeFeedback(float volume01);

    // ---------- Driver ----------
    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_IsVirtualSinkInstalled();

    // ---------- ABI 2: Jam Room ----------
    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_JamConfigure(FT_JamConfig* config);

    /// <summary>FT_E_INVALIDARG if no capture device; HRESULT on stream failure.</summary>
    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_JamStart();

    /// <summary>Also stops jam-source recordings.</summary>
    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_JamStop();

    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_JamGetStatus(FT_JamStatus* status);

    // ---------- ABI 2: Recorder ----------
    /// <summary>*recordingId receives a positive id on success.</summary>
    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_StartRecording(FT_RecordingRequest* request, int* recordingId);

    /// <summary>Finalizes the WAV synchronously.</summary>
    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_StopRecording(int recordingId);

    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_GetRecordingStatus(int recordingId, FT_RecordingStatus* status);

    // ---------- ABI 2: Spectrum / sleep fade ----------
    /// <summary>binCount 1..FT_SPECTRUM_MAX_BINS; bins 0..1 (dBFS mapped from [-90, 0]). FT_E_NOT_FOUND = no such session.</summary>
    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_GetAppSpectrum(char* appId, float* bins, int binCount);

    /// <summary>Global post-DSP multiplier (1 = off, 0 = silent).</summary>
    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static partial int FT_SetSleepFade(float gain01);

    /// <summary>True when FineTune.Engine.dll can be loaded from the app directory / search path.</summary>
    public static bool IsEngineAvailable()
    {
        try
        {
            if (NativeLibrary.TryLoad(DllName, typeof(EngineNative).Assembly, DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.AssemblyDirectory, out IntPtr handle))
            {
                bool ok = NativeLibrary.TryGetExport(handle, nameof(FT_GetAbiVersion), out _);
                return ok;
            }
        }
        catch (Exception ex) when (ex is BadImageFormatException or DllNotFoundException)
        {
            return false;
        }
        return false;
    }

    /// <summary>Verifies the managed struct sizes and field offsets match the native 64-bit layout
    /// (the values documented in FineTuneEngine.h and static_asserted in Exports.cpp). Throws on mismatch.</summary>
    public static void ValidateLayouts()
    {
        var errors = CheckLayouts();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException("FineTune.Engine ABI layout mismatch:" + Environment.NewLine + string.Join(Environment.NewLine, errors));
        }
    }

    /// <summary>Debug-build startup self-check: runs <see cref="CheckLayouts"/>, writes the result to the debugger
    /// output and (debugger break +) throws on a mismatch. Calls are compiled out of Release builds.</summary>
    [Conditional("DEBUG")]
    public static void DebugValidateLayouts()
    {
        var errors = CheckLayouts();
        if (errors.Count == 0)
        {
            Debug.WriteLine($"FineTune.Engine ABI {FT_ENGINE_ABI_VERSION} struct layouts OK.");
            return;
        }
        string message = "FineTune.Engine ABI layout mismatch:" + Environment.NewLine + string.Join(Environment.NewLine, errors);
        Debug.WriteLine(message);
        if (Debugger.IsAttached) Debugger.Break();
        throw new InvalidOperationException(message);
    }

    /// <summary>
    /// Compares every mirrored struct with the documented native layout: <c>sizeof(T)</c> (the bytes actually passed
    /// through the blittable P/Invokes), <c>Marshal.SizeOf</c> and <c>Marshal.OffsetOf</c> for each field. Structs that
    /// contain [InlineArray] fields (unsupported by the classic marshaller) are checked with pointer arithmetic.
    /// Returns an empty list when everything matches.
    /// </summary>
    public static IReadOnlyList<string> CheckLayouts()
    {
        var errors = new List<string>();
        if (IntPtr.Size != 8)
        {
            errors.Add($"Process is {IntPtr.Size * 8}-bit; the engine ABI is defined for 64-bit (x64 / ARM64) only.");
            return errors;
        }

        // ---- ABI 1 ----
        Size<FT_DeviceInfo>(errors, 72, viaMarshal: true);
        Offsets<FT_DeviceInfo>(errors,
            ("uid", 0), ("name", 8), ("iconPath", 16), ("flow", 24), ("transport", 28), ("formFactor", 32),
            ("isDefault", 36), ("isDefaultComms", 40), ("supportsAutoEQ", 44), ("volumeTier", 48), ("sampleRate", 52),
            ("bitsPerSample", 56), ("channels", 58), ("isFloat", 60), ("exclusiveInUse", 64));

        Size<FT_SessionInfo>(errors, 56, viaMarshal: true);
        Offsets<FT_SessionInfo>(errors,
            ("pid", 0), ("appId", 8), ("displayName", 16), ("exePath", 24), ("deviceUid", 32), ("volume", 40),
            ("muted", 44), ("isActive", 48), ("isSystemSounds", 52));

        Size<FT_EQSettings>(errors, 44, viaMarshal: true);
        Offsets<FT_EQSettings>(errors, ("enabled", 0), ("bandGainsDb", 4));

        Size<FT_AutoEQFilter>(errors, 16, viaMarshal: true);
        Offsets<FT_AutoEQFilter>(errors, ("type", 0), ("frequency", 4), ("gainDb", 8), ("q", 12));

        Size<FT_AutoEQProfile>(errors, 180, viaMarshal: false);
        {
            FT_AutoEQProfile p = default;
            byte* b = (byte*)&p;
            Raw(errors, nameof(FT_AutoEQProfile), "enabled", (byte*)&p.enabled - b, 0);
            Raw(errors, nameof(FT_AutoEQProfile), "preampEnabled", (byte*)&p.preampEnabled - b, 4);
            Raw(errors, nameof(FT_AutoEQProfile), "preampDb", (byte*)&p.preampDb - b, 8);
            Raw(errors, nameof(FT_AutoEQProfile), "optimizedSampleRate", (byte*)&p.optimizedSampleRate - b, 12);
            Raw(errors, nameof(FT_AutoEQProfile), "filterCount", (byte*)&p.filterCount - b, 16);
            Raw(errors, nameof(FT_AutoEQProfile), "filters", (byte*)&p.filters - b, 20);
            Raw(errors, nameof(FT_AutoEQProfile), "filters[9]", (byte*)&p.filters[FT_AUTOEQ_MAX_FILTERS - 1] - b, 20 + 16 * 9);
        }

        Size<FT_AppState>(errors, 160, viaMarshal: false);
        {
            FT_AppState s = default;
            byte* b = (byte*)&s;
            Raw(errors, nameof(FT_AppState), "appId", (byte*)&s.appId - b, 0);
            Raw(errors, nameof(FT_AppState), "sliderVolume", (byte*)&s.sliderVolume - b, 8);
            Raw(errors, nameof(FT_AppState), "muted", (byte*)&s.muted - b, 12);
            Raw(errors, nameof(FT_AppState), "boost", (byte*)&s.boost - b, 16);
            Raw(errors, nameof(FT_AppState), "routingMode", (byte*)&s.routingMode - b, 20);
            Raw(errors, nameof(FT_AppState), "followsDefault", (byte*)&s.followsDefault - b, 24);
            Raw(errors, nameof(FT_AppState), "deviceUid", (byte*)&s.deviceUid - b, 32);
            Raw(errors, nameof(FT_AppState), "multiDeviceCount", (byte*)&s.multiDeviceCount - b, 40);
            Raw(errors, nameof(FT_AppState), "multiDeviceUids", (byte*)&s.multiDeviceUids - b, 48);
            Raw(errors, nameof(FT_AppState), "multiDeviceUids[7]", (byte*)&s.multiDeviceUids[FT_MAX_MULTI_DEVICES - 1] - b, 48 + 8 * 7);
            Raw(errors, nameof(FT_AppState), "eq", (byte*)&s.eq - b, 112);
        }

        Size<FT_GlobalDspSettings>(errors, 8, viaMarshal: true);
        Offsets<FT_GlobalDspSettings>(errors, ("loudnessCompensationEnabled", 0), ("loudnessEqualizationEnabled", 4));

        Size<FT_EngineCallbacks>(errors, 40, viaMarshal: false);
        {
            FT_EngineCallbacks c = default;
            byte* b = (byte*)&c;
            Raw(errors, nameof(FT_EngineCallbacks), "onDevice", (byte*)&c.onDevice - b, 0);
            Raw(errors, nameof(FT_EngineCallbacks), "onSession", (byte*)&c.onSession - b, 8);
            Raw(errors, nameof(FT_EngineCallbacks), "onMediaKey", (byte*)&c.onMediaKey - b, 16);
            Raw(errors, nameof(FT_EngineCallbacks), "onLog", (byte*)&c.onLog - b, 24);
            Raw(errors, nameof(FT_EngineCallbacks), "user", (byte*)&c.user - b, 32);
        }

        // ---- ABI 2 ----
        Size<FT_JamConfig>(errors, 160, viaMarshal: true);
        Offsets<FT_JamConfig>(errors,
            ("captureDeviceUid", 0), ("monitorDeviceUid", 8), ("backingAppId", 16), ("inputChannelMode", 24),
            ("inputGainDb", 28), ("gateEnabled", 32), ("gateThresholdDb", 36), ("eq", 40), ("reverbEnabled", 84),
            ("reverbMix", 88), ("reverbRoomSize", 92), ("reverbDamping", 96), ("monitorEnabled", 100),
            ("monitorLevel", 104), ("backingLevel", 108), ("backingMuted", 112), ("duckEnabled", 116),
            ("duckDepthDb", 120), ("metronomeEnabled", 124), ("metronomeBpm", 128), ("beatsPerBar", 132),
            ("beatUnit", 136), ("accentFirstBeat", 140), ("metronomeLevel", 144), ("tunerEnabled", 148),
            ("tunerA4Hz", 152), ("reserved", 156));

        Size<FT_JamStatus>(errors, 80, viaMarshal: true);
        Offsets<FT_JamStatus>(errors,
            ("state", 0), ("sampleRate", 4), ("inputPeak", 8), ("outputPeak", 12), ("backingPeak", 16),
            ("duckGainDb", 20), ("captureLatencyMs", 24), ("renderLatencyMs", 28), ("totalLatencyMs", 32),
            ("lowLatency", 36), ("metronomeBeat", 40), ("metronomeBar", 44), ("countInBeatsRemaining", 48),
            ("tunerHz", 52), ("tunerMidiNote", 56), ("tunerCents", 60), ("tunerConfidence", 64),
            ("backingActive", 68), ("lastError", 72), ("reserved", 76));

        Size<FT_RecordingRequest>(errors, 24, viaMarshal: true);
        Offsets<FT_RecordingRequest>(errors, ("source", 0), ("countInBars", 4), ("appId", 8), ("filePath", 16));

        Size<FT_RecordingStatus>(errors, 568, viaMarshal: true);
        Offsets<FT_RecordingStatus>(errors,
            ("state", 0), ("source", 4), ("sampleRate", 8), ("channels", 12), ("framesWritten", 16),
            ("elapsedSeconds", 24), ("peak", 32), ("droppedFrames", 36), ("lastError", 40), ("reserved", 44),
            ("filePath", 48));
        {
            // The inline wchar_t buffer must be 2-byte chars, 260 of them, starting at 48.
            FT_RecordingStatus r = default;
            byte* b = (byte*)&r;
            Raw(errors, nameof(FT_RecordingStatus), "filePath (pointer)", (byte*)r.filePath - b, 48);
            Raw(errors, nameof(FT_RecordingStatus), "filePath[259]", (byte*)&r.filePath[FT_RECORDING_PATH_CHARS - 1] - b, 48 + 2 * (FT_RECORDING_PATH_CHARS - 1));
        }

        return errors;

        static void Size<T>(List<string> errors, int expected, bool viaMarshal) where T : unmanaged
        {
            int actual = sizeof(T);
            if (actual != expected) errors.Add($"sizeof({typeof(T).Name}) = {actual}, expected {expected}.");
            if (viaMarshal)
            {
                int marshalled = Marshal.SizeOf<T>();
                if (marshalled != expected) errors.Add($"Marshal.SizeOf<{typeof(T).Name}>() = {marshalled}, expected {expected}.");
            }
        }

        static void Offsets<T>(List<string> errors, params (string Field, int Offset)[] fields) where T : unmanaged
        {
            foreach (var (field, expected) in fields)
            {
                int actual;
                try
                {
                    actual = Marshal.OffsetOf<T>(field).ToInt32();
                }
                catch (ArgumentException)
                {
                    errors.Add($"{typeof(T).Name}.{field} is missing from the managed mirror.");
                    continue;
                }
                if (actual != expected) errors.Add($"offsetof({typeof(T).Name}, {field}) = {actual}, expected {expected}.");
            }
        }

        static void Raw(List<string> errors, string type, string field, long actual, int expected)
        {
            if (actual != expected) errors.Add($"offsetof({type}, {field}) = {actual}, expected {expected}.");
        }
    }
}
