// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// Independent reference math for the adversarial tests. Deliberately does NOT use
// BiquadMath so that the engine's coefficient design is checked against a separate
// transcription of the RBJ Audio EQ Cookbook.
#pragma once
#include <cmath>
#include <complex>
#include <cstddef>
#include <cstdlib>
#include <limits>
#include <vector>

namespace ft_adv {

const double kPiRef = 3.14159265358979323846;

struct RefBiquad {
    double b0, b1, b2, a0, a1, a2;  // un-normalized
};

enum RefType { RefPeak, RefLowShelf, RefHighShelf, RefHighPass, RefUnity };

/// RBJ cookbook (unnormalized). Returns unity when f is not strictly inside (0, fs/2).
inline RefBiquad rbj(RefType type, double f, double q, double gainDb, double fs) {
    RefBiquad u = {1, 0, 0, 1, 0, 0};
    if (type == RefUnity || !(f > 0.0) || !(f < fs / 2.0) || !(q > 0.0)) return u;
    if (type != RefHighPass && gainDb == 0.0) return u;
    const double A = std::pow(10.0, gainDb / 40.0);
    const double w0 = 2.0 * kPiRef * f / fs;
    const double cw = std::cos(w0), sw = std::sin(w0);
    const double alpha = sw / (2.0 * q);
    RefBiquad r;
    switch (type) {
        case RefPeak:
            r.b0 = 1 + alpha * A; r.b1 = -2 * cw; r.b2 = 1 - alpha * A;
            r.a0 = 1 + alpha / A; r.a1 = -2 * cw; r.a2 = 1 - alpha / A;
            break;
        case RefLowShelf: {
            const double s = 2 * std::sqrt(A) * alpha;
            r.b0 = A * ((A + 1) - (A - 1) * cw + s);
            r.b1 = 2 * A * ((A - 1) - (A + 1) * cw);
            r.b2 = A * ((A + 1) - (A - 1) * cw - s);
            r.a0 = (A + 1) + (A - 1) * cw + s;
            r.a1 = -2 * ((A - 1) + (A + 1) * cw);
            r.a2 = (A + 1) + (A - 1) * cw - s;
            break;
        }
        case RefHighShelf: {
            const double s = 2 * std::sqrt(A) * alpha;
            r.b0 = A * ((A + 1) + (A - 1) * cw + s);
            r.b1 = -2 * A * ((A - 1) + (A + 1) * cw);
            r.b2 = A * ((A + 1) + (A - 1) * cw - s);
            r.a0 = (A + 1) - (A - 1) * cw + s;
            r.a1 = 2 * ((A - 1) - (A + 1) * cw);
            r.a2 = (A + 1) - (A - 1) * cw - s;
            break;
        }
        case RefHighPass:
            r.b0 = (1 + cw) / 2; r.b1 = -(1 + cw); r.b2 = (1 + cw) / 2;
            r.a0 = 1 + alpha; r.a1 = -2 * cw; r.a2 = 1 - alpha;
            break;
        default:
            return u;
    }
    return r;
}

inline double refMagDb(const RefBiquad& r, double f, double fs) {
    const std::complex<double> z1 = std::polar(1.0, -2.0 * kPiRef * f / fs);
    const std::complex<double> z2 = z1 * z1;
    const std::complex<double> h = (r.b0 + r.b1 * z1 + r.b2 * z2) / (r.a0 + r.a1 * z1 + r.a2 * z2);
    return 20.0 * std::log10(std::abs(h));
}

/// Steady-state gain (dB) of a pure sinusoid in `y` (one channel, stride `stride`, starting
/// at `start`, `n` samples) by a 2-parameter least-squares fit onto sin/cos at `f`.
/// Independent of whole-period alignment.
inline double sineGainDb(const float* y, int stride, long start, long n, double f, double fs, double inAmp) {
    double ss = 0, cc = 0, sc = 0, ys = 0, yc = 0;
    for (long i = 0; i < n; ++i) {
        const double ph = 2.0 * kPiRef * f * static_cast<double>(start + i) / fs;
        const double s = std::sin(ph), c = std::cos(ph);
        const double v = y[static_cast<size_t>(start + i) * stride];
        ss += s * s; cc += c * c; sc += s * c; ys += v * s; yc += v * c;
    }
    const double det = ss * cc - sc * sc;
    const double a = (ys * cc - yc * sc) / det;
    const double b = (yc * ss - ys * sc) / det;
    return 20.0 * std::log10(std::sqrt(a * a + b * b) / inAmp);
}

/// Max |x[i] - x[i-1]| over one channel.
inline double maxStep(const std::vector<float>& x, int stride, int channel, size_t from = 1) {
    double m = 0.0;
    const size_t frames = x.size() / static_cast<size_t>(stride);
    for (size_t i = from < 1 ? 1 : from; i < frames; ++i) {
        const double d = std::fabs(static_cast<double>(x[i * stride + channel]) - x[(i - 1) * stride + channel]);
        if (d > m) m = d;
    }
    return m;
}

inline float qnan() { return std::numeric_limits<float>::quiet_NaN(); }
inline float pinf() { return std::numeric_limits<float>::infinity(); }

}  // namespace ft_adv
