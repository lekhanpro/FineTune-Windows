// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
// Stage 6: RT-safe asymptotic soft limiter.
//   out(x) = sign(x) * (0.95 + 0.05 * (|x| - 0.95) / ((|x| - 0.95) + 0.05))  for |x| > 0.95
// Buffers whose peak is <= 0.95 are skipped entirely. Output is always within [-1, 1];
// NaN maps to 0 and +/-Inf to +/-1.
#pragma once

namespace ft {
namespace dsp {

class SoftLimiter {
public:
    static constexpr float kThreshold = 0.95f;
    static constexpr float kCeiling = 1.0f;
    static constexpr float kHeadroom = 0.05f;

    /// In-place over `samples` interleaved samples (frames * channels).
    static void process(float* interleaved, int samples);

    /// Limit a single sample.
    static float processSample(float x);

    /// max |x| (NaN counts as above threshold so it is sanitized).
    static bool needsLimiting(const float* samples, int count);
};

}  // namespace dsp
}  // namespace ft
