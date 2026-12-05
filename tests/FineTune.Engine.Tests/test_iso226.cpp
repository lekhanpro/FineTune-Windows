// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. ISO 226:2023 table / formula and the 4-section fit.
#include <cmath>

#include "../../src/FineTune.Engine/dsp/BiquadMath.h"
#include "../../src/FineTune.Engine/loudness/ISO226Contours.h"
#include "../../src/FineTune.Engine/loudness/LoudnessCompensator.h"
#include "ft_test.h"

using namespace ft::loudness;

TEST(ISO226_TableSpotChecks) {
    CHECK_EQ(kISO226BandCount, 29);
    CHECK_EQ(kISO226ReferenceIndex, 17);
    CHECK_NEAR(kISO226Frequencies[0], 20.0, 0.0);
    CHECK_NEAR(kISO226Frequencies[2], 31.5, 0.0);
    CHECK_NEAR(kISO226Frequencies[17], 1000.0, 0.0);
    CHECK_NEAR(kISO226Frequencies[28], 12500.0, 0.0);
    CHECK_NEAR(kISO226AlphaR, 0.300, 0.0);
    // 20 Hz row (Tf per ISO 389-7:2019).
    CHECK_NEAR(kISO226AlphaF[0], 0.635, 0.0);
    CHECK_NEAR(kISO226LU[0], -31.5, 0.0);
    CHECK_NEAR(kISO226Tf[0], 78.1, 0.0);
    // 1 kHz row.
    CHECK_NEAR(kISO226AlphaF[17], 0.300, 0.0);
    CHECK_NEAR(kISO226LU[17], 0.0, 0.0);
    CHECK_NEAR(kISO226Tf[17], 2.4, 0.0);
    // 4 kHz and 12.5 kHz rows.
    CHECK_NEAR(kISO226AlphaF[23], 0.289, 0.0);
    CHECK_NEAR(kISO226LU[23], 1.0, 0.0);
    CHECK_NEAR(kISO226Tf[23], -5.4, 0.0);
    CHECK_NEAR(kISO226AlphaF[28], 0.354, 0.0);
    CHECK_NEAR(kISO226LU[28], -3.5, 0.0);
    CHECK_NEAR(kISO226Tf[28], 12.3, 0.0);
    for (int i = 1; i < kISO226BandCount; ++i) CHECK(kISO226Frequencies[i] > kISO226Frequencies[i - 1]);
}

TEST(ISO226_FormulaReproducesLoudnessLevelAt1kHz) {
    for (double phon = 20.0; phon <= 90.0; phon += 2.5) {
        CHECK_NEAR(ISO226Contours::soundPressureLevel(kISO226ReferenceIndex, phon), phon, 1e-9);
    }
}

TEST(ISO226_FortyPhonContourShape) {
    // Published 40-phon contour values (dB SPL). The 2023 revision of the table moves these
    // by well under 0.5 dB, so they bound the implementation of Formula (1) + Table 1.
    const double ref[kISO226BandCount] = {99.85, 93.94, 88.17, 82.63, 77.78, 73.08, 68.48, 64.37, 60.59, 56.70,
                                          53.41, 50.40, 47.58, 44.98, 43.05, 41.34, 40.06, 40.01, 41.82, 42.51,
                                          39.23, 36.51, 35.61, 36.65, 40.01, 45.83, 51.80, 54.28, 51.49};
    double c[kISO226BandCount];
    ISO226Contours::contour(40.0, c);
    for (int i = 0; i < kISO226BandCount; ++i) CHECK_NEAR(c[i], ref[i], 0.5);
    // Most sensitive region around 3–4 kHz.
    CHECK(c[22] < c[17] && c[23] < c[17]);
}

TEST(ISO226_ContoursMonotonicInPhon) {
    for (int b = 0; b < kISO226BandCount; ++b) {
        double prev = -1e9;
        for (double phon = 20.0; phon <= 90.0; phon += 1.0) {
            const double l = ISO226Contours::soundPressureLevel(b, phon);
            CHECK(l > prev);
            prev = l;
        }
    }
}

TEST(ISO226_DeltaGainAndInterpolation) {
    for (int b = 0; b < kISO226BandCount; ++b) CHECK_NEAR(ISO226Contours::deltaGainDb(b, 80.0, 80.0), 0.0, 1e-9);
    CHECK_NEAR(ISO226Contours::deltaGainDb(kISO226ReferenceIndex, 40.0, 80.0), 0.0, 1e-9);
    CHECK(ISO226Contours::deltaGainDb(0, 40.0, 80.0) > 15.0);   // bass boost at low level
    CHECK(ISO226Contours::deltaGainDb(23, 40.0, 80.0) < 0.0);   // slight 4 kHz cut
    CHECK(ISO226Contours::deltaGainDb(0, 20.0, 80.0) > ISO226Contours::deltaGainDb(0, 40.0, 80.0));

    double curve[kISO226BandCount];
    ISO226Contours::deltaGainsDb(40.0, 80.0, curve);
    CHECK_NEAR(ISO226Contours::interpolate(curve, 1000.0), 0.0, 1e-12);
    CHECK_NEAR(ISO226Contours::interpolate(curve, 100.0), curve[7], 1e-12);
    CHECK_NEAR(ISO226Contours::interpolate(curve, 10.0), curve[0], 1e-12);
    CHECK_NEAR(ISO226Contours::interpolate(curve, 20000.0), curve[28], 1e-12);
    // Log-midpoint between 100 and 125 Hz is the arithmetic mean of the two values.
    CHECK_NEAR(ISO226Contours::interpolate(curve, std::sqrt(100.0 * 125.0)), 0.5 * (curve[7] + curve[8]), 1e-9);
}

TEST(LoudnessCompensator_PhonMapping) {
    CHECK_NEAR(LoudnessCompensator::phonForVolume(0.0), 20.0, 1e-12);
    CHECK_NEAR(LoudnessCompensator::phonForVolume(1.0), 80.0, 1e-12);
    CHECK_NEAR(LoudnessCompensator::phonForVolume(0.25), 50.0, 1e-12);
    CHECK_NEAR(LoudnessCompensator::phonForVolume(-3.0), 20.0, 1e-12);
    CHECK_NEAR(LoudnessCompensator::phonForVolume(7.0), 80.0, 1e-12);
    CHECK_NEAR(LoudnessCompensator::fitFrequency(0), 20.0, 1e-9);
    CHECK_NEAR(LoudnessCompensator::fitFrequency(kLoudnessFitPointCount - 1), 20000.0, 1e-6);
    CHECK_EQ(kLoudnessFitPointCount, 96);
}

namespace {
double maxFitError(const LoudnessFitResult& r, double phon, double fs, double fLo, double fHi) {
    double worst = 0.0;
    for (int i = 0; i < 400; ++i) {
        const double f = fLo * std::pow(fHi / fLo, i / 399.0);
        double model = 0.0;
        for (int j = 0; j < kLoudnessSectionCount; ++j) {
            if (!r.sectionActive[j]) continue;
            model += ft::dsp::BiquadMath::magnitudeDb(LoudnessCompensator::sectionCoeffs(j, r.gainsDb[j], fs), f, fs);
        }
        const double e = std::fabs(model - LoudnessCompensator::targetDb(f, phon));
        if (e > worst) worst = e;
    }
    return worst;
}
}  // namespace

TEST(LoudnessCompensator_FitAccuracyAt40Phon) {
    const double rates[] = {44100.0, 48000.0, 96000.0};
    for (size_t k = 0; k < 3; ++k) {
        const LoudnessFitResult r = LoudnessCompensator::fit(40.0, rates[k]);
        CHECK(!r.bypass);
        CHECK(maxFitError(r, 40.0, rates[k], 50.0, 10000.0) < 1.5);
        CHECK(r.rmsErrorDb < 1.0);
        CHECK(r.gainsDb[0] > 10.0);   // 80 Hz shelf boosts bass
        CHECK(r.gainsDb[2] < 0.0);    // 3.2 kHz presence dip
        CHECK(r.gainsDb[3] > 0.0);    // 10 kHz shelf lifts treble
    }
    // Other levels stay well fitted too.
    CHECK(maxFitError(LoudnessCompensator::fit(20.0, 48000.0), 20.0, 48000.0, 50.0, 10000.0) < 1.5);
    CHECK(maxFitError(LoudnessCompensator::fit(60.0, 48000.0), 60.0, 48000.0, 50.0, 10000.0) < 1.5);
}

TEST(LoudnessCompensator_BypassSkipAndLowRates) {
    CHECK(LoudnessCompensator::fit(80.0, 48000.0).bypass);

    LoudnessCompensator comp;
    comp.prepare(48000.0, 2);
    CHECK(comp.isBypassed());          // disabled by default
    comp.setEnabled(true);
    comp.setVolume(1.0);               // 80 phon -> all gains < 0.1 dB -> bypass
    CHECK(comp.isBypassed());
    comp.setVolume(0.25);              // 50 phon
    CHECK(!comp.isBypassed());
    const int fits = comp.fitCount();
    CHECK_NEAR(comp.currentPhon(), 50.0, 1e-9);
    // 50.5 phon: |dphon| < 1 -> skipped.
    const double v505 = std::pow((50.5 - 20.0) / 60.0, 2.0);
    comp.setVolume(v505);
    CHECK_EQ(comp.fitCount(), fits);
    CHECK_NEAR(comp.currentPhon(), 50.0, 1e-9);
    // 52 phon: refit.
    comp.setVolume(std::pow((52.0 - 20.0) / 60.0, 2.0));
    CHECK_EQ(comp.fitCount(), fits + 1);
    CHECK_NEAR(comp.currentPhon(), 52.0, 1e-9);
    comp.setEnabled(false);
    CHECK(comp.isBypassed());

    // 16 kHz device (HFP): 10 kHz shelf is above Nyquist and excluded, fit still finite.
    const LoudnessFitResult low = LoudnessCompensator::fit(30.0, 16000.0);
    CHECK(!low.sectionActive[3]);
    CHECK_EQ(low.gainsDb[3], 0.0);
    for (int j = 0; j < 3; ++j) CHECK(std::isfinite(low.gainsDb[j]));
    CHECK(maxFitError(low, 30.0, 16000.0, 50.0, 5000.0) < 2.5);
}
