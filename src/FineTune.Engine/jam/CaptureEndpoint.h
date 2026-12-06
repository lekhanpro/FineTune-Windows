// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// Low-latency shared-mode capture of one input endpoint for the Jam Room:
//   * IAudioClient3::InitializeSharedAudioStream at the engine's minimum period (event
//     driven); fallback IAudioClient::Initialize, shared, event driven, 10 ms buffer,
//   * a dedicated MMCSS "Pro Audio" thread converts each packet of the mix format
//     (float32 / float64 / PCM16 / PCM24 / PCM32) to interleaved float and hands it to the
//     RT packet handler (chunked to maxFramesPerCallback()),
//   * AUDCLNT_E_DEVICE_INVALIDATED (unplug, format change) marks the endpoint failed; the
//     owner restarts it.
// Windows only (WASAPI). Control methods on one control (MTA) thread.
#pragma once
#include <atomic>
#include <cstdint>
#include <thread>
#include <vector>

#include "../src/Common.h"
#include "../wasapi/DeviceInspector.h"

namespace ft {
namespace jam {

class CaptureEndpoint {
public:
    using PacketHandler = void (*)(void* context, const float* interleaved, uint32_t frames);

    CaptureEndpoint() = default;
    ~CaptureEndpoint();
    CaptureEndpoint(const CaptureEndpoint&) = delete;
    CaptureEndpoint& operator=(const CaptureEndpoint&) = delete;

    HRESULT open(IMMDevice* device);
    HRESULT start(PacketHandler handler, void* context);
    void stop();

    uint32_t sampleRate() const { return format_.sampleRate; }
    uint16_t channels() const { return format_.channels; }
    bool lowLatency() const { return lowLatency_; }
    bool failed() const { return failed_.load(std::memory_order_acquire); }
    HRESULT lastError() const { return lastError_.load(std::memory_order_acquire); }
    /// Capture period + reported stream latency in milliseconds.
    double latencyMs() const { return latencyMs_; }
    uint32_t maxFramesPerCallback() const { return chunkFrames_; }

    /// Pure: converts `frames` frames of `fmt` to interleaved float (unit-testable).
    static void toFloat(const uint8_t* src, const wasapi::FormatSummary& fmt, float* dst, uint32_t frames);

private:
    void captureThread();

    ComPtr<IAudioClient> client_;
    ComPtr<IAudioCaptureClient> capture_;
    UniqueHandle sampleEvent_;
    UniqueHandle stopEvent_;
    std::thread thread_;
    wasapi::FormatSummary format_;
    PacketHandler handler_ = nullptr;
    void* context_ = nullptr;
    std::vector<float> scratch_;
    uint32_t chunkFrames_ = 0;
    double latencyMs_ = 0.0;
    bool lowLatency_ = false;
    std::atomic<bool> failed_{false};
    std::atomic<HRESULT> lastError_{S_OK};
};

}  // namespace jam
}  // namespace ft
