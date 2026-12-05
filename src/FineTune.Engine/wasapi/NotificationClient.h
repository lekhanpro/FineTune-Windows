// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// IMMNotificationClient (spec §4 hotplug). Runs on audio-service notification threads, so
// it only translates the notification and hands it to a poster (the engine posts to its
// worker). Property changes are filtered to the ones FineTune reacts to:
//   PKEY_AudioEngine_DeviceFormat          -> FT_DEVEVT_FORMAT_CHANGED (A2DP <-> HFP etc.)
//   friendly name / icon / form factor     -> FT_DEVEVT_PROPERTY_CHANGED
#pragma once
#include <functional>
#include <mutex>
#include <string>

#include "../src/Common.h"

namespace ft {
namespace wasapi {

struct DeviceNotification {
    int32_t event = FT_DEVEVT_PROPERTY_CHANGED;  // FT_DeviceEvent
    std::wstring uid;
    int32_t flow = -1;  // FT_DataFlow for DEFAULT_CHANGED, else -1
    int32_t role = -1;  // ERole for DEFAULT_CHANGED, else -1
    uint32_t newState = 0;
};

class NotificationClient final : public IMMNotificationClient {
public:
    using Poster = std::function<void(const DeviceNotification&)>;

    explicit NotificationClient(Poster poster);
    /// Stops forwarding (call before UnregisterEndpointNotificationCallback).
    void detach();

    ULONG STDMETHODCALLTYPE AddRef() override;
    ULONG STDMETHODCALLTYPE Release() override;
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** out) override;

    HRESULT STDMETHODCALLTYPE OnDeviceStateChanged(LPCWSTR deviceId, DWORD newState) override;
    HRESULT STDMETHODCALLTYPE OnDeviceAdded(LPCWSTR deviceId) override;
    HRESULT STDMETHODCALLTYPE OnDeviceRemoved(LPCWSTR deviceId) override;
    HRESULT STDMETHODCALLTYPE OnDefaultDeviceChanged(EDataFlow flow, ERole role, LPCWSTR defaultDeviceId) override;
    HRESULT STDMETHODCALLTYPE OnPropertyValueChanged(LPCWSTR deviceId, const PROPERTYKEY key) override;

private:
    ~NotificationClient() = default;
    void forward(const DeviceNotification& n);

    volatile LONG refs_ = 1;
    std::mutex mutex_;
    Poster poster_;
};

}  // namespace wasapi
}  // namespace ft
