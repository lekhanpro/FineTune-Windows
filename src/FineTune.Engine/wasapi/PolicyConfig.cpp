// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "PolicyConfig.h"

#include "../src/Guids.h"
#include "../src/Log.h"

namespace ft {
namespace wasapi {

HRESULT PolicyConfig::initialize() {
    if (policy_) return S_OK;
    const HRESULT hr = CoCreateInstance(guids::CLSID_PolicyConfig, nullptr, CLSCTX_ALL, guids::IID_PolicyConfig,
                                        policy_.putVoid());
    if (FAILED(hr)) {
        FT_LOGW(L"IPolicyConfig unavailable: 0x%08lx (default switching disabled)", static_cast<unsigned long>(hr));
    }
    return hr;
}

HRESULT PolicyConfig::setDefaultEndpoint(const std::wstring& uid, ERole role) {
    if (!policy_) return E_NOINTERFACE;
    if (uid.empty()) return E_INVALIDARG;
    return policy_->SetDefaultEndpoint(uid.c_str(), role);
}

HRESULT PolicyConfig::setDefaultEndpointAllRoles(const std::wstring& uid) {
    HRESULT first = S_OK;
    const ERole roles[] = {eConsole, eMultimedia, eCommunications};
    for (ERole role : roles) {
        const HRESULT hr = setDefaultEndpoint(uid, role);
        if (FAILED(hr) && SUCCEEDED(first)) first = hr;
    }
    return first;
}

HRESULT PolicyConfig::setDeviceFormat(const std::wstring& uid, WAVEFORMATEX* endpointFormat, WAVEFORMATEX* mixFormat) {
    if (!policy_) return E_NOINTERFACE;
    if (uid.empty() || endpointFormat == nullptr) return E_INVALIDARG;
    return policy_->SetDeviceFormat(uid.c_str(), endpointFormat, mixFormat);
}

HRESULT PolicyConfig::getDeviceFormat(const std::wstring& uid, bool defaultFormat, WAVEFORMATEX** format) {
    if (!policy_) return E_NOINTERFACE;
    if (uid.empty() || format == nullptr) return E_INVALIDARG;
    return policy_->GetDeviceFormat(uid.c_str(), defaultFormat ? TRUE : FALSE, format);
}

}  // namespace wasapi
}  // namespace ft
