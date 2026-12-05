// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
#include "GainComputer.h"

#include <cmath>

namespace ft {
namespace loudness {

double GainComputer::compressionGainDb(double levelDb) {
    const double threshold = kTargetLoudnessDb + kCompressionThresholdOffsetDb;
    const double slope = 1.0 - 1.0 / kCompressionRatio;
    const double over = levelDb - threshold;
    const double halfKnee = kCompressionKneeDb * 0.5;
    if (over <= -halfKnee) return 0.0;
    if (over < halfKnee) {
        const double x = over + halfKnee;
        return -slope * x * x / (2.0 * kCompressionKneeDb);
    }
    return -slope * over;
}

double GainComputer::computeGainDb(double smoothedLevelDb) {
    if (!std::isfinite(smoothedLevelDb)) return 0.0;
    if (smoothedLevelDb < kTargetLoudnessDb) {
        double boost = kTargetLoudnessDb - smoothedLevelDb;
        if (boost > kMaxBoostDb) boost = kMaxBoostDb;
        if (smoothedLevelDb < kNoiseFloorThresholdDb && boost > kLowLevelMaxBoostDb) boost = kLowLevelMaxBoostDb;
        return boost;
    }
    double g = compressionGainDb(smoothedLevelDb);
    if (g < -kMaxCutDb) g = -kMaxCutDb;
    return g;
}

}  // namespace loudness
}  // namespace ft
