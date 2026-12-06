// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// Jam Room session (Windows): capture endpoint -> JamDspChain -> low-latency monitor
// output through the existing tap::RenderEndpoint, plus the backing app captured with
// tap::ProcessLoopbackTap (works in Tier A and Tier B).
//   * Capture RT thread: JamDspChain, monitor ring write, recording sinks (input), and the
//     backing gain (level * mute * duck) published to GainLinks::jamBackingGain() for the
//     backing app's tap (Tier A) and the engine's Tier-B session-volume follower.
//   * Backing RT thread: applies the same gain (ramped) to the captured backing audio,
//     meters it and feeds recording sinks (backing / mix).
//   * Analysis thread (non-RT, 20 ms tick): drains the tuner ring and runs YIN.
// No allocation, locks, logging or COM on the RT threads; recorders attach through
// RtPointerSlot. Control methods run on the engine worker (COM MTA).
#pragma once
#include <atomic>
#include <cstdint>
#include <functional>
#include <string>
#include <thread>
#include <vector>

#include "../include/FineTuneEngine.h"
#include "../src/Common.h"
#include "../tap/ProcessLoopbackTap.h"
#include "../tap/RenderEndpoint.h"
#include "../tap/SpscRingBuffer.h"
#include "CaptureEndpoint.h"
#include "JamDspChain.h"
#include "RtPointerSlot.h"
#include "YinPitchDetector.h"

namespace ft {
namespace wasapi {
class DeviceEnumerator;
}
namespace jam {

/// One recorder input: a stereo SPSC ring filled by an RT thread, drained by the writer.
struct RecordSink {
    tap::SpscRingBuffer ring;
    std::atomic<uint32_t> dropped{0};
    bool waitForCountIn = false;  // set before publishing
    std::atomic<bool> armed{false};
};

class JamSession {
public:
    static constexpr int kMaxSinks = 4;
    static constexpr uint32_t kAnalysisTickMs = 20;
    static constexpr double kTunerHoldMs = 250.0;

    using PidResolver = std::function<std::vector<DWORD>(const std::wstring& appId)>;

    JamSession(wasapi::DeviceEnumerator& devices, PidResolver pids);
    ~JamSession();
    JamSession(const JamSession&) = delete;
    JamSession& operator=(const JamSession&) = delete;

    /// Stores the configuration and applies it (live DSP; restarts changed streams).
    FT_RESULT configure(const FT_JamConfig& config);
    FT_RESULT start();
    void stop();
    /// Restarts failed streams and (re)attaches the backing app when it appears.
    void healthCheck();

    bool running() const { return running_.load(std::memory_order_acquire); }
    void status(FT_JamStatus* out) const;
    /// Backing app id while the jam runs with a backing track ("" otherwise).
    std::wstring activeBackingAppId() const { return running() ? backingAppId_ : std::wstring(); }
    uint32_t sampleRate() const { return sampleRate_.load(std::memory_order_acquire); }
    /// Incremented every time a running session stops (worker thread). Recorders bound to
    /// an older generation must be finalized.
    uint64_t generation() const { return generation_; }

    // ---- recorder hookup (worker thread) ----
    bool attachInputSink(RecordSink* sink);
    bool attachBackingSink(RecordSink* sink);
    void detachSink(RecordSink* sink);
    void requestCountIn(int bars) { chain_.metronome().requestCountIn(bars); }
    bool countingIn() const { return chain_.metronome().countingIn(); }

private:
    static void onCapture(void* context, const float* interleaved, uint32_t frames);
    static void onBacking(void* context, const float* interleaved, uint32_t frames);
    static void writeSink(RecordSink& sink, const float* stereo, uint32_t frames);
    FT_RESULT startCapture();
    HRESULT startMonitor();
    void stopMonitor();
    void startBacking();
    void stopBacking();
    void analysisThread();
    void publishBackingGain(bool active);

    wasapi::DeviceEnumerator& devices_;
    PidResolver pids_;

    FT_JamConfig config_{};
    std::wstring captureUid_;   // configured ("" = default)
    std::wstring monitorUid_;
    std::wstring backingAppId_;
    std::wstring openCaptureUid_;  // resolved ids of the running streams
    std::wstring openMonitorUid_;
    DWORD backingPid_ = 0;
    uint64_t generation_ = 1;

    CaptureEndpoint capture_;
    tap::RenderEndpoint render_;
    RtPointerSlot<tap::RenderEndpoint> monitorSlot_;  // published while render_ is running
    tap::ProcessLoopbackTap backing_;
    JamDspChain chain_;
    std::vector<float> monitorBuf_;  // RT scratch (capture thread)
    std::vector<float> dryBuf_;
    std::vector<float> backingBuf_;  // RT scratch (backing thread)

    RtPointerSlot<RecordSink> inputSinks_[kMaxSinks];
    RtPointerSlot<RecordSink> backingSinks_[kMaxSinks];

    std::atomic<bool> running_{false};
    std::atomic<bool> monitorOpen_{false};
    std::atomic<bool> backingActive_{false};
    std::atomic<bool> backingConfigured_{false};
    std::atomic<bool> backingMuted_{false};
    std::atomic<float> backingLevel_{1.0f};
    std::atomic<float> backingPeak_{0.0f};
    std::atomic<int32_t> lastError_{0};
    std::atomic<int32_t> state_{FT_JAM_STOPPED};
    std::atomic<uint32_t> sampleRate_{0};
    std::atomic<float> captureLatencyMs_{0.0f};
    std::atomic<float> renderLatencyMs_{0.0f};
    std::atomic<bool> lowLatency_{false};
    double backingCurrentGain_ = 1.0;  // backing RT
    float backingMeter_ = 0.0f;        // backing RT
    double backingRampCoeff_ = 0.0;

    // Tuner (analysis thread writes, any thread reads).
    std::atomic<float> tunerA4_{440.0f};
    std::atomic<float> tunerHz_{0.0f};
    std::atomic<int32_t> tunerNote_{-1};
    std::atomic<float> tunerCents_{0.0f};
    std::atomic<float> tunerConfidence_{0.0f};
    YinPitchDetector yin_;
    std::vector<float> tunerHistory_;
    std::vector<float> tunerDrain_;
    std::thread analysis_;
    UniqueHandle analysisStop_;
};

}  // namespace jam
}  // namespace ft
