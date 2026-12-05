// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "NotificationClient.h"

#include "../src/Guids.h"

namespace ft {
namespace wasapi {

NotificationClient::NotificationClient(Poster poster) : poster_(std::move(poster)) {}

void NotificationClient::detach() {
    std::lock_guard<std::mutex> lock(mutex_);
    poster_ = nullptr;
}

ULONG STDMETHODCALLTYPE NotificationClient::AddRef() { return InterlockedIncrement(&refs_); }

ULONG STDMETHODCALLTYPE NotificationClient::Release() {
    const ULONG r = InterlockedDecrement(&refs_);
    if (r == 0) delete this;
    return r;
}

HRESULT STDMETHODCALLTYPE NotificationClient::QueryInterface(REFIID riid, void** out) {
    if (out == nullptr) return E_POINTER;
    if (IsEqualIID(riid, guids::IID_Unknown) || IsEqualIID(riid, guids::IID_MMNotificationClient)) {
        *out = static_cast<IMMNotificationClient*>(this);
        AddRef();
        return S_OK;
    }
    *out = nullptr;
    return E_NOINTERFACE;
}

void NotificationClient::forward(const DeviceNotification& n) {
    std::lock_guard<std::mutex> lock(mutex_);
    if (poster_) poster_(n);
}

HRESULT STDMETHODCALLTYPE NotificationClient::OnDeviceStateChanged(LPCWSTR deviceId, DWORD newState) {
    if (deviceId == nullptr) return S_OK;
    DeviceNotification n;
    n.event = FT_DEVEVT_STATE_CHANGED;
    n.uid = deviceId;
    n.newState = newState;
    forward(n);
    return S_OK;
}

HRESULT STDMETHODCALLTYPE NotificationClient::OnDeviceAdded(LPCWSTR deviceId) {
    if (deviceId == nullptr) return S_OK;
    DeviceNotification n;
    n.event = FT_DEVEVT_ADDED;
    n.uid = deviceId;
    forward(n);
    return S_OK;
}

HRESULT STDMETHODCALLTYPE NotificationClient::OnDeviceRemoved(LPCWSTR deviceId) {
    if (deviceId == nullptr) return S_OK;
    DeviceNotification n;
    n.event = FT_DEVEVT_REMOVED;
    n.uid = deviceId;
    forward(n);
    return S_OK;
}

HRESULT STDMETHODCALLTYPE NotificationClient::OnDefaultDeviceChanged(EDataFlow flow, ERole role, LPCWSTR defaultDeviceId) {
    DeviceNotification n;
    n.event = FT_DEVEVT_DEFAULT_CHANGED;
    n.uid = defaultDeviceId != nullptr ? defaultDeviceId : L"";
    n.flow = flow == eCapture ? FT_FLOW_CAPTURE : FT_FLOW_RENDER;
    n.role = static_cast<int32_t>(role);
    forward(n);
    return S_OK;
}

HRESULT STDMETHODCALLTYPE NotificationClient::OnPropertyValueChanged(LPCWSTR deviceId, const PROPERTYKEY key) {
    if (deviceId == nullptr) return S_OK;
    DeviceNotification n;
    n.uid = deviceId;
    if (guids::sameKey(key, guids::PKEY_AudioEngineDeviceFormat)) {
        n.event = FT_DEVEVT_FORMAT_CHANGED;
    } else if (guids::sameKey(key, guids::PKEY_DeviceFriendlyName) || guids::sameKey(key, guids::PKEY_DeviceClassIconPath) ||
               guids::sameKey(key, guids::PKEY_AudioEndpointFormFactor)) {
        n.event = FT_DEVEVT_PROPERTY_CHANGED;
    } else {
        return S_OK;
    }
    forward(n);
    return S_OK;
}

}  // namespace wasapi
}  // namespace ft
