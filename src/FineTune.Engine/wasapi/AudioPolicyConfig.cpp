// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "AudioPolicyConfig.h"

#include "../src/Guids.h"
#include "../src/Log.h"

namespace ft {
namespace wasapi {

namespace {

const wchar_t kMmDevApiPrefix[] = L"\\\\?\\SWD#MMDEVAPI#";
const wchar_t kRenderInterfaceSuffix[] = L"#{e6327cad-dcec-4949-ae8a-991e976a79d2}";
const wchar_t kCaptureInterfaceSuffix[] = L"#{2eef81be-33fa-4800-9670-1cd474972c3f}";
const wchar_t kActivatableClass[] = L"Windows.Media.Internal.AudioPolicyConfig";

struct Combase {
    typedef HRESULT(WINAPI* RoGetActivationFactoryFn)(FtHString, REFIID, void**);
    typedef HRESULT(WINAPI* WindowsCreateStringFn)(PCWSTR, UINT32, FtHString*);
    typedef HRESULT(WINAPI* WindowsDeleteStringFn)(FtHString);
    typedef PCWSTR(WINAPI* WindowsGetStringRawBufferFn)(FtHString, UINT32*);

    RoGetActivationFactoryFn getFactory = nullptr;
    WindowsCreateStringFn createString = nullptr;
    WindowsDeleteStringFn deleteString = nullptr;
    WindowsGetStringRawBufferFn rawBuffer = nullptr;

    bool ok() const { return getFactory && createString && deleteString && rawBuffer; }

    static const Combase& get() {
        static const Combase instance = []() {
            Combase c;
            HMODULE m = LoadLibraryExW(L"combase.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
            if (m == nullptr) return c;
            c.getFactory = reinterpret_cast<RoGetActivationFactoryFn>(
                reinterpret_cast<void*>(GetProcAddress(m, "RoGetActivationFactory")));
            c.createString = reinterpret_cast<WindowsCreateStringFn>(
                reinterpret_cast<void*>(GetProcAddress(m, "WindowsCreateString")));
            c.deleteString = reinterpret_cast<WindowsDeleteStringFn>(
                reinterpret_cast<void*>(GetProcAddress(m, "WindowsDeleteString")));
            c.rawBuffer = reinterpret_cast<WindowsGetStringRawBufferFn>(
                reinterpret_cast<void*>(GetProcAddress(m, "WindowsGetStringRawBuffer")));
            return c;
        }();
        return instance;
    }
};

/// Owns an HSTRING.
class HStr {
public:
    HStr() = default;
    explicit HStr(const std::wstring& s) {
        const Combase& c = Combase::get();
        if (c.ok() && !s.empty()) c.createString(s.c_str(), static_cast<UINT32>(s.size()), &h_);
    }
    ~HStr() { reset(); }
    HStr(const HStr&) = delete;
    HStr& operator=(const HStr&) = delete;
    void reset() {
        if (h_ != nullptr) Combase::get().deleteString(h_);
        h_ = nullptr;
    }
    FtHString get() const { return h_; }
    FtHString detach() {
        FtHString h = h_;
        h_ = nullptr;
        return h;
    }
    void attach(FtHString h) {
        reset();
        h_ = h;
    }
    FtHString* put() {
        reset();
        return &h_;
    }
    std::wstring str() const {
        if (h_ == nullptr) return std::wstring();
        UINT32 len = 0;
        PCWSTR p = Combase::get().rawBuffer(h_, &len);
        return p != nullptr ? std::wstring(p, len) : std::wstring();
    }

private:
    FtHString h_ = nullptr;
};

}  // namespace

HRESULT AudioPolicyConfig::initialize() {
    if (factory_) return S_OK;
    const Combase& c = Combase::get();
    if (!c.ok()) return E_NOTIMPL;
    HStr className{std::wstring(kActivatableClass)};
    if (className.get() == nullptr) return E_OUTOFMEMORY;

    const bool modern = windowsBuildNumber() >= k21H2Build;
    const GUID* order[2] = {modern ? &guids::IID_AudioPolicyConfigFactory21H2 : &guids::IID_AudioPolicyConfigFactoryDownlevel,
                            modern ? &guids::IID_AudioPolicyConfigFactoryDownlevel : &guids::IID_AudioPolicyConfigFactory21H2};
    HRESULT hr = E_NOINTERFACE;
    for (const GUID* iid : order) {
        hr = c.getFactory(className.get(), *iid, factory_.putVoid());
        if (SUCCEEDED(hr) && factory_) {
            FT_LOGI(L"AudioPolicyConfig factory acquired (%ls variant, build %u)",
                    iid == &guids::IID_AudioPolicyConfigFactory21H2 ? L"21H2+" : L"downlevel", windowsBuildNumber());
            return S_OK;
        }
        factory_.reset();
    }
    FT_LOGW(L"AudioPolicyConfig factory unavailable: 0x%08lx (per-app routing disabled)", static_cast<unsigned long>(hr));
    return hr;
}

std::wstring AudioPolicyConfig::toPolicyId(const std::wstring& mmDeviceId, EDataFlow flow) {
    if (mmDeviceId.empty()) return std::wstring();
    return std::wstring(kMmDevApiPrefix) + mmDeviceId + (flow == eCapture ? kCaptureInterfaceSuffix : kRenderInterfaceSuffix);
}

std::wstring AudioPolicyConfig::fromPolicyId(const std::wstring& policyId) {
    std::wstring id = policyId;
    const std::wstring prefix(kMmDevApiPrefix);
    if (startsWithNoCase(id, prefix)) id = id.substr(prefix.size());
    const std::wstring suffixes[] = {kRenderInterfaceSuffix, kCaptureInterfaceSuffix};
    for (const auto& suffix : suffixes) {
        if (id.size() >= suffix.size() && equalsNoCase(id.substr(id.size() - suffix.size()), suffix)) {
            id = id.substr(0, id.size() - suffix.size());
            break;
        }
    }
    return id;
}

HRESULT AudioPolicyConfig::setPersistedDefault(DWORD pid, EDataFlow flow, const std::wstring& uid) {
    if (!factory_) return E_NOINTERFACE;
    if (pid == 0) return E_INVALIDARG;
    // Empty uid -> NULL HSTRING, which clears the per-app override.
    HStr device;
    if (!uid.empty()) {
        HStr created{toPolicyId(uid, flow)};
        if (created.get() == nullptr) return E_OUTOFMEMORY;
        device.attach(created.detach());
    }
    HRESULT first = S_OK;
    const ERole roles[] = {eConsole, eMultimedia};
    for (ERole role : roles) {
        const HRESULT hr = factory_->SetPersistedDefaultAudioEndpoint(pid, flow, role, device.get());
        if (FAILED(hr) && SUCCEEDED(first)) first = hr;
    }
    return first;
}

HRESULT AudioPolicyConfig::getPersistedDefault(DWORD pid, EDataFlow flow, ERole role, std::wstring* uid) {
    if (uid == nullptr) return E_POINTER;
    uid->clear();
    if (!factory_) return E_NOINTERFACE;
    if (pid == 0) return E_INVALIDARG;
    HStr value;
    const HRESULT hr = factory_->GetPersistedDefaultAudioEndpoint(pid, flow, role, value.put());
    if (FAILED(hr)) return hr;
    *uid = fromPolicyId(value.str());
    return S_OK;
}

HRESULT AudioPolicyConfig::clearAll() {
    if (!factory_) return E_NOINTERFACE;
    return factory_->ClearAllPersistedApplicationDefaultEndpoints();
}

}  // namespace wasapi
}  // namespace ft
