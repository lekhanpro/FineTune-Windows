// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
// Shared math constants and small RT-safe helpers (portable: MSVC C++20 / g++ -std=c++1z).
#pragma once
#include <cmath>

namespace ft {

constexpr double kPi = 3.14159265358979323846264338327950288;
constexpr double kTwoPi = 2.0 * kPi;
constexpr double kHalfPi = 0.5 * kPi;
constexpr double kSqrt2 = 1.41421356237309504880168872420969808;
constexpr double kInvSqrt2 = 0.70710678118654752440084436210484904;
constexpr double kLn10 = 2.30258509299404568401799145468436421;

namespace dsp {

/// Floor used when converting silence to decibels.
constexpr double kMinusInfinityDb = -120.0;

template <typename T>
inline T clampValue(T v, T lo, T hi) {
    return v < lo ? lo : (v > hi ? hi : v);
}

inline double dbToLinear(double db) {
    return std::exp(db * (kLn10 / 20.0));
}

/// 20*log10(|x|) with a floor so silence maps to kMinusInfinityDb instead of -inf.
inline double linearToDb(double linear) {
    const double a = std::fabs(linear);
    if (!(a > 1e-6)) return kMinusInfinityDb;
    return 20.0 * std::log10(a);
}

/// 10*log10(power) with the same floor (power = mean square).
inline double powerToDb(double power) {
    if (!(power > 1e-12)) return kMinusInfinityDb;
    return 10.0 * std::log10(power);
}

/// One-pole smoothing coefficient alpha = 1 - exp(-stepMs / timeMs).
inline double smoothingAlpha(double stepMs, double timeMs) {
    if (!(timeMs > 0.0)) return 1.0;
    return 1.0 - std::exp(-stepMs / timeMs);
}

inline bool isFiniteSample(float x) {
    // Works for NaN (comparison false) and +/-Inf (fails the bound).
    return std::fabs(x) <= 3.4028234e38f;
}

}  // namespace dsp
}  // namespace ft
