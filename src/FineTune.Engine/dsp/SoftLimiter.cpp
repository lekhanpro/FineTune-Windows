// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
#include "SoftLimiter.h"

#include <cmath>

namespace ft {
namespace dsp {

bool SoftLimiter::needsLimiting(const float* samples, int count) {
    if (samples == nullptr) return false;
    const float t = kThreshold;
    for (int i = 0; i < count; ++i) {
        // !(a <= t) is true for |x| > t and for NaN.
        if (!(std::fabs(samples[i]) <= t)) return true;
    }
    return false;
}

float SoftLimiter::processSample(float x) {
    const double t = static_cast<double>(kThreshold);
    const double h = 1.0 - t;  // headroom 0.05 (exactly ceiling - threshold)
    const double a = std::fabs(static_cast<double>(x));
    if (a <= t) return x;                       // includes +/-0 and denormals
    if (std::isnan(a)) return 0.0f;
    if (std::isinf(a)) return x > 0.0f ? 1.0f : -1.0f;
    const double over = a - t;
    double y = t + h * (over / (over + h));
    if (y > 1.0) y = 1.0;
    const float out = static_cast<float>(y);
    const float bounded = out > 1.0f ? 1.0f : out;
    return x < 0.0f ? -bounded : bounded;
}

void SoftLimiter::process(float* interleaved, int samples) {
    if (interleaved == nullptr || samples <= 0) return;
    if (!needsLimiting(interleaved, samples)) return;  // zero overhead path
    for (int i = 0; i < samples; ++i) interleaved[i] = processSample(interleaved[i]);
}

}  // namespace dsp
}  // namespace ft
