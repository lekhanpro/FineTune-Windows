// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// Undocumented-but-stable IPolicyConfig (Windows 7 .. 11), CLSID_PolicyConfigClient
// {870af99c-171d-4f9e-af0d-e63df40c2bc9}, IID {f8679f50-850a-41cf-9c72-430f290290c8}.
// Used for system default endpoint switching (all roles) and device format changes.
// The vtable is declared locally (same layout as the interface in the Windows audio
// control panel); only SetDefaultEndpoint / Get+SetDeviceFormat / ResetDeviceFormat are
// called.
#pragma once
#include <string>

#include "../src/Common.h"

namespace ft {
namespace wasapi {

struct FtDeviceShareMode {
    int mode;
};

struct IFtPolicyConfig : public IUnknown {
    virtual HRESULT STDMETHODCALLTYPE GetMixFormat(PCWSTR deviceId, WAVEFORMATEX** format) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetDeviceFormat(PCWSTR deviceId, INT defaultFormat, WAVEFORMATEX** format) = 0;
    virtual HRESULT STDMETHODCALLTYPE ResetDeviceFormat(PCWSTR deviceId) = 0;
    virtual HRESULT STDMETHODCALLTYPE SetDeviceFormat(PCWSTR deviceId, WAVEFORMATEX* endpointFormat,
                                                      WAVEFORMATEX* mixFormat) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetProcessingPeriod(PCWSTR deviceId, INT defaultPeriod, PINT64 defaultHns,
                                                          PINT64 minimumHns) = 0;
    virtual HRESULT STDMETHODCALLTYPE SetProcessingPeriod(PCWSTR deviceId, PINT64 periodHns) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetShareMode(PCWSTR deviceId, FtDeviceShareMode* mode) = 0;
    virtual HRESULT STDMETHODCALLTYPE SetShareMode(PCWSTR deviceId, FtDeviceShareMode* mode) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetPropertyValue(PCWSTR deviceId, INT fxStore, const PROPERTYKEY& key,
                                                       PROPVARIANT* value) = 0;
    virtual HRESULT STDMETHODCALLTYPE SetPropertyValue(PCWSTR deviceId, INT fxStore, const PROPERTYKEY& key,
                                                       PROPVARIANT* value) = 0;
    virtual HRESULT STDMETHODCALLTYPE SetDefaultEndpoint(PCWSTR deviceId, ERole role) = 0;
    virtual HRESULT STDMETHODCALLTYPE SetEndpointVisibility(PCWSTR deviceId, INT visible) = 0;
};

class PolicyConfig {
public:
    HRESULT initialize();
    void shutdown() { policy_.reset(); }
    bool available() const { return static_cast<bool>(policy_); }

    HRESULT setDefaultEndpoint(const std::wstring& uid, ERole role);
    /// eConsole + eMultimedia + eCommunications. Returns the first failure (all attempted).
    HRESULT setDefaultEndpointAllRoles(const std::wstring& uid);
    HRESULT setDeviceFormat(const std::wstring& uid, WAVEFORMATEX* endpointFormat, WAVEFORMATEX* mixFormat);
    /// CoTaskMem-allocated result (caller frees with CoTaskMemFree).
    HRESULT getDeviceFormat(const std::wstring& uid, bool defaultFormat, WAVEFORMATEX** format);

private:
    ComPtr<IFtPolicyConfig> policy_;
};

}  // namespace wasapi
}  // namespace ft
