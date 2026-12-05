// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
// Soft-knee static gain curve of the loudness equalizer.
//   level < target            : boost = min(target - level, maxBoost)
//                               (capped to lowLevelMaxBoost when level < noiseFloor)
//   level >= target           : soft-knee downward compression around
//                               threshold = target + compressionThresholdOffset,
//                               ratio 1.6, knee 8 dB, limited to maxCut.
#pragma once

namespace ft {
namespace loudness {

constexpr double kTargetLoudnessDb = -12.0;
constexpr double kMaxBoostDb = 6.0;
constexpr double kMaxCutDb = 4.0;
constexpr double kCompressionThresholdOffsetDb = 6.0;
constexpr double kCompressionRatio = 1.6;
constexpr double kCompressionKneeDb = 8.0;
constexpr double kNoiseFloorThresholdDb = -40.0;
constexpr double kLowLevelMaxBoostDb = 0.5;

class GainComputer {
public:
    /// Desired gain (dB) for a smoothed loudness level (dB). Pure / RT-safe.
    static double computeGainDb(double smoothedLevelDb);

    /// Soft-knee compressor gain reduction (<= 0 dB) for `levelDb`.
    static double compressionGainDb(double levelDb);
};

}  // namespace loudness
}  // namespace ft
