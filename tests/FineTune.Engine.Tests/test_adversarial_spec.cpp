// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// Constant-by-constant / formula-by-formula audit of the DSP code against MASTER_PROMPT §3,
// using independently transcribed reference values (test_adversarial_util.h).
#include <cmath>
#include <cstring>
#include <string>
#include <vector>

#include "../../src/FineTune.Engine/dsp/AutoEQProcessor.h"
#include "../../src/FineTune.Engine/dsp/BiquadMath.h"
#include "../../src/FineTune.Engine/dsp/EQPresets.h"
#include "../../src/FineTune.Engine/dsp/EQProcessor.h"
#include "../../src/FineTune.Engine/dsp/SoftLimiter.h"
#include "../../src/FineTune.Engine/dsp/VolumeMapping.h"
#include "../../src/FineTune.Engine/loudness/GainComputer.h"
#include "../../src/FineTune.Engine/loudness/GainSmoother.h"
#include "../../src/FineTune.Engine/loudness/ISO226Contours.h"
#include "../../src/FineTune.Engine/loudness/KWeightingFilter.h"
#include "../../src/FineTune.Engine/loudness/LoudnessCompensator.h"
#include "../../src/FineTune.Engine/loudness/LoudnessDetector.h"
#include "../../src/FineTune.Engine/tap/AppDspChain.h"
#include "../../src/FineTune.Engine/tap/OutputGate.h"
#include "ft_test.h"
#include "test_adversarial_util.h"
#include "test_util.h"

using namespace ft::dsp;
using namespace ft_adv;

namespace {

bool coeffsMatch(const BiquadCoeffs& c, const RefBiquad& r, double tol) {
    const double v[5] = {r.b0 / r.a0, r.b1 / r.a0, r.b2 / r.a0, r.a1 / r.a0, r.a2 / r.a0};
    const double w[5] = {c.b0, c.b1, c.b2, c.a1, c.a2};
    for (int i = 0; i < 5; ++i) {
        if (!(std::fabs(v[i] - w[i]) <= tol * (1.0 + std::fabs(v[i])))) return false;
    }
    return true;
}

}  // namespace

TEST(Audit_RbjCoefficientsMatchIndependentCookbook) {
    const double rates[] = {8000.0, 22050.0, 44100.0, 48000.0, 96000.0, 384000.0};
    const double freqs[] = {20.0, 31.25, 100.0, 1000.0, 3200.0, 3999.0, 10000.0, 19000.0};
    const double qs[] = {0.1, 0.5, 0.7071067811865476, 1.4, 10.0};
    const double gains[] = {-30.0, -12.0, -0.1, 0.1, 4.0, 12.0, 30.0};
    long bad = 0, checked = 0;
    for (double fs : rates)
        for (double f : freqs)
            for (double q : qs) {
                if (!coeffsMatch(BiquadMath::highPass(f, q, fs), rbj(RefHighPass, f, q, 0.0, fs), 1e-12)) ++bad;
                for (double g : gains) {
                    ++checked;
                    if (!coeffsMatch(BiquadMath::peaking(f, q, g, fs), rbj(RefPeak, f, q, g, fs), 1e-12)) ++bad;
                    if (!coeffsMatch(BiquadMath::lowShelf(f, q, g, fs), rbj(RefLowShelf, f, q, g, fs), 1e-12)) ++bad;
                    if (!coeffsMatch(BiquadMath::highShelf(f, q, g, fs), rbj(RefHighShelf, f, q, g, fs), 1e-12)) ++bad;
                }
            }
    CHECK(checked > 1000);
    CHECK_EQ(bad, 0L);
}

TEST(Audit_NyquistGuardAllDesigns) {
    const double rates[] = {8000.0, 22050.0, 44100.0, 384000.0};
    for (double fs : rates) {
        const double fsHalf = fs / 2.0;
        const double bad[] = {fsHalf, fsHalf * 1.0000001, fs, 2.0 * fs, 1e300};
        for (double f : bad) {
            CHECK(BiquadMath::peaking(f, 1.4, 6.0, fs).isUnity());
            CHECK(BiquadMath::lowShelf(f, 0.7, 6.0, fs).isUnity());
            CHECK(BiquadMath::highShelf(f, 0.7, 6.0, fs).isUnity());
            CHECK(BiquadMath::highPass(f, 0.7, fs).isUnity());
        }
        CHECK(!BiquadMath::peaking(std::nextafter(fsHalf, 0.0), 1.4, 6.0, fs).isUnity());
        // Realistic near-Nyquist designs are strictly stable (at fs/2 - 1 ulp the poles are
        // numerically on the unit circle but cancelled by the zeros; that is not a usable band).
        CHECK(BiquadMath::isStable(BiquadMath::peaking(0.499 * fs, 1.4, 12.0, fs)));
        CHECK(BiquadMath::isStable(BiquadMath::highShelf(0.499 * fs, 0.7, 12.0, fs)));
    }
    // Spec: band frequency >= fs/2 bypassed with [1,0,0,0,0] in the EQ.
    float g[kEQBandCount];
    for (int i = 0; i < kEQBandCount; ++i) g[i] = 6.0f;
    const BiquadCascade c8 = EQProcessor::designCascade(g, true, 8000.0);
    int active = 0;
    for (int i = 0; i < c8.sectionCount; ++i) active += c8.sections[i].isUnity() ? 0 : 1;
    CHECK_EQ(active, 7);  // 4k (== fs/2), 8k, 16k bypassed
}

TEST(Audit_PrewarpFormulaExact) {
    const double fsPairs[][2] = {{48000.0, 44100.0}, {48000.0, 8000.0}, {48000.0, 384000.0}, {44100.0, 22050.0}};
    for (size_t k = 0; k < sizeof(fsPairs) / sizeof(fsPairs[0]); ++k) {
        const double src = fsPairs[k][0], dst = fsPairs[k][1];
        for (double f = 10.0; f < src / 2.0; f *= 1.37) {
            const double fa = src / kPiRef * std::tan(kPiRef * f / src);
            const double fw = dst / kPiRef * std::atan(kPiRef * fa / dst);
            CHECK_NEAR(BiquadMath::prewarp(f, src, dst), fw, 1e-9 * fw);
            CHECK(fw < dst / 2.0);
        }
    }
    CHECK_NEAR(BiquadMath::prewarp(1000.0, 48000.0, 48000.0), 1000.0, 1e-9);
    CHECK(BiquadMath::prewarp(24000.0, 48000.0, 44100.0) <= 0.0);
    CHECK(BiquadMath::prewarp(-1.0, 48000.0, 44100.0) <= 0.0);
}

TEST(Audit_EqBandsQAndRange) {
    const double expectF[10] = {31.25, 62.5, 125, 250, 500, 1000, 2000, 4000, 8000, 16000};
    const char* expectL[10] = {"32", "64", "125", "250", "500", "1k", "2k", "4k", "8k", "16k"};
    for (int i = 0; i < 10; ++i) {
        CHECK_EQ(kEQFrequencies[i], expectF[i]);
        CHECK(std::string(kEQBandLabels[i]) == expectL[i]);
    }
    CHECK_EQ(kEQQ, 1.4);
    CHECK_EQ(kEQMinGainDb, -12.0);
    CHECK_EQ(kEQMaxGainDb, 12.0);
    // Out-of-range gains clamp to +/-12 dB.
    float g[10] = {40, -40, 0, 0, 0, 0, 0, 0, 0, 0};
    const BiquadCascade c = EQProcessor::designCascade(g, true, 48000.0);
    const RefBiquad r0 = rbj(RefPeak, 31.25, 1.4, 12.0, 48000.0);
    const RefBiquad r1 = rbj(RefPeak, 62.5, 1.4, -12.0, 48000.0);
    const double probes[] = {20.0, 31.25, 45.0, 62.5, 200.0, 1000.0};
    for (double fr : probes) {
        CHECK_NEAR(BiquadMath::cascadeMagnitudeDb(c.sections, c.sectionCount, fr, 48000.0),
                   refMagDb(r0, fr, 48000.0) + refMagDb(r1, fr, 48000.0), 1e-9);
    }
}

TEST(Audit_TwentyPresetsExact) {
    struct P { const char* name; int cat; float g[10]; };
    const P ref[20] = {
        {"Flat", 0, {0, 0, 0, 0, 0, 0, 0, 0, 0, 0}},
        {"Bass Boost", 0, {6, 6, 5, -1, 0, 0, 0, 0, 0, 0}},
        {"Bass Cut", 0, {-6, -5, -4, -2, 0, 0, 0, 0, 0, 0}},
        {"Treble Boost", 0, {0, 0, 0, 0, 0, 0, 2, 4, 5, 6}},
        {"Vocal Clarity", 1, {-4, -2, -1, -3, 0, 2, 4, 4, 1, 0}},
        {"Podcast", 1, {-6, -4, -2, -1, 0, 2, 4, 3, 1, 0}},
        {"Spoken Word", 1, {-8, -6, -3, -2, 0, 2, 4, 4, 2, 0}},
        {"Loudness", 2, {5, 4, 2, 0, -2, -2, 0, 2, 4, 5}},
        {"Late Night", 2, {-6, -4, -2, 0, 0, 1, 2, 2, 1, 0}},
        {"Small Speakers", 2, {3, 4, 5, 2, 0, 1, 2, 2, 1, 0}},
        {"Rock", 3, {4, 3, 2, 0, -1, 0, 2, 3, 2, 1}},
        {"Pop", 3, {3, 3, 2, 0, -1, 1, 2, 3, 3, 4}},
        {"Electronic", 3, {7, 6, 4, 0, -2, -2, 1, 3, 4, 3}},
        {"Jazz", 3, {3, 2, 1, 0, 0, 0, 1, 2, 2, 1}},
        {"Classical", 3, {0, 0, 0, 0, 0, 0, 1, 2, 2, 2}},
        {"Hip-Hop", 3, {6, 5, 4, 0, -1, 0, 2, 3, 4, 3}},
        {"R&B", 3, {4, 4, 3, 1, -1, 0, 2, 3, 3, 2}},
        {"Deep", 3, {5, 6, 4, 1, -2, -2, 0, 1, 2, 1}},
        {"Acoustic", 3, {0, 1, 2, 2, 1, 0, 1, 2, 2, 1}},
        {"Movie", 4, {4, 4, 3, -1, -1, 1, 3, 3, 2, 1}},
    };
    REQUIRE(kEQPresetCount == 20);
    for (int p = 0; p < 20; ++p) {
        int found = -1;
        for (int i = 0; i < kEQPresetCount; ++i)
            if (std::string(kEQPresets[i].name) == ref[p].name) found = i;
        REQUIRE(found >= 0);
        CHECK_EQ(static_cast<int>(kEQPresets[found].category), ref[p].cat);
        for (int b = 0; b < 10; ++b) CHECK_EQ(kEQPresets[found].gainsDb[b], ref[p].g[b]);
    }
}

TEST(Audit_AutoEqPreampValidationAndLimits) {
    CHECK_EQ(kAutoEQMaxFilters, 10);
    CHECK_EQ(kAutoEQMaxPreampDb, 30.0);
    CHECK_EQ(kAutoEQMaxFilterGainDb, 30.0);
    CHECK_EQ(kAutoEQDefaultSampleRate, 48000.0);
    CHECK_EQ(kAutoEQPrewarpToleranceHz, 1.0);

    FT_AutoEQProfile p;
    std::memset(&p, 0, sizeof(p));
    p.enabled = 1;
    p.preampEnabled = 1;
    p.optimizedSampleRate = 48000.0f;
    const float preamps[] = {-6.5f, 0.0f, 3.0f, -45.0f, 45.0f};
    const double expect[] = {std::pow(10.0, -6.5 / 20.0), 1.0, std::pow(10.0, 3.0 / 20.0), std::pow(10.0, -30.0 / 20.0),
                             std::pow(10.0, 30.0 / 20.0)};
    for (int i = 0; i < 5; ++i) {
        p.preampDb = preamps[i];
        CHECK_NEAR(AutoEQProcessor::designCascade(&p, 48000.0).preGain, expect[i], 1e-12 * expect[i]);
    }
    p.preampEnabled = 0;
    p.preampDb = -10.0f;
    CHECK_EQ(AutoEQProcessor::designCascade(&p, 48000.0).preGain, 1.0);

    // Validation: frequency > 0, Q > 0, |gain| <= 30, known type, finite.
    FT_AutoEQFilter f;
    f.type = FT_FILTER_PEAKING; f.frequency = 1000.0f; f.gainDb = 30.0f; f.q = 1.0f;
    CHECK(AutoEQProcessor::isValidFilter(f));
    f.gainDb = -30.0f; CHECK(AutoEQProcessor::isValidFilter(f));
    f.gainDb = 30.01f; CHECK(!AutoEQProcessor::isValidFilter(f));
    f.gainDb = 1.0f; f.q = 0.0f; CHECK(!AutoEQProcessor::isValidFilter(f));
    f.q = 1.0f; f.frequency = 0.0f; CHECK(!AutoEQProcessor::isValidFilter(f));
    f.frequency = qnan(); CHECK(!AutoEQProcessor::isValidFilter(f));
    f.frequency = 1000.0f; f.q = pinf(); CHECK(!AutoEQProcessor::isValidFilter(f));
    f.q = 1.0f; f.type = 7; CHECK(!AutoEQProcessor::isValidFilter(f));
    f.type = -1; CHECK(!AutoEQProcessor::isValidFilter(f));

    // filterCount beyond 10 or negative is clamped, never read out of bounds.
    p.preampEnabled = 0;
    for (int i = 0; i < FT_AUTOEQ_MAX_FILTERS; ++i) {
        p.filters[i].type = FT_FILTER_PEAKING;
        p.filters[i].frequency = 100.0f * static_cast<float>(i + 1);
        p.filters[i].gainDb = 3.0f;
        p.filters[i].q = 1.0f;
    }
    p.filterCount = 1000;
    CHECK(AutoEQProcessor::designCascade(&p, 48000.0).sectionCount <= 10);
    p.filterCount = -5;
    CHECK(AutoEQProcessor::designCascade(&p, 48000.0).bypass);
}

TEST(Audit_SoftLimiterFormulaAndFastPath) {
    CHECK_EQ(SoftLimiter::kThreshold, 0.95f);
    CHECK_EQ(SoftLimiter::kCeiling, 1.0f);
    CHECK_EQ(SoftLimiter::kHeadroom, 0.05f);
    for (double x = 0.951; x < 1000.0; x *= 1.01) {
        const double over = x - 0.95;
        const double expect = 0.95 + 0.05 * over / (over + 0.05);
        CHECK_NEAR(SoftLimiter::processSample(static_cast<float>(x)), expect, 2e-6);
        CHECK_NEAR(SoftLimiter::processSample(static_cast<float>(-x)), -expect, 2e-6);
    }
    // Fast path: a buffer whose peak is exactly 0.95 is left bit-identical.
    std::vector<float> b(256);
    for (size_t i = 0; i < b.size(); ++i) b[i] = 0.95f * std::sin(0.1f * static_cast<float>(i));
    b[17] = -0.95f;
    const std::vector<float> copy = b;
    SoftLimiter::process(&b[0], static_cast<int>(b.size()));
    CHECK(std::memcmp(&b[0], &copy[0], b.size() * sizeof(float)) == 0);
}

TEST(Audit_KWeightingConstantsAndTdf2) {
    CHECK_EQ(ft::loudness::kKWeightShelfFrequency, 1500.0);
    CHECK_EQ(ft::loudness::kKWeightShelfGainDb, 4.0);
    CHECK_EQ(ft::loudness::kKWeightHighPassFrequency, 38.0);
    const double rates[] = {8000.0, 44100.0, 48000.0, 384000.0};
    for (double fs : rates) {
        ft::loudness::KWeightingFilter k;
        k.prepare(fs);
        CHECK(coeffsMatch(k.shelf(), rbj(RefHighShelf, 1500.0, 1.0 / std::sqrt(2.0), 4.0, fs), 1e-12));
        CHECK(coeffsMatch(k.highPass(), rbj(RefHighPass, 38.0, 1.0 / std::sqrt(2.0), 0.0, fs), 1e-12));
        // TDF-II output must equal a direct-form-I reference run of the same coefficients.
        const BiquadCoeffs s = k.shelf(), h = k.highPass();
        double x1 = 0, x2 = 0, y1 = 0, y2 = 0, u1 = 0, u2 = 0, v1 = 0, v2 = 0;
        ft_test_util::Noise n(99);
        double maxErr = 0;
        for (int i = 0; i < 20000; ++i) {
            const double x = n.next(1.0f);
            const double y = s.b0 * x + s.b1 * x1 + s.b2 * x2 - s.a1 * y1 - s.a2 * y2;
            x2 = x1; x1 = x; y2 = y1; y1 = y;
            const double v = h.b0 * y + h.b1 * u1 + h.b2 * u2 - h.a1 * v1 - h.a2 * v2;
            u2 = u1; u1 = y; v2 = v1; v1 = v;
            const double e = std::fabs(k.process(x) - v);
            if (e > maxErr) maxErr = e;
        }
        CHECK(maxErr < 1e-9);
    }
    // Response shape at 48 kHz: HPF -3.01 dB at 38 Hz; shelf -> +4 dB at high f.
    ft::loudness::KWeightingFilter k;
    k.prepare(48000.0);
    CHECK_NEAR(BiquadMath::magnitudeDb(k.highPass(), 38.0, 48000.0), -3.0103, 0.01);
    CHECK_NEAR(BiquadMath::magnitudeDb(k.shelf(), 20000.0, 48000.0), 4.0, 0.15);
    CHECK_NEAR(BiquadMath::magnitudeDb(k.shelf(), 20.0, 48000.0), 0.0, 0.01);
}

TEST(Audit_DetectorSmootherAndGainComputerConstants) {
    using namespace ft::loudness;
    CHECK_EQ(kAnalysisWindowMs, 400.0);
    CHECK_EQ(kAnalysisHopMs, 100.0);
    CHECK_EQ(kDetectorAttackMs, 25.0);
    CHECK_EQ(kDetectorReleaseMs, 600.0);
    CHECK_EQ(kTargetLoudnessDb, -12.0);
    CHECK_EQ(kMaxBoostDb, 6.0);
    CHECK_EQ(kMaxCutDb, 4.0);
    CHECK_EQ(kCompressionThresholdOffsetDb, 6.0);
    CHECK_EQ(kCompressionRatio, 1.6);
    CHECK_EQ(kCompressionKneeDb, 8.0);
    CHECK_EQ(kNoiseFloorThresholdDb, -40.0);
    CHECK_EQ(kLowLevelMaxBoostDb, 0.5);
    CHECK_EQ(kGainAttackMs, 250.0);
    CHECK_EQ(kGainReleaseMs, 3000.0);

    const double rates[] = {8000.0, 22050.0, 48000.0, 384000.0};
    for (double fs : rates) {
        LoudnessDetector d;
        d.prepare(fs);
        CHECK_EQ(d.hopSamples(), static_cast<int>(std::floor(fs * 0.1 + 0.5)));
        CHECK_EQ(d.windowBlocks(), 4);
        CHECK_NEAR(d.attackAlpha(), 1.0 - std::exp(-100.0 / 25.0), 1e-15);
        CHECK_NEAR(d.releaseAlpha(), 1.0 - std::exp(-100.0 / 600.0), 1e-15);
    }
    GainSmoother s;
    CHECK_NEAR(s.attackAlpha(), 1.0 - std::exp(-100.0 / 250.0), 1e-15);
    CHECK_NEAR(s.releaseAlpha(), 1.0 - std::exp(-100.0 / 3000.0), 1e-15);
    // Attack is used when the gain DEcreases.
    s.reset(0.0);
    CHECK_NEAR(s.update(-10.0), -10.0 * s.attackAlpha(), 1e-12);
    s.reset(0.0);
    CHECK_NEAR(s.update(10.0), 10.0 * s.releaseAlpha(), 1e-12);

    // Gain computer: bounded [-4, +6], 0.5 dB cap below -40 dB, NaN -> 0, monotone non-increasing.
    double prev = 1e9;
    for (double l = -150.0; l <= 30.0; l += 0.01) {
        const double g = GainComputer::computeGainDb(l);
        CHECK(g <= 6.0 + 1e-12 && g >= -4.0 - 1e-12);
        if (l < -40.0) CHECK(g <= 0.5 + 1e-12);
        if (l > -39.995) CHECK(g <= prev + 1e-12);  // the -40 dB noise-floor cap is a step
        prev = g;
    }
    CHECK_EQ(GainComputer::computeGainDb(-12.0), 0.0);
    CHECK_EQ(GainComputer::computeGainDb(-18.0), 6.0);
    CHECK_EQ(GainComputer::computeGainDb(-60.0), 0.5);
    CHECK_EQ(GainComputer::computeGainDb(std::numeric_limits<double>::quiet_NaN()), 0.0);
    // Above the knee: slope 1 - 1/1.6 per dB over threshold -6 dB.
    CHECK_NEAR(GainComputer::compressionGainDb(-6.0 + 5.0), -(1.0 - 1.0 / 1.6) * 5.0, 1e-12);
    CHECK_EQ(GainComputer::compressionGainDb(-6.0 - 4.0), 0.0);
}

TEST(Audit_ISO226_2023_Table1AllBands) {
    using namespace ft::loudness;
    const double f[29] = {20, 25, 31.5, 40, 50, 63, 80, 100, 125, 160, 200, 250, 315, 400, 500,
                          630, 800, 1000, 1250, 1600, 2000, 2500, 3150, 4000, 5000, 6300, 8000, 10000, 12500};
    const double af[29] = {0.635, 0.602, 0.569, 0.537, 0.509, 0.482, 0.456, 0.433, 0.412, 0.391,
                           0.373, 0.357, 0.343, 0.330, 0.320, 0.311, 0.303, 0.300, 0.295, 0.292,
                           0.290, 0.290, 0.289, 0.289, 0.289, 0.293, 0.303, 0.323, 0.354};
    const double lu[29] = {-31.5, -27.2, -23.1, -19.3, -16.1, -13.1, -10.4, -8.2, -6.3, -4.6,
                           -3.2, -2.1, -1.2, -0.5, 0.0, 0.4, 0.5, 0.0, -2.7, -4.2,
                           -1.2, 1.4, 2.3, 1.0, -2.3, -7.2, -11.2, -10.9, -3.5};
    const double tf[29] = {78.1, 68.7, 59.5, 51.1, 44.0, 37.5, 31.5, 26.5, 22.1, 17.9,
                           14.4, 11.4, 8.6, 6.2, 4.4, 3.0, 2.2, 2.4, 3.5, 1.7,
                           -1.3, -4.2, -6.0, -5.4, -1.5, 6.0, 12.6, 13.9, 12.3};
    REQUIRE(kISO226BandCount == 29);
    for (int i = 0; i < 29; ++i) {
        CHECK_EQ(kISO226Frequencies[i], f[i]);
        CHECK_EQ(kISO226AlphaF[i], af[i]);
        CHECK_EQ(kISO226LU[i], lu[i]);
        CHECK_EQ(kISO226Tf[i], tf[i]);
    }
    CHECK_EQ(kISO226Tf[0], 78.1);
    CHECK_EQ(kISO226AlphaR, 0.300);
    CHECK_EQ(kISO226ThresholdAt1kHz, 2.4);
    CHECK_EQ(kISO226ReferenceIndex, 17);
    CHECK_EQ(kISO226Frequencies[17], 1000.0);

    // Formula (1) recomputed independently for 20..90 phon.
    for (double ln = 20.0; ln <= 90.0; ln += 10.0) {
        for (int i = 0; i < 29; ++i) {
            const double inner = std::pow(4e-10, 0.3 - af[i]) * (std::pow(10.0, 0.03 * ln) - std::pow(10.0, 0.072)) +
                                 std::pow(10.0, af[i] * (tf[i] + lu[i]) / 10.0);
            const double lf = 10.0 / af[i] * std::log10(inner) - lu[i];
            CHECK_NEAR(ISO226Contours::soundPressureLevel(i, ln), lf, 1e-9);
        }
        CHECK_NEAR(ISO226Contours::soundPressureLevel(17, ln), ln, 1e-6);  // 1 kHz identity
    }
}

TEST(Audit_PhonMappingFitGridAndSections) {
    using namespace ft::loudness;
    for (double v = 0.0; v <= 1.0; v += 0.01)
        CHECK_NEAR(LoudnessCompensator::phonForVolume(v), 20.0 + 60.0 * std::sqrt(v), 1e-12);
    CHECK_EQ(LoudnessCompensator::phonForVolume(-1.0), 20.0);
    CHECK_EQ(LoudnessCompensator::phonForVolume(7.0), 80.0);
    CHECK_EQ(kLoudnessReferencePhon, 80.0);
    CHECK_EQ(kLoudnessPhonSkipThreshold, 1.0);
    CHECK_EQ(kLoudnessBypassGainDb, 0.1);
    CHECK_EQ(kLoudnessFitPointCount, 96);
    CHECK_EQ(kLoudnessFitIterations, 3);
    CHECK_NEAR(LoudnessCompensator::fitFrequency(0), 20.0, 1e-9);
    CHECK_NEAR(LoudnessCompensator::fitFrequency(95), 20000.0, 1e-6);
    CHECK_NEAR(LoudnessCompensator::fitFrequency(1) / LoudnessCompensator::fitFrequency(0), std::pow(1000.0, 1.0 / 95.0),
               1e-12);
    REQUIRE(kLoudnessSectionCount == 4);
    CHECK(kLoudnessSections[0].type == CompensationSectionType::LowShelf);
    CHECK_EQ(kLoudnessSections[0].frequency, 80.0);
    CHECK_EQ(kLoudnessSections[0].q, 0.707);
    CHECK(kLoudnessSections[1].type == CompensationSectionType::Peaking);
    CHECK_EQ(kLoudnessSections[1].frequency, 180.0);
    CHECK_EQ(kLoudnessSections[1].q, 0.7);
    CHECK(kLoudnessSections[2].type == CompensationSectionType::Peaking);
    CHECK_EQ(kLoudnessSections[2].frequency, 3200.0);
    CHECK_EQ(kLoudnessSections[2].q, 0.7);
    CHECK(kLoudnessSections[3].type == CompensationSectionType::HighShelf);
    CHECK_EQ(kLoudnessSections[3].frequency, 10000.0);
    CHECK_EQ(kLoudnessSections[3].q, 0.85);
    // Section coefficients are the RBJ designs at those parameters.
    CHECK(coeffsMatch(LoudnessCompensator::sectionCoeffs(0, 5.0, 48000.0), rbj(RefLowShelf, 80.0, 0.707, 5.0, 48000.0), 1e-12));
    CHECK(coeffsMatch(LoudnessCompensator::sectionCoeffs(1, 2.0, 48000.0), rbj(RefPeak, 180.0, 0.7, 2.0, 48000.0), 1e-12));
    CHECK(coeffsMatch(LoudnessCompensator::sectionCoeffs(2, -1.0, 48000.0), rbj(RefPeak, 3200.0, 0.7, -1.0, 48000.0), 1e-12));
    CHECK(coeffsMatch(LoudnessCompensator::sectionCoeffs(3, 3.0, 48000.0), rbj(RefHighShelf, 10000.0, 0.85, 3.0, 48000.0), 1e-12));
    // 80 phon (full volume) => all gains ~0 => bypass.
    CHECK(LoudnessCompensator::fit(80.0, 48000.0).bypass);
    CHECK(!LoudnessCompensator::fit(40.0, 48000.0).bypass);
}

TEST(Audit_GateVuVolumeConstants) {
    CHECK_EQ(ft::tap::kVuPeakAlpha, 0.35);
    CHECK_EQ(ft::tap::kGateSilenceThreshold, 1e-5f);
    CHECK(ft::tap::kGateRampMs >= 15.0 && ft::tap::kGateRampMs <= 20.0);
    CHECK_EQ(ft::tap::kGateSilenceHoldMs, 500.0);
    CHECK_EQ(VolumeMapping::sliderToGain(0.5), 0.25);
    CHECK_EQ(VolumeMapping::sliderToGain(2.0), 1.0);
    CHECK_EQ(VolumeMapping::gainToSlider(0.25), 0.5);
    CHECK_EQ(VolumeMapping::gainToSlider(9.0), 1.0);
    CHECK_EQ(VolumeMapping::sanitizeBoost(3.0), 3.0);
    CHECK_EQ(VolumeMapping::sanitizeBoost(9.0), 4.0);
    CHECK_EQ(VolumeMapping::sanitizeBoost(std::numeric_limits<double>::quiet_NaN()), 1.0);
    for (double p = 0.0; p <= 1.0; p += 0.05)
        CHECK_NEAR(ft::tap::OutputGate::rampGain(p), 0.5 * (1.0 - std::cos(kPiRef * p)), 1e-7);
}
