// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Shared helpers for the engine tests.
#pragma once
#include <cmath>
#include <cstdint>
#include <vector>

#include "../../src/FineTune.Engine/dsp/MathConstants.h"

namespace ft_test_util {

/// Deterministic white noise in [-amplitude, amplitude] (xorshift32).
class Noise {
public:
    explicit Noise(uint32_t seed = 0x12345678u) : s_(seed ? seed : 1u) {}
    float next(float amplitude = 1.0f) {
        s_ ^= s_ << 13;
        s_ ^= s_ >> 17;
        s_ ^= s_ << 5;
        const double u = static_cast<double>(s_) / 4294967295.0;  // [0,1]
        return static_cast<float>((2.0 * u - 1.0) * amplitude);
    }

private:
    uint32_t s_;
};

inline void fillSine(std::vector<float>& buf, int frames, int channels, double freq, double fs, double amp,
                     long startFrame = 0) {
    buf.resize(static_cast<size_t>(frames) * channels);
    for (int i = 0; i < frames; ++i) {
        const float v = static_cast<float>(amp * std::sin(ft::kTwoPi * freq * (startFrame + i) / fs));
        for (int c = 0; c < channels; ++c) buf[static_cast<size_t>(i) * channels + c] = v;
    }
}

inline bool allFinite(const float* x, size_t n) {
    for (size_t i = 0; i < n; ++i) {
        if (!std::isfinite(x[i])) return false;
    }
    return true;
}

inline float peakAbs(const float* x, size_t n) {
    float p = 0.0f;
    for (size_t i = 0; i < n; ++i) {
        const float a = std::fabs(x[i]);
        if (a > p) p = a;
    }
    return p;
}

inline double rms(const float* x, size_t n) {
    if (n == 0) return 0.0;
    double s = 0.0;
    for (size_t i = 0; i < n; ++i) s += static_cast<double>(x[i]) * x[i];
    return std::sqrt(s / static_cast<double>(n));
}

inline double toDb(double linear) { return 20.0 * std::log10(linear > 1e-30 ? linear : 1e-30); }

}  // namespace ft_test_util
