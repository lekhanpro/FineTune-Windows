// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// One Tier-A app tap: ProcessLoopbackTap (capture of the app's process tree, which renders
// silently into the FineTune Audio Sink) -> AppDspChain (stages 1..6) ->
// MultiDeviceRenderer (1..N physical destinations).
//   * Device switches are crossfaded: the chain fades out (equal-power, 50 ms), the new
//     destinations are opened in the meantime, the destination set is swapped after
//     60 ms and the chain fades back in.
//   * Capture format is fixed for the tap's lifetime (rate/channels of the primary
//     destination at creation); each destination resamples via its DriftCompensator, so
//     a destination format change (A2DP <-> HFP) only rebuilds that destination.
// Control methods run on the engine worker; onPacket runs on the capture RT thread.
#pragma once
#include <atomic>
#include <cstdint>
#include <memory>
#include <string>
#include <vector>

#include "../src/Common.h"
#include "../src/EngineTypes.h"
#include "../src/WorkerThread.h"
#include "../jam/SpectrumAnalyzer.h"
#include "AppDspChain.h"
#include "MultiDeviceRenderer.h"
#include "ProcessLoopbackTap.h"

namespace ft {
namespace tap {

struct TapSettings {
    float slider = 1.0f;
    float boost = 1.0f;
    bool muted = false;
    int32_t routingMode = FT_ROUTE_SINGLE;
    FT_EQSettings eq{};
    bool hasAutoEQ = false;
    FT_AutoEQProfile autoEQ{};
    bool loudnessCompensation = false;
    bool loudnessEqualization = false;
    float deviceVolume = 1.0f;        // loudness compensation phon input
    float deviceSoftwareGain = 1.0f;  // software-tier device gain (single mode only)
};

struct Destination {
    std::wstring uid;
    ComPtr<IMMDevice> device;
};

class AppTap : public std::enable_shared_from_this<AppTap> {
public:
    static constexpr double kSwitchFadeMs = 50.0;
    static constexpr uint32_t kSwitchSettleMs = 60;

    AppTap(WorkerThread& worker, std::wstring appId, DWORD pid);
    ~AppTap();
    AppTap(const AppTap&) = delete;
    AppTap& operator=(const AppTap&) = delete;

    HRESULT start(const std::vector<Destination>& destinations, const TapSettings& settings, uint32_t captureRate,
                  uint16_t captureChannels);
    void stop();

    /// Applies DSP / volume settings (only the parts that changed).
    void apply(const TapSettings& settings);
    /// Crossfaded switch to a new destination list (no-op + apply when unchanged).
    void switchTo(const std::vector<Destination>& destinations, const TapSettings& settings);
    /// Drops a destination that failed (device invalidated). Returns remaining count.
    size_t dropDestination(const std::wstring& uid);

    bool captureFailed() const { return capture_.failed(); }
    std::vector<std::wstring> failedDestinations() const { return renderer_.failedUids(); }
    std::vector<std::wstring> destinations() const { return target_; }
    std::wstring primary() const { return target_.empty() ? std::wstring() : target_.front(); }
    float peak() const { return chain_.peak(); }
    /// Jam Room: this tap renders the backing track (its post gain follows the jam's
    /// level / mute / ducking).
    void setBackingLinked(bool linked) { backingLinked_.store(linked, std::memory_order_relaxed); }
    /// Worker: live post-EQ spectrum (enables the RT feed on first use).
    void computeSpectrum(float* bins, int count);
    /// Worker: stops the spectrum feed when it was not polled for `idleMs`.
    void spectrumIdleCheck(uint64_t nowMs, uint64_t idleMs);
    DWORD pid() const { return pid_; }
    const std::wstring& appId() const { return appId_; }
    bool running() const { return running_; }

private:
    static void onPacket(void* context, const float* interleaved, uint32_t frames);
    void completeSwitch(uint64_t token);
    void applyInternal(const TapSettings& settings, bool force);

    WorkerThread& worker_;
    std::wstring appId_;
    DWORD pid_;
    ProcessLoopbackTap capture_;
    MultiDeviceRenderer renderer_;
    AppDspChain chain_;
    std::vector<float> processed_;  // RT scratch, sized in start()
    jam::SpectrumAnalyzer spectrum_;
    uint64_t spectrumLastRequest_ = 0;  // worker
    std::atomic<bool> backingLinked_{false};

    bool running_ = false;
    bool hasApplied_ = false;
    TapSettings applied_;
    TapSettings pendingSettings_;
    std::vector<std::wstring> target_;
    uint64_t switchToken_ = 0;
    uint64_t switchTimer_ = 0;
};

}  // namespace tap
}  // namespace ft
