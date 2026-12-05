// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
#include "BiquadMath.h"

#include <cmath>

#include "MathConstants.h"

namespace ft {
namespace dsp {
namespace BiquadMath {

namespace {

bool isFiniteValue(double x) { return std::isfinite(x); }

bool validDesign(double f, double q, double fs) {
    return isFiniteValue(f) && isFiniteValue(q) && isFiniteValue(fs) && fs > 0.0 && q > 0.0 && isBelowNyquist(f, fs);
}

BiquadCoeffs normalize(double b0, double b1, double b2, double a0, double a1, double a2) {
    if (!isFiniteValue(a0) || a0 == 0.0) return BiquadCoeffs::unity();
    const double inv = 1.0 / a0;
    BiquadCoeffs c;
    c.b0 = b0 * inv;
    c.b1 = b1 * inv;
    c.b2 = b2 * inv;
    c.a1 = a1 * inv;
    c.a2 = a2 * inv;
    if (!isFiniteValue(c.b0) || !isFiniteValue(c.b1) || !isFiniteValue(c.b2) || !isFiniteValue(c.a1) || !isFiniteValue(c.a2)) {
        return BiquadCoeffs::unity();
    }
    return c;
}

}  // namespace

bool isBelowNyquist(double frequency, double sampleRate) {
    return frequency > 0.0 && sampleRate > 0.0 && frequency < sampleRate * 0.5;
}

BiquadCoeffs peaking(double frequency, double q, double gainDb, double sampleRate) {
    if (!isFiniteValue(gainDb) || gainDb == 0.0 || !validDesign(frequency, q, sampleRate)) {
        return BiquadCoeffs::unity();
    }
    const double A = std::pow(10.0, gainDb / 40.0);
    const double w0 = kTwoPi * frequency / sampleRate;
    const double cw = std::cos(w0);
    const double alpha = std::sin(w0) / (2.0 * q);
    return normalize(1.0 + alpha * A, -2.0 * cw, 1.0 - alpha * A,
                     1.0 + alpha / A, -2.0 * cw, 1.0 - alpha / A);
}

BiquadCoeffs lowShelf(double frequency, double q, double gainDb, double sampleRate) {
    if (!isFiniteValue(gainDb) || gainDb == 0.0 || !validDesign(frequency, q, sampleRate)) {
        return BiquadCoeffs::unity();
    }
    const double A = std::pow(10.0, gainDb / 40.0);
    const double w0 = kTwoPi * frequency / sampleRate;
    const double cw = std::cos(w0);
    const double alpha = std::sin(w0) / (2.0 * q);
    const double k = 2.0 * std::sqrt(A) * alpha;
    const double b0 = A * ((A + 1.0) - (A - 1.0) * cw + k);
    const double b1 = 2.0 * A * ((A - 1.0) - (A + 1.0) * cw);
    const double b2 = A * ((A + 1.0) - (A - 1.0) * cw - k);
    const double a0 = (A + 1.0) + (A - 1.0) * cw + k;
    const double a1 = -2.0 * ((A - 1.0) + (A + 1.0) * cw);
    const double a2 = (A + 1.0) + (A - 1.0) * cw - k;
    return normalize(b0, b1, b2, a0, a1, a2);
}

BiquadCoeffs highShelf(double frequency, double q, double gainDb, double sampleRate) {
    if (!isFiniteValue(gainDb) || gainDb == 0.0 || !validDesign(frequency, q, sampleRate)) {
        return BiquadCoeffs::unity();
    }
    const double A = std::pow(10.0, gainDb / 40.0);
    const double w0 = kTwoPi * frequency / sampleRate;
    const double cw = std::cos(w0);
    const double alpha = std::sin(w0) / (2.0 * q);
    const double k = 2.0 * std::sqrt(A) * alpha;
    const double b0 = A * ((A + 1.0) + (A - 1.0) * cw + k);
    const double b1 = -2.0 * A * ((A - 1.0) + (A + 1.0) * cw);
    const double b2 = A * ((A + 1.0) + (A - 1.0) * cw - k);
    const double a0 = (A + 1.0) - (A - 1.0) * cw + k;
    const double a1 = 2.0 * ((A - 1.0) - (A + 1.0) * cw);
    const double a2 = (A + 1.0) - (A - 1.0) * cw - k;
    return normalize(b0, b1, b2, a0, a1, a2);
}

BiquadCoeffs highPass(double frequency, double q, double sampleRate) {
    if (!validDesign(frequency, q, sampleRate)) return BiquadCoeffs::unity();
    const double w0 = kTwoPi * frequency / sampleRate;
    const double cw = std::cos(w0);
    const double alpha = std::sin(w0) / (2.0 * q);
    return normalize((1.0 + cw) * 0.5, -(1.0 + cw), (1.0 + cw) * 0.5,
                     1.0 + alpha, -2.0 * cw, 1.0 - alpha);
}

BiquadCoeffs neutral(double frequency, double q, double sampleRate) {
    if (!validDesign(frequency, q, sampleRate)) return BiquadCoeffs::unity();
    const double w0 = kTwoPi * frequency / sampleRate;
    const double cw = std::cos(w0);
    const double alpha = std::sin(w0) / (2.0 * q);
    const double a0 = 1.0 + alpha;
    BiquadCoeffs c;
    c.b0 = 1.0;
    c.a1 = -2.0 * cw / a0;
    c.a2 = (1.0 - alpha) / a0;
    c.b1 = c.a1;
    c.b2 = c.a2;
    if (!isFiniteValue(c.a1) || !isFiniteValue(c.a2)) return BiquadCoeffs::unity();
    return c;
}

double prewarp(double frequency, double fsSrc, double fsDst) {
    if (!isFiniteValue(frequency) || !isFiniteValue(fsSrc) || !isFiniteValue(fsDst) || fsSrc <= 0.0 || fsDst <= 0.0) {
        return 0.0;
    }
    if (!isBelowNyquist(frequency, fsSrc)) return 0.0;
    const double fAnalog = (fsSrc / kPi) * std::tan(kPi * frequency / fsSrc);
    if (!isFiniteValue(fAnalog) || fAnalog <= 0.0) return 0.0;
    return (fsDst / kPi) * std::atan(kPi * fAnalog / fsDst);
}

double magnitude(const BiquadCoeffs& c, double frequency, double sampleRate) {
    const double w = kTwoPi * frequency / sampleRate;
    const double c1 = std::cos(w), s1 = std::sin(w);
    const double c2 = std::cos(2.0 * w), s2 = std::sin(2.0 * w);
    // e^{-jw} = c1 - j s1
    const double nr = c.b0 + c.b1 * c1 + c.b2 * c2;
    const double ni = -(c.b1 * s1 + c.b2 * s2);
    const double dr = 1.0 + c.a1 * c1 + c.a2 * c2;
    const double di = -(c.a1 * s1 + c.a2 * s2);
    const double num = nr * nr + ni * ni;
    const double den = dr * dr + di * di;
    if (!(den > 0.0)) return 0.0;
    return std::sqrt(num / den);
}

double magnitudeDb(const BiquadCoeffs& c, double frequency, double sampleRate) {
    const double m = magnitude(c, frequency, sampleRate);
    if (!(m > 1e-15)) return -300.0;
    return 20.0 * std::log10(m);
}

double cascadeMagnitudeDb(const BiquadCoeffs* sections, int count, double frequency, double sampleRate) {
    double db = 0.0;
    for (int i = 0; i < count; ++i) db += magnitudeDb(sections[i], frequency, sampleRate);
    return db;
}

bool isStable(const BiquadCoeffs& c) {
    // Jury / stability triangle for 1 + a1 z^-1 + a2 z^-2.
    return std::fabs(c.a2) < 1.0 && std::fabs(c.a1) < 1.0 + c.a2;
}

}  // namespace BiquadMath
}  // namespace dsp
}  // namespace ft
