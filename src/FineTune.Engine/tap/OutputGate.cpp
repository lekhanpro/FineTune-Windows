// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
#include "OutputGate.h"

#include <cmath>

#include "../dsp/MathConstants.h"

namespace ft {
namespace tap {

OutputGate::OutputGate()
    : phase_(Phase::Armed), rampPosition_(0), rampSamples_(1), silenceHoldSamples_(1),
      silentSamples_(0) {
    prepare(48000.0);
}

void OutputGate::prepare(double sampleRate) {
    if (!(sampleRate > 0.0)) sampleRate = 48000.0;
    rampSamples_ = static_cast<int>(std::floor(sampleRate * kGateRampMs / 1000.0 + 0.5));
    if (rampSamples_ < 1) rampSamples_ = 1;
    silenceHoldSamples_ = static_cast<int>(std::floor(sampleRate * kGateSilenceHoldMs / 1000.0 + 0.5));
    if (silenceHoldSamples_ < 1) silenceHoldSamples_ = 1;
    reset();
}

void OutputGate::reset() {
    phase_ = Phase::Armed;
    rampPosition_ = 0;
    silentSamples_ = 0;
}

void OutputGate::forceOpen() {
    phase_ = Phase::Open;
    rampPosition_ = rampSamples_;
    silentSamples_ = 0;
}

float OutputGate::rampGain(double progress) {
    const double p = progress < 0.0 ? 0.0 : (progress > 1.0 ? 1.0 : progress);
    return static_cast<float>(0.5 * (1.0 - std::cos(kPi * p)));
}

void OutputGate::advance(float bufferPeak, int frames, float* gains) {
    if (frames <= 0) return;
    const bool hasSignal = bufferPeak > kGateSilenceThreshold;  // NaN -> silent

    if (hasSignal) {
        silentSamples_ = 0;
        if (phase_ == Phase::Armed) {
            phase_ = Phase::Ramping;
            rampPosition_ = 0;
        }
    } else if (phase_ != Phase::Armed) {
        // Saturating add (avoid overflow during very long silences).
        if (silentSamples_ < silenceHoldSamples_) {
            const int remaining = silenceHoldSamples_ - silentSamples_;
            silentSamples_ += frames < remaining ? frames : remaining;
        }
        if (silentSamples_ >= silenceHoldSamples_) {
            reset();
        }
    }

    switch (phase_) {
        case Phase::Armed:
            for (int i = 0; i < frames; ++i) gains[i] = 0.0f;
            break;
        case Phase::Open:
            for (int i = 0; i < frames; ++i) gains[i] = 1.0f;
            break;
        case Phase::Ramping: {
            int i = 0;
            for (; i < frames; ++i) {
                gains[i] = rampGain(static_cast<double>(rampPosition_) / static_cast<double>(rampSamples_));
                if (++rampPosition_ >= rampSamples_) {
                    rampPosition_ = rampSamples_;
                    phase_ = Phase::Open;
                    ++i;
                    break;
                }
            }
            for (; i < frames; ++i) gains[i] = 1.0f;
            break;
        }
    }
}

}  // namespace tap
}  // namespace ft
