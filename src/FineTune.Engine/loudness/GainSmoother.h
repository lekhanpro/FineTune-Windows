// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
// Per-hop asymmetric gain smoothing in dB: 250 ms when reducing gain (attack),
// 3000 ms when recovering/increasing gain (release); alpha = 1 - exp(-hopMs / timeMs).
#pragma once

namespace ft {
namespace loudness {

constexpr double kGainAttackMs = 250.0;
constexpr double kGainReleaseMs = 3000.0;

class GainSmoother {
public:
    GainSmoother();

    void prepare(double hopMs);
    void reset(double gainDb = 0.0) { currentDb_ = gainDb; }

    /// Advance one hop toward targetDb; returns the new smoothed gain (dB).
    double update(double targetDb);

    double currentDb() const { return currentDb_; }
    double attackAlpha() const { return attackAlpha_; }
    double releaseAlpha() const { return releaseAlpha_; }

private:
    double currentDb_;
    double attackAlpha_;
    double releaseAlpha_;
};

}  // namespace loudness
}  // namespace ft
