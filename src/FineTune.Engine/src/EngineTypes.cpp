// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "EngineTypes.h"

#include <cmath>

namespace ft {

namespace {
float clampFinite(float v, float lo, float hi, float fallback) {
    if (!std::isfinite(v)) return fallback;
    return v < lo ? lo : (v > hi ? hi : v);
}
}  // namespace

AppStateRecord AppStateRecord::from(const FT_AppState& s) {
    AppStateRecord r;
    r.appId = s.appId != nullptr ? s.appId : L"";
    r.sliderVolume = clampFinite(s.sliderVolume, 0.0f, 1.0f, 1.0f);
    r.muted = s.muted != 0;
    r.boost = clampFinite(s.boost, 1.0f, 4.0f, 1.0f);
    r.routingMode = s.routingMode == FT_ROUTE_MULTI ? FT_ROUTE_MULTI : FT_ROUTE_SINGLE;
    r.followsDefault = s.followsDefault != 0 || s.deviceUid == nullptr || s.deviceUid[0] == L'\0';
    r.deviceUid = (s.deviceUid != nullptr) ? s.deviceUid : L"";
    const int count = s.multiDeviceCount < 0 ? 0 : (s.multiDeviceCount > FT_MAX_MULTI_DEVICES ? FT_MAX_MULTI_DEVICES : s.multiDeviceCount);
    for (int i = 0; i < count; ++i) {
        if (s.multiDeviceUids[i] == nullptr || s.multiDeviceUids[i][0] == L'\0') continue;
        std::wstring uid(s.multiDeviceUids[i]);
        bool dup = false;
        for (const auto& existing : r.multiDeviceUids) dup = dup || existing == uid;
        if (!dup) r.multiDeviceUids.push_back(uid);
    }
    r.eq.enabled = s.eq.enabled != 0 ? 1 : 0;
    for (int i = 0; i < FT_EQ_BANDS; ++i) r.eq.bandGainsDb[i] = clampFinite(s.eq.bandGainsDb[i], -12.0f, 12.0f, 0.0f);
    return r;
}

bool AppStateRecord::eqActive() const {
    if (eq.enabled == 0) return false;
    for (int i = 0; i < FT_EQ_BANDS; ++i) {
        if (std::fabs(eq.bandGainsDb[i]) > 1e-3f) return true;
    }
    return false;
}

FT_DeviceInfo toDeviceInfo(const DeviceRecord& rec) {
    FT_DeviceInfo info{};
    info.uid = rec.uid.c_str();
    info.name = rec.name.c_str();
    info.iconPath = rec.iconPath.empty() ? nullptr : rec.iconPath.c_str();
    info.flow = rec.flow;
    info.transport = rec.transport;
    info.formFactor = rec.formFactor;
    info.isDefault = rec.isDefault ? 1 : 0;
    info.isDefaultComms = rec.isDefaultComms ? 1 : 0;
    info.supportsAutoEQ = rec.supportsAutoEQ ? 1 : 0;
    info.volumeTier = rec.volumeTier;
    info.sampleRate = rec.sampleRate;
    info.bitsPerSample = rec.bitsPerSample;
    info.channels = rec.channels;
    info.isFloat = rec.isFloat ? 1 : 0;
    info.exclusiveInUse = rec.exclusiveInUse ? 1 : 0;
    return info;
}

FT_SessionInfo toSessionInfo(const SessionRecord& rec) {
    FT_SessionInfo info{};
    info.pid = rec.pid;
    info.appId = rec.appId.c_str();
    info.displayName = rec.displayName.c_str();
    info.exePath = rec.exePath.empty() ? nullptr : rec.exePath.c_str();
    info.deviceUid = rec.deviceUid.c_str();
    info.volume = rec.volume;
    info.muted = rec.muted ? 1 : 0;
    info.isActive = rec.isActive ? 1 : 0;
    info.isSystemSounds = rec.isSystemSounds ? 1 : 0;
    return info;
}

}  // namespace ft
