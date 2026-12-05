// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// Rapid parameter changes while processing: no clicks above a threshold, no NaN, bounded.
// The click metric is the largest sample-to-sample step, compared against the largest
// step of the same signal in steady state.
#include <cmath>
#include <cstring>
#include <vector>

#include "../../src/FineTune.Engine/dsp/AutoEQProcessor.h"
#include "../../src/FineTune.Engine/dsp/DeferredDeleter.h"
#include "../../src/FineTune.Engine/dsp/EQPresets.h"
#include "../../src/FineTune.Engine/dsp/EQProcessor.h"
#include "../../src/FineTune.Engine/loudness/LoudnessCompensator.h"
#include "../../src/FineTune.Engine/tap/AppDspChain.h"
#include "ft_test.h"
#include "test_adversarial_util.h"
#include "test_util.h"

using namespace ft::dsp;
using namespace ft_adv;
using ft::tap::AppDspChain;

namespace {

const double kFs = 48000.0;

void sineBlock(std::vector<float>& b, int frames, int ch, double f, double amp, long& t) {
    b.resize(static_cast<size_t>(frames) * ch);
    for (int i = 0; i < frames; ++i, ++t) {
        const float v = static_cast<float>(amp * std::sin(2.0 * kPiRef * f * t / kFs));
        for (int c = 0; c < ch; ++c) b[static_cast<size_t>(i) * ch + c] = v;
    }
}

}  // namespace

TEST(Adv_EqSliderDragAcrossZeroIsClickFree) {
    // A 100 Hz tone through an EQ whose 125 Hz band is boosted. Dragging OTHER bands back
    // and forth across 0 dB (where their section becomes unity) must not disturb the
    // filter state of the active band.
    EQProcessor eq;
    eq.prepare(kFs, 1);
    float g[kEQBandCount] = {0, 0, 6, 0, 0, 0, 0, 0, 0, 0};
    eq.setSettings(g, true);
    long t = 0;
    std::vector<float> blk, all;
    for (int k = 0; k < 50; ++k) {  // settle
        sineBlock(blk, 256, 1, 100.0, 0.3, t);
        eq.process(&blk[0], 256);
    }
    std::vector<float> steady;
    for (int k = 0; k < 20; ++k) {
        sineBlock(blk, 256, 1, 100.0, 0.3, t);
        eq.process(&blk[0], 256);
        steady.insert(steady.end(), blk.begin(), blk.end());
    }
    const double steadyStep = maxStep(steady, 1, 0);
    for (int k = 0; k < 400; ++k) {
        // 31.25 Hz and 16 kHz sliders oscillate between -0.5 .. +0.5 dB, crossing 0 dB.
        const float v = 0.5f * static_cast<float>(std::sin(k * 0.7));
        g[0] = (k % 3 == 0) ? 0.0f : v;
        g[9] = (k % 4 == 0) ? 0.0f : -v;
        g[5] = (k % 5 == 0) ? 0.0f : 0.25f;
        eq.setSettings(g, true);
        sineBlock(blk, 256, 1, 100.0, 0.3, t);
        eq.process(&blk[0], 256);
        all.insert(all.end(), blk.begin(), blk.end());
        if (k % 64 == 0) DeferredDeleter::shared().collect();
    }
    CHECK(ft_test_util::allFinite(&all[0], all.size()));
    const double dragStep = maxStep(all, 1, 0);
    CHECK(dragStep < steadyStep * 1.25 + 1e-4);
}

TEST(Adv_EqFullRangeSliderSweepNoBlowUp) {
    // Every band slammed between -12 and +12 dB every 32 frames at 384 kHz and 8 kHz.
    const double rates[] = {8000.0, 384000.0};
    for (double fs : rates) {
        EQProcessor eq;
        eq.prepare(fs, 2);
        std::vector<float> blk(64);
        ft_test_util::Noise n(3);
        bool ok = true;
        for (int k = 0; k < 4000; ++k) {
            float g[kEQBandCount];
            for (int b = 0; b < kEQBandCount; ++b) g[b] = ((k + b) % 2) ? 12.0f : -12.0f;
            eq.setSettings(g, (k % 7) != 0);  // also toggles enabled
            for (size_t i = 0; i < blk.size(); ++i) blk[i] = n.next(0.5f);
            eq.process(&blk[0], 32);
            if (!ft_test_util::allFinite(&blk[0], blk.size()) || ft_test_util::peakAbs(&blk[0], blk.size()) > 20.0f) ok = false;
            if (k % 256 == 0) DeferredDeleter::shared().collect();
        }
        CHECK(ok);
        CHECK_EQ(eq.nanRecoveryCount(), 0);
    }
}

TEST(Adv_CompensatorVolumeSweepIsClickFree) {
    ft::loudness::LoudnessCompensator lc;
    lc.prepare(kFs, 1);
    lc.setEnabled(true);
    lc.setVolume(0.6);
    long t = 0;
    std::vector<float> blk, steady, sweep;
    const double f = 150.0;
    for (int k = 0; k < 100; ++k) {
        sineBlock(blk, 480, 1, f, 0.05, t);
        lc.process(&blk[0], 480);
    }
    for (int k = 0; k < 20; ++k) {
        sineBlock(blk, 480, 1, f, 0.05, t);
        lc.process(&blk[0], 480);
        steady.insert(steady.end(), blk.begin(), blk.end());
    }
    // Sweep 0.6 -> 0 -> 1 -> 0.6 in small steps (every callback), crossing the bypass point.
    int fits = lc.fitCount();
    for (int k = 0; k < 600; ++k) {
        double v = k < 200 ? 0.6 - 0.003 * k : (k < 400 ? 0.005 * (k - 200) : 1.0 - 0.002 * (k - 400));
        lc.setVolume(v);
        sineBlock(blk, 480, 1, f, 0.05, t);
        lc.process(&blk[0], 480);
        sweep.insert(sweep.end(), blk.begin(), blk.end());
        if (k % 64 == 0) DeferredDeleter::shared().collect();
    }
    CHECK(lc.fitCount() > fits);
    CHECK(ft_test_util::allFinite(&sweep[0], sweep.size()));
    // Gain changes up to ~+20 dB at 150 Hz, so the natural step grows with gain; allow the
    // steady step scaled by the max gain ratio, but no discontinuities.
    const double steadyPeak = ft_test_util::peakAbs(&steady[0], steady.size());
    const double sweepPeak = ft_test_util::peakAbs(&sweep[0], sweep.size());
    const double steadyStep = maxStep(steady, 1, 0);
    CHECK(maxStep(sweep, 1, 0) < steadyStep * (sweepPeak / steadyPeak) * 1.3 + 1e-4);
}

TEST(Adv_ChainVolumeAndMuteTogglingIsSmooth) {
    AppDspChain chain;
    chain.prepare(kFs, 2, 2, 512);
    std::vector<float> in(2 * 128, 0.2f), out(2 * 128), all;
    for (int k = 0; k < 40; ++k) chain.process(&in[0], &out[0], 128);  // gate open
    for (int k = 0; k < 2000; ++k) {
        switch (k % 5) {
            case 0: chain.setTargetVolume(1.0f); break;
            case 1: chain.setTargetVolume(0.0f); break;
            case 2: chain.setMuted(true); break;
            case 3: chain.setMuted(false); break;
            case 4: chain.setAppVolume(static_cast<float>((k * 37) % 100) / 100.0f, 1.0f); break;
        }
        chain.process(&in[0], &out[0], 128);
        all.insert(all.end(), out.begin(), out.end());
    }
    CHECK(ft_test_util::allFinite(&all[0], all.size()));
    // Volume ramp is a 10 ms one-pole: per-sample step <= |dTarget| * coeff (+ gate ramp).
    const double coeff = 1.0 - std::exp(-1.0 / (kFs * ft::tap::kVolumeRampMs / 1000.0));
    const double gateSlope = kPiRef / 2.0 / (kFs * ft::tap::kGateRampMs / 1000.0);
    CHECK(maxStep(all, 2, 0) <= 0.2 * (coeff + gateSlope) * 1.05);
}

TEST(Adv_ChainCrossfadeReversalsAreContinuous) {
    AppDspChain chain;
    chain.prepare(kFs, 1, 1, 512);
    std::vector<float> in(64, 0.5f), out(64), all;
    for (int k = 0; k < 40; ++k) chain.process(&in[0], &out[0], 64);
    for (int k = 0; k < 3000; ++k) {
        if (k % 3 == 0) chain.beginCrossfade(ft::tap::CrossfadeState::Direction::FadeOut, 20.0);
        if (k % 3 == 1) chain.beginCrossfade(ft::tap::CrossfadeState::Direction::FadeIn, 35.0);
        chain.process(&in[0], &out[0], 64);
        all.insert(all.end(), out.begin(), out.end());
    }
    CHECK(ft_test_util::allFinite(&all[0], all.size()));
    // Equal-power fade over >= 20 ms: max slope pi/2 / 960 samples (x amplitude 0.5).
    const double slope = kPiRef / 2.0 / (kFs * 0.020);
    CHECK(maxStep(all, 1, 0) <= 0.5 * slope * 1.1 + 1e-6);
}

TEST(Adv_ChainRandomControlStormStaysBounded) {
    AppDspChain chain;
    chain.prepare(kFs, 2, 6, 256);
    ft_test_util::Noise n(77);
    std::vector<float> in(2 * 300), out(6 * 300);
    FT_AutoEQProfile prof;
    std::memset(&prof, 0, sizeof(prof));
    prof.enabled = 1;
    prof.preampEnabled = 1;
    prof.optimizedSampleRate = 44100.0f;
    prof.filterCount = 10;
    bool ok = true;
    for (int k = 0; k < 3000; ++k) {
        const int action = static_cast<int>((n.next(1.0f) + 1.0f) * 5.0f);
        switch (action) {
            case 0: chain.setAppVolume((n.next(1.0f) + 1.0f) * 0.6f, 1.0f + static_cast<float>(k % 4)); break;
            case 1: chain.setEQ(kEQPresets[k % kEQPresetCount].gainsDb, k % 9 != 0); break;
            case 2:
                for (int i = 0; i < 10; ++i) {
                    prof.filters[i].type = i % 3;
                    prof.filters[i].frequency = 20.0f + (n.next(1.0f) + 1.0f) * 11000.0f;
                    prof.filters[i].gainDb = n.next(30.0f);
                    prof.filters[i].q = 0.1f + (n.next(1.0f) + 1.0f) * 5.0f;
                }
                prof.preampDb = n.next(30.0f);
                chain.setAutoEQ(k % 11 ? &prof : nullptr);
                break;
            case 3: chain.setLoudness(k % 2 == 0, k % 3 == 0, (n.next(1.0f) + 1.0f) * 0.5); break;
            case 4: chain.setMuted(k % 2 == 0); break;
            case 5: chain.setRoutingMode(k % 2); chain.setDeviceSoftwareGain((n.next(1.0f) + 1.0f) * 0.5f); break;
            case 6: chain.beginCrossfade(static_cast<ft::tap::CrossfadeState::Direction>(k % 3), n.next(100.0f), k % 2 == 0); break;
            case 7: chain.setStereoChannelPreference(k % 7, (k + 3) % 7); break;
            default: break;
        }
        for (size_t i = 0; i < in.size(); ++i) in[i] = n.next(1.0f);
        chain.process(&in[0], &out[0], 300);
        if (!ft_test_util::allFinite(&out[0], out.size()) || ft_test_util::peakAbs(&out[0], out.size()) > 1.0f) ok = false;
        if (k % 128 == 0) DeferredDeleter::shared().collect();
    }
    CHECK(ok);
    CHECK(std::isfinite(chain.peak()));
}
