// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// Extreme sample rates (8 kHz, 22.05 kHz, 384 kHz) and measured frequency responses of the
// EQ presets and AutoEQ filters against the analytic RBJ magnitude (independent transcription).
#include <cmath>
#include <cstring>
#include <vector>

#include "../../src/FineTune.Engine/dsp/AutoEQProcessor.h"
#include "../../src/FineTune.Engine/dsp/BiquadMath.h"
#include "../../src/FineTune.Engine/dsp/EQPresets.h"
#include "../../src/FineTune.Engine/dsp/EQProcessor.h"
#include "../../src/FineTune.Engine/loudness/LoudnessCompensator.h"
#include "../../src/FineTune.Engine/loudness/LoudnessEqualizer.h"
#include "../../src/FineTune.Engine/tap/AppDspChain.h"
#include "ft_test.h"
#include "test_adversarial_util.h"
#include "test_util.h"

using namespace ft::dsp;
using namespace ft_adv;

namespace {

const double kExtremeRates[] = {8000.0, 22050.0, 384000.0};

double analyticEqDb(const float* gains, double f, double fs) {
    double db = 0.0;
    for (int b = 0; b < 10; ++b) {
        db += refMagDb(rbj(RefPeak, kEQFrequencies[b], 1.4, gains[b], fs), f, fs);
    }
    return db;
}

/// Measure the steady-state gain of `proc` (a callable on a mono buffer) at frequency f.
template <typename Proc>
double measureDb(Proc& proc, double f, double fs) {
    // Warm-up long enough for the lowest-Q / lowest-frequency section (>= 20 time constants).
    long warm = static_cast<long>(fs * 0.35);
    const long minCycles = static_cast<long>(std::ceil(fs / f * 8.0));
    long meas = minCycles > 4096 ? minCycles : 4096;
    const long total = warm + meas;
    std::vector<float> buf(static_cast<size_t>(total));
    const double amp = 0.25;
    for (long i = 0; i < total; ++i) buf[static_cast<size_t>(i)] = static_cast<float>(amp * std::sin(2.0 * kPiRef * f * i / fs));
    // Process in callback-sized blocks.
    for (long i = 0; i < total; i += 480) {
        const long n = (total - i) < 480 ? (total - i) : 480;
        proc(&buf[static_cast<size_t>(i)], static_cast<int>(n));
    }
    return sineGainDb(&buf[0], 1, warm, meas, f, fs, amp);
}

struct EqProc {
    EQProcessor* eq;
    void operator()(float* p, int n) { eq->process(p, n); }
};
struct AutoEqProc {
    AutoEQProcessor* aeq;
    void operator()(float* p, int n) { aeq->process(p, n); }
};

}  // namespace

TEST(Adv_EqPresetFrequencyResponseMatchesAnalyticRbj_48k) {
    const double fs = 48000.0;
    const double probes[] = {25.0, 31.25, 45.0, 125.0, 700.0, 1000.0, 3000.0, 8000.0, 12000.0, 16000.0, 20000.0};
    double worst = 0.0;
    for (int p = 0; p < kEQPresetCount; ++p) {
        EQProcessor eq;
        eq.prepare(fs, 1);
        eq.setSettings(kEQPresets[p].gainsDb, true);
        EqProc proc = {&eq};
        for (double f : probes) {
            eq.resetState();
            const double m = measureDb(proc, f, fs);
            const double a = analyticEqDb(kEQPresets[p].gainsDb, f, fs);
            const double e = std::fabs(m - a);
            if (e > worst) worst = e;
            CHECK_NEAR(m, a, 0.01);
        }
    }
    CHECK(worst < 0.01);
}

TEST(Adv_EqResponseAtExtremeRates) {
    // Max-boost, alternating and a preset at 8 k / 22.05 k / 384 k. Bands at/above fs/2 must
    // contribute exactly 0 dB (unity), the rest must match RBJ.
    float alt[10], maxg[10];
    for (int i = 0; i < 10; ++i) {
        alt[i] = (i % 2 ? -12.0f : 12.0f);
        maxg[i] = 12.0f;
    }
    const float* sets[3] = {alt, maxg, kEQPresets[12].gainsDb /* Electronic */};
    for (double fs : kExtremeRates) {
        for (int s = 0; s < 3; ++s) {
            EQProcessor eq;
            eq.prepare(fs, 1);
            eq.setSettings(sets[s], true);
            CHECK(!eq.isBypassed());
            EqProc proc = {&eq};
            const double probes[] = {31.25, 100.0, 1000.0, 3000.0, 0.45 * fs};
            for (double f : probes) {
                eq.resetState();
                CHECK_NEAR(measureDb(proc, f, fs), analyticEqDb(sets[s], f, fs), 0.02);
            }
            // Stability of every designed section.
            const BiquadCascade c = EQProcessor::designCascade(sets[s], true, fs);
            for (int k = 0; k < c.sectionCount; ++k) CHECK(BiquadMath::isStable(c.sections[k]));
        }
    }
}

TEST(Adv_AutoEqResponseWithPrewarpMatchesAnalytic) {
    FT_AutoEQProfile p;
    std::memset(&p, 0, sizeof(p));
    p.enabled = 1;
    p.preampEnabled = 1;
    p.preampDb = -4.5f;
    p.optimizedSampleRate = 48000.0f;
    p.filterCount = 5;
    const int types[5] = {FT_FILTER_LOWSHELF, FT_FILTER_PEAKING, FT_FILTER_PEAKING, FT_FILTER_PEAKING, FT_FILTER_HIGHSHELF};
    const float fr[5] = {105.0f, 450.0f, 2900.0f, 7600.0f, 10000.0f};
    const float gn[5] = {6.2f, -3.1f, 4.4f, -7.9f, 2.5f};
    const float qs[5] = {0.7f, 1.9f, 3.3f, 5.0f, 0.7f};
    for (int i = 0; i < 5; ++i) {
        p.filters[i].type = types[i];
        p.filters[i].frequency = fr[i];
        p.filters[i].gainDb = gn[i];
        p.filters[i].q = qs[i];
    }
    const double rates[] = {48000.0, 44100.0, 22050.0, 8000.0, 384000.0};
    for (double fs : rates) {
        AutoEQProcessor aeq;
        aeq.prepare(fs, 1);
        aeq.setProfile(&p);
        AutoEqProc proc = {&aeq};
        const bool warp = std::fabs(48000.0 - fs) > 1.0;
        RefBiquad ref[5];
        for (int i = 0; i < 5; ++i) {
            double f = fr[i];
            if (warp) {
                const double fa = 48000.0 / kPiRef * std::tan(kPiRef * f / 48000.0);
                f = fs / kPiRef * std::atan(kPiRef * fa / fs);
            }
            const RefType t = types[i] == FT_FILTER_LOWSHELF ? RefLowShelf
                            : types[i] == FT_FILTER_HIGHSHELF ? RefHighShelf : RefPeak;
            ref[i] = rbj(t, f, qs[i], gn[i], fs);
        }
        const double probes[] = {60.0, 450.0, 1000.0, 2900.0, 3900.0};
        for (double f : probes) {
            if (f >= fs / 2.0) continue;
            double a = -4.5;
            for (int i = 0; i < 5; ++i) a += refMagDb(ref[i], f, fs);
            aeq.resetState();
            CHECK_NEAR(measureDb(proc, f, fs), a, 0.02);
        }
    }
}

TEST(Adv_LoudnessCompensatorExtremeRates) {
    for (double fs : kExtremeRates) {
        for (double v = 0.0; v <= 1.0; v += 0.125) {
            const ft::loudness::LoudnessFitResult r = ft::loudness::LoudnessCompensator::fit(
                ft::loudness::LoudnessCompensator::phonForVolume(v), fs);
            for (int j = 0; j < 4; ++j) CHECK(std::isfinite(r.gainsDb[j]) && std::fabs(r.gainsDb[j]) <= 30.0);
            CHECK(std::isfinite(r.rmsErrorDb));
            const BiquadCascade c = ft::loudness::LoudnessCompensator::designCascade(r, fs);
            for (int k = 0; k < c.sectionCount; ++k) CHECK(BiquadMath::isStable(c.sections[k]));
        }
        // 10 kHz shelf must be inactive at 8 k and 22.05 k? (10 k < 11.025 k: active there.)
        const ft::loudness::LoudnessFitResult r = ft::loudness::LoudnessCompensator::fit(40.0, fs);
        CHECK_EQ(r.sectionActive[3], 10000.0 < fs / 2.0);
        CHECK_EQ(r.sectionActive[2], 3200.0 < fs / 2.0);
        if (fs >= 22050.0) CHECK(r.rmsErrorDb < 1.5);
    }
}

TEST(Adv_FullChainAtExtremeRatesStaysClean) {
    for (double fs : kExtremeRates) {
        for (int outCh = 1; outCh <= 8; outCh += 7) {
            ft::tap::AppDspChain chain;
            chain.prepare(fs, 2, outCh, 1024);
            chain.setAppVolume(1.0f, 2.0f);
            chain.setEQ(kEQPresets[1].gainsDb, true);  // Bass Boost
            chain.setLoudness(true, true, 0.3);
            const int frames = static_cast<int>(fs / 100.0);  // 10 ms callbacks
            std::vector<float> in(static_cast<size_t>(frames) * 2), out(static_cast<size_t>(frames) * outCh);
            ft_test_util::Noise n(42);
            bool ok = true;
            for (int k = 0; k < 300; ++k) {  // 3 s
                for (size_t i = 0; i < in.size(); ++i) in[i] = n.next(0.5f);
                chain.process(&in[0], &out[0], frames);
                if (!ft_test_util::allFinite(&out[0], out.size()) || ft_test_util::peakAbs(&out[0], out.size()) > 1.0f)
                    ok = false;
            }
            CHECK(ok);
            CHECK(ft_test_util::rms(&out[0], out.size()) > 0.01);
            CHECK(chain.gatePhase() == ft::tap::OutputGate::Phase::Open);
            CHECK(std::isfinite(chain.loudnessEqualizer().currentGainDb()));
        }
    }
}

TEST(Adv_LoudnessEqualizerConvergesAtExtremeRates) {
    for (double fs : kExtremeRates) {
        ft::loudness::LoudnessEqualizer le;
        le.prepare(fs, 1);
        le.setEnabled(true);
        // Quiet 1 kHz-ish tone (~-24 dB K-weighted): converges to the +6 dB boost cap.
        const double f = fs > 4000.0 ? 1000.0 : 500.0;
        std::vector<float> buf(static_cast<size_t>(fs / 10.0));
        long t = 0;
        for (int k = 0; k < 400; ++k) {  // 40 s
            for (size_t i = 0; i < buf.size(); ++i, ++t)
                buf[i] = static_cast<float>(0.09 * std::sin(2.0 * kPiRef * f * t / fs));
            le.process(&buf[0], static_cast<int>(buf.size()));
        }
        CHECK_NEAR(le.currentGainDb(), 6.0, 0.1);
        CHECK(ft_test_util::allFinite(&buf[0], buf.size()));
    }
}
