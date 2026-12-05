// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
// Stage 2: per-app 10-band graphic EQ (cascaded RBJ peaking biquads, Q = 1.4).
#pragma once
#include "BiquadProcessor.h"

namespace ft {
namespace dsp {

constexpr int kEQBandCount = 10;
constexpr double kEQFrequencies[kEQBandCount] = {31.25, 62.5, 125.0, 250.0, 500.0,
                                                 1000.0, 2000.0, 4000.0, 8000.0, 16000.0};
constexpr const char* kEQBandLabels[kEQBandCount] = {"32", "64", "125", "250", "500",
                                                     "1k", "2k", "4k", "8k", "16k"};
constexpr double kEQQ = 1.4;
constexpr double kEQMinGainDb = -12.0;
constexpr double kEQMaxGainDb = 12.0;

class EQProcessor {
public:
    EQProcessor();

    /// Control thread, stream stopped. Resets delay lines and re-designs coefficients
    /// for the new sample rate.
    void prepare(double sampleRate, int channels);

    /// Control thread. Gains are clamped to [-12, +12] dB (non-finite -> 0). Delay lines
    /// are not reset. A flat or disabled EQ is bypassed (zero RT cost).
    void setSettings(const float gainsDb[kEQBandCount], bool enabled);

    /// RT thread. In-place on interleaved frames.
    void process(float* interleaved, int frames) { biquads_.process(interleaved, frames); }

    /// RT-safe delay line reset (NaN recovery at chain level).
    void resetState() { biquads_.resetState(); }

    /// Pure design function: 10 peaking sections, Nyquist-guarded.
    static BiquadCascade designCascade(const float gainsDb[kEQBandCount], bool enabled, double sampleRate);

    bool isBypassed() const { return biquads_.isBypassed(); }
    double sampleRate() const { return sampleRate_; }
    int nanRecoveryCount() const { return biquads_.nanRecoveryCount(); }
    const BiquadProcessor& biquads() const { return biquads_; }

private:
    BiquadProcessor biquads_;
    double sampleRate_;
    float gainsDb_[kEQBandCount];
    bool enabled_;
};

}  // namespace dsp
}  // namespace ft
