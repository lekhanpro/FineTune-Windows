// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
// RBJ Audio EQ Cookbook coefficient design + analysis helpers. Non-RT friendly (no alloc),
// so these may also be called from RT code if ever needed.
#pragma once
#include "BiquadCoeffs.h"

namespace ft {
namespace dsp {
namespace BiquadMath {

/// Peaking EQ. Returns unity when gain == 0 dB or when the design is invalid
/// (f <= 0, f >= fs/2 [Nyquist guard], q <= 0, fs <= 0, non-finite input).
BiquadCoeffs peaking(double frequency, double q, double gainDb, double sampleRate);

/// RBJ low shelf (shelf slope expressed through Q). Same guards as peaking().
BiquadCoeffs lowShelf(double frequency, double q, double gainDb, double sampleRate);

/// RBJ high shelf. Same guards as peaking().
BiquadCoeffs highShelf(double frequency, double q, double gainDb, double sampleRate);

/// RBJ 2nd-order high-pass. Unity when invalid / at or above Nyquist.
BiquadCoeffs highPass(double frequency, double q, double sampleRate);

/// "Neutral" section: the RBJ peaking / low-shelf / high-shelf design evaluated at
/// exactly 0 dB (A = 1), which reduces for all three types to b = a with
///   a1 = -2 cos(w0) / (1 + alpha),  a2 = (1 - alpha) / (1 + alpha).
/// Its response is exactly 1 at every frequency, but unlike unity() it keeps the poles of
/// the band, so delay state carried over from a non-zero gain decays smoothly instead of
/// being dropped (click-free slider drags through 0 dB). Unity when the design is invalid
/// (same guards as peaking(), including the Nyquist guard).
BiquadCoeffs neutral(double frequency, double q, double sampleRate);

/// Bilinear pre-warp of a frequency designed for fsSrc so it lands at the same analog
/// frequency when designed for fsDst (spec §3 Stage 3):
///   fAnalog = fsSrc/pi * tan(pi f / fsSrc);  fWarped = fsDst/pi * atan(pi fAnalog / fsDst)
/// Returns a value <= 0 when the input frequency is not representable at fsSrc
/// (f <= 0 or f >= fsSrc/2); callers must bypass such filters with unity.
double prewarp(double frequency, double fsSrc, double fsDst);

/// True when `frequency` is strictly inside (0, fs/2).
bool isBelowNyquist(double frequency, double sampleRate);

/// Complex response magnitude |H(e^jw)| of one section at `frequency`.
double magnitude(const BiquadCoeffs& c, double frequency, double sampleRate);

/// 20*log10 |H| of one section.
double magnitudeDb(const BiquadCoeffs& c, double frequency, double sampleRate);

/// Sum of dB responses of a cascade.
double cascadeMagnitudeDb(const BiquadCoeffs* sections, int count, double frequency, double sampleRate);

/// True when both poles lie strictly inside the unit circle (stability triangle test).
bool isStable(const BiquadCoeffs& c);

}  // namespace BiquadMath
}  // namespace dsp
}  // namespace ft
