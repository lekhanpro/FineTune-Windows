// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "VirtualSinkDetector.h"

#include <algorithm>
#include <thread>

#include "../src/Guids.h"

namespace ft {
namespace tap {

bool VirtualSinkDetector::matches(const std::wstring& friendlyName, const std::wstring& ownerFilterId) {
    if (containsNoCase(friendlyName, kEndpointNameToken)) return true;
    std::wstring normalized = ownerFilterId;
    std::replace(normalized.begin(), normalized.end(), L'#', L'\\');
    return containsNoCase(normalized, kInstanceIdToken);
}

std::wstring VirtualSinkDetector::ownerFilterId(IMMDevice* device) {
    if (device == nullptr) return std::wstring();
    ComPtr<IDeviceTopology> topology;
    if (FAILED(device->Activate(guids::IID_DeviceTopology, CLSCTX_ALL, nullptr, topology.putVoid())) || !topology) {
        return std::wstring();
    }
    UINT connectorCount = 0;
    if (FAILED(topology->GetConnectorCount(&connectorCount)) || connectorCount == 0) return std::wstring();
    ComPtr<IConnector> connector;
    if (FAILED(topology->GetConnector(0, connector.put())) || !connector) return std::wstring();
    LPWSTR connected = nullptr;
    if (FAILED(connector->GetDeviceIdConnectedTo(&connected))) return std::wstring();
    return takeCoTaskString(connected);
}

bool VirtualSinkDetector::isSink(IMMDevice* device) {
    if (device == nullptr) return false;
    ComPtr<IPropertyStore> store;
    std::wstring name;
    if (SUCCEEDED(device->OpenPropertyStore(STGM_READ, store.put())) && store) {
        name = readStringProperty(store.get(), guids::PKEY_DeviceFriendlyName);
    }
    if (containsNoCase(name, kEndpointNameToken)) return true;
    return matches(name, ownerFilterId(device));
}

std::wstring VirtualSinkDetector::findActiveSink(IMMDeviceEnumerator* enumerator) {
    if (enumerator == nullptr) return std::wstring();
    ComPtr<IMMDeviceCollection> collection;
    if (FAILED(enumerator->EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE, collection.put())) || !collection) {
        return std::wstring();
    }
    UINT count = 0;
    if (FAILED(collection->GetCount(&count))) return std::wstring();
    for (UINT i = 0; i < count; ++i) {
        ComPtr<IMMDevice> device;
        if (FAILED(collection->Item(i, device.put())) || !device) continue;
        if (!isSink(device.get())) continue;
        LPWSTR id = nullptr;
        if (SUCCEEDED(device->GetId(&id))) return takeCoTaskString(id);
    }
    return std::wstring();
}

bool VirtualSinkDetector::probeInstalled() {
    bool installed = false;
    std::thread probe([&installed]() {
        ComApartment com;
        if (!com.ok()) return;
        ComPtr<IMMDeviceEnumerator> enumerator;
        if (FAILED(CoCreateInstance(guids::CLSID_MMDeviceEnumerator, nullptr, CLSCTX_ALL, guids::IID_MMDeviceEnumerator,
                                    enumerator.putVoid()))) {
            return;
        }
        installed = !findActiveSink(enumerator.get()).empty();
    });
    probe.join();
    return installed;
}

}  // namespace tap
}  // namespace ft
