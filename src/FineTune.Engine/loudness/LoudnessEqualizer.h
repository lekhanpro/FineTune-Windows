// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
// Stage 4: wideband loudness leveler.
//   mono downmix -> K-weighting -> 400 ms / 100 ms RMS detector (attack 25 / release 600)
//   -> GainComputer (target -12 dB, +6/-4 dB, soft knee) -> GainSmoother (250 / 3000 ms)
//   -> linear-interpolated gain over each hop, applied to every output channel.
#pragma once
#include <atomic>

#include "GainSmoother.h"
#include "KWeightingFilter.h"
#include "LoudnessDetector.h"

namespace ft {
namespace loudness {

class LoudnessEqualizer {
public:
    LoudnessEqualizer();

    /// Control thread, stream stopped.
    void prepare(double sampleRate, int channels);

    /// Any thread (atomic). Re-enabling restarts detector/gain state at 0 dB.
    void setEnabled(bool enabled) { enabled_.store(enabled, std::memory_order_release); }
    bool isEnabled() const { return enabled_.load(std::memory_order_acquire); }

    /// RT thread, in place.
    void process(float* interleaved, int frames);

    /// RT-safe full state reset (gain back to 0 dB).
    void resetState();

    /// Current applied gain in dB (for meters/tests; updated per hop).
    double currentGainDb() const { return static_cast<double>(publishedGainDb_.load(std::memory_order_relaxed)); }
    double smoothedLevelDb() const { return detector_.smoothedLevelDb(); }

private:
    KWeightingFilter kWeighting_;
    LoudnessDetector detector_;
    GainSmoother smoother_;
    std::atomic<bool> enabled_;
    std::atomic<float> publishedGainDb_;
    bool wasEnabled_;   // RT-owned
    int channels_;
    double gainLinear_;
    double gainStep_;
    int rampRemaining_;
};

}  // namespace loudness
}  // namespace ft
