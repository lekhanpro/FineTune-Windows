// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. DriftCompensator: Hermite resampling + PI fill control.
#include <cmath>
#include <vector>

#include "../../src/FineTune.Engine/dsp/MathConstants.h"
#include "../../src/FineTune.Engine/tap/DriftCompensator.h"
#include "ft_test.h"
#include "test_util.h"

using ft::tap::DriftCompensator;
using ft::tap::SpscRingBuffer;

TEST(Drift_HermiteInterpolation) {
    CHECK_NEAR(DriftCompensator::hermite(1, 2, 3, 4, 0.0f), 2.0, 1e-7);
    CHECK_NEAR(DriftCompensator::hermite(1, 2, 3, 4, 0.5f), 2.5, 1e-6);  // linear data reproduced
    CHECK_NEAR(DriftCompensator::hermite(1, 2, 3, 4, 0.999f), 2.999, 1e-5);
    CHECK_NEAR(DriftCompensator::hermite(0, 0, 0, 0, 0.3f), 0.0, 0.0);
    // Symmetric data: the midpoint of a peak is above both neighbours.
    CHECK(DriftCompensator::hermite(0, 1, 1, 0, 0.5f) > 1.0f);
}

TEST(Drift_UnityRatioIsDelayedPassthrough) {
    SpscRingBuffer ring;
    ring.prepare(1 << 14);
    DriftCompensator dc;
    dc.prepare(2, 48000.0, 48000.0, 512, 5.0);  // 240-frame target
    dc.setControllerEnabled(false);
    std::vector<float> in(480 * 2), out(256 * 2);
    for (int i = 0; i < 480; ++i) {
        in[2 * i] = static_cast<float>(i);
        in[2 * i + 1] = -static_cast<float>(i);
    }
    ring.writeFrames(&in[0], 480, 2);
    CHECK_EQ(dc.process(ring, &out[0], 256), 256);
    CHECK(dc.isPrimed());
    // Output = input delayed by 3 frames (4-point history), exact at mu == 0.
    for (int i = 3; i < 256; ++i) {
        CHECK_EQ(out[2 * i], static_cast<float>(i - 3));
        CHECK_EQ(out[2 * i + 1], -static_cast<float>(i - 3));
    }
    CHECK_NEAR(dc.currentRatio(), 1.0, 0.0);
}

TEST(Drift_SampleRateConversionKeepsSineClean) {
    const double src = 44100.0, dst = 48000.0, f = 1000.0;
    SpscRingBuffer ring;
    ring.prepare(1 << 16);
    DriftCompensator dc;
    dc.prepare(1, src, dst, 480, 10.0);
    dc.setControllerEnabled(false);
    CHECK_NEAR(dc.nominalRatio(), src / dst, 1e-12);
    std::vector<float> in(441), out(480), all;
    long srcPos = 0;
    for (int k = 0; k < 120; ++k) {
        for (int i = 0; i < 441; ++i) in[i] = static_cast<float>(std::sin(ft::kTwoPi * f * (srcPos + i) / src));
        srcPos += 441;
        ring.writeFrames(&in[0], 441, 1);
        dc.process(ring, &out[0], 480);
        if (k >= 20) all.insert(all.end(), out.begin(), out.end());
    }
    CHECK_EQ(dc.underrunCount(), 0);
    // Least-squares fit of a 1 kHz sinusoid at the output rate.
    double ss = 0, sc = 0, cc = 0, ys = 0, yc = 0;
    for (size_t n = 0; n < all.size(); ++n) {
        const double t = static_cast<double>(n);
        const double s = std::sin(ft::kTwoPi * f * t / dst), c = std::cos(ft::kTwoPi * f * t / dst);
        ss += s * s; sc += s * c; cc += c * c; ys += all[n] * s; yc += all[n] * c;
    }
    const double det = ss * cc - sc * sc;
    const double a = (ys * cc - yc * sc) / det, b = (yc * ss - ys * sc) / det;
    CHECK_NEAR(std::sqrt(a * a + b * b), 1.0, 0.005);
    double err = 0.0;
    for (size_t n = 0; n < all.size(); ++n) {
        const double t = static_cast<double>(n);
        const double model = a * std::sin(ft::kTwoPi * f * t / dst) + b * std::cos(ft::kTwoPi * f * t / dst);
        err += (all[n] - model) * (all[n] - model);
    }
    CHECK(std::sqrt(err / static_cast<double>(all.size())) < 2e-3);
}

namespace {
struct DriftSim {
    int underrunsAfterStart;
    double finalAdjust;
    double finalFill;
    double target;
    double maxFillDeviation;  // after settling
};

DriftSim simulateDrift(double driftPpm, double seconds) {
    SpscRingBuffer ring;
    ring.prepare(1 << 15);
    DriftCompensator dc;
    dc.prepare(2, 48000.0, 48000.0, 480, 20.0);  // 960 frames target
    std::vector<float> in(1024 * 2, 0.25f), out(480 * 2);
    double acc = 0.0;
    DriftSim r;
    r.underrunsAfterStart = 0;
    r.maxFillDeviation = 0.0;
    const int iters = static_cast<int>(seconds * 100.0);
    int underrunsAtPrime = -1;
    for (int k = 0; k < iters; ++k) {
        acc += 480.0 * (1.0 + driftPpm * 1e-6);
        const int n = static_cast<int>(acc);
        acc -= n;
        ring.writeFrames(&in[0], static_cast<size_t>(n), 2);
        dc.process(ring, &out[0], 480);
        if (dc.isPrimed() && underrunsAtPrime < 0) underrunsAtPrime = dc.underrunCount();
        if (k > iters * 2 / 3) {
            const double dev = std::fabs(dc.smoothedFillFrames() - dc.targetFillFrames());
            if (dev > r.maxFillDeviation) r.maxFillDeviation = dev;
        }
    }
    r.underrunsAfterStart = dc.underrunCount() - (underrunsAtPrime < 0 ? 0 : underrunsAtPrime);
    r.finalAdjust = dc.currentAdjust();
    r.finalFill = dc.smoothedFillFrames();
    r.target = dc.targetFillFrames();
    return r;
}
}  // namespace

TEST(Drift_PIControllerTracksFastProducer) {
    const DriftSim s = simulateDrift(+500.0, 120.0);
    CHECK_EQ(s.underrunsAfterStart, 0);
    CHECK_NEAR(s.finalAdjust, 500e-6, 120e-6);
    CHECK(s.maxFillDeviation < 0.25 * s.target);
}

TEST(Drift_PIControllerTracksSlowProducer) {
    const DriftSim s = simulateDrift(-700.0, 120.0);
    CHECK_EQ(s.underrunsAfterStart, 0);
    CHECK_NEAR(s.finalAdjust, -700e-6, 150e-6);
    CHECK(s.maxFillDeviation < 0.25 * s.target);
}

TEST(Drift_UnderrunAndOverflowRecovery) {
    SpscRingBuffer ring;
    ring.prepare(1 << 16);
    DriftCompensator dc;
    dc.prepare(1, 48000.0, 48000.0, 480, 10.0);  // 480-frame target
    std::vector<float> in(8192, 0.5f), out(480, 1.0f);
    // Not primed yet: silence.
    ring.writeFrames(&in[0], 100, 1);
    CHECK_EQ(dc.process(ring, &out[0], 480), 0);
    CHECK_EQ(ft_test_util::peakAbs(&out[0], out.size()), 0.0f);
    CHECK(!dc.isPrimed());
    // Prime, then starve.
    ring.writeFrames(&in[0], 500, 1);
    CHECK_EQ(dc.process(ring, &out[0], 480), 480);
    CHECK(dc.isPrimed());
    const int produced = dc.process(ring, &out[0], 480);
    CHECK(produced < 480);
    CHECK_EQ(dc.underrunCount(), 1);
    CHECK(!dc.isPrimed());
    CHECK_EQ(out[479], 0.0f);
    // Massive overflow: dropped back near the target.
    ring.writeFrames(&in[0], 8000, 1);
    dc.process(ring, &out[0], 480);
    CHECK_EQ(dc.overflowDropCount(), 1);
    CHECK(ring.availableRead() < 1000u);
}
