// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
#include "EQProcessor.h"

#include <cmath>

#include "BiquadMath.h"
#include "MathConstants.h"

namespace ft {
namespace dsp {

EQProcessor::EQProcessor() : sampleRate_(48000.0), enabled_(false) {
    for (int i = 0; i < kEQBandCount; ++i) gainsDb_[i] = 0.0f;
}

void EQProcessor::prepare(double sampleRate, int channels) {
    sampleRate_ = sampleRate > 0.0 ? sampleRate : 48000.0;
    biquads_.prepare(channels);
    biquads_.setCascade(designCascade(gainsDb_, enabled_, sampleRate_));
}

void EQProcessor::setSettings(const float gainsDb[kEQBandCount], bool enabled) {
    for (int i = 0; i < kEQBandCount; ++i) {
        float g = gainsDb != nullptr ? gainsDb[i] : 0.0f;
        if (!std::isfinite(g)) g = 0.0f;
        gainsDb_[i] = static_cast<float>(clampValue(static_cast<double>(g), kEQMinGainDb, kEQMaxGainDb));
    }
    enabled_ = enabled;
    biquads_.setCascade(designCascade(gainsDb_, enabled_, sampleRate_));
}

BiquadCascade EQProcessor::designCascade(const float gainsDb[kEQBandCount], bool enabled, double sampleRate) {
    BiquadCascade c;
    if (!enabled || gainsDb == nullptr) {
        c.bypass = true;
        return c;
    }
    // Band i always lives in section slot i so that the delay state of every band survives
    // other bands crossing 0 dB during slider drags. A flat band of an otherwise active EQ
    // uses the "neutral" section (exactly 0 dB, same poles) rather than unity: unity slots
    // hold zero state, so dropping a band to 0 dB would discard its delay state abruptly
    // (an audible click, and a violation of "do not zero delay buffers when gains change").
    // Bands at/above Nyquist stay hard unity (spec Nyquist guard).
    int active = 0;
    for (int i = 0; i < kEQBandCount; ++i) {
        double g = gainsDb[i];
        if (!std::isfinite(g)) g = 0.0;
        g = clampValue(g, kEQMinGainDb, kEQMaxGainDb);
        // Nyquist guard lives in BiquadMath::peaking (frequency >= fs/2 -> unity).
        c.sections[i] = BiquadMath::peaking(kEQFrequencies[i], kEQQ, g, sampleRate);
        if (!c.sections[i].isUnity()) ++active;
    }
    if (active > 0) {
        for (int i = 0; i < kEQBandCount; ++i) {
            if (c.sections[i].isUnity()) c.sections[i] = BiquadMath::neutral(kEQFrequencies[i], kEQQ, sampleRate);
        }
    }
    c.sectionCount = active == 0 ? 0 : kEQBandCount;
    c.preGain = 1.0;
    c.bypass = (active == 0);
    return c;
}

}  // namespace dsp
}  // namespace ft
