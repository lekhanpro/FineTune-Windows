// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0.
#include "NoiseGate.h"

#include <cmath>
#include <cstddef>

#include "../dsp/MathConstants.h"

namespace ft {
namespace jam {

namespace {
double coeffFor(double ms, double fs) {
    // One-pole coefficient: y += (1 - c) * (x - y) reaches 63 % after `ms`.
    if (!(ms > 0.0) || !(fs > 0.0)) return 0.0;
    return std::exp(-1.0 / (ms * 0.001 * fs));
}
}  // namespace

NoiseGate::NoiseGate()
    : sampleRate_(48000.0),
      detectorCoeff_(0.0),
      attackCoeff_(0.0),
      releaseCoeff_(0.0),
      holdSamples_(0),
      floorGain_(dsp::dbToLinear(kFloorDb)),
      enabled_(false),
      thresholdDb_(-60.0f),
      gainOut_(1.0f),
      openOut_(true),
      envelope_(0.0),
      gain_(1.0),
      holdCounter_(0),
      open_(true) {
    prepare(48000.0);
}

void NoiseGate::prepare(double sampleRate) {
    sampleRate_ = sampleRate > 0.0 ? sampleRate : 48000.0;
    detectorCoeff_ = coeffFor(kDetectorReleaseMs, sampleRate_);
    attackCoeff_ = coeffFor(kAttackMs, sampleRate_);
    releaseCoeff_ = coeffFor(kReleaseMs, sampleRate_);
    holdSamples_ = static_cast<int>(std::lround(kHoldMs * 0.001 * sampleRate_));
    reset();
}

void NoiseGate::reset() {
    envelope_ = 0.0;
    gain_ = floorGain_;
    holdCounter_ = 0;
    open_ = false;
    gainOut_.store(static_cast<float>(gain_), std::memory_order_relaxed);
    openOut_.store(false, std::memory_order_relaxed);
}

void NoiseGate::setThresholdDb(float db) {
    if (!std::isfinite(db)) db = -60.0f;
    thresholdDb_.store(dsp::clampValue(db, kMinThresholdDb, kMaxThresholdDb), std::memory_order_relaxed);
}

void NoiseGate::process(float* x, int frames, int channels) {
    if (x == nullptr || frames <= 0 || channels <= 0) return;
    if (!enabled_.load(std::memory_order_relaxed)) {
        // Bypassed: keep the state "open" so enabling never starts with a hard mute.
        gain_ = 1.0;
        open_ = true;
        holdCounter_ = holdSamples_;
        gainOut_.store(1.0f, std::memory_order_relaxed);
        openOut_.store(true, std::memory_order_relaxed);
        return;
    }
    const double openThreshold = dsp::dbToLinear(thresholdDb_.load(std::memory_order_relaxed));
    const double closeThreshold = openThreshold * dsp::dbToLinear(-kHysteresisDb);
    for (int f = 0; f < frames; ++f) {
        float* frame = x + static_cast<size_t>(f) * channels;
        double level = 0.0;
        for (int c = 0; c < channels; ++c) {
            const double a = std::fabs(static_cast<double>(frame[c]));
            if (a > level) level = a;
        }
        if (!(level <= 1e30)) level = 0.0;  // NaN / Inf never opens the gate
        envelope_ = level > envelope_ ? level : envelope_ * detectorCoeff_;

        if (envelope_ >= openThreshold) {
            open_ = true;
            holdCounter_ = holdSamples_;
        } else if (open_ && envelope_ < closeThreshold) {
            if (holdCounter_ > 0) {
                --holdCounter_;
            } else {
                open_ = false;
            }
        }
        const double target = open_ ? 1.0 : floorGain_;
        const double c = target > gain_ ? attackCoeff_ : releaseCoeff_;
        gain_ = target + (gain_ - target) * c;
        const float g = static_cast<float>(gain_);
        for (int ch = 0; ch < channels; ++ch) frame[ch] *= g;
    }
    gainOut_.store(static_cast<float>(gain_), std::memory_order_relaxed);
    openOut_.store(open_, std::memory_order_relaxed);
}

}  // namespace jam
}  // namespace ft
