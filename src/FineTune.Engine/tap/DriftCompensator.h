// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
// Consumer-side fractional resampler for multi-device output (spec §2 Tier A, step 3).
// Each destination render client pulls from its own SpscRingBuffer through a
// DriftCompensator, which
//   * resamples with 4-point, 3rd-order Hermite interpolation at a variable ratio
//     (input frames consumed per output frame = nominal srcRate/dstRate * (1 + adjust)),
//   * runs a PI controller on the (smoothed) ring fill level so the buffer stays at the
//     target latency even when the source and destination clocks drift
//     (critically damped: tauP = 4 s, tauI = 16 s; |adjust| <= 0.5 %),
//   * primes (outputs silence) until the target fill is reached, re-primes after an
//     underrun, and drops excess frames if the fill exceeds 4x the target.
// prepare() allocates; process() is RT-safe (no alloc/lock).
#pragma once
#include <vector>

#include "SpscRingBuffer.h"

namespace ft {
namespace tap {

constexpr double kDriftMaxAdjust = 0.005;           // +/- 5000 ppm
constexpr double kDriftProportionalSeconds = 4.0;   // tauP
constexpr double kDriftIntegralSeconds = 16.0;      // tauI
constexpr double kDriftFillSmoothingSeconds = 0.5;  // EMA of the fill measurement
constexpr double kDriftOverflowFactor = 4.0;

class DriftCompensator {
public:
    DriftCompensator();

    /// Non-RT. `targetLatencyMs` is the steady-state ring fill (input side).
    void prepare(int channels, double sourceRate, double destinationRate, int maxOutputFrames,
                 double targetLatencyMs);

    /// Reset interpolator, controller and priming state (consumer thread or stopped).
    void reset();

    /// Consumer/RT thread. Fills out[outFrames * channels]. Returns the number of frames
    /// produced from real input; the remainder (on underrun/priming) is zero-filled.
    int process(SpscRingBuffer& ring, float* out, int outFrames);

    /// Disable the PI controller (fixed nominal ratio), e.g. for offline conversion.
    void setControllerEnabled(bool enabled) { controllerEnabled_ = enabled; }

    double nominalRatio() const { return nominalRatio_; }
    double currentRatio() const { return ratio_; }
    double currentAdjust() const { return adjust_; }
    double smoothedFillFrames() const { return smoothedFill_; }
    double targetFillFrames() const { return targetFill_; }
    bool isPrimed() const { return primed_; }
    int underrunCount() const { return underruns_; }
    int overflowDropCount() const { return overflowDrops_; }
    int channels() const { return channels_; }

    /// 4-point, 3rd-order Hermite (Catmull-Rom) interpolation between x0 and x1 at t in [0,1).
    static float hermite(float xm1, float x0, float x1, float x2, float t) {
        const float c0 = x0;
        const float c1 = 0.5f * (x1 - xm1);
        const float c2 = xm1 - 2.5f * x0 + 2.0f * x1 - 0.5f * x2;
        const float c3 = 0.5f * (x2 - xm1) + 1.5f * (x0 - x1);
        return ((c3 * t + c2) * t + c1) * t + c0;
    }

private:
    bool pullFrame(SpscRingBuffer& ring);
    void updateController(size_t fillFrames, int outFrames);

    int channels_;
    double sourceRate_;
    double destinationRate_;
    double nominalRatio_;
    double ratio_;
    double adjust_;
    double integral_;
    double targetFill_;
    double smoothedFill_;
    double mu_;
    bool primed_;
    bool controllerEnabled_;
    bool fillInitialized_;
    int underruns_;
    int overflowDrops_;
    int stagingFrames_;
    int stagingPos_;
    int stagingCount_;
    std::vector<float> staging_;  // stagingFrames_ * channels_
    std::vector<float> history_;  // 4 frames: [xm1, x0, x1, x2] each channels_ wide
};

}  // namespace tap
}  // namespace ft
