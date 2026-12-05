// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
#include "GainSmoother.h"

#include <cmath>

#include "../dsp/MathConstants.h"
#include "LoudnessDetector.h"

namespace ft {
namespace loudness {

GainSmoother::GainSmoother() : currentDb_(0.0), attackAlpha_(0.0), releaseAlpha_(0.0) {
    prepare(kAnalysisHopMs);
}

void GainSmoother::prepare(double hopMs) {
    attackAlpha_ = dsp::smoothingAlpha(hopMs, kGainAttackMs);
    releaseAlpha_ = dsp::smoothingAlpha(hopMs, kGainReleaseMs);
}

double GainSmoother::update(double targetDb) {
    if (!std::isfinite(targetDb)) targetDb = 0.0;
    const double alpha = targetDb < currentDb_ ? attackAlpha_ : releaseAlpha_;
    currentDb_ += alpha * (targetDb - currentDb_);
    if (!std::isfinite(currentDb_)) currentDb_ = 0.0;
    return currentDb_;
}

}  // namespace loudness
}  // namespace ft
