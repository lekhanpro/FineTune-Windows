// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
// Equal-power crossfade envelope used during device switches:
//   fade-in  gain = sin(pi/2 * p),  fade-out gain = cos(pi/2 * p),  p in [0, 1]
// so fadeIn(p)^2 + fadeOut(p)^2 == 1 (constant power when the old and new streams overlap).
// After a fade-out completes the multiplier holds at 0 until a fade-in or reset();
// after a fade-in completes it holds at 1. A new fade starts from the current multiplier
// (no jumps when reversing direction mid-fade). RT-owned; begin() may be called on the RT
// thread (AppDspChain forwards control-thread requests through an atomic mailbox).
#pragma once

namespace ft {
namespace tap {

constexpr double kDefaultCrossfadeMs = 50.0;

class CrossfadeState {
public:
    enum class Direction : int { None = 0, FadeIn = 1, FadeOut = 2 };

    CrossfadeState();

    void prepare(double sampleRate);
    /// Inactive, multiplier 1.
    void reset();
    /// Start a fade of `durationMs` (<= 0 => instantaneous). With `restart` the fade starts
    /// from its beginning (fade-in from 0, fade-out from 1) instead of from the current
    /// multiplier.
    void begin(Direction direction, double durationMs = kDefaultCrossfadeMs, bool restart = false);

    /// Per-sample multiplier; advances the envelope by one sample.
    float next();

    bool isActive() const { return active_; }
    Direction direction() const { return direction_; }
    double progress() const {
        return totalSamples_ > 0 ? static_cast<double>(position_) / static_cast<double>(totalSamples_) : 1.0;
    }
    float multiplier() const { return current_; }

    static float fadeInGain(double progress);
    static float fadeOutGain(double progress);

private:
    float evaluate() const;

    double sampleRate_;
    Direction direction_;
    bool active_;
    long position_;      // samples elapsed in the current fade
    long totalSamples_;  // fade length in samples (0 => instantaneous)
    float current_;
};

}  // namespace tap
}  // namespace ft
