// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// One physical render destination of an app tap (spec §2 Tier A step 3):
//   * IAudioClient3::InitializeSharedAudioStream at the engine's minimum period
//     (low-latency, event driven); falls back to IAudioClient::Initialize, shared,
//     event driven, 10 ms buffer,
//   * a dedicated MMCSS "Pro Audio" render thread that pulls processed frames from this
//     destination's SpscRingBuffer through a DriftCompensator (source -> device rate and
//     capture/render clock drift), adapts channels and converts to the device mix format
//     (float32 / PCM16 / PCM24 / PCM32),
//   * AUDCLNT_E_DEVICE_INVALIDATED (unplug, format change, BT profile switch) marks the
//     endpoint failed; the control thread rebuilds it.
// The ring's producer is the capture thread of the owning AppTap.
#pragma once
#include <atomic>
#include <cstdint>
#include <string>
#include <thread>
#include <vector>

#include "../src/Common.h"
#include "../wasapi/DeviceInspector.h"
#include "DriftCompensator.h"
#include "SpscRingBuffer.h"

namespace ft {
namespace tap {

class RenderEndpoint {
public:
    static constexpr double kDefaultTargetLatencyMs = 30.0;
    static constexpr double kRingSeconds = 0.5;

    RenderEndpoint() = default;
    ~RenderEndpoint();
    RenderEndpoint(const RenderEndpoint&) = delete;
    RenderEndpoint& operator=(const RenderEndpoint&) = delete;

    /// Control thread. `sourceChannels` / `sourceRate` describe what the producer writes.
    HRESULT open(IMMDevice* device, const std::wstring& uid, int sourceChannels, double sourceRate,
                 double targetLatencyMs = kDefaultTargetLatencyMs);
    HRESULT start();
    void stop();

    SpscRingBuffer& ring() { return ring_; }
    const std::wstring& uid() const { return uid_; }
    int sourceChannels() const { return sourceChannels_; }
    uint32_t deviceRate() const { return format_.sampleRate; }
    uint16_t deviceChannels() const { return format_.channels; }
    bool lowLatency() const { return lowLatency_; }
    bool failed() const { return failed_.load(std::memory_order_acquire); }
    bool running() const { return thread_.joinable(); }
    /// Estimated output latency (ring fill target + device buffer) in ms, valid after open().
    double latencyMs() const { return latencyMs_; }

    /// Channel adaptation + sample conversion of `frames` source frames into a device
    /// buffer (pure; unit-testable). `fmt` must be valid.
    static void writeFrames(const float* src, int srcChannels, uint8_t* dst, const wasapi::FormatSummary& fmt,
                            uint32_t frames);

private:
    void renderThread();

    std::wstring uid_;
    ComPtr<IAudioClient> client_;
    ComPtr<IAudioRenderClient> render_;
    UniqueHandle sampleEvent_;
    UniqueHandle stopEvent_;
    std::thread thread_;
    SpscRingBuffer ring_;
    DriftCompensator drift_;
    std::vector<float> scratch_;
    wasapi::FormatSummary format_;
    uint32_t bufferFrames_ = 0;
    double latencyMs_ = 0.0;
    int sourceChannels_ = 2;
    bool lowLatency_ = false;
    std::atomic<bool> failed_{false};
};

}  // namespace tap
}  // namespace ft
