// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// C-ABI surface (include/FineTuneEngine.h). Every export forwards to the process-wide
// Engine singleton and converts any escaping C++ exception into an FT_RESULT, so no
// exception ever crosses the DLL boundary into the managed caller.
#include <future>
#include <new>
#include <stdexcept>

#include "../include/FineTuneEngine.h"
#include "Engine.h"

namespace {

template <typename F>
FT_RESULT guarded(F&& fn) noexcept {
    try {
        return fn();
    } catch (const std::bad_alloc&) {
        return static_cast<FT_RESULT>(E_OUTOFMEMORY);
    } catch (const std::future_error&) {
        return FT_E_NOT_INITIALIZED;  // worker stopped while the call was queued
    } catch (const std::runtime_error&) {
        return FT_E_NOT_INITIALIZED;
    } catch (...) {
        return FT_E_FAIL;
    }
}

ft::Engine& engine() { return ft::Engine::instance(); }

}  // namespace

extern "C" {

FT_API int32_t FT_CALL FT_GetAbiVersion(void) { return FT_ENGINE_ABI_VERSION; }

FT_API FT_RESULT FT_CALL FT_Initialize(const FT_EngineCallbacks* callbacks, const wchar_t* journalPath) {
    return guarded([&]() { return engine().initialize(callbacks, journalPath); });
}

FT_API FT_RESULT FT_CALL FT_Shutdown(void) {
    return guarded([&]() { return engine().shutdown(); });
}

FT_API int32_t FT_CALL FT_GetEngineTier(void) {
    return guarded([&]() -> FT_RESULT { return engine().tier(); });
}

FT_API FT_RESULT FT_CALL FT_RunOrphanCleanup(void) {
    return guarded([&]() { return engine().runOrphanCleanup(); });
}

FT_API FT_RESULT FT_CALL FT_EnumerateDevices(int32_t flow, FT_DeviceCallback cb, void* user) {
    return guarded([&]() { return engine().enumerateDevices(flow, cb, user); });
}

FT_API FT_RESULT FT_CALL FT_SetDefaultDevice(const wchar_t* uid, int32_t flow) {
    return guarded([&]() { return engine().setDefaultDevice(uid, flow); });
}

FT_API FT_RESULT FT_CALL FT_GetDeviceVolume(const wchar_t* uid, float* volume01, int32_t* muted) {
    return guarded([&]() { return engine().getDeviceVolume(uid, volume01, muted); });
}

FT_API FT_RESULT FT_CALL FT_SetDeviceVolume(const wchar_t* uid, float volume01) {
    return guarded([&]() { return engine().setDeviceVolume(uid, volume01); });
}

FT_API FT_RESULT FT_CALL FT_SetDeviceMute(const wchar_t* uid, int32_t muted) {
    return guarded([&]() { return engine().setDeviceMute(uid, muted); });
}

FT_API FT_RESULT FT_CALL FT_SetDeviceVolumeTierOverride(const wchar_t* uid, int32_t tier) {
    return guarded([&]() { return engine().setDeviceVolumeTierOverride(uid, tier); });
}

FT_API int32_t FT_CALL FT_GetEffectiveVolumeTier(const wchar_t* uid) {
    return guarded([&]() -> FT_RESULT { return engine().getEffectiveVolumeTier(uid); });
}

FT_API FT_RESULT FT_CALL FT_FlushDdc(void) {
    return guarded([&]() { return engine().flushDdc(); });
}

FT_API FT_RESULT FT_CALL FT_GetSupportedSampleRates(const wchar_t* uid, uint32_t* rates, int32_t* count) {
    return guarded([&]() { return engine().getSupportedSampleRates(uid, rates, count); });
}

FT_API FT_RESULT FT_CALL FT_SetDeviceSampleRate(const wchar_t* uid, uint32_t sampleRate) {
    return guarded([&]() { return engine().setDeviceSampleRate(uid, sampleRate); });
}

FT_API FT_RESULT FT_CALL FT_SetDeviceAutoEQ(const wchar_t* uid, const FT_AutoEQProfile* profile) {
    return guarded([&]() { return engine().setDeviceAutoEQ(uid, profile); });
}

FT_API FT_RESULT FT_CALL FT_EnumerateSessions(FT_SessionCallback cb, void* user) {
    return guarded([&]() { return engine().enumerateSessions(cb, user); });
}

FT_API FT_RESULT FT_CALL FT_SetAppState(const FT_AppState* state) {
    return guarded([&]() { return engine().setAppState(state); });
}

FT_API FT_RESULT FT_CALL FT_SetAppIgnored(const wchar_t* appId, int32_t ignored) {
    return guarded([&]() { return engine().setAppIgnored(appId, ignored); });
}

FT_API FT_RESULT FT_CALL FT_GetAppPeak(const wchar_t* appId, float* peak01) {
    return guarded([&]() { return engine().getAppPeak(appId, peak01); });
}

FT_API FT_RESULT FT_CALL FT_GetDevicePeak(const wchar_t* uid, float* peak01) {
    return guarded([&]() { return engine().getDevicePeak(uid, peak01); });
}

FT_API FT_RESULT FT_CALL FT_SetGlobalDspSettings(const FT_GlobalDspSettings* s) {
    return guarded([&]() { return engine().setGlobalDspSettings(s); });
}

FT_API FT_RESULT FT_CALL FT_SetSystemSoundsVolume(float volume01) {
    return guarded([&]() { return engine().setSystemSoundsVolume(volume01); });
}

FT_API FT_RESULT FT_CALL FT_GetSystemSoundsVolume(float* volume01) {
    return guarded([&]() { return engine().getSystemSoundsVolume(volume01); });
}

FT_API FT_RESULT FT_CALL FT_EnableMediaKeyHook(int32_t enabled) {
    return guarded([&]() { return engine().enableMediaKeyHook(enabled); });
}

FT_API int32_t FT_CALL FT_IsMediaKeyHookActive(void) {
    return guarded([&]() -> FT_RESULT { return engine().isMediaKeyHookActive(); });
}

FT_API FT_RESULT FT_CALL FT_PlayVolumeFeedback(float volume01) {
    return guarded([&]() { return engine().playVolumeFeedback(volume01); });
}

FT_API int32_t FT_CALL FT_IsVirtualSinkInstalled(void) {
    const FT_RESULT r = guarded([&]() -> FT_RESULT { return engine().isVirtualSinkInstalled(); });
    return r > 0 ? 1 : 0;
}

}  // extern "C"
