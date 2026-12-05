// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// Smart 3-tier device volume backend (spec §4 DeviceVolumeMonitor):
//   Tier 1 hardware: IAudioEndpointVolume scalar + mute, IAudioEndpointVolumeCallback for
//          external changes. IDENTITY mapping (the scalar is already audio-tapered).
//          Quantization guard: our own writes carry an event context and are not echoed;
//          reads within one hardware step of the last requested value return the request
//          (discrete-step USB DACs never make the slider jitter or spiral).
//   Tier 2 ddc: HDMI/DisplayPort endpoints matched to a DDC/CI monitor with VCP 0x62.
//          Identity 0..100 mapping, debounced writes, software mute (DdcController).
//   Tier 3 software: endpoints without hardware/DDC control, or user override. The
//          engine keeps volume/mute/saved volume; taps apply slider^2 in single-device
//          mode; the Windows endpoint is parked at 100%.
// Worker thread only (callbacks from COM threads only post).
#pragma once
#include <functional>
#include <map>
#include <memory>
#include <string>
#include <vector>

#include "../src/CallbackLink.h"
#include "../src/Common.h"
#include "../src/EngineTypes.h"

namespace ft {
namespace ddc {
class DdcController;
}
namespace wasapi {

class DeviceEnumerator;

class DeviceVolumeMonitor {
public:
    /// Posted (from COM threads) when an endpoint volume changed externally.
    using ChangePoster = std::function<void(const std::wstring& uid)>;

    DeviceVolumeMonitor(DeviceEnumerator& devices, ddc::DdcController& ddc, ChangePoster onExternalChange);
    ~DeviceVolumeMonitor();
    DeviceVolumeMonitor(const DeviceVolumeMonitor&) = delete;
    DeviceVolumeMonitor& operator=(const DeviceVolumeMonitor&) = delete;

    /// Attach endpoint volume callbacks for exactly these devices (render + capture).
    void sync(const std::vector<DeviceRecord>& devices);
    void clear();

    /// Auto-detected tier for a device record (before user override).
    int32_t autoTier(const DeviceRecord& rec);
    int32_t effectiveTier(const std::wstring& uid);
    /// -1 = automatic.
    FT_RESULT setTierOverride(const std::wstring& uid, int32_t tier);

    FT_RESULT getVolume(const std::wstring& uid, float* volume01, int32_t* muted);
    FT_RESULT setVolume(const std::wstring& uid, float volume01);
    FT_RESULT setMute(const std::wstring& uid, bool muted);

    /// Linear gain the taps apply for a software-tier device: slider^2, 0 when muted, 1 for
    /// hardware / DDC devices.
    float softwareGain(const std::wstring& uid);
    /// Device volume 0..1 for loudness compensation (phon mapping).
    float loudnessVolume(const std::wstring& uid);
    /// Called on the worker for an external endpoint change: drops the quantization guard.
    void noteExternalChange(const std::wstring& uid);
    /// DDC topology changed (re-match HDMI/DP endpoints).
    void invalidateDdcMatches();

    float peak(const std::wstring& uid);

private:
    class VolumeCallback;
    struct Entry {
        std::wstring uid;
        std::wstring name;
        int32_t transport = FT_TRANSPORT_UNKNOWN;
        int32_t flow = FT_FLOW_RENDER;
        ComPtr<IAudioEndpointVolume> endpoint;
        ComPtr<IAudioMeterInformation> meter;
        ComPtr<IAudioEndpointVolumeCallback> callback;
        bool hardwareCapable = false;
        float stepSize = 0.0f;
        bool hasRequest = false;
        float lastRequested = 0.0f;
        int32_t overrideTier = -1;
        std::wstring ddcKey;
        bool ddcMatched = false;
        bool ddcChecked = false;
        // software tier state
        float swVolume = 1.0f;
        bool swMuted = false;
        float swSaved = 1.0f;
    };

    Entry* find(const std::wstring& uid);
    Entry& ensure(const std::wstring& uid);
    void attach(Entry& e);
    void detach(Entry& e);
    bool resolveDdc(Entry& e);
    int32_t tierOf(Entry& e);
    void parkEndpointAtFull(Entry& e);

    DeviceEnumerator& devices_;
    ddc::DdcController& ddc_;
    ChangePoster poster_;
    GUID context_;
    std::shared_ptr<CallbackLink<DeviceVolumeMonitor>> link_;
    std::map<std::wstring, std::unique_ptr<Entry>> entries_;
};

}  // namespace wasapi
}  // namespace ft
