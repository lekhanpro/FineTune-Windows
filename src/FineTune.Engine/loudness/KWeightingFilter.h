// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
// ITU-R BS.1770 K-weighting sidechain filter (mono, Transposed Direct Form II):
//   stage 1: high shelf +4.0 dB @ 1500 Hz, Q = 1/sqrt(2)
//   stage 2: 2nd-order Butterworth high-pass @ 38 Hz, Q = 1/sqrt(2)
#pragma once
#include "../dsp/BiquadCoeffs.h"

namespace ft {
namespace loudness {

constexpr double kKWeightShelfFrequency = 1500.0;
constexpr double kKWeightShelfGainDb = 4.0;
constexpr double kKWeightHighPassFrequency = 38.0;

class KWeightingFilter {
public:
    KWeightingFilter();

    /// Control thread / prepare-time.
    void prepare(double sampleRate);
    /// RT-safe.
    void reset();

    /// RT-safe: filter one mono sample.
    double process(double x) {
        double y = shelf_.b0 * x + s1_[0];
        s1_[0] = shelf_.b1 * x - shelf_.a1 * y + s1_[1];
        s1_[1] = shelf_.b2 * x - shelf_.a2 * y;
        const double x2 = y;
        y = highPass_.b0 * x2 + s2_[0];
        s2_[0] = highPass_.b1 * x2 - highPass_.a1 * y + s2_[1];
        s2_[1] = highPass_.b2 * x2 - highPass_.a2 * y;
        return y;
    }

    /// Flush denormal-range / non-finite state (call once per buffer).
    void sanitize();

    const dsp::BiquadCoeffs& shelf() const { return shelf_; }
    const dsp::BiquadCoeffs& highPass() const { return highPass_; }

private:
    dsp::BiquadCoeffs shelf_;
    dsp::BiquadCoeffs highPass_;
    double s1_[2];
    double s2_[2];
};

}  // namespace loudness
}  // namespace ft
