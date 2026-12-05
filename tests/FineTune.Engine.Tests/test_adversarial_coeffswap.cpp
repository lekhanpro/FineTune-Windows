// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// Adversarial coefficient-swap tests (regressions for the click bugs found in the DSP audit):
//   * BiquadProcessor used Transposed DF-II, whose state depends on the coefficients that
//     produced it, so every slider step produced a transient; and a band crossing 0 dB was
//     turned into a unity slot whose delay state was zeroed (spec: "do not zero delay
//     buffers when gains change"). Now: Direct Form I + "neutral" 0 dB sections.
// Guards (passed before and after the fix, kept to pin the behaviour): smooth single-band
// drags, re-activation after bypass, block-size invariance (1-frame buffers must equal one
// big buffer, including a coefficient change at the same sample), static DF-I accuracy,
// and the neutral section's exact identity.
#include <cmath>
#include <cstring>
#include <vector>

#include "../../src/FineTune.Engine/dsp/AutoEQProcessor.h"
#include "../../src/FineTune.Engine/dsp/BiquadMath.h"
#include "../../src/FineTune.Engine/dsp/BiquadProcessor.h"
#include "../../src/FineTune.Engine/dsp/DeferredDeleter.h"
#include "../../src/FineTune.Engine/dsp/EQProcessor.h"
#include "../../src/FineTune.Engine/loudness/LoudnessCompensator.h"
#include "ft_test.h"
#include "test_adversarial_util.h"
#include "test_util.h"

using namespace ft::dsp;
using namespace ft_adv;

namespace {

const double kFs = 48000.0;

void sine(std::vector<float>& b, int frames, double f, double amp, long& t, double fs = kFs) {
    b.resize(static_cast<size_t>(frames));
    for (int i = 0; i < frames; ++i, ++t) b[static_cast<size_t>(i)] = static_cast<float>(amp * std::sin(2.0 * kPiRef * f * t / fs));
}

BiquadCascade eqCascade(const float g[kEQBandCount]) { return EQProcessor::designCascade(g, true, kFs); }

}  // namespace

TEST(Adv_NeutralSectionIsExactIdentityWithBandPoles) {
    const double rates[] = {8000.0, 22050.0, 48000.0, 384000.0};
    for (double fs : rates) {
        for (int b = 0; b < kEQBandCount; ++b) {
            const double f = kEQFrequencies[b];
            const BiquadCoeffs n = BiquadMath::neutral(f, kEQQ, fs);
            if (f >= fs / 2.0) {
                CHECK(n.isUnity());  // Nyquist guard
                continue;
            }
            CHECK(!n.isUnity());
            CHECK_EQ(n.b0, 1.0);
            CHECK_EQ(n.b1, n.a1);
            CHECK_EQ(n.b2, n.a2);
            CHECK(BiquadMath::isStable(n));
            // Same poles as any non-zero-gain RBJ peaking design of this band at A -> 1.
            const RefBiquad r = rbj(RefPeak, f, kEQQ, 1e-9, fs);
            CHECK_NEAR(n.a1, r.a1 / r.a0, 1e-9);
            CHECK_NEAR(n.a2, r.a2 / r.a0, 1e-9);
            for (double pf = 10.0; pf < fs / 2.0; pf *= 1.37) CHECK_NEAR(BiquadMath::magnitudeDb(n, pf, fs), 0.0, 1e-9);
        }
    }
    CHECK(BiquadMath::neutral(0.0, 1.0, 48000.0).isUnity());
    CHECK(BiquadMath::neutral(1000.0, 0.0, 48000.0).isUnity());
    CHECK(BiquadMath::neutral(1000.0, 1.0, -1.0).isUnity());
    CHECK(BiquadMath::neutral(std::nan(""), 1.0, 48000.0).isUnity());
}

TEST(Adv_EqFlatBandsAreNeutralWhileActiveAndResponseUnchanged) {
    float g[kEQBandCount] = {0, 0, 6, 0, 0, 0, 0, 0, 0, 0};
    const double rates[] = {8000.0, 22050.0, 48000.0};
    for (double fs : rates) {
        const BiquadCascade c = EQProcessor::designCascade(g, true, fs);
        CHECK(!c.bypass);
        CHECK_EQ(c.sectionCount, kEQBandCount);
        for (int b = 0; b < kEQBandCount; ++b) {
            if (kEQFrequencies[b] >= fs / 2.0) CHECK(c.sections[b].isUnity());
            else CHECK(!c.sections[b].isUnity());
        }
        const RefBiquad r = rbj(RefPeak, 125.0, kEQQ, 6.0, fs);
        for (double pf = 15.0; pf < fs / 2.0; pf *= 1.21) {
            CHECK_NEAR(BiquadMath::cascadeMagnitudeDb(c.sections, c.sectionCount, pf, fs), refMagDb(r, pf, fs), 1e-7);
        }
    }
    // All flat -> still a zero-cost bypass.
    float flat[kEQBandCount] = {0, 0, 0, 0, 0, 0, 0, 0, 0, 0};
    CHECK(EQProcessor::designCascade(flat, true, 48000.0).bypass);
}

TEST(Adv_EqBandsTogglingThroughZeroDbAreClickFree) {
    // 100 Hz tone through a +6 dB 125 Hz band; three other bands are toggled between 0 dB
    // and +/-tog every 256-frame buffer. Before the fix the max step was 2-12x the steady
    // step (state zeroing + TDF-II coefficient swap transients).
    const double toggles[] = {0.5, 1.0, 3.0};
    for (double tog : toggles) {
        EQProcessor eq;
        eq.prepare(kFs, 1);
        float g[kEQBandCount] = {0, 0, 6, 0, 0, 0, 0, 0, 0, 0};
        eq.setSettings(g, true);
        long t = 0;
        std::vector<float> blk, steady, all;
        for (int k = 0; k < 70; ++k) {
            sine(blk, 256, 100.0, 0.3, t);
            eq.process(&blk[0], 256);
            if (k >= 50) steady.insert(steady.end(), blk.begin(), blk.end());
        }
        for (int k = 0; k < 300; ++k) {
            g[0] = (k % 2) ? static_cast<float>(tog) : 0.0f;
            g[9] = ((k / 2) % 2) ? static_cast<float>(-tog) : 0.0f;
            g[5] = ((k / 3) % 2) ? static_cast<float>(tog) : 0.0f;
            eq.setSettings(g, true);
            sine(blk, 256, 100.0, 0.3, t);
            eq.process(&blk[0], 256);
            all.insert(all.end(), blk.begin(), blk.end());
            if (k % 64 == 0) DeferredDeleter::shared().collect();
        }
        const double ratio = maxStep(all, 1, 0) / maxStep(steady, 1, 0);
        CHECK(ratio < 1.35);
        CHECK_EQ(eq.nanRecoveryCount(), 0);
    }
}

TEST(Adv_EqSmoothSliderDragIsClickFree) {
    // A single band dragged -12 -> +12 -> -12 dB in 0.25 dB steps, one step per 128-frame
    // buffer, on a tone at the band centre. The output may only change as fast as the
    // gain changes: max step stays within the natural slope of the loudest output.
    EQProcessor eq;
    eq.prepare(kFs, 1);
    float g[kEQBandCount] = {0, 0, 0, 0, -12, 0, 0, 0, 0, 0};
    eq.setSettings(g, true);
    long t = 0;
    std::vector<float> blk, all;
    for (int k = 0; k < 40; ++k) {
        sine(blk, 128, 500.0, 0.05, t);
        eq.process(&blk[0], 128);
    }
    for (int k = 0; k < 193; ++k) {
        const double v = k <= 96 ? -12.0 + 0.25 * k : 12.0 - 0.25 * (k - 96);
        g[4] = static_cast<float>(v);
        eq.setSettings(g, true);
        sine(blk, 128, 500.0, 0.05, t);
        eq.process(&blk[0], 128);
        all.insert(all.end(), blk.begin(), blk.end());
    }
    const double peak = ft_test_util::peakAbs(&all[0], all.size());
    const double naturalSlope = peak * 2.0 * kPiRef * 500.0 / kFs;
    CHECK(peak > 0.05 * 3.5);  // reached ~ +12 dB
    CHECK(maxStep(all, 1, 0) < naturalSlope * 1.1);
}

TEST(Adv_ReenableAfterBypassIsClickFree) {
    // Disabled (bypassed) EQ passes a tone; enabling a gentle setting mid-stream must not
    // produce a discontinuity. Same for an AutoEQ preamp/filter.
    EQProcessor eq;
    eq.prepare(kFs, 1);
    float g[kEQBandCount] = {0, 0, 0, 0, 0, 0, 1.0f, 0, 0, 0};
    long t = 0;
    std::vector<float> blk, all;
    for (int k = 0; k < 10; ++k) {
        sine(blk, 256, 300.0, 0.5, t);
        eq.process(&blk[0], 256);
        all.insert(all.end(), blk.begin(), blk.end());
    }
    eq.setSettings(g, true);
    for (int k = 0; k < 10; ++k) {
        sine(blk, 256, 300.0, 0.5, t);
        eq.process(&blk[0], 256);
        all.insert(all.end(), blk.begin(), blk.end());
    }
    const double natural = 0.5 * 1.13 * 2.0 * kPiRef * 300.0 / kFs;
    CHECK(maxStep(all, 1, 0) < natural * 1.1);

    AutoEQProcessor aeq;
    aeq.prepare(kFs, 2);
    FT_AutoEQProfile p;
    std::memset(&p, 0, sizeof(p));
    p.enabled = 1;
    p.preampEnabled = 1;
    p.preampDb = -1.0f;
    p.optimizedSampleRate = 48000.0f;
    p.filterCount = 1;
    p.filters[0].type = FT_FILTER_PEAKING;
    p.filters[0].frequency = 3000.0f;
    p.filters[0].gainDb = 1.0f;
    p.filters[0].q = 1.0f;
    std::vector<float> st(512), allL;
    t = 0;
    for (int k = 0; k < 20; ++k) {
        if (k == 10) aeq.setProfile(&p);
        for (int i = 0; i < 256; ++i, ++t) {
            const float v = static_cast<float>(0.5 * std::sin(2.0 * kPiRef * 300.0 * t / kFs));
            st[2 * i] = v;
            st[2 * i + 1] = -v;
        }
        aeq.process(&st[0], 256);
        for (int i = 0; i < 256; ++i) allL.push_back(st[2 * i]);
    }
    CHECK(maxStep(allL, 1, 0) < 0.5 * 2.0 * kPiRef * 300.0 / kFs * 1.1);
}

TEST(Adv_BlockSizeInvarianceWithMidStreamCoefficientChange) {
    // Processing frame-by-frame, in odd chunks, or in one block must give the same output,
    // including when the cascade changes at the same sample (and slots go unity <-> active
    // and the whole processor goes bypass -> active -> bypass).
    const int total = 6000;
    const int switches[] = {1000, 2500, 4000, 5000};
    float gA[kEQBandCount] = {3, 0, 0, 0, 0, -2, 0, 0, 0, 6};
    float gB[kEQBandCount] = {0, 0, 4, 0, 0, 0, 0, 0, 0, 0};
    BiquadCascade bypass;  // default: bypass
    BiquadCascade unitySlots;  // positional cascade with explicit unity slots
    unitySlots.bypass = false;
    unitySlots.sectionCount = 10;
    unitySlots.sections[3] = BiquadMath::peaking(250.0, 1.4, 5.0, kFs);
    const BiquadCascade* sequence[] = {nullptr, nullptr, &bypass, nullptr, &unitySlots};
    BiquadCascade cA = eqCascade(gA), cB = eqCascade(gB);
    sequence[0] = &cA;
    sequence[1] = &cB;
    sequence[3] = &cA;

    ft_test_util::Noise n(5);
    std::vector<float> input(static_cast<size_t>(total) * 2);
    for (size_t i = 0; i < input.size(); ++i) input[i] = n.next(0.4f);

    const int chunkSizes[] = {total, 1, 7, 333};
    std::vector<float> reference;
    for (int cs : chunkSizes) {
        BiquadProcessor bp;
        bp.prepare(2);
        std::vector<float> buf = input;
        int seg = 0;
        bp.setCascade(*sequence[0]);
        int pos = 0;
        while (pos < total) {
            const int nextSwitch = seg < 4 ? switches[seg] : total;
            int len = cs;
            if (pos + len > nextSwitch) len = nextSwitch - pos;
            bp.process(&buf[static_cast<size_t>(pos) * 2], len);
            pos += len;
            if (pos == nextSwitch && seg < 4) {
                ++seg;
                bp.setCascade(*sequence[seg]);
            }
        }
        CHECK(ft_test_util::allFinite(&buf[0], buf.size()));
        if (reference.empty()) {
            reference = buf;
        } else {
            double maxDiff = 0.0;
            for (size_t i = 0; i < buf.size(); ++i) maxDiff = std::fmax(maxDiff, std::fabs(buf[i] - reference[i]));
            CHECK(maxDiff < 1e-6);
        }
    }
    DeferredDeleter::shared().collect();
}

TEST(Adv_StaticCascadeMatchesDirectEvaluation) {
    // With fixed coefficients the DF-I processor must equal a straightforward double
    // reference of the cascade (zero initial state) to float precision, at every rate.
    const double rates[] = {8000.0, 22050.0, 48000.0, 384000.0};
    for (double fs : rates) {
        float g[kEQBandCount] = {12, -12, 6, -6, 3, -3, 9, -9, 12, -12};
        const BiquadCascade c = EQProcessor::designCascade(g, true, fs);
        BiquadProcessor bp;
        bp.prepare(1);
        bp.setCascade(c);
        std::vector<float> buf(4096);
        ft_test_util::Noise n(11);
        for (size_t i = 0; i < buf.size(); ++i) buf[i] = n.next(0.25f);
        std::vector<double> ref(buf.begin(), buf.end());
        for (int s = 0; s < c.sectionCount; ++s) {
            const BiquadCoeffs& q = c.sections[s];
            double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
            for (size_t i = 0; i < ref.size(); ++i) {
                const double x = ref[i];
                const double y = q.b0 * x + q.b1 * x1 + q.b2 * x2 - q.a1 * y1 - q.a2 * y2;
                x2 = x1; x1 = x; y2 = y1; y1 = y;
                ref[i] = y;
            }
        }
        // The engine rounds to float only at the cascade output; tolerance relative.
        bp.process(&buf[0], static_cast<int>(buf.size()));
        double maxErr = 0.0, peak = 0.0;
        for (size_t i = 0; i < buf.size(); ++i) {
            maxErr = std::fmax(maxErr, std::fabs(buf[i] - ref[i]));
            peak = std::fmax(peak, std::fabs(ref[i]));
        }
        CHECK(maxErr <= peak * 1e-6 + 1e-9);
    }
    DeferredDeleter::shared().collect();
}

TEST(Adv_CompensatorVolumeStepsDoNotClick) {
    // Volume sweeps re-fit the 4-section ISO 226 cascade every ~1 phon. Each swap must not
    // produce a discontinuity: per-buffer max step stays within the natural slope of the
    // local output peak (+15 %).
    ft::loudness::LoudnessCompensator lc;
    lc.prepare(kFs, 1);
    lc.setEnabled(true);
    lc.setVolume(0.6);
    long t = 0;
    std::vector<float> blk;
    const double f = 150.0;
    for (int k = 0; k < 100; ++k) {
        sine(blk, 480, f, 0.05, t);
        lc.process(&blk[0], 480);
    }
    std::vector<float> prevTail;
    double worst = 0.0;
    for (int k = 0; k < 400; ++k) {
        const double v = k < 200 ? 0.6 - 0.0029 * k : 0.02 + 0.0049 * (k - 200);
        lc.setVolume(v);
        sine(blk, 480, f, 0.05, t);
        std::vector<float> withPrev;
        if (!prevTail.empty()) withPrev.push_back(prevTail.back());
        lc.process(&blk[0], 480);
        withPrev.insert(withPrev.end(), blk.begin(), blk.end());
        const double pk = ft_test_util::peakAbs(&blk[0], blk.size());
        const double ratio = maxStep(withPrev, 1, 0) / (pk * 2.0 * kPiRef * f / kFs);
        if (ratio > worst) worst = ratio;
        prevTail = blk;
        if (k % 64 == 0) DeferredDeleter::shared().collect();
    }
    CHECK(worst < 1.15);
}
