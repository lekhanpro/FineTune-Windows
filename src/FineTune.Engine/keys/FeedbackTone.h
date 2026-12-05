// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// Subtle volume "pop" played after a media-key volume step (spec §5), throttled to one per
// 0.15 s. The click is synthesized once per call into one of four rotating in-memory WAV
// buffers (PlaySound SND_MEMORY|SND_ASYNC requires the buffer to outlive playback; the
// throttle guarantees a buffer is never reused while still playing).
// Amplitude: callers pass the gain (1 for hardware/DDC tiers whose endpoint volume
// already attenuates; slider^2 for software-tier outputs).
#pragma once
#include <array>
#include <cstdint>
#include <mutex>
#include <vector>

namespace ft {
namespace keys {

class FeedbackTone {
public:
    static constexpr uint32_t kThrottleMs = 150;
    static constexpr uint32_t kSampleRate = 44100;
    static constexpr uint32_t kDurationMs = 45;

    FeedbackTone() = default;
    /// Stops a click still playing from one of our buffers before the buffers are freed.
    ~FeedbackTone();
    FeedbackTone(const FeedbackTone&) = delete;
    FeedbackTone& operator=(const FeedbackTone&) = delete;

    /// Returns false when throttled or playback failed.
    bool play(float gain);
    /// Builds a 16-bit mono PCM WAV image of the click (pure; unit-testable).
    static std::vector<uint8_t> synthesize(float gain);

private:
    std::mutex mutex_;
    std::array<std::vector<uint8_t>, 4> buffers_;
    size_t next_ = 0;
    uint64_t lastPlayMs_ = 0;
};

}  // namespace keys
}  // namespace ft
