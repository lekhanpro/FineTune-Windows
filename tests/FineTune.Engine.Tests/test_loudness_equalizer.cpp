// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. LoudnessEqualizer: gain computer, smoother, detector,
// K-weighting and end-to-end dynamics.
#include <cmath>
#include <cstring>
#include <vector>

#include "../../src/FineTune.Engine/dsp/BiquadMath.h"
#include "../../src/FineTune.Engine/loudness/GainComputer.h"
#include "../../src/FineTune.Engine/loudness/GainSmoother.h"
#include "../../src/FineTune.Engine/loudness/KWeightingFilter.h"
#include "../../src/FineTune.Engine/loudness/LoudnessDetector.h"
#include "../../src/FineTune.Engine/loudness/LoudnessEqualizer.h"
#include "ft_test.h"
#include "test_util.h"

using namespace ft::loudness;

TEST(GainComputer_StaticCurve) {
    CHECK_NEAR(kTargetLoudnessDb, -12.0, 0.0);
    CHECK_NEAR(kMaxBoostDb, 6.0, 0.0);
    CHECK_NEAR(kMaxCutDb, 4.0, 0.0);
    CHECK_NEAR(kCompressionThresholdOffsetDb, 6.0, 0.0);
    CHECK_NEAR(kCompressionRatio, 1.6, 0.0);
    CHECK_NEAR(kCompressionKneeDb, 8.0, 0.0);
    CHECK_NEAR(kNoiseFloorThresholdDb, -40.0, 0.0);
    CHECK_NEAR(kLowLevelMaxBoostDb, 0.5, 0.0);

    CHECK_NEAR(GainComputer::computeGainDb(-15.0), 3.0, 1e-12);
    CHECK_NEAR(GainComputer::computeGainDb(-30.0), 6.0, 1e-12);   // capped at maxBoost
    CHECK_NEAR(GainComputer::computeGainDb(-40.0), 6.0, 1e-12);   // at the floor: not below it
    CHECK_NEAR(GainComputer::computeGainDb(-40.1), 0.5, 1e-12);   // noise floor guard
    CHECK_NEAR(GainComputer::computeGainDb(-90.0), 0.5, 1e-12);
    CHECK_NEAR(GainComputer::computeGainDb(-12.0), 0.0, 1e-12);
    CHECK_NEAR(GainComputer::computeGainDb(-10.0), 0.0, 1e-12);   // knee start
    // Above the knee: (1 - 1/1.6) * (L - (-6)).
    CHECK_NEAR(GainComputer::computeGainDb(0.0), -0.375 * 6.0, 1e-12);
    CHECK_NEAR(GainComputer::computeGainDb(30.0), -4.0, 1e-12);   // capped at maxCut
    // Inside the knee: quadratic, continuous at both edges.
    CHECK_NEAR(GainComputer::compressionGainDb(-6.0), -0.375 * 16.0 / 16.0, 1e-12);
    CHECK_NEAR(GainComputer::compressionGainDb(-2.0 - 1e-9), GainComputer::compressionGainDb(-2.0 + 1e-9), 1e-6);
    CHECK_NEAR(GainComputer::compressionGainDb(-10.0 + 1e-9), 0.0, 1e-6);
    double prev = 1e9;
    for (double l = -12.0; l <= 20.0; l += 0.01) {
        const double g = GainComputer::computeGainDb(l);
        CHECK(g <= prev + 1e-12);
        CHECK(g >= -kMaxCutDb && g <= kMaxBoostDb);
        prev = g;
    }
}

TEST(GainSmoother_AsymmetricCoefficients) {
    GainSmoother s;
    s.prepare(100.0);
    CHECK_NEAR(s.attackAlpha(), 1.0 - std::exp(-100.0 / 250.0), 1e-12);
    CHECK_NEAR(s.releaseAlpha(), 1.0 - std::exp(-100.0 / 3000.0), 1e-12);
    s.reset(0.0);
    CHECK_NEAR(s.update(-4.0), -4.0 * s.attackAlpha(), 1e-12);   // reducing: fast
    s.reset(0.0);
    CHECK_NEAR(s.update(6.0), 6.0 * s.releaseAlpha(), 1e-12);    // recovering: slow
    s.reset(0.0);
    for (int i = 0; i < 300; ++i) s.update(6.0);                  // 30 s
    CHECK_NEAR(s.currentDb(), 6.0, 1e-3);
}

TEST(LoudnessDetector_WindowHopAndSmoothing) {
    LoudnessDetector d;
    d.prepare(48000.0);
    CHECK_EQ(d.hopSamples(), 4800);
    CHECK_EQ(d.windowBlocks(), 4);
    CHECK_NEAR(d.attackAlpha(), 1.0 - std::exp(-100.0 / 25.0), 1e-12);
    CHECK_NEAR(d.releaseAlpha(), 1.0 - std::exp(-100.0 / 600.0), 1e-12);
    int hops = 0;
    for (int i = 0; i < 4800 * 8; ++i) {
        if (d.push(0.01)) ++hops;  // mean square 0.01 -> -20 dB
    }
    CHECK_EQ(hops, 8);
    CHECK_NEAR(d.windowLevelDb(), -20.0, 1e-9);
    CHECK_NEAR(d.smoothedLevelDb(), -20.0, 1e-3);
    // Drop to silence: window falls over 4 hops, smoothing releases slowly.
    for (int i = 0; i < 4800; ++i) d.push(0.0);
    CHECK_NEAR(d.windowLevelDb(), 10.0 * std::log10(0.01 * 3.0 / 4.0), 1e-9);
    CHECK(d.smoothedLevelDb() > d.windowLevelDb());
}

TEST(KWeighting_Response) {
    KWeightingFilter k;
    k.prepare(48000.0);
    const double fs = 48000.0;
    const double low = ft::dsp::BiquadMath::magnitudeDb(k.shelf(), 10.0, fs) +
                       ft::dsp::BiquadMath::magnitudeDb(k.highPass(), 10.0, fs);
    const double high = ft::dsp::BiquadMath::magnitudeDb(k.shelf(), 12000.0, fs) +
                        ft::dsp::BiquadMath::magnitudeDb(k.highPass(), 12000.0, fs);
    CHECK(low < -20.0);
    CHECK_NEAR(high, 4.0, 0.3);
    CHECK_NEAR(ft::dsp::BiquadMath::magnitudeDb(k.highPass(), 38.0, fs), -3.01, 0.05);
    // Time domain: DC is removed.
    double y = 0.0;
    for (int i = 0; i < 48000; ++i) y = k.process(0.5);
    CHECK(std::fabs(y) < 1e-3);
}

namespace {
// Run a stereo 1 kHz sine of `amp` through the leveler for `seconds`; returns the gain
// reported at the end and the extreme gains reported along the way.
struct RunResult {
    double finalDb;
    double minDb;
    double maxDb;
    double outRms;
};

RunResult runSine(LoudnessEqualizer& le, double amp, double seconds, long& frameCursor) {
    const int block = 480;
    std::vector<float> buf;
    RunResult r;
    r.minDb = 1e9;
    r.maxDb = -1e9;
    double sumSq = 0.0;
    long count = 0;
    const int blocks = static_cast<int>(seconds * 48000.0 / block);
    for (int k = 0; k < blocks; ++k) {
        ft_test_util::fillSine(buf, block, 2, 1000.0, 48000.0, amp, frameCursor);
        frameCursor += block;
        le.process(&buf[0], block);
        const double g = le.currentGainDb();
        if (g < r.minDb) r.minDb = g;
        if (g > r.maxDb) r.maxDb = g;
        if (k >= blocks - 100) {
            for (size_t i = 0; i < buf.size(); ++i) sumSq += static_cast<double>(buf[i]) * buf[i];
            count += static_cast<long>(buf.size());
        }
    }
    r.finalDb = le.currentGainDb();
    r.outRms = std::sqrt(sumSq / static_cast<double>(count));
    return r;
}
}  // namespace

TEST(LoudnessEqualizer_QuietSignalBoostedAtMost6dB) {
    LoudnessEqualizer le;
    le.prepare(48000.0, 2);
    le.setEnabled(true);
    long cursor = 0;
    const double amp = 0.03;  // ~ -33.5 dBFS RMS
    const RunResult r = runSine(le, amp, 30.0, cursor);
    CHECK(r.maxDb <= kMaxBoostDb + 1e-9);
    CHECK(r.finalDb > 5.5);
    const double expectedRms = amp / std::sqrt(2.0) * std::pow(10.0, r.finalDb / 20.0);
    CHECK_NEAR(r.outRms, expectedRms, expectedRms * 0.01);
}

TEST(LoudnessEqualizer_LoudSignalCutAtMost4dB) {
    LoudnessEqualizer le;
    le.prepare(48000.0, 2);
    le.setEnabled(true);
    long cursor = 0;
    const RunResult r = runSine(le, 1.0, 10.0, cursor);
    CHECK(r.minDb >= -kMaxCutDb - 1e-9);
    CHECK(r.finalDb < -0.5);
    CHECK(r.maxDb <= 1e-9);  // never boosts a loud signal
    // Even an absurdly hot signal is never cut by more than 4 dB.
    LoudnessEqualizer hot;
    hot.prepare(48000.0, 2);
    hot.setEnabled(true);
    long c2 = 0;
    const RunResult h = runSine(hot, 20.0, 5.0, c2);
    CHECK(h.minDb >= -kMaxCutDb - 1e-9);
    CHECK(h.finalDb < -3.5);
}

TEST(LoudnessEqualizer_NoiseFloorGuard) {
    LoudnessEqualizer le;
    le.prepare(48000.0, 2);
    le.setEnabled(true);
    long cursor = 0;
    const RunResult r = runSine(le, 0.003, 20.0, cursor);  // ~ -53 dBFS
    CHECK(r.maxDb <= kLowLevelMaxBoostDb + 1e-9);
    CHECK(r.finalDb > 0.3);
    // Digital silence: no boost beyond 0.5 dB and output stays silent.
    std::vector<float> zeros(480 * 2, 0.0f);
    for (int k = 0; k < 500; ++k) le.process(&zeros[0], 480);
    CHECK(le.currentGainDb() <= kLowLevelMaxBoostDb + 1e-9);
    CHECK_EQ(ft_test_util::peakAbs(&zeros[0], zeros.size()), 0.0f);
}

TEST(LoudnessEqualizer_AttackFasterThanRelease) {
    LoudnessEqualizer le;
    le.prepare(48000.0, 2);
    le.setEnabled(true);
    long cursor = 0;
    runSine(le, 0.03, 30.0, cursor);                         // settle at +6 dB
    const RunResult down = runSine(le, 1.0, 1.5, cursor);    // loud: cut quickly
    CHECK(down.finalDb < 0.0);
    const RunResult up = runSine(le, 0.03, 1.5, cursor);     // quiet again: recovers slowly
    CHECK(up.finalDb < 2.0);
}

TEST(LoudnessEqualizer_DisabledIsBitTransparent) {
    LoudnessEqualizer le;
    le.prepare(48000.0, 2);
    std::vector<float> a, b;
    ft_test_util::fillSine(a, 4800, 2, 440.0, 48000.0, 0.2);
    b = a;
    le.process(&a[0], 4800);
    CHECK(std::memcmp(&a[0], &b[0], a.size() * sizeof(float)) == 0);
    CHECK(!le.isEnabled());
}
