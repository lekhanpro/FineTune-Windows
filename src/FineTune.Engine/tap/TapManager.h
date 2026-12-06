// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// Per-app control (spec §2):
//   Tier A (FineTune Audio Sink present, build >= 20348, AudioPolicyConfig available):
//     every non-ignored app with pushed state is routed into the sink
//     (SetPersistedDefaultAudioEndpoint eConsole+eMultimedia, journaled by CrashGuard
//     BEFORE the redirect), its sink sessions are held at 1.0/unmuted, and an AppTap
//     renders it through the DSP chain to the resolved destination(s). Ignored apps are
//     torn down and their routing restored.
//   Tier B (driverless): ISimpleAudioVolume = slider^2 (boost ignored), mute, single-mode
//     routing via SetPersistedDefaultAudioEndpoint; DSP-only features report
//     FT_E_DRIVER_REQUIRED (state is still stored and applied where possible).
// Engine worker thread only.
#pragma once
#include <cstdint>
#include <map>
#include <memory>
#include <set>
#include <string>
#include <vector>

#include "../src/EngineTypes.h"
#include "../src/WorkerThread.h"
#include "AppTap.h"

namespace ft {
namespace wasapi {
class DeviceEnumerator;
class AudioSessionMonitor;
class AudioPolicyConfig;
class DeviceVolumeMonitor;
}  // namespace wasapi
namespace tap {

class CrashGuard;

class TapManager {
public:
    static constexpr uint32_t kTapRetryBackoffMs = 10000;

    TapManager(WorkerThread& worker, wasapi::DeviceEnumerator& devices, wasapi::AudioSessionMonitor& sessions,
               wasapi::AudioPolicyConfig& policy, CrashGuard& crashGuard, wasapi::DeviceVolumeMonitor& volumes);
    ~TapManager();
    TapManager(const TapManager&) = delete;
    TapManager& operator=(const TapManager&) = delete;

    /// Active (non-sink) render devices and the default render endpoint.
    void setDeviceSnapshot(const std::vector<DeviceRecord>& renderDevices, const std::wstring& defaultRender);
    void setTier(int32_t tier);
    int32_t tier() const { return tier_; }

    FT_RESULT setAppState(const AppStateRecord& state);
    FT_RESULT setAppIgnored(const std::wstring& appId, bool ignored);
    FT_RESULT setGlobalDsp(bool loudnessCompensation, bool loudnessEqualization);
    FT_RESULT setDeviceAutoEQ(const std::wstring& uid, const FT_AutoEQProfile* profile);

    /// Sessions / devices / volumes changed: bring every app to its desired state.
    void reconcileAll();
    /// Destination endpoint format changed (or was invalidated): rebuild affected outputs.
    void onDeviceFormatChanged(const std::wstring& uid);
    /// Detects failed captures / destinations and rebuilds them.
    void healthCheck();
    /// Stops every tap and restores routing (clean shutdown / tier loss).
    void shutdown();

    /// `fromTap` (optional) tells whether the value is the tap's smoothed VU peak (else raw meter).
    float appPeak(const std::wstring& appId, bool* fromTap = nullptr);
    /// Primary destination of the tap serving `rootPid` ("" when not tapped).
    std::wstring primaryDestinationFor(DWORD rootPid) const;

    // ---- ABI 2 ----
    /// Live post-EQ spectrum from the app's tap (Tier A). False when the app is not tapped.
    bool appSpectrum(const std::wstring& appId, float* bins, int count);
    /// Disables tap spectrum feeds that were not polled for `idleMs`.
    void sweepSpectrum(uint64_t idleMs);
    /// Jam Room backing app ("" = none): its taps follow GainLinks::jamBackingGain().
    void setBackingApp(const std::wstring& appId);
    /// Re-applies the sleep-fade / backing multipliers to session volumes (Tier B and
    /// untapped Tier-A processes). Taps read the multipliers on their RT thread.
    void applyGainMultipliers();

private:
    struct AppEntry {
        AppStateRecord state;
        bool hasState = false;
        bool ignored = false;
        std::map<DWORD, std::shared_ptr<AppTap>> taps;
        std::set<DWORD> tierBRouted;     // pids we explicitly routed in Tier B
        std::wstring tierBRoutedUid;     // device they were routed to
        bool tierBVolumeTouched = false;
        float appliedMultiplier = 1.0f;  // sleep fade x backing gain last pushed to sessions
    };

    static std::wstring keyOf(const std::wstring& appId) { return toLower(appId); }
    AppEntry& entry(const std::wstring& appId);
    void reconcile(AppEntry& app);
    void reconcileTierA(AppEntry& app);
    void reconcileTierB(AppEntry& app);
    void stopTap(AppEntry& app, DWORD pid, bool restoreRouting);
    void teardownApp(AppEntry& app, bool restoreRouting);
    void releaseTierB(AppEntry& app);
    bool routeToSink(DWORD pid, AppEntry& app);
    void restoreRouting(DWORD pid);
    std::vector<std::wstring> resolveDestinations(const AppStateRecord& s) const;
    std::vector<Destination> materialize(const std::vector<std::wstring>& uids) const;
    TapSettings settingsFor(const AppEntry& app, const std::vector<std::wstring>& destinations);
    const DeviceRecord* renderDevice(const std::wstring& uid) const;

    WorkerThread& worker_;
    wasapi::DeviceEnumerator& devices_;
    wasapi::AudioSessionMonitor& sessions_;
    wasapi::AudioPolicyConfig& policy_;
    CrashGuard& crashGuard_;
    wasapi::DeviceVolumeMonitor& volumes_;

    int32_t tier_ = FT_TIER_DRIVERLESS;
    bool loudnessCompensation_ = false;
    bool loudnessEqualization_ = false;
    std::map<std::wstring, AutoEQRecord> autoEq_;  // by device uid
    std::map<std::wstring, AppEntry> apps_;        // by lowercase app id
    std::map<DWORD, uint64_t> retryAfter_;         // tap start backoff per pid
    std::vector<DeviceRecord> renderDevices_;
    std::wstring defaultRender_;
    std::wstring backingAppId_;

    float multiplierFor(const AppEntry& app) const;
    void pushSessionVolume(AppEntry& app, bool zeroWhenMuted);
};

}  // namespace tap
}  // namespace ft
