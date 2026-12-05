// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — Native Engine C-ABI contract.
// GPL-3.0. Port of ronitsingh10/FineTune.
//
// THIS FILE IS THE STABLE CONTRACT between FineTune.Engine.dll (C++20) and
// FineTune.App (C# .NET 8, P/Invoke in src/FineTune.App/Interop/EngineNative.cs).
// Rules:
//   * All strings are UTF-16 (wchar_t, LPCWSTR), NUL-terminated.
//   * Strings returned by the engine inside structs are valid only for the
//     duration of the callback / until the next call to the same getter.
//     Callers copy immediately.
//   * Every function returns FT_RESULT (0 = OK, negative = error, HRESULT-compatible
//     values may be returned as-is).
//   * Callbacks are invoked on ENGINE WORKER THREADS (never on RT audio threads).
//     The app must marshal to the UI dispatcher.
//   * Struct layouts are sequential, natural alignment; 64-bit only (x64 and ARM64
//     share the same LLP64 layout, so one managed mirror serves both).
#pragma once
#include <stdint.h>
#include <wchar.h>

#ifdef FINETUNE_ENGINE_EXPORTS
#define FT_API __declspec(dllexport)
#else
#define FT_API __declspec(dllimport)
#endif
#define FT_CALL __cdecl

#ifdef __cplusplus
extern "C" {
#endif

typedef int32_t FT_RESULT;
#define FT_OK                    0
#define FT_E_FAIL               -1
#define FT_E_INVALIDARG         -2
#define FT_E_NOT_INITIALIZED    -3
#define FT_E_NOT_FOUND          -4
#define FT_E_DRIVER_REQUIRED    -5   /* feature needs FineTune Virtual Sink (Tier A) */
#define FT_E_UNSUPPORTED        -6
#define FT_E_DEVICE_IN_USE      -7   /* exclusive / hog mode */

#define FT_ENGINE_ABI_VERSION    1
#define FT_EQ_BANDS             10
#define FT_AUTOEQ_MAX_FILTERS   10
#define FT_MAX_MULTI_DEVICES     8

/* ---------- Enums ---------- */
typedef enum FT_DataFlow { FT_FLOW_RENDER = 0, FT_FLOW_CAPTURE = 1 } FT_DataFlow;

typedef enum FT_EngineTier {
    FT_TIER_DRIVERLESS = 0,   /* Tier B: session volume / policy routing only */
    FT_TIER_FULL_DSP   = 1    /* Tier A: virtual sink present, process-loopback taps */
} FT_EngineTier;

typedef enum FT_Transport {
    FT_TRANSPORT_UNKNOWN = 0, FT_TRANSPORT_BUILTIN = 1, FT_TRANSPORT_USB = 2,
    FT_TRANSPORT_BLUETOOTH = 3, FT_TRANSPORT_HDMI = 4, FT_TRANSPORT_DISPLAYPORT = 5,
    FT_TRANSPORT_SPDIF = 6, FT_TRANSPORT_VIRTUAL = 7, FT_TRANSPORT_LINE = 8
} FT_Transport;

typedef enum FT_FormFactor {   /* mirrors EndpointFormFactor */
    FT_FF_REMOTE_NETWORK = 0, FT_FF_SPEAKERS = 1, FT_FF_LINELEVEL = 2, FT_FF_HEADPHONES = 3,
    FT_FF_MICROPHONE = 4, FT_FF_HEADSET = 5, FT_FF_HANDSET = 6, FT_FF_DIGITAL_PASSTHROUGH = 7,
    FT_FF_SPDIF = 8, FT_FF_DIGITAL_DISPLAY = 9, FT_FF_UNKNOWN = 10
} FT_FormFactor;

typedef enum FT_VolumeTier {
    FT_VOLTIER_HARDWARE = 0, FT_VOLTIER_DDC = 1, FT_VOLTIER_SOFTWARE = 2
} FT_VolumeTier;

typedef enum FT_DeviceEvent {
    FT_DEVEVT_ADDED = 0, FT_DEVEVT_REMOVED = 1, FT_DEVEVT_STATE_CHANGED = 2,
    FT_DEVEVT_DEFAULT_CHANGED = 3, FT_DEVEVT_PROPERTY_CHANGED = 4,
    FT_DEVEVT_FORMAT_CHANGED = 5,   /* PKEY_AudioEngine_DeviceFormat (A2DP<->HFP) */
    FT_DEVEVT_VOLUME_CHANGED = 6    /* IAudioEndpointVolumeCallback / DDC / software */
} FT_DeviceEvent;

typedef enum FT_SessionEvent {
    FT_SESSEVT_ADDED = 0, FT_SESSEVT_REMOVED = 1, FT_SESSEVT_VOLUME_CHANGED = 2,
    FT_SESSEVT_STATE_CHANGED = 3
} FT_SessionEvent;

typedef enum FT_MediaKey {
    FT_KEY_VOLUME_UP = 0, FT_KEY_VOLUME_DOWN = 1, FT_KEY_VOLUME_MUTE = 2
} FT_MediaKey;

typedef enum FT_RoutingMode { FT_ROUTE_SINGLE = 0, FT_ROUTE_MULTI = 1 } FT_RoutingMode;

typedef enum FT_AutoEQFilterType {
    FT_FILTER_PEAKING = 0, FT_FILTER_LOWSHELF = 1, FT_FILTER_HIGHSHELF = 2
} FT_AutoEQFilterType;

/* ---------- Structs ---------- */
typedef struct FT_DeviceInfo {
    const wchar_t* uid;            /* WASAPI endpoint ID */
    const wchar_t* name;           /* PKEY_Device_FriendlyName */
    const wchar_t* iconPath;       /* PKEY_DeviceClass_IconPath (may be NULL) */
    int32_t  flow;                 /* FT_DataFlow */
    int32_t  transport;            /* FT_Transport */
    int32_t  formFactor;           /* FT_FormFactor */
    int32_t  isDefault;            /* default eMultimedia endpoint */
    int32_t  isDefaultComms;       /* default eCommunications endpoint */
    int32_t  supportsAutoEQ;
    int32_t  volumeTier;           /* FT_VolumeTier (auto-detected, before user override) */
    uint32_t sampleRate;
    uint16_t bitsPerSample;
    uint16_t channels;
    int32_t  isFloat;
    int32_t  exclusiveInUse;       /* hog/exclusive mode detected */
} FT_DeviceInfo;

typedef struct FT_SessionInfo {
    uint32_t pid;                  /* root process of the grouped app */
    const wchar_t* appId;          /* normalized persistence id: lowercase exe name or AUMID */
    const wchar_t* displayName;
    const wchar_t* exePath;        /* for icon extraction (may be NULL) */
    const wchar_t* deviceUid;      /* endpoint the session currently renders to */
    float   volume;                /* ISimpleAudioVolume scalar 0..1 (session; NOT slider) */
    int32_t muted;
    int32_t isActive;              /* AudioSessionStateActive */
    int32_t isSystemSounds;
} FT_SessionInfo;

typedef struct FT_EQSettings {
    int32_t enabled;
    float   bandGainsDb[FT_EQ_BANDS];  /* clamped [-12, +12] */
} FT_EQSettings;

typedef struct FT_AutoEQFilter {
    int32_t type;                  /* FT_AutoEQFilterType */
    float   frequency;
    float   gainDb;
    float   q;
} FT_AutoEQFilter;

typedef struct FT_AutoEQProfile {
    int32_t enabled;
    int32_t preampEnabled;
    float   preampDb;              /* clamped [-30, +30] */
    float   optimizedSampleRate;   /* default 48000 */
    int32_t filterCount;           /* <= FT_AUTOEQ_MAX_FILTERS */
    FT_AutoEQFilter filters[FT_AUTOEQ_MAX_FILTERS];
} FT_AutoEQProfile;

/* Full per-app DSP + routing state pushed from the app (single source of truth = settings.json). */
typedef struct FT_AppState {
    const wchar_t* appId;
    float   sliderVolume;          /* 0..1 slider; engine applies x^2 itself */
    int32_t muted;
    float   boost;                 /* 1, 2, 3, 4 */
    int32_t routingMode;           /* FT_RoutingMode */
    int32_t followsDefault;        /* single mode: follow Windows default */
    const wchar_t* deviceUid;      /* single mode explicit device (NULL if follows default) */
    int32_t multiDeviceCount;
    const wchar_t* multiDeviceUids[FT_MAX_MULTI_DEVICES];
    FT_EQSettings eq;
} FT_AppState;

typedef struct FT_GlobalDspSettings {
    int32_t loudnessCompensationEnabled;
    int32_t loudnessEqualizationEnabled;
} FT_GlobalDspSettings;

/* ---------- Callbacks (engine worker threads) ---------- */
typedef void (FT_CALL *FT_DeviceCallback)(int32_t evt /*FT_DeviceEvent*/, const FT_DeviceInfo* device, void* user);
typedef void (FT_CALL *FT_SessionCallback)(int32_t evt /*FT_SessionEvent*/, const FT_SessionInfo* session, void* user);
/* While the hook is enabled the engine swallows VK_VOLUME_* (returns 1) and posts the key
   asynchronously to this callback; the hook procedure itself never blocks. */
typedef void (FT_CALL *FT_MediaKeyCallback)(int32_t key /*FT_MediaKey*/, int32_t isRepeat, void* user);
typedef void (FT_CALL *FT_LogCallback)(int32_t level /*0 dbg,1 info,2 warn,3 err*/, const wchar_t* msg, void* user);

typedef struct FT_EngineCallbacks {
    FT_DeviceCallback   onDevice;
    FT_SessionCallback  onSession;
    FT_MediaKeyCallback onMediaKey;
    FT_LogCallback      onLog;
    void* user;
} FT_EngineCallbacks;

/* ---------- Lifecycle ---------- */
FT_API int32_t   FT_CALL FT_GetAbiVersion(void);
/* journalPath: CrashGuard journal (e.g. %LOCALAPPDATA%\FineTune\active_tapped_pids.json).
   Initialize performs OrphanedTapCleanup BEFORE creating any taps. */
FT_API FT_RESULT FT_CALL FT_Initialize(const FT_EngineCallbacks* callbacks, const wchar_t* journalPath);
/* Synchronously restores every redirected app's persisted endpoint, then tears down. */
FT_API FT_RESULT FT_CALL FT_Shutdown(void);
FT_API int32_t   FT_CALL FT_GetEngineTier(void);              /* FT_EngineTier */
FT_API FT_RESULT FT_CALL FT_RunOrphanCleanup(void);           /* explicit re-run (watchdog / uninstaller) */

/* ---------- Devices ---------- */
/* Enumerate: invokes cb synchronously once per active device (excludes FineTune Audio Sink). */
FT_API FT_RESULT FT_CALL FT_EnumerateDevices(int32_t flow, FT_DeviceCallback cb, void* user);
FT_API FT_RESULT FT_CALL FT_SetDefaultDevice(const wchar_t* uid, int32_t flow); /* eConsole|eMultimedia|eCommunications */
FT_API FT_RESULT FT_CALL FT_GetDeviceVolume(const wchar_t* uid, float* volume01, int32_t* muted);
FT_API FT_RESULT FT_CALL FT_SetDeviceVolume(const wchar_t* uid, float volume01);  /* tier-aware: hw scalar / DDC 0..100 / sw */
FT_API FT_RESULT FT_CALL FT_SetDeviceMute(const wchar_t* uid, int32_t muted);
FT_API FT_RESULT FT_CALL FT_SetDeviceVolumeTierOverride(const wchar_t* uid, int32_t tier /* -1 = auto */);
FT_API int32_t   FT_CALL FT_GetEffectiveVolumeTier(const wchar_t* uid);
FT_API FT_RESULT FT_CALL FT_FlushDdc(void);                   /* flushSync() for pending DDC writes */
/* Supported sample rates: writes up to *count rates into rates[], updates *count. */
FT_API FT_RESULT FT_CALL FT_GetSupportedSampleRates(const wchar_t* uid, uint32_t* rates, int32_t* count);
FT_API FT_RESULT FT_CALL FT_SetDeviceSampleRate(const wchar_t* uid, uint32_t sampleRate);
FT_API FT_RESULT FT_CALL FT_SetDeviceAutoEQ(const wchar_t* uid, const FT_AutoEQProfile* profile /* NULL = none */);

/* ---------- Sessions / Apps ---------- */
FT_API FT_RESULT FT_CALL FT_EnumerateSessions(FT_SessionCallback cb, void* user);
FT_API FT_RESULT FT_CALL FT_SetAppState(const FT_AppState* state);   /* creates/updates tap or session control */
FT_API FT_RESULT FT_CALL FT_SetAppIgnored(const wchar_t* appId, int32_t ignored); /* tears down tap + restores routing */
FT_API FT_RESULT FT_CALL FT_GetAppPeak(const wchar_t* appId, float* peak01); /* smoothed VU peak (alpha 0.35) */
FT_API FT_RESULT FT_CALL FT_GetDevicePeak(const wchar_t* uid, float* peak01);
FT_API FT_RESULT FT_CALL FT_SetGlobalDspSettings(const FT_GlobalDspSettings* s);
FT_API FT_RESULT FT_CALL FT_SetSystemSoundsVolume(float volume01);   /* Alert Volume */
FT_API FT_RESULT FT_CALL FT_GetSystemSoundsVolume(float* volume01);

/* ---------- Media keys ---------- */
FT_API FT_RESULT FT_CALL FT_EnableMediaKeyHook(int32_t enabled);    /* WH_KEYBOARD_LL on dedicated thread */
FT_API int32_t   FT_CALL FT_IsMediaKeyHookActive(void);
FT_API FT_RESULT FT_CALL FT_PlayVolumeFeedback(float volume01);    /* throttled 0.15 s */

/* ---------- Driver ---------- */
FT_API int32_t   FT_CALL FT_IsVirtualSinkInstalled(void);

#ifdef __cplusplus
}
#endif
