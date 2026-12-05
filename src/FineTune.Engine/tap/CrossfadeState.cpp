// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
#include "CrossfadeState.h"

#include <cmath>

#include "../dsp/MathConstants.h"

namespace ft {
namespace tap {

namespace {
double clamp01(double p) { return p < 0.0 ? 0.0 : (p > 1.0 ? 1.0 : p); }
}  // namespace

CrossfadeState::CrossfadeState()
    : sampleRate_(48000.0), direction_(Direction::None), active_(false), position_(0), totalSamples_(0),
      current_(1.0f) {}

void CrossfadeState::prepare(double sampleRate) {
    sampleRate_ = sampleRate > 0.0 ? sampleRate : 48000.0;
    reset();
}

void CrossfadeState::reset() {
    direction_ = Direction::None;
    active_ = false;
    position_ = 0;
    totalSamples_ = 0;
    current_ = 1.0f;
}

float CrossfadeState::fadeInGain(double progress) {
    if (progress >= 1.0) return 1.0f;
    if (progress <= 0.0) return 0.0f;
    return static_cast<float>(std::sin(kHalfPi * progress));
}

float CrossfadeState::fadeOutGain(double progress) {
    if (progress >= 1.0) return 0.0f;
    if (progress <= 0.0) return 1.0f;
    return static_cast<float>(std::cos(kHalfPi * progress));
}

float CrossfadeState::evaluate() const {
    const double p = progress();
    switch (direction_) {
        case Direction::FadeIn: return fadeInGain(p);
        case Direction::FadeOut: return fadeOutGain(p);
        case Direction::None: break;
    }
    return 1.0f;
}

void CrossfadeState::begin(Direction direction, double durationMs, bool restart) {
    if (direction == Direction::None) {
        reset();
        return;
    }
    // Start where the current multiplier is so reversing mid-fade is continuous.
    const double m = clamp01(static_cast<double>(current_));
    const double start = restart ? 0.0
                       : direction == Direction::FadeIn ? std::asin(m) / kHalfPi : std::acos(m) / kHalfPi;
    direction_ = direction;
    const double samples = durationMs > 0.0 && std::isfinite(durationMs) ? sampleRate_ * durationMs / 1000.0 : 0.0;
    if (samples < 1.0) {
        totalSamples_ = 0;
        position_ = 0;
        active_ = false;
    } else {
        totalSamples_ = static_cast<long>(std::floor(samples + 0.5));
        position_ = static_cast<long>(std::floor(clamp01(start) * static_cast<double>(totalSamples_) + 0.5));
        active_ = position_ < totalSamples_;
    }
    current_ = evaluate();
}

float CrossfadeState::next() {
    if (!active_) return current_;
    const float out = evaluate();
    if (++position_ >= totalSamples_) {
        position_ = totalSamples_;
        active_ = false;
        current_ = evaluate();  // exact hold value (0 or 1)
    } else {
        current_ = out;
    }
    return out;
}

}  // namespace tap
}  // namespace ft
