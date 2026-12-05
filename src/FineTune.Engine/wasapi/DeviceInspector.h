// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// Device Inspector data (spec §4): current device/mix format, supported sample rates
// (44.1/48/88.2/96/176.4/192 kHz probed with IsFormatSupported in exclusive mode),
// sample-rate changes through IPolicyConfig::SetDeviceFormat, and exclusive ("hog") mode
// detection (a shared-mode Initialize probe returning AUDCLNT_E_DEVICE_IN_USE).
#pragma once
#include <cstdint>
#include <string>
#include <vector>

#include "../src/Common.h"
#include "../src/EngineTypes.h"

namespace ft {
namespace wasapi {

class PolicyConfig;

struct FormatSummary {
    uint32_t sampleRate = 0;
    uint16_t bitsPerSample = 0;  // valid bits
    uint16_t containerBits = 0;
    uint16_t channels = 0;
    bool isFloat = false;
    bool valid = false;
};

class DeviceInspector {
public:
    static constexpr uint32_t kCandidateRates[] = {44100, 48000, 88200, 96000, 176400, 192000};

    /// Fills sampleRate/bits/channels/isFloat/exclusiveInUse of `rec` (rec.flow must be set).
    /// Capture endpoints are inspected through the property store only (no IAudioClient).
    static void inspect(IMMDevice* device, DeviceRecord& rec);
    static FormatSummary summarize(const WAVEFORMATEX* format);
    /// PKEY_AudioEngine_DeviceFormat (the hardware format); falls back to the mix format.
    static bool deviceFormat(IMMDevice* device, std::vector<uint8_t>& formatBytes);
    /// PKEY_AudioEngine_DeviceFormat only (no audio client activation).
    static bool deviceFormatProperty(IMMDevice* device, std::vector<uint8_t>& formatBytes);
    /// Exclusive-mode IsFormatSupported probe at `rate` in the current layout, retrying with
    /// a 32-bit container for packed PCM. `accepted` receives the format the driver took.
    static bool probeExclusiveFormat(IAudioClient* client, uint32_t rate, const FormatSummary& current,
                                     WAVEFORMATEXTENSIBLE* accepted);
    static bool mixFormat(IMMDevice* device, std::vector<uint8_t>& formatBytes);
    static bool isExclusiveInUse(IMMDevice* device);
    static std::vector<uint32_t> supportedSampleRates(IMMDevice* device);
    static HRESULT setSampleRate(PolicyConfig& policy, IMMDevice* device, const std::wstring& uid, uint32_t rate);
    /// Builds a WAVEFORMATEXTENSIBLE (PCM or float) with the standard channel mask.
    static WAVEFORMATEXTENSIBLE makeExtensible(uint32_t rate, uint16_t channels, uint16_t containerBits,
                                               uint16_t validBits, bool isFloat);
    static DWORD defaultChannelMask(uint16_t channels);
};

}  // namespace wasapi
}  // namespace ft
