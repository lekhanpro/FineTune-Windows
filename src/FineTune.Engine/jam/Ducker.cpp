// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0.
#include "Ducker.h"

#include <cmath>
#include <cstddef>

#include "../dsp/MathConstants.h"

namespace ft {
namespace jam {

Ducker::Ducker()
    : sampleRate_(48000.0),
      detectorCoeff_(0.0),
      enabled_(false),
      depthDb_(12.0f),
      thresholdDb_(kDefaultThresholdDb),
      gainOut_(1.0f),
      gainDbOut_(0.0f),
      envelope_(0.0),
      currentDb_(0.0) {
    prepare(48000.0);
}

void Ducker::prepare(double sampleRate) {
    sampleRate_ = sampleRate > 0.0 ? sampleRate : 48000.0;
    detectorCoeff_ = std::exp(-1.0 / (kDetectorReleaseMs * 0.001 * sampleRate_));
    reset();
}

void Ducker::reset() {
    envelope_ = 0.0;
    currentDb_ = 0.0;
    gainOut_.store(1.0f, std::memory_order_relaxed);
    gainDbOut_.store(0.0f, std::memory_order_relaxed);
}

void Ducker::setDepthDb(float db) {
    if (!std::isfinite(db)) db = 0.0f;
    depthDb_.store(dsp::clampValue(db, 0.0f, kMaxDepthDb), std::memory_order_relaxed);
}

void Ducker::setThresholdDb(float db) {
    if (!std::isfinite(db)) db = kDefaultThresholdDb;
    thresholdDb_.store(dsp::clampValue(db, -80.0f, 0.0f), std::memory_order_relaxed);
}

float Ducker::processSidechain(const float* x, int frames, int channels, float* gainsOut) {
    if (frames <= 0) return gain();
    const bool enabled = enabled_.load(std::memory_order_relaxed);
    const double depth = enabled ? static_cast<double>(depthDb_.load(std::memory_order_relaxed)) : 0.0;
    const double threshold = dsp::dbToLinear(thresholdDb_.load(std::memory_order_relaxed));
    // Linear-in-dB slew rates: a full-depth move takes exactly attack / release time.
    const double fullDepth = depth > 0.0 ? depth : static_cast<double>(kMaxDepthDb);
    const double attackStep = fullDepth / (kAttackMs * 0.001 * sampleRate_);
    const double releaseStep = fullDepth / (kReleaseMs * 0.001 * sampleRate_);
    double g = dsp::dbToLinear(currentDb_);
    for (int f = 0; f < frames; ++f) {
        double level = 0.0;
        if (x != nullptr && channels > 0) {
            const float* frame = x + static_cast<size_t>(f) * channels;
            for (int c = 0; c < channels; ++c) {
                const double a = std::fabs(static_cast<double>(frame[c]));
                if (a > level) level = a;
            }
            if (!(level <= 1e30)) level = 0.0;
        }
        envelope_ = level > envelope_ ? level : envelope_ * detectorCoeff_;
        const double target = (enabled && envelope_ > threshold) ? -depth : 0.0;
        if (currentDb_ > target) {
            currentDb_ -= attackStep;
            if (currentDb_ < target) currentDb_ = target;
        } else if (currentDb_ < target) {
            currentDb_ += releaseStep;
            if (currentDb_ > target) currentDb_ = target;
        }
        if (gainsOut != nullptr) {
            g = dsp::dbToLinear(currentDb_);
            gainsOut[f] = static_cast<float>(g);
        }
    }
    g = dsp::dbToLinear(currentDb_);
    gainOut_.store(static_cast<float>(g), std::memory_order_relaxed);
    gainDbOut_.store(static_cast<float>(currentDb_), std::memory_order_relaxed);
    return static_cast<float>(g);
}

}  // namespace jam
}  // namespace ft
