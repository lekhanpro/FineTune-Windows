// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "SystemSoundsSession.h"

#include <algorithm>
#include <cmath>

#include "../src/Guids.h"
#include "DeviceEnumerator.h"

namespace ft {
namespace wasapi {

HRESULT SystemSoundsSession::find(ComPtr<ISimpleAudioVolume>& out) {
    out.reset();
    IMMDeviceEnumerator* enumerator = devices_.raw();
    if (enumerator == nullptr) return E_UNEXPECTED;
    ComPtr<IMMDevice> device;
    HRESULT hr = enumerator->GetDefaultAudioEndpoint(eRender, eConsole, device.put());
    if (FAILED(hr) || !device) return FAILED(hr) ? hr : E_FAIL;
    ComPtr<IAudioSessionManager2> manager;
    hr = device->Activate(guids::IID_AudioSessionManager2, CLSCTX_ALL, nullptr, manager.putVoid());
    if (FAILED(hr) || !manager) return FAILED(hr) ? hr : E_FAIL;
    ComPtr<IAudioSessionEnumerator> sessions;
    hr = manager->GetSessionEnumerator(sessions.put());
    if (FAILED(hr) || !sessions) return FAILED(hr) ? hr : E_FAIL;
    int count = 0;
    sessions->GetCount(&count);
    for (int i = 0; i < count; ++i) {
        ComPtr<IAudioSessionControl> control;
        if (FAILED(sessions->GetSession(i, control.put())) || !control) continue;
        ComPtr<IAudioSessionControl2> control2;
        if (FAILED(control.as(guids::IID_AudioSessionControl2, control2)) || !control2) continue;
        if (control2->IsSystemSoundsSession() != S_OK) continue;
        return control2.as(guids::IID_SimpleAudioVolume, out);
    }
    return HRESULT_FROM_WIN32(ERROR_NOT_FOUND);
}

HRESULT SystemSoundsSession::getVolume(float* volume01) {
    if (volume01 == nullptr) return E_POINTER;
    ComPtr<ISimpleAudioVolume> volume;
    const HRESULT hr = find(volume);
    if (FAILED(hr)) return hr;
    return volume->GetMasterVolume(volume01);
}

HRESULT SystemSoundsSession::setVolume(float volume01, const GUID* eventContext) {
    if (!std::isfinite(volume01)) return E_INVALIDARG;
    volume01 = std::min(1.0f, std::max(0.0f, volume01));
    ComPtr<ISimpleAudioVolume> volume;
    const HRESULT hr = find(volume);
    if (FAILED(hr)) return hr;
    return volume->SetMasterVolume(volume01, eventContext);
}

}  // namespace wasapi
}  // namespace ft
