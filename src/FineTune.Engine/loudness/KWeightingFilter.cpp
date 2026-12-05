// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
#include "KWeightingFilter.h"

#include <cmath>

#include "../dsp/BiquadMath.h"
#include "../dsp/MathConstants.h"

namespace ft {
namespace loudness {

KWeightingFilter::KWeightingFilter()
    : shelf_(dsp::BiquadCoeffs::unity()), highPass_(dsp::BiquadCoeffs::unity()) {
    reset();
}

void KWeightingFilter::prepare(double sampleRate) {
    shelf_ = dsp::BiquadMath::highShelf(kKWeightShelfFrequency, kInvSqrt2, kKWeightShelfGainDb, sampleRate);
    highPass_ = dsp::BiquadMath::highPass(kKWeightHighPassFrequency, kInvSqrt2, sampleRate);
    reset();
}

void KWeightingFilter::reset() {
    s1_[0] = s1_[1] = 0.0;
    s2_[0] = s2_[1] = 0.0;
}

void KWeightingFilter::sanitize() {
    double* all[4] = {&s1_[0], &s1_[1], &s2_[0], &s2_[1]};
    for (int i = 0; i < 4; ++i) {
        const double v = *all[i];
        if (!std::isfinite(v)) {
            reset();
            return;
        }
        if (std::fabs(v) < 1e-30) *all[i] = 0.0;
    }
}

}  // namespace loudness
}  // namespace ft
