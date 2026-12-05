// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// Per-process default endpoint routing through the internal WinRT activation factory
// "Windows.Media.Internal.AudioPolicyConfig" (IAudioPolicyConfigFactory), the mechanism
// behind Settings > "App volume and device preferences". Design modeled on EarTrumpet
// (MIT): the interface IID changed in Windows 10 21H2 (build 21390+):
//   21H2+    {ab3d4648-e242-459f-b02f-541c70306324}
//   older    {2a59116d-6c4f-45e0-a74f-707e3fef9258}
// Both variants share the vtable layout declared below; the wrapper probes the IID that
// matches the running build first and falls back to the other one.
// Device ids are passed as HSTRINGs in device-interface form:
//   \\?\SWD#MMDEVAPI#{0.0.0.00000000}.{guid}#{e6327cad-dcec-4949-ae8a-991e976a79d2}  (render)
//   \\?\SWD#MMDEVAPI#{0.0.1.00000000}.{guid}#{2eef81be-33fa-4800-9670-1cd474972c3f}  (capture)
// combase entry points (RoGetActivationFactory, Windows*String) are resolved at run time.
#pragma once
#include <string>

#include "../src/Common.h"

namespace ft {
namespace wasapi {

using FtHString = void*;  // HSTRING

/// IInspectable-derived factory vtable. Methods prefixed `Reserved` are never called.
struct IFtAudioPolicyConfigFactory : public IUnknown {
    // IInspectable
    virtual HRESULT STDMETHODCALLTYPE GetIids(ULONG* count, IID** iids) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetRuntimeClassName(FtHString* name) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetTrustLevel(int* level) = 0;
    // IAudioPolicyConfigFactory
    virtual HRESULT STDMETHODCALLTYPE Reserved_add_CtxVolumeChange() = 0;
    virtual HRESULT STDMETHODCALLTYPE Reserved_remove_CtxVolumeChanged() = 0;
    virtual HRESULT STDMETHODCALLTYPE Reserved_add_RingerVibrateStateChanged() = 0;
    virtual HRESULT STDMETHODCALLTYPE Reserved_remove_RingerVibrateStateChange() = 0;
    virtual HRESULT STDMETHODCALLTYPE Reserved_SetVolumeGroupGainForId() = 0;
    virtual HRESULT STDMETHODCALLTYPE Reserved_GetVolumeGroupGainForId() = 0;
    virtual HRESULT STDMETHODCALLTYPE Reserved_GetActiveVolumeGroupForEndpointId() = 0;
    virtual HRESULT STDMETHODCALLTYPE Reserved_GetVolumeGroupsForEndpoint() = 0;
    virtual HRESULT STDMETHODCALLTYPE Reserved_GetCurrentVolumeContext() = 0;
    virtual HRESULT STDMETHODCALLTYPE Reserved_SetVolumeGroupMuteForId() = 0;
    virtual HRESULT STDMETHODCALLTYPE Reserved_GetVolumeGroupMuteForId() = 0;
    virtual HRESULT STDMETHODCALLTYPE Reserved_SetRingerVibrateState() = 0;
    virtual HRESULT STDMETHODCALLTYPE Reserved_GetRingerVibrateState() = 0;
    virtual HRESULT STDMETHODCALLTYPE Reserved_SetPreferredChatApplication() = 0;
    virtual HRESULT STDMETHODCALLTYPE Reserved_ResetPreferredChatApplication() = 0;
    virtual HRESULT STDMETHODCALLTYPE Reserved_GetPreferredChatApplication() = 0;
    virtual HRESULT STDMETHODCALLTYPE Reserved_GetCurrentChatApplications() = 0;
    virtual HRESULT STDMETHODCALLTYPE Reserved_add_ChatContextChanged() = 0;
    virtual HRESULT STDMETHODCALLTYPE Reserved_remove_ChatContextChanged() = 0;
    virtual HRESULT STDMETHODCALLTYPE SetPersistedDefaultAudioEndpoint(UINT processId, EDataFlow flow, ERole role,
                                                                       FtHString deviceId) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetPersistedDefaultAudioEndpoint(UINT processId, EDataFlow flow, ERole role,
                                                                       FtHString* deviceId) = 0;
    virtual HRESULT STDMETHODCALLTYPE ClearAllPersistedApplicationDefaultEndpoints() = 0;
};

class AudioPolicyConfig {
public:
    static constexpr uint32_t k21H2Build = 21390;

    HRESULT initialize();
    void shutdown() { factory_.reset(); }
    bool available() const { return static_cast<bool>(factory_); }

    /// Routes `pid` (and, through Windows' per-app persistence, its app identity) to the
    /// MMDevice endpoint `uid` for eConsole and eMultimedia. Empty uid clears the override.
    HRESULT setPersistedDefault(DWORD pid, EDataFlow flow, const std::wstring& uid);
    /// MMDevice id of the persisted override ("" when none).
    HRESULT getPersistedDefault(DWORD pid, EDataFlow flow, ERole role, std::wstring* uid);
    HRESULT clearAll();

    static std::wstring toPolicyId(const std::wstring& mmDeviceId, EDataFlow flow);
    static std::wstring fromPolicyId(const std::wstring& policyId);

private:
    ComPtr<IFtAudioPolicyConfigFactory> factory_;
};

}  // namespace wasapi
}  // namespace ft
