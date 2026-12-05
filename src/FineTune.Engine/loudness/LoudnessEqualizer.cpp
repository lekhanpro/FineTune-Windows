// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
#include "LoudnessEqualizer.h"

#include <cmath>

#include "../dsp/MathConstants.h"
#include "GainComputer.h"

namespace ft {
namespace loudness {

LoudnessEqualizer::LoudnessEqualizer()
    : enabled_(false), publishedGainDb_(0.0f), wasEnabled_(false), channels_(0), gainLinear_(1.0),
      gainStep_(0.0), rampRemaining_(0) {}

void LoudnessEqualizer::prepare(double sampleRate, int channels) {
    channels_ = channels > 0 ? channels : 0;
    kWeighting_.prepare(sampleRate);
    detector_.prepare(sampleRate);
    smoother_.prepare(kAnalysisHopMs);
    resetState();
}

void LoudnessEqualizer::resetState() {
    kWeighting_.reset();
    detector_.reset();
    smoother_.reset(0.0);
    gainLinear_ = 1.0;
    gainStep_ = 0.0;
    rampRemaining_ = 0;
    publishedGainDb_.store(0.0f, std::memory_order_relaxed);
}

void LoudnessEqualizer::process(float* interleaved, int frames) {
    const bool enabled = isEnabled();
    if (!enabled) {
        wasEnabled_ = false;
        return;
    }
    if (!wasEnabled_) {
        resetState();
        wasEnabled_ = true;
    }
    if (interleaved == nullptr || frames <= 0 || channels_ <= 0) return;

    const int ch = channels_;
    const double invCh = 1.0 / static_cast<double>(ch);
    const int hop = detector_.hopSamples();
    float* p = interleaved;
    for (int i = 0; i < frames; ++i, p += ch) {
        double mono = 0.0;
        for (int c = 0; c < ch; ++c) mono += static_cast<double>(p[c]);
        mono *= invCh;
        if (!std::isfinite(mono)) mono = 0.0;
        const double k = kWeighting_.process(mono);
        if (detector_.push(k * k)) {
            const double targetDb = GainComputer::computeGainDb(detector_.smoothedLevelDb());
            const double smoothedDb = smoother_.update(targetDb);
            const double targetLinear = dsp::dbToLinear(smoothedDb);
            gainStep_ = (targetLinear - gainLinear_) / static_cast<double>(hop);
            rampRemaining_ = hop;
            publishedGainDb_.store(static_cast<float>(smoothedDb), std::memory_order_relaxed);
        }
        if (rampRemaining_ > 0) {
            gainLinear_ += gainStep_;
            if (--rampRemaining_ == 0) gainLinear_ = dsp::dbToLinear(smoother_.currentDb());
        }
        const float g = static_cast<float>(gainLinear_);
        for (int c = 0; c < ch; ++c) p[c] *= g;
    }
    kWeighting_.sanitize();
}

}  // namespace loudness
}  // namespace ft
