// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. BiquadMath: RBJ coefficients, unity, Nyquist guard, prewarp.
#include <cmath>
#include <cstring>
#include <limits>

#include "../../src/FineTune.Engine/dsp/AutoEQProcessor.h"
#include "../../src/FineTune.Engine/dsp/BiquadMath.h"
#include "../../src/FineTune.Engine/dsp/EQProcessor.h"
#include "../../src/FineTune.Engine/dsp/MathConstants.h"
#include "ft_test.h"

using namespace ft::dsp;

namespace {

// Independent long-double transcription of the RBJ cookbook peaking EQ (reference).
void referencePeaking(long double f, long double q, long double g, long double fs, long double out[5]) {
    const long double pi = 3.141592653589793238462643383279502884L;
    const long double A = std::pow(10.0L, g / 40.0L);
    const long double w0 = 2.0L * pi * f / fs;
    const long double alpha = std::sin(w0) / (2.0L * q);
    const long double a0 = 1.0L + alpha / A;
    out[0] = (1.0L + alpha * A) / a0;
    out[1] = (-2.0L * std::cos(w0)) / a0;
    out[2] = (1.0L - alpha * A) / a0;
    out[3] = (-2.0L * std::cos(w0)) / a0;
    out[4] = (1.0L - alpha / A) / a0;
}

bool isUnity(const BiquadCoeffs& c) { return c.isUnity(); }

}  // namespace

TEST(BiquadMath_UnityCoefficients) {
    const BiquadCoeffs u = BiquadCoeffs::unity();
    CHECK_EQ(u.b0, 1.0);
    CHECK_EQ(u.b1, 0.0);
    CHECK_EQ(u.b2, 0.0);
    CHECK_EQ(u.a1, 0.0);
    CHECK_EQ(u.a2, 0.0);
    CHECK_NEAR(BiquadMath::magnitudeDb(u, 1234.0, 48000.0), 0.0, 1e-12);
}

TEST(BiquadMath_PeakingMatchesCookbookReference) {
    const double cases[][4] = {{1000.0, 1.4, 6.0, 48000.0},  {31.25, 1.4, -12.0, 44100.0},
                               {16000.0, 1.4, 12.0, 48000.0}, {250.0, 0.7, 3.5, 96000.0},
                               {8000.0, 4.0, -7.0, 192000.0}};
    for (size_t i = 0; i < sizeof(cases) / sizeof(cases[0]); ++i) {
        const BiquadCoeffs c = BiquadMath::peaking(cases[i][0], cases[i][1], cases[i][2], cases[i][3]);
        long double r[5];
        referencePeaking(cases[i][0], cases[i][1], cases[i][2], cases[i][3], r);
        CHECK_NEAR(c.b0, r[0], 1e-12);
        CHECK_NEAR(c.b1, r[1], 1e-12);
        CHECK_NEAR(c.b2, r[2], 1e-12);
        CHECK_NEAR(c.a1, r[3], 1e-12);
        CHECK_NEAR(c.a2, r[4], 1e-12);
    }
}

TEST(BiquadMath_PeakingKnownValues) {
    // 1 kHz, Q 1.4, +6 dB @ 48 kHz (hand-checked RBJ values).
    const BiquadCoeffs c = BiquadMath::peaking(1000.0, 1.4, 6.0, 48000.0);
    const double w0 = ft::kTwoPi * 1000.0 / 48000.0;
    CHECK_NEAR(std::cos(w0), 0.9914448613738104, 1e-15);
    // a1 == b1 for a peaking filter.
    CHECK_NEAR(c.a1, c.b1, 1e-15);
    // Gain at the center frequency is exactly the requested gain; DC and Nyquist are 0 dB.
    CHECK_NEAR(BiquadMath::magnitudeDb(c, 1000.0, 48000.0), 6.0, 1e-9);
    CHECK_NEAR(BiquadMath::magnitudeDb(c, 0.0, 48000.0), 0.0, 1e-9);
    CHECK_NEAR(BiquadMath::magnitudeDb(c, 24000.0, 48000.0), 0.0, 1e-6);
    CHECK(BiquadMath::isStable(c));
}

TEST(BiquadMath_PeakingBoostCutAreReciprocal) {
    const BiquadCoeffs up = BiquadMath::peaking(500.0, 1.4, 9.0, 48000.0);
    const BiquadCoeffs down = BiquadMath::peaking(500.0, 1.4, -9.0, 48000.0);
    for (double f = 20.0; f < 24000.0; f *= 1.37) {
        CHECK_NEAR(BiquadMath::magnitudeDb(up, f, 48000.0) + BiquadMath::magnitudeDb(down, f, 48000.0), 0.0, 1e-9);
    }
}

TEST(BiquadMath_ShelvesAndHighPass) {
    const double fs = 48000.0;
    const BiquadCoeffs ls = BiquadMath::lowShelf(100.0, 0.707, 8.0, fs);
    CHECK_NEAR(BiquadMath::magnitudeDb(ls, 0.0, fs), 8.0, 1e-9);
    CHECK_NEAR(BiquadMath::magnitudeDb(ls, 100.0, fs), 4.0, 1e-6);  // half gain at f0
    CHECK_NEAR(BiquadMath::magnitudeDb(ls, 24000.0, fs), 0.0, 1e-6);
    const BiquadCoeffs hs = BiquadMath::highShelf(5000.0, 0.707, -6.0, fs);
    CHECK_NEAR(BiquadMath::magnitudeDb(hs, 0.0, fs), 0.0, 1e-9);
    CHECK_NEAR(BiquadMath::magnitudeDb(hs, 5000.0, fs), -3.0, 1e-6);
    CHECK_NEAR(BiquadMath::magnitudeDb(hs, 24000.0, fs), -6.0, 1e-6);
    const BiquadCoeffs hp = BiquadMath::highPass(38.0, ft::kInvSqrt2, fs);
    CHECK(BiquadMath::magnitudeDb(hp, 1.0, fs) < -60.0);
    CHECK_NEAR(BiquadMath::magnitudeDb(hp, 38.0, fs), -3.0103, 0.01);
    CHECK_NEAR(BiquadMath::magnitudeDb(hp, 24000.0, fs), 0.0, 1e-6);
    CHECK(BiquadMath::isStable(ls));
    CHECK(BiquadMath::isStable(hs));
    CHECK(BiquadMath::isStable(hp));
}

TEST(BiquadMath_UnityAtZeroDb) {
    CHECK(isUnity(BiquadMath::peaking(1000.0, 1.4, 0.0, 48000.0)));
    CHECK(isUnity(BiquadMath::lowShelf(80.0, 0.707, 0.0, 48000.0)));
    CHECK(isUnity(BiquadMath::highShelf(10000.0, 0.85, 0.0, 48000.0)));
    float flat[kEQBandCount] = {0, 0, 0, 0, 0, 0, 0, 0, 0, 0};
    const BiquadCascade c = EQProcessor::designCascade(flat, true, 48000.0);
    CHECK(c.bypass);
    CHECK_EQ(c.sectionCount, 0);
}

TEST(BiquadMath_NyquistGuardReturnsUnity) {
    CHECK(isUnity(BiquadMath::peaking(24000.0, 1.4, 6.0, 48000.0)));   // == fs/2
    CHECK(isUnity(BiquadMath::peaking(30000.0, 1.4, 6.0, 48000.0)));   // > fs/2
    CHECK(isUnity(BiquadMath::peaking(16000.0, 1.4, 6.0, 22050.0)));
    CHECK(isUnity(BiquadMath::lowShelf(0.0, 0.7, 6.0, 48000.0)));
    CHECK(isUnity(BiquadMath::highShelf(-5.0, 0.7, 6.0, 48000.0)));
    CHECK(isUnity(BiquadMath::peaking(1000.0, 0.0, 6.0, 48000.0)));    // Q <= 0
    CHECK(isUnity(BiquadMath::peaking(1000.0, 1.0, std::numeric_limits<double>::quiet_NaN(), 48000.0)));
    CHECK(isUnity(BiquadMath::peaking(1000.0, 1.0, 6.0, 0.0)));
    CHECK(isUnity(BiquadMath::highPass(24000.0, 0.7, 48000.0)));
    CHECK(!isUnity(BiquadMath::peaking(23999.0, 1.4, 6.0, 48000.0)));

    // EQ at 22.05 kHz: the 16 kHz band is bypassed, the remaining 9 are active.
    float gains[kEQBandCount] = {3, 3, 3, 3, 3, 3, 3, 3, 3, 3};
    // Sections are positional (band i -> slot i); bypassed bands are unity slots.
    const BiquadCascade c = EQProcessor::designCascade(gains, true, 22050.0);
    CHECK_EQ(c.sectionCount, 10);
    int active = 0;
    for (int i = 0; i < c.sectionCount; ++i) active += c.sections[i].isUnity() ? 0 : 1;
    CHECK_EQ(active, 9);
    CHECK(c.sections[9].isUnity());
    // At 8 kHz sample rate, 4 kHz and up are bypassed (4000 >= 8000/2).
    const BiquadCascade c8 = EQProcessor::designCascade(gains, true, 8000.0);
    int active8 = 0;
    for (int i = 0; i < c8.sectionCount; ++i) active8 += c8.sections[i].isUnity() ? 0 : 1;
    CHECK_EQ(active8, 7);
    CHECK(c8.sections[7].isUnity() && c8.sections[8].isUnity() && c8.sections[9].isUnity());
}

TEST(BiquadMath_AllEqDesignsStable) {
    const double rates[] = {8000.0, 16000.0, 22050.0, 44100.0, 48000.0, 88200.0, 96000.0, 192000.0, 384000.0};
    const double gains[] = {-12.0, -6.0, -0.5, 0.5, 6.0, 12.0};
    for (size_t r = 0; r < sizeof(rates) / sizeof(rates[0]); ++r) {
        for (int b = 0; b < kEQBandCount; ++b) {
            for (size_t g = 0; g < sizeof(gains) / sizeof(gains[0]); ++g) {
                CHECK(BiquadMath::isStable(BiquadMath::peaking(kEQFrequencies[b], kEQQ, gains[g], rates[r])) ||
                      isUnity(BiquadMath::peaking(kEQFrequencies[b], kEQQ, gains[g], rates[r])));
            }
        }
    }
    for (double q = 0.1; q <= 10.0; q *= 1.8) {
        for (double f = 10.0; f < 24000.0; f *= 2.1) {
            CHECK(BiquadMath::isStable(BiquadMath::peaking(f, q, 30.0, 48000.0)));
            CHECK(BiquadMath::isStable(BiquadMath::lowShelf(f, q, -30.0, 48000.0)));
            CHECK(BiquadMath::isStable(BiquadMath::highShelf(f, q, 30.0, 48000.0)));
        }
    }
}

TEST(BiquadMath_PrewarpFormula) {
    // Identity when the rates match.
    CHECK_NEAR(BiquadMath::prewarp(1000.0, 48000.0, 48000.0), 1000.0, 1e-9);
    CHECK_NEAR(BiquadMath::prewarp(15000.0, 44100.0, 44100.0), 15000.0, 1e-8);
    // Closed form check 48k -> 44.1k.
    const double f = 10000.0;
    const double fa = 48000.0 / ft::kPi * std::tan(ft::kPi * f / 48000.0);
    const double fw = 44100.0 / ft::kPi * std::atan(ft::kPi * fa / 44100.0);
    CHECK_NEAR(BiquadMath::prewarp(f, 48000.0, 44100.0), fw, 1e-9);
    // Both digital designs map to the same analog frequency.
    const double w = BiquadMath::prewarp(f, 48000.0, 44100.0);
    CHECK_NEAR(44100.0 / ft::kPi * std::tan(ft::kPi * w / 44100.0), fa, 1e-6);
    // Low frequencies barely move; high frequencies move down toward the new Nyquist.
    CHECK_NEAR(BiquadMath::prewarp(100.0, 48000.0, 44100.0), 100.0, 0.01);
    CHECK(BiquadMath::prewarp(20000.0, 48000.0, 44100.0) < 20000.0);
    CHECK(BiquadMath::prewarp(20000.0, 48000.0, 44100.0) < 22050.0);
    // Unrepresentable input frequencies -> <= 0 (caller bypasses).
    CHECK(BiquadMath::prewarp(24000.0, 48000.0, 44100.0) <= 0.0);
    CHECK(BiquadMath::prewarp(25000.0, 48000.0, 96000.0) <= 0.0);
    CHECK(BiquadMath::prewarp(0.0, 48000.0, 44100.0) <= 0.0);
    CHECK(BiquadMath::prewarp(1000.0, 0.0, 44100.0) <= 0.0);
}

TEST(AutoEQ_DesignValidationPreampAndPrewarp) {
    FT_AutoEQProfile p;
    std::memset(&p, 0, sizeof(p));
    p.enabled = 1;
    p.preampEnabled = 1;
    p.preampDb = -40.0f;  // clamped to -30
    p.optimizedSampleRate = 48000.0f;
    p.filterCount = 15;   // clamped to 10
    for (int i = 0; i < 10; ++i) {
        p.filters[i].type = FT_FILTER_PEAKING;
        p.filters[i].frequency = 100.0f * static_cast<float>(i + 1);
        p.filters[i].gainDb = 3.0f;
        p.filters[i].q = 1.0f;
    }
    p.filters[1].frequency = 0.0f;     // invalid
    p.filters[2].q = 0.0f;             // invalid
    p.filters[3].gainDb = 31.0f;       // invalid (|gain| > 30)
    p.filters[4].gainDb = std::numeric_limits<float>::quiet_NaN(); // invalid
    p.filters[5].type = 7;             // invalid type
    p.filters[6].type = FT_FILTER_LOWSHELF;
    p.filters[7].type = FT_FILTER_HIGHSHELF;
    p.filters[8].gainDb = 30.0f;       // valid (boundary)

    BiquadCascade c = AutoEQProcessor::designCascade(&p, 48000.0);
    CHECK(!c.bypass);
    CHECK_EQ(c.sectionCount, 5);  // filters 0, 6, 7, 8, 9
    CHECK_NEAR(c.preGain, std::pow(10.0, -30.0 / 20.0), 1e-12);

    // Same device rate (within 1 Hz): no prewarp -> identical to the direct design.
    BiquadCascade same = AutoEQProcessor::designCascade(&p, 48000.5);
    const BiquadCoeffs direct = BiquadMath::peaking(100.0, 1.0, 3.0, 48000.5);
    CHECK_NEAR(same.sections[0].b0, direct.b0, 1e-15);
    CHECK_NEAR(same.sections[0].a1, direct.a1, 1e-15);

    // Different rate: prewarped design.
    p.filters[9].frequency = 20000.0f;
    BiquadCascade warped = AutoEQProcessor::designCascade(&p, 44100.0);
    const double fw = BiquadMath::prewarp(20000.0, 48000.0, 44100.0);
    const BiquadCoeffs expect = BiquadMath::peaking(fw, 1.0, 3.0, 44100.0);
    const BiquadCoeffs& last = warped.sections[warped.sectionCount - 1];
    CHECK_NEAR(last.b0, expect.b0, 1e-12);
    CHECK_NEAR(last.a2, expect.a2, 1e-12);

    // Above the profile's Nyquist -> filter bypassed.
    p.filters[9].frequency = 25000.0f;
    BiquadCascade dropped = AutoEQProcessor::designCascade(&p, 96000.0);
    CHECK_EQ(dropped.sectionCount, 4);

    // Preamp disabled -> unity pre-gain; disabled profile / null -> bypass.
    p.preampEnabled = 0;
    CHECK_EQ(AutoEQProcessor::designCascade(&p, 48000.0).preGain, 1.0);
    p.enabled = 0;
    CHECK(AutoEQProcessor::designCascade(&p, 48000.0).bypass);
    CHECK(AutoEQProcessor::designCascade(nullptr, 48000.0).bypass);

    // Default rate used when optimizedSampleRate is 0.
    p.enabled = 1;
    p.optimizedSampleRate = 0.0f;
    p.filterCount = 1;
    p.filters[0].frequency = 1000.0f;
    BiquadCascade def = AutoEQProcessor::designCascade(&p, 48000.0);
    CHECK_NEAR(def.sections[0].b0, BiquadMath::peaking(1000.0, 1.0, 3.0, 48000.0).b0, 1e-15);
}
