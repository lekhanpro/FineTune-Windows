// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Algorithm after Jezar's public-domain Freeverb.
#include "FreeverbReverb.h"

#include <cmath>
#include <cstddef>

#include "../dsp/MathConstants.h"

namespace ft {
namespace jam {

namespace {
const int kCombTuning[FreeverbReverb::kCombCount] = {1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617};
const int kAllpassTuning[FreeverbReverb::kAllpassCount] = {556, 441, 341, 225};

int scaledLength(int samplesAt44k, double fs) {
    const long n = std::lround(static_cast<double>(samplesAt44k) * fs / 44100.0);
    return n < 1 ? 1 : static_cast<int>(n);
}

inline float flushDenormal(float v) { return std::fabs(v) < 1e-20f ? 0.0f : v; }

float clamp01(float v, float fallback) {
    if (!std::isfinite(v)) return fallback;
    return dsp::clampValue(v, 0.0f, 1.0f);
}
}  // namespace

FreeverbReverb::FreeverbReverb()
    : sampleRate_(0.0), enabled_(false), mix_(0.25f), room_(0.5f), damp_(0.5f), width_(1.0f), wasEnabled_(false) {
    prepare(48000.0);
}

void FreeverbReverb::prepare(double sampleRate) {
    sampleRate_ = sampleRate > 0.0 ? sampleRate : 48000.0;
    for (int i = 0; i < kCombCount; ++i) {
        combL_[i].buffer.assign(static_cast<size_t>(scaledLength(kCombTuning[i], sampleRate_)), 0.0f);
        combR_[i].buffer.assign(static_cast<size_t>(scaledLength(kCombTuning[i] + kStereoSpread, sampleRate_)), 0.0f);
    }
    for (int i = 0; i < kAllpassCount; ++i) {
        allpassL_[i].buffer.assign(static_cast<size_t>(scaledLength(kAllpassTuning[i], sampleRate_)), 0.0f);
        allpassR_[i].buffer.assign(static_cast<size_t>(scaledLength(kAllpassTuning[i] + kStereoSpread, sampleRate_)), 0.0f);
    }
    reset();
}

void FreeverbReverb::reset() {
    for (int i = 0; i < kCombCount; ++i) {
        for (float& v : combL_[i].buffer) v = 0.0f;
        for (float& v : combR_[i].buffer) v = 0.0f;
        combL_[i].index = combR_[i].index = 0;
        combL_[i].store = combR_[i].store = 0.0f;
    }
    for (int i = 0; i < kAllpassCount; ++i) {
        for (float& v : allpassL_[i].buffer) v = 0.0f;
        for (float& v : allpassR_[i].buffer) v = 0.0f;
        allpassL_[i].index = allpassR_[i].index = 0;
    }
}

void FreeverbReverb::setMix(float v) { mix_.store(clamp01(v, 0.0f), std::memory_order_relaxed); }
void FreeverbReverb::setRoomSize(float v) { room_.store(clamp01(v, 0.5f), std::memory_order_relaxed); }
void FreeverbReverb::setDamping(float v) { damp_.store(clamp01(v, 0.5f), std::memory_order_relaxed); }
void FreeverbReverb::setWidth(float v) { width_.store(clamp01(v, 1.0f), std::memory_order_relaxed); }

float FreeverbReverb::processComb(Comb& c, float input, float feedback, float damp1, float damp2) {
    float* buf = c.buffer.data();
    const float output = buf[c.index];
    c.store = flushDenormal(output * damp2 + c.store * damp1);
    buf[c.index] = flushDenormal(input + c.store * feedback);
    if (++c.index >= static_cast<int>(c.buffer.size())) c.index = 0;
    return output;
}

float FreeverbReverb::processAllpass(Allpass& a, float input) {
    float* buf = a.buffer.data();
    const float bufout = buf[a.index];
    const float output = -input + bufout;
    buf[a.index] = flushDenormal(input + bufout * kAllpassFeedback);
    if (++a.index >= static_cast<int>(a.buffer.size())) a.index = 0;
    return output;
}

void FreeverbReverb::process(float* x, int frames, int channels) {
    if (x == nullptr || frames <= 0 || channels <= 0) return;
    const bool enabled = enabled_.load(std::memory_order_relaxed);
    if (!enabled) {
        if (wasEnabled_) {
            reset();  // a later re-enable must not replay a stale tail
            wasEnabled_ = false;
        }
        return;
    }
    wasEnabled_ = true;
    const float mix = mix_.load(std::memory_order_relaxed);
    const float feedback = feedbackFor(room_.load(std::memory_order_relaxed));
    const float damp1 = damp_.load(std::memory_order_relaxed) * kScaleDamp;
    const float damp2 = 1.0f - damp1;
    const float width = width_.load(std::memory_order_relaxed);
    const float wet = mix * kScaleWet;
    const float wet1 = wet * (width * 0.5f + 0.5f);
    const float wet2 = wet * ((1.0f - width) * 0.5f);
    const float dry = 1.0f - mix;

    for (int f = 0; f < frames; ++f) {
        float* frame = x + static_cast<size_t>(f) * channels;
        const float inL = frame[0];
        const float inR = channels >= 2 ? frame[1] : inL;
        float in = (inL + inR) * kFixedGain;
        if (!dsp::isFiniteSample(in)) in = 0.0f;
        float outL = 0.0f, outR = 0.0f;
        for (int i = 0; i < kCombCount; ++i) {
            outL += processComb(combL_[i], in, feedback, damp1, damp2);
            outR += processComb(combR_[i], in, feedback, damp1, damp2);
        }
        for (int i = 0; i < kAllpassCount; ++i) {
            outL = processAllpass(allpassL_[i], outL);
            outR = processAllpass(allpassR_[i], outR);
        }
        const float wetL = outL * wet1 + outR * wet2;
        const float wetR = outR * wet1 + outL * wet2;
        if (channels >= 2) {
            frame[0] = inL * dry + wetL;
            frame[1] = inR * dry + wetR;
        } else {
            frame[0] = inL * dry + 0.5f * (wetL + wetR);
        }
    }
}

}  // namespace jam
}  // namespace ft
