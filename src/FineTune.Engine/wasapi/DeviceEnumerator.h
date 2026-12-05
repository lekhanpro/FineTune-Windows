// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// IMMDeviceEnumerator wrapper (spec §4 "Device Enumeration & Hotplug"):
//   * enumerates DEVICE_STATE_ACTIVE render/capture endpoints, excluding the FineTune
//     Audio Sink unless asked for,
//   * classifies transport / form factor and AutoEQ eligibility,
//   * fills format + exclusive-mode data through DeviceInspector.
// Control (worker) thread only.
#pragma once
#include <string>
#include <vector>

#include "../src/Common.h"
#include "../src/EngineTypes.h"

namespace ft {
namespace wasapi {

class DeviceEnumerator {
public:
    HRESULT initialize();
    void shutdown();
    IMMDeviceEnumerator* raw() const { return enumerator_.get(); }

    /// Endpoint by id (any state). Null when unknown.
    ComPtr<IMMDevice> device(const std::wstring& uid) const;
    /// Active endpoints of `flow` (FT_DataFlow). The sink is skipped unless includeSink.
    std::vector<DeviceRecord> enumerate(int32_t flow, bool includeSink = false, bool probeFormats = true);
    /// Describes one endpoint (any state). Returns false when the endpoint cannot be opened.
    bool describe(const std::wstring& uid, DeviceRecord& out, bool probeFormats = true);
    bool describe(IMMDevice* device, DeviceRecord& out, bool probeFormats = true);

    /// Default endpoint id for flow/role ("" if none).
    std::wstring defaultId(EDataFlow flow, ERole role) const;
    /// Default render (eMultimedia) endpoint that is not the sink; falls back to the first
    /// active non-sink render endpoint.
    std::wstring defaultPhysicalRender();

    /// Cached sink endpoint id ("" when absent); refreshSink() re-probes.
    const std::wstring& sinkId() const { return sinkId_; }
    const std::wstring& refreshSink();
    bool isSinkId(const std::wstring& uid) const { return !uid.empty() && !sinkId_.empty() && equalsNoCase(uid, sinkId_); }

    // ---- classification rules (pure; unit-testable) ----
    static int32_t classifyTransport(int32_t formFactor, const std::wstring& ownerFilterId,
                                     const std::wstring& enumeratorName, const std::wstring& name,
                                     const std::wstring& adapterName);
    static bool supportsAutoEQ(int32_t transport, int32_t formFactor, const std::wstring& name);
    static int32_t mapFormFactor(uint32_t endpointFormFactor);

private:
    ComPtr<IMMDeviceEnumerator> enumerator_;
    std::wstring sinkId_;
};

}  // namespace wasapi
}  // namespace ft
