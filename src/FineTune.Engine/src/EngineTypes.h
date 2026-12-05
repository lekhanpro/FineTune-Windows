// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// Owned (std::wstring based) mirrors of the C-ABI structs. Subsystems exchange these;
// the C structs (with borrowed const wchar_t* pointers) are only materialized right
// before a callback is invoked (see toDeviceInfo / toSessionInfo).
#pragma once
#include <array>
#include <cstdint>
#include <string>
#include <vector>

#include "../include/FineTuneEngine.h"

namespace ft {

struct DeviceRecord {
    std::wstring uid;
    std::wstring name;
    std::wstring iconPath;
    std::wstring adapterName;     // PKEY_DeviceInterface_FriendlyName ("NVIDIA High Definition Audio")
    std::wstring ownerFilterId;   // KS topology filter the endpoint is connected to
    std::wstring enumeratorName;  // PKEY_Device_EnumeratorName when exposed
    int32_t flow = FT_FLOW_RENDER;
    int32_t transport = FT_TRANSPORT_UNKNOWN;
    int32_t formFactor = FT_FF_UNKNOWN;
    bool isDefault = false;
    bool isDefaultComms = false;
    bool supportsAutoEQ = false;
    int32_t volumeTier = FT_VOLTIER_HARDWARE;
    uint32_t sampleRate = 0;
    uint16_t bitsPerSample = 0;
    uint16_t channels = 0;
    bool isFloat = false;
    bool exclusiveInUse = false;
    bool isVirtualSink = false;
    uint32_t state = 0;  // DEVICE_STATE_*
};

struct SessionRecord {
    uint32_t pid = 0;  // root pid of the grouped app
    std::wstring appId;
    std::wstring displayName;
    std::wstring exePath;
    std::wstring deviceUid;
    float volume = 1.0f;
    bool muted = false;
    bool isActive = false;
    bool isSystemSounds = false;

    std::wstring key() const { return std::to_wstring(pid) + L"|" + deviceUid; }
};

struct AutoEQRecord {
    bool valid = false;
    FT_AutoEQProfile profile{};
};

/// Owned copy of FT_AppState.
struct AppStateRecord {
    std::wstring appId;
    float sliderVolume = 1.0f;
    bool muted = false;
    float boost = 1.0f;
    int32_t routingMode = FT_ROUTE_SINGLE;
    bool followsDefault = true;
    std::wstring deviceUid;
    std::vector<std::wstring> multiDeviceUids;
    FT_EQSettings eq{};

    static AppStateRecord from(const FT_AppState& s);
    bool eqActive() const;
};

/// Pointers into `rec` — valid while `rec` lives and is unmodified.
FT_DeviceInfo toDeviceInfo(const DeviceRecord& rec);
FT_SessionInfo toSessionInfo(const SessionRecord& rec);

}  // namespace ft
