// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Jam Room effects: NoiseGate, FreeverbReverb, Ducker.
#include <algorithm>
#include <cmath>
#include <limits>
#include <cstring>
#include <vector>

#include "../../src/FineTune.Engine/jam/Ducker.h"
#include "../../src/FineTune.Engine/jam/FreeverbReverb.h"
#include "../../src/FineTune.Engine/jam/NoiseGate.h"
#include "ft_test.h"
#include "test_util.h"

using ft::jam::Ducker;
using ft::jam::FreeverbReverb;
using ft::jam::NoiseGate;
using ft_test_util::Noise;
using ft_test_util::fillSine;
using ft_test_util::peakAbs;
using ft_test_util::rms;
using ft_test_util::toDb;

// ------------------------------------------------------------------ NoiseGate

TEST(NoiseGate_DisabledIsBitExactBypass) {
    NoiseGate g;
    g.prepare(48000.0);
    Noise n(7u);
    std::vector<float> a(2 * 4800), b;
    for (float& v : a) v = n.next(0.001f);
    b = a;
    g.process(&a[0], 4800, 2);
    CHECK(std::memcmp(&a[0], &b[0], a.size() * sizeof(float)) == 0);
    CHECK_NEAR(g.currentGain(), 1.0, 0.0);
}

TEST(NoiseGate_AttenuatesNoiseBelowThreshold) {
    const double fs = 48000.0;
    NoiseGate g;
    g.prepare(fs);
    g.setThresholdDb(-40.0f);
    g.setEnabled(true);
    Noise n(11u);
    std::vector<float> x(static_cast<size_t>(fs));  // 1 s mono, about -66 dBFS peak
    for (float& v : x) v = n.next(0.0005f);
    const double inRms = rms(&x[0], x.size());
    g.process(&x[0], static_cast<int>(x.size()), 1);
    const size_t tail = x.size() / 2;
    const double outRms = rms(&x[tail], x.size() - tail);
    CHECK(toDb(outRms) - toDb(inRms) < -60.0);
    CHECK(!g.isOpen());
}

TEST(NoiseGate_OpensFastAndPassesSignalAboveThreshold) {
    const double fs = 48000.0;
    NoiseGate g;
    g.prepare(fs);
    g.setThresholdDb(-40.0f);
    g.setEnabled(true);
    std::vector<float> x;
    fillSine(x, 9600, 1, 440.0, fs, 0.5);
    std::vector<float> ref = x;
    g.process(&x[0], 9600, 1);
    CHECK(g.isOpen());
    // Fully open after 5 ms (attack time constant 1 ms -> 1 - e^-5 > 99 %).
    for (int i = 240; i < 9600; ++i) {
        if (std::fabs(x[i] - ref[i]) > 0.01f * std::fabs(ref[i]) + 1e-4f) {
            CHECK(false);
            break;
        }
    }
    CHECK_NEAR(g.currentGain(), 1.0, 1e-3);
}

TEST(NoiseGate_HoldsThenReleases) {
    const double fs = 48000.0;
    NoiseGate g;
    g.prepare(fs);
    g.setThresholdDb(-30.0f);
    g.setEnabled(true);
    std::vector<float> tone;
    fillSine(tone, 4800, 1, 1000.0, fs, 0.5);
    g.process(&tone[0], 4800, 1);
    REQUIRE(g.isOpen());
    // Silence: detector decays in ~10 ms, then the 50 ms hold keeps the gate open.
    std::vector<float> silence(static_cast<size_t>(0.040 * fs), 0.0f);
    g.process(&silence[0], static_cast<int>(silence.size()), 1);
    CHECK(g.isOpen());
    CHECK(g.currentGain() > 0.99f);
    std::vector<float> more(static_cast<size_t>(1.0 * fs), 0.0f);
    g.process(&more[0], static_cast<int>(more.size()), 1);
    CHECK(!g.isOpen());
    CHECK(g.currentGain() < 0.001f);  // closes ~85 ms in, then 100 ms release towards -80 dB
}

TEST(NoiseGate_ThresholdClampAndNaNSafety) {
    NoiseGate g;
    g.setThresholdDb(-200.0f);
    CHECK_NEAR(g.thresholdDb(), -80.0, 0.0);
    g.setThresholdDb(12.0f);
    CHECK_NEAR(g.thresholdDb(), 0.0, 0.0);
    g.setThresholdDb(std::numeric_limits<float>::quiet_NaN());
    CHECK_NEAR(g.thresholdDb(), -60.0, 0.0);
    g.setEnabled(true);
    std::vector<float> x(64, std::numeric_limits<float>::quiet_NaN());
    g.process(&x[0], 64, 1);
    CHECK(!g.isOpen());  // NaN never opens the gate
}

// ------------------------------------------------------------------ Freeverb

TEST(Freeverb_FeedbackBelowUnityForAllRoomSizes) {
    for (int i = 0; i <= 10; ++i) {
        const float fb = FreeverbReverb::feedbackFor(static_cast<float>(i) / 10.0f);
        CHECK(fb >= 0.7f);
        CHECK(fb < 0.99f);
    }
}

TEST(Freeverb_MixZeroIsDryPassthrough) {
    FreeverbReverb r;
    r.prepare(48000.0);
    r.setMix(0.0f);
    r.setEnabled(true);
    Noise n(3u);
    std::vector<float> a(2 * 2048), b;
    for (float& v : a) v = n.next(0.5f);
    b = a;
    r.process(&a[0], 2048, 2);
    for (size_t i = 0; i < a.size(); ++i) {
        if (a[i] != b[i]) {
            CHECK(false);
            break;
        }
    }
}

TEST(Freeverb_ImpulseTailDecaysAndStaysFinite) {
    const double rates[3] = {44100.0, 48000.0, 96000.0};
    for (double fs : rates) {
        FreeverbReverb r;
        r.prepare(fs);
        r.setRoomSize(1.0f);  // longest tail
        r.setDamping(0.0f);
        r.setMix(1.0f);
        r.setEnabled(true);
        const int block = 512;
        std::vector<float> buf(2 * block, 0.0f);
        buf[0] = buf[1] = 1.0f;
        double early = 0.0, late = 0.0;
        const int blocks = static_cast<int>(20.0 * fs / block);  // 20 s
        bool finite = true;
        for (int b = 0; b < blocks; ++b) {
            r.process(&buf[0], block, 2);
            finite = finite && ft_test_util::allFinite(&buf[0], buf.size());
            const double e = rms(&buf[0], buf.size());
            if (b * block < fs) early = e > early ? e : early;
            if (b == blocks - 1) late = e;
            std::fill(buf.begin(), buf.end(), 0.0f);
        }
        CHECK(finite);
        CHECK(early > 1e-4);
        CHECK(late < early * 1e-5);  // > 100 dB of decay after 20 s at maximum room size
    }
}

TEST(Freeverb_BoundedForFullScaleNoise) {
    FreeverbReverb r;
    r.prepare(48000.0);
    r.setRoomSize(1.0f);
    r.setDamping(0.0f);
    r.setMix(1.0f);
    r.setEnabled(true);
    Noise n(99u);
    std::vector<float> buf(2 * 480);
    float maxFirst = 0.0f, maxLast = 0.0f;
    double rmsFirst = 0.0, rmsLast = 0.0;
    bool finite = true;
    for (int b = 0; b < 2000; ++b) {  // 20 s
        for (float& v : buf) v = n.next(1.0f);
        r.process(&buf[0], 480, 2);
        finite = finite && ft_test_util::allFinite(&buf[0], buf.size());
        const float p = peakAbs(&buf[0], buf.size());
        const double e = rms(&buf[0], buf.size());
        if (b >= 200 && b < 1000) {  // 2..10 s (after the tail has built up)
            maxFirst = p > maxFirst ? p : maxFirst;
            rmsFirst += e / 800.0;
        } else if (b >= 1200) {      // 12..20 s
            maxLast = p > maxLast ? p : maxLast;
            rmsLast += e / 800.0;
        }
    }
    CHECK(finite);
    // Stationary input -> stationary output: no growth between the two windows.
    CHECK(rmsLast < rmsFirst * 1.1);
    CHECK(maxLast < maxFirst * 1.5f);
    // Absolute bound: input <= 2 * 0.015, each comb <= 0.03 / (1 - 0.98) = 1.5, eight combs
    // <= 12, four Freeverb allpasses (|out| <= 3 |in|) and the wet scale 3: < 2916. Real
    // noise stays orders of magnitude below that.
    CHECK(maxLast < 50.0f);
    CHECK(rmsLast > 0.05);
}

TEST(Freeverb_MonoProcessingAndDisableResetsTail) {
    FreeverbReverb r;
    r.prepare(48000.0);
    r.setMix(0.5f);
    r.setEnabled(true);
    std::vector<float> x(4800, 0.0f);
    x[0] = 1.0f;
    r.process(&x[0], 4800, 1);
    CHECK(ft_test_util::allFinite(&x[0], x.size()));
    CHECK(peakAbs(&x[100], 4700) > 0.0f);  // wet tail present
    r.setEnabled(false);
    std::vector<float> s(480, 0.0f);
    r.process(&s[0], 480, 1);  // bypass: untouched, state cleared
    r.setEnabled(true);
    r.process(&s[0], 480, 1);
    CHECK_NEAR(peakAbs(&s[0], s.size()), 0.0, 0.0);  // no stale tail after re-enable
}

// ------------------------------------------------------------------ Ducker

namespace {
// Runs `seconds` of sidechain (amplitude `amp` sine or silence) in `block`-frame chunks and
// records the gain in dB per frame.
void runDucker(Ducker& d, double fs, double seconds, double amp, std::vector<float>& gainDb, int block = 64) {
    const int total = static_cast<int>(std::lround(seconds * fs));
    std::vector<float> sc(static_cast<size_t>(block));
    std::vector<float> g(static_cast<size_t>(block));
    static long phase = 0;
    for (int done = 0; done < total; done += block) {
        const int n = total - done < block ? total - done : block;
        for (int i = 0; i < n; ++i) {
            sc[static_cast<size_t>(i)] = static_cast<float>(amp * std::sin(ft::kTwoPi * 220.0 * (phase + i) / fs));
        }
        phase += n;
        d.processSidechain(&sc[0], n, 1, &g[0]);
        for (int i = 0; i < n; ++i) gainDb.push_back(static_cast<float>(toDb(g[static_cast<size_t>(i)])));
    }
}
}  // namespace

TEST(Ducker_AttackReachesDepthIn50ms) {
    const double rates[3] = {44100.0, 48000.0, 96000.0};
    for (double fs : rates) {
        Ducker d;
        d.prepare(fs);
        d.setDepthDb(12.0f);
        d.setEnabled(true);
        std::vector<float> db;
        runDucker(d, fs, 0.2, 0.5, db);
        const int at25 = static_cast<int>(0.025 * fs);
        const int at49 = static_cast<int>(0.049 * fs);
        const int at51 = static_cast<int>(0.051 * fs);
        CHECK_NEAR(db[static_cast<size_t>(at25)], -6.0, 0.1);  // linear in dB: halfway at 25 ms
        CHECK(db[static_cast<size_t>(at49)] > -12.0f + 0.05f);
        CHECK_NEAR(db[static_cast<size_t>(at51)], -12.0, 1e-3);
        CHECK_NEAR(d.gainDb(), -12.0, 1e-3);
        CHECK_NEAR(d.gain(), std::pow(10.0, -12.0 / 20.0), 1e-4);
    }
}

TEST(Ducker_ReleaseReturnsToUnityOver400ms) {
    const double fs = 48000.0;
    Ducker d;
    d.prepare(fs);
    d.setDepthDb(18.0f);
    d.setEnabled(true);
    std::vector<float> db;
    runDucker(d, fs, 0.3, 0.5, db);
    REQUIRE(std::fabs(d.gainDb() + 18.0f) < 1e-3f);
    std::vector<float> rel;
    runDucker(d, fs, 0.6, 0.0, rel);
    // The detector (10 ms release) drops below -40 dBFS within ~40 ms of silence, then the
    // gain rises linearly: still ducked at 300 ms, back at 0 dB by 400 ms + detector time.
    CHECK(rel[static_cast<size_t>(0.300 * fs)] < -2.0f);
    CHECK(rel[static_cast<size_t>(0.300 * fs)] > -12.0f);
    CHECK_NEAR(rel[static_cast<size_t>(0.460 * fs)], 0.0, 1e-4);
    // Monotonic recovery.
    bool monotonic = true;
    for (size_t i = 1; i < rel.size(); ++i) monotonic = monotonic && rel[i] >= rel[i - 1] - 1e-6f;
    CHECK(monotonic);
}

TEST(Ducker_DisabledOrQuietSidechainNeverDucks) {
    const double fs = 48000.0;
    Ducker d;
    d.prepare(fs);
    d.setDepthDb(12.0f);
    std::vector<float> db;
    runDucker(d, fs, 0.2, 0.5, db);  // disabled
    CHECK_NEAR(d.gainDb(), 0.0, 0.0);
    d.reset();  // the detector kept tracking the loud sidechain while disabled
    d.setEnabled(true);
    db.clear();
    runDucker(d, fs, 0.2, 0.001, db);  // -60 dBFS < -40 dBFS threshold
    CHECK_NEAR(d.gainDb(), 0.0, 0.0);
    d.setDepthDb(100.0f);
    CHECK_NEAR(d.depthDb(), 18.0, 0.0);
    d.setDepthDb(-5.0f);
    CHECK_NEAR(d.depthDb(), 0.0, 0.0);
}

TEST(Ducker_BlockSizeIndependent) {
    const double fs = 48000.0;
    Ducker a, b;
    a.prepare(fs);
    b.prepare(fs);
    a.setDepthDb(10.0f);
    b.setDepthDb(10.0f);
    a.setEnabled(true);
    b.setEnabled(true);
    std::vector<float> sc(4800);
    fillSine(sc, 4800, 1, 300.0, fs, 0.3);
    std::vector<float> ga(4800), gb(4800);
    a.processSidechain(&sc[0], 4800, 1, &ga[0]);
    int off = 0;
    const int sizes[5] = {1, 7, 64, 333, 1000};
    int k = 0;
    while (off < 4800) {
        const int n = sizes[k++ % 5] < 4800 - off ? sizes[(k - 1) % 5] : 4800 - off;
        b.processSidechain(&sc[static_cast<size_t>(off)], n, 1, &gb[static_cast<size_t>(off)]);
        off += n;
    }
    bool same = true;
    for (int i = 0; i < 4800; ++i) same = same && std::fabs(ga[static_cast<size_t>(i)] - gb[static_cast<size_t>(i)]) < 1e-6f;
    CHECK(same);
}
