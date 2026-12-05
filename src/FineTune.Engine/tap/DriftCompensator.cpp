// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
#include "DriftCompensator.h"

#include <cmath>
#include <cstring>

namespace ft {
namespace tap {

DriftCompensator::DriftCompensator()
    : channels_(0), sourceRate_(48000.0), destinationRate_(48000.0), nominalRatio_(1.0), ratio_(1.0),
      adjust_(0.0), integral_(0.0), targetFill_(0.0), smoothedFill_(0.0), mu_(0.0), primed_(false),
      controllerEnabled_(true), fillInitialized_(false), underruns_(0), overflowDrops_(0), stagingFrames_(0),
      stagingPos_(0), stagingCount_(0) {}

void DriftCompensator::prepare(int channels, double sourceRate, double destinationRate, int maxOutputFrames,
                               double targetLatencyMs) {
    channels_ = channels > 0 ? channels : 1;
    sourceRate_ = sourceRate > 0.0 ? sourceRate : 48000.0;
    destinationRate_ = destinationRate > 0.0 ? destinationRate : 48000.0;
    nominalRatio_ = sourceRate_ / destinationRate_;
    if (nominalRatio_ < 0.125) nominalRatio_ = 0.125;
    if (nominalRatio_ > 8.0) nominalRatio_ = 8.0;
    if (maxOutputFrames < 1) maxOutputFrames = 1;
    targetFill_ = targetLatencyMs > 0.0 ? sourceRate_ * targetLatencyMs / 1000.0 : 0.0;
    // Enough staging for one full callback at the maximum ratio plus slack.
    stagingFrames_ = static_cast<int>(std::ceil(maxOutputFrames * nominalRatio_ * (1.0 + kDriftMaxAdjust))) + 8;
    staging_.assign(static_cast<size_t>(stagingFrames_) * channels_, 0.0f);
    history_.assign(static_cast<size_t>(4) * channels_, 0.0f);
    reset();
}

void DriftCompensator::reset() {
    ratio_ = nominalRatio_;
    adjust_ = 0.0;
    integral_ = 0.0;
    smoothedFill_ = targetFill_;
    fillInitialized_ = false;
    mu_ = 0.0;
    primed_ = false;
    stagingPos_ = 0;
    stagingCount_ = 0;
    if (!history_.empty()) std::memset(&history_[0], 0, history_.size() * sizeof(float));
}

bool DriftCompensator::pullFrame(SpscRingBuffer& ring) {
    if (stagingPos_ >= stagingCount_) {
        const size_t got = ring.readFrames(&staging_[0], static_cast<size_t>(stagingFrames_),
                                           static_cast<size_t>(channels_));
        stagingPos_ = 0;
        stagingCount_ = static_cast<int>(got);
        if (got == 0) return false;
    }
    const int ch = channels_;
    // Shift history left by one frame and append the new frame as x2.
    std::memmove(&history_[0], &history_[ch], static_cast<size_t>(3 * ch) * sizeof(float));
    std::memcpy(&history_[3 * ch], &staging_[static_cast<size_t>(stagingPos_) * ch],
                static_cast<size_t>(ch) * sizeof(float));
    ++stagingPos_;
    return true;
}

void DriftCompensator::updateController(size_t fillFrames, int outFrames) {
    const double dt = static_cast<double>(outFrames) / destinationRate_;
    const double fill = static_cast<double>(fillFrames);
    if (!fillInitialized_) {
        smoothedFill_ = fill;
        fillInitialized_ = true;
    } else {
        const double a = 1.0 - std::exp(-dt / kDriftFillSmoothingSeconds);
        smoothedFill_ += a * (fill - smoothedFill_);
    }
    if (!controllerEnabled_ || targetFill_ <= 0.0) {
        adjust_ = 0.0;
        ratio_ = nominalRatio_;
        return;
    }
    // adjust (fraction) that removes the error in tauP seconds; integral with tauI.
    const double error = smoothedFill_ - targetFill_;          // input frames
    const double p = error / (sourceRate_ * kDriftProportionalSeconds);
    integral_ += p * (dt / kDriftIntegralSeconds);
    if (integral_ > kDriftMaxAdjust) integral_ = kDriftMaxAdjust;   // anti-windup
    if (integral_ < -kDriftMaxAdjust) integral_ = -kDriftMaxAdjust;
    double a = p + integral_;
    if (a > kDriftMaxAdjust) a = kDriftMaxAdjust;
    if (a < -kDriftMaxAdjust) a = -kDriftMaxAdjust;
    adjust_ = a;
    ratio_ = nominalRatio_ * (1.0 + adjust_);
}

int DriftCompensator::process(SpscRingBuffer& ring, float* out, int outFrames) {
    if (out == nullptr || outFrames <= 0 || channels_ <= 0 || staging_.empty()) return 0;
    const int ch = channels_;
    const size_t fill = ring.availableRead() / static_cast<size_t>(ch) +
                        static_cast<size_t>(stagingCount_ - stagingPos_);

    if (!primed_) {
        if (static_cast<double>(fill) >= targetFill_ && fill > 0) {
            primed_ = true;
            fillInitialized_ = false;
        } else {
            std::memset(out, 0, static_cast<size_t>(outFrames) * ch * sizeof(float));
            return 0;
        }
    }

    // Overflow guard: drop back to the target if the producer ran far ahead.
    if (targetFill_ > 0.0 && static_cast<double>(fill) > kDriftOverflowFactor * targetFill_) {
        const size_t excess = fill - static_cast<size_t>(targetFill_);
        size_t dropFromStaging = static_cast<size_t>(stagingCount_ - stagingPos_);
        if (dropFromStaging > excess) dropFromStaging = excess;
        stagingPos_ += static_cast<int>(dropFromStaging);
        ring.discard((excess - dropFromStaging) * static_cast<size_t>(ch));
        integral_ = 0.0;
        fillInitialized_ = false;
        ++overflowDrops_;
        updateController(static_cast<size_t>(targetFill_), outFrames);
    } else {
        updateController(fill, outFrames);
    }

    const double step = ratio_;
    for (int i = 0; i < outFrames; ++i) {
        while (mu_ >= 1.0) {
            if (!pullFrame(ring)) {
                // Underrun: silence for the rest of the buffer and re-prime.
                std::memset(out + static_cast<size_t>(i) * ch, 0,
                            static_cast<size_t>(outFrames - i) * ch * sizeof(float));
                ++underruns_;
                primed_ = false;
                return i;
            }
            mu_ -= 1.0;
        }
        const float t = static_cast<float>(mu_);
        float* o = out + static_cast<size_t>(i) * ch;
        const float* h = &history_[0];
        for (int c = 0; c < ch; ++c) {
            o[c] = hermite(h[c], h[ch + c], h[2 * ch + c], h[3 * ch + c], t);
        }
        mu_ += step;
    }
    return outFrames;
}

}  // namespace tap
}  // namespace ft
