// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace FineTune.Interop;

// Exact managed mirrors of src/FineTune.Engine/include/FineTuneEngine.h (FT_ENGINE_ABI_VERSION 1).
// All structs are blittable, LayoutKind.Sequential with natural alignment (identical on x64 and arm64).
// Strings inside structs are native UTF-16 pointers (IntPtr) owned by whoever allocated them:
//   * engine → app (callbacks): valid only during the callback, copy with Marshal.PtrToStringUni.
//   * app → engine (FT_AppState): allocated by NativeAudioEngine (Marshal.StringToHGlobalUni) and freed after the call.
// Sizes (bytes, 64-bit): FT_DeviceInfo 72, FT_SessionInfo 56, FT_EQSettings 44, FT_AutoEQFilter 16,
// FT_AutoEQProfile 180, FT_AppState 160, FT_GlobalDspSettings 8, FT_EngineCallbacks 40 (verified by EngineNative.ValidateLayouts).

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

    public const int FT_ENGINE_ABI_VERSION = 1;
    public const int FT_EQ_BANDS = 10;
    public const int FT_AUTOEQ_MAX_FILTERS = 10;
    public const int FT_MAX_MULTI_DEVICES = 8;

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

    /// <summary>Verifies the managed struct sizes match the native 64-bit layout. Throws on mismatch.</summary>
    public static void ValidateLayouts()
    {
        Check<FT_DeviceInfo>(72);
        Check<FT_SessionInfo>(56);
        Check<FT_EQSettings>(44);
        Check<FT_AutoEQFilter>(16);
        Check<FT_AutoEQProfile>(180);
        Check<FT_AppState>(160);
        Check<FT_GlobalDspSettings>(8);
        Check<FT_EngineCallbacks>(40);

        static void Check<T>(int expected) where T : unmanaged
        {
            int actual = sizeof(T);
            if (actual != expected)
            {
                throw new InvalidOperationException($"ABI layout mismatch: sizeof({typeof(T).Name}) = {actual}, expected {expected}.");
            }
        }
    }
}
