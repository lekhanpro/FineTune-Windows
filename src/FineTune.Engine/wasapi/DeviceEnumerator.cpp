// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "DeviceEnumerator.h"

#include "../src/Guids.h"
#include "../src/Log.h"
#include "../tap/VirtualSinkDetector.h"
#include "DeviceInspector.h"

namespace ft {
namespace wasapi {

HRESULT DeviceEnumerator::initialize() {
    if (enumerator_) return S_OK;
    const HRESULT hr = CoCreateInstance(guids::CLSID_MMDeviceEnumerator, nullptr, CLSCTX_ALL,
                                        guids::IID_MMDeviceEnumerator, enumerator_.putVoid());
    if (FAILED(hr)) {
        FT_LOGE(L"CoCreateInstance(MMDeviceEnumerator) failed: 0x%08lx", static_cast<unsigned long>(hr));
        return hr;
    }
    refreshSink();
    return S_OK;
}

void DeviceEnumerator::shutdown() {
    enumerator_.reset();
    sinkId_.clear();
}

ComPtr<IMMDevice> DeviceEnumerator::device(const std::wstring& uid) const {
    ComPtr<IMMDevice> dev;
    if (!enumerator_ || uid.empty()) return dev;
    if (FAILED(enumerator_->GetDevice(uid.c_str(), dev.put()))) dev.reset();
    return dev;
}

std::wstring DeviceEnumerator::defaultId(EDataFlow flow, ERole role) const {
    if (!enumerator_) return std::wstring();
    ComPtr<IMMDevice> dev;
    if (FAILED(enumerator_->GetDefaultAudioEndpoint(flow, role, dev.put())) || !dev) return std::wstring();
    LPWSTR id = nullptr;
    if (FAILED(dev->GetId(&id))) return std::wstring();
    return takeCoTaskString(id);
}

std::wstring DeviceEnumerator::defaultPhysicalRender() {
    std::wstring id = defaultId(eRender, eMultimedia);
    if (!id.empty() && !isSinkId(id)) return id;
    const std::vector<DeviceRecord> devices = enumerate(FT_FLOW_RENDER, false, false);
    return devices.empty() ? std::wstring() : devices.front().uid;
}

const std::wstring& DeviceEnumerator::refreshSink() {
    sinkId_ = tap::VirtualSinkDetector::findActiveSink(enumerator_.get());
    return sinkId_;
}

std::vector<DeviceRecord> DeviceEnumerator::enumerate(int32_t flow, bool includeSink, bool probeFormats) {
    std::vector<DeviceRecord> result;
    if (!enumerator_) return result;
    const EDataFlow df = flow == FT_FLOW_CAPTURE ? eCapture : eRender;
    ComPtr<IMMDeviceCollection> collection;
    if (FAILED(enumerator_->EnumAudioEndpoints(df, DEVICE_STATE_ACTIVE, collection.put())) || !collection) return result;
    UINT count = 0;
    if (FAILED(collection->GetCount(&count))) return result;
    result.reserve(count);
    for (UINT i = 0; i < count; ++i) {
        ComPtr<IMMDevice> dev;
        if (FAILED(collection->Item(i, dev.put())) || !dev) continue;
        DeviceRecord rec;
        if (!describe(dev.get(), rec, probeFormats)) continue;
        if (rec.isVirtualSink && !includeSink) continue;
        result.push_back(std::move(rec));
    }
    return result;
}

bool DeviceEnumerator::describe(const std::wstring& uid, DeviceRecord& out, bool probeFormats) {
    ComPtr<IMMDevice> dev = device(uid);
    if (!dev) return false;
    return describe(dev.get(), out, probeFormats);
}

bool DeviceEnumerator::describe(IMMDevice* dev, DeviceRecord& out, bool probeFormats) {
    if (dev == nullptr) return false;
    LPWSTR id = nullptr;
    if (FAILED(dev->GetId(&id))) return false;
    out = DeviceRecord();
    out.uid = takeCoTaskString(id);

    DWORD state = 0;
    if (SUCCEEDED(dev->GetState(&state))) out.state = state;

    ComPtr<IMMEndpoint> endpoint;
    EDataFlow df = eRender;
    if (SUCCEEDED(ComPtr<IMMDevice>(dev).as(guids::IID_MMEndpoint, endpoint)) && endpoint) endpoint->GetDataFlow(&df);
    out.flow = df == eCapture ? FT_FLOW_CAPTURE : FT_FLOW_RENDER;

    ComPtr<IPropertyStore> store;
    uint32_t formFactor = 10;
    if (SUCCEEDED(dev->OpenPropertyStore(STGM_READ, store.put())) && store) {
        out.name = readStringProperty(store.get(), guids::PKEY_DeviceFriendlyName);
        out.iconPath = readStringProperty(store.get(), guids::PKEY_DeviceClassIconPath);
        out.adapterName = readStringProperty(store.get(), guids::PKEY_DeviceInterfaceFriendlyName);
        out.enumeratorName = readStringProperty(store.get(), guids::PKEY_DeviceEnumeratorName);
        readUInt32Property(store.get(), guids::PKEY_AudioEndpointFormFactor, &formFactor);
    }
    if (out.name.empty()) out.name = out.uid;
    out.formFactor = mapFormFactor(formFactor);
    out.ownerFilterId = tap::VirtualSinkDetector::ownerFilterId(dev);
    out.isVirtualSink = out.flow == FT_FLOW_RENDER && tap::VirtualSinkDetector::matches(out.name, out.ownerFilterId);
    out.transport = out.isVirtualSink ? FT_TRANSPORT_VIRTUAL
                                      : classifyTransport(out.formFactor, out.ownerFilterId, out.enumeratorName,
                                                          out.name, out.adapterName);
    out.supportsAutoEQ = out.flow == FT_FLOW_RENDER && supportsAutoEQ(out.transport, out.formFactor, out.name);

    const EDataFlow defFlow = out.flow == FT_FLOW_CAPTURE ? eCapture : eRender;
    out.isDefault = equalsNoCase(defaultId(defFlow, eMultimedia), out.uid);
    out.isDefaultComms = equalsNoCase(defaultId(defFlow, eCommunications), out.uid);

    if (probeFormats && (state & DEVICE_STATE_ACTIVE) != 0) DeviceInspector::inspect(dev, out);
    return true;
}

int32_t DeviceEnumerator::mapFormFactor(uint32_t ff) {
    // EndpointFormFactor values map 1:1 onto FT_FormFactor (RemoteNetworkDevice = 0 ...
    // DigitalAudioDisplayDevice = 9, UnknownFormFactor = 10).
    return ff <= 10 ? static_cast<int32_t>(ff) : FT_FF_UNKNOWN;
}

int32_t DeviceEnumerator::classifyTransport(int32_t formFactor, const std::wstring& ownerFilterId,
                                            const std::wstring& enumeratorName, const std::wstring& name,
                                            const std::wstring& adapterName) {
    std::wstring owner = toLower(ownerFilterId);
    for (auto& c : owner) {
        if (c == L'#') c = L'\\';
    }
    const std::wstring enumName = toLower(enumeratorName);
    auto ownerHas = [&owner](const wchar_t* token) { return owner.find(token) != std::wstring::npos; };
    auto busIs = [&](const wchar_t* token) {
        return enumName == token || ownerHas((std::wstring(L"\\\\?\\") + token + L"\\").c_str()) ||
               ownerHas((std::wstring(L"{2}.\\\\?\\") + token + L"\\").c_str()) ||
               ownerHas((std::wstring(L"\\") + token + L"\\").c_str());
    };

    if (formFactor == FT_FF_REMOTE_NETWORK) return FT_TRANSPORT_VIRTUAL;
    if (enumName == L"bthenum" || enumName == L"bthhfenum" || enumName == L"bthledevice" || ownerHas(L"bthenum") ||
        ownerHas(L"bthhfenum") || ownerHas(L"bthle") || ownerHas(L"bluetooth") ||
        containsNoCase(adapterName, L"bluetooth")) {
        return FT_TRANSPORT_BLUETOOTH;
    }
    if (enumName == L"usb" || busIs(L"usb") || ownerHas(L"usbaudio") || ownerHas(L"\\usb\\")) return FT_TRANSPORT_USB;
    if (formFactor == FT_FF_DIGITAL_DISPLAY) {
        if (containsNoCase(name, L"displayport") || containsNoCase(adapterName, L"displayport") ||
            containsNoCase(name, L" dp ") || containsNoCase(name, L"(dp")) {
            return FT_TRANSPORT_DISPLAYPORT;
        }
        return FT_TRANSPORT_HDMI;
    }
    if (formFactor == FT_FF_SPDIF || formFactor == FT_FF_DIGITAL_PASSTHROUGH) return FT_TRANSPORT_SPDIF;
    if (enumName == L"root" || enumName == L"swd" || busIs(L"root") || ownerHas(L"\\\\?\\root\\") ||
        ownerHas(L"{2}.\\\\?\\root\\") || containsNoCase(name, L"virtual") || containsNoCase(name, L"vb-audio") ||
        containsNoCase(name, L"voicemeeter") || containsNoCase(adapterName, L"virtual")) {
        return FT_TRANSPORT_VIRTUAL;
    }
    if (enumName == L"hdaudio" || enumName == L"intelaudio" || enumName == L"acp" || ownerHas(L"hdaudio") ||
        ownerHas(L"intelaudio") || ownerHas(L"\\acpi\\") || ownerHas(L"\\pci\\")) {
        if (formFactor == FT_FF_LINELEVEL) return FT_TRANSPORT_LINE;
        return FT_TRANSPORT_BUILTIN;
    }
    if (formFactor == FT_FF_LINELEVEL) return FT_TRANSPORT_LINE;
    if (formFactor == FT_FF_SPEAKERS || formFactor == FT_FF_HEADPHONES || formFactor == FT_FF_HEADSET ||
        formFactor == FT_FF_MICROPHONE) {
        return FT_TRANSPORT_BUILTIN;
    }
    return FT_TRANSPORT_UNKNOWN;
}

bool DeviceEnumerator::supportsAutoEQ(int32_t transport, int32_t formFactor, const std::wstring& name) {
    switch (transport) {
        case FT_TRANSPORT_HDMI:
        case FT_TRANSPORT_DISPLAYPORT:
        case FT_TRANSPORT_SPDIF:
        case FT_TRANSPORT_VIRTUAL: return false;
        default: break;
    }
    if (formFactor == FT_FF_DIGITAL_DISPLAY || formFactor == FT_FF_SPDIF || formFactor == FT_FF_DIGITAL_PASSTHROUGH ||
        formFactor == FT_FF_REMOTE_NETWORK || formFactor == FT_FF_MICROPHONE) {
        return false;
    }
    // Known display / monitor speakers that enumerate as generic speakers.
    if (containsNoCase(name, L"monitor") || containsNoCase(name, L"display audio")) return false;
    if (formFactor == FT_FF_HEADPHONES || formFactor == FT_FF_HEADSET) return true;
    if (transport == FT_TRANSPORT_BLUETOOTH || transport == FT_TRANSPORT_USB) return true;
    return false;
}

}  // namespace wasapi
}  // namespace ft
