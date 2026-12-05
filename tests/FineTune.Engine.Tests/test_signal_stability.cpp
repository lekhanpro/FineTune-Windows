// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Signal stability: white noise through every preset,
// extreme AutoEQ, NaN recovery, coefficient swaps without state reset, deferred deletion.
#include <cmath>
#include <cstring>
#include <limits>
#include <set>
#include <string>
#include <vector>

#include "../../src/FineTune.Engine/dsp/AutoEQProcessor.h"
#include "../../src/FineTune.Engine/dsp/BiquadMath.h"
#include "../../src/FineTune.Engine/dsp/DeferredDeleter.h"
#include "../../src/FineTune.Engine/dsp/EQPresets.h"
#include "../../src/FineTune.Engine/dsp/EQProcessor.h"
#include "../../src/FineTune.Engine/loudness/LoudnessCompensator.h"
#include "ft_test.h"
#include "test_util.h"

using namespace ft::dsp;
using ft_test_util::Noise;

TEST(EQPresets_TableMatchesSpec) {
    CHECK_EQ(kEQPresetCount, 20);
    int perCategory[5] = {0, 0, 0, 0, 0};
    std::set<std::string> ids, names;
    for (int i = 0; i < kEQPresetCount; ++i) {
        perCategory[static_cast<int>(kEQPresets[i].category)]++;
        ids.insert(kEQPresets[i].id);
        names.insert(kEQPresets[i].name);
        for (int b = 0; b < 10; ++b) {
            CHECK(kEQPresets[i].gainsDb[b] >= -12.0f && kEQPresets[i].gainsDb[b] <= 12.0f);
        }
    }
    CHECK_EQ(ids.size(), static_cast<size_t>(20));
    CHECK_EQ(names.size(), static_cast<size_t>(20));
    CHECK_EQ(perCategory[0], 4);  // Utility
    CHECK_EQ(perCategory[1], 3);  // Speech
    CHECK_EQ(perCategory[2], 3);  // Listening
    CHECK_EQ(perCategory[3], 9);  // Music
    CHECK_EQ(perCategory[4], 1);  // Media
    const float electronic[10] = {7, 6, 4, 0, -2, -2, 1, 3, 4, 3};
    const float vocal[10] = {-4, -2, -1, -3, 0, 2, 4, 4, 1, 0};
    const float movie[10] = {4, 4, 3, -1, -1, 1, 3, 3, 2, 1};
    for (int b = 0; b < 10; ++b) {
        CHECK_EQ(kEQPresets[0].gainsDb[b], 0.0f);
        CHECK_EQ(kEQPresets[12].gainsDb[b], electronic[b]);
        CHECK_EQ(kEQPresets[4].gainsDb[b], vocal[b]);
        CHECK_EQ(kEQPresets[19].gainsDb[b], movie[b]);
    }
    CHECK(std::string(kEQPresets[15].name) == "Hip-Hop");
    CHECK(std::string(kEQPresets[16].name) == "R&B");
    CHECK_NEAR(kEQFrequencies[0], 31.25, 0.0);
    CHECK_NEAR(kEQFrequencies[9], 16000.0, 0.0);
    CHECK_NEAR(kEQQ, 1.4, 0.0);
    CHECK(std::string(kEQBandLabels[5]) == "1k");
}

TEST(Stability_WhiteNoiseTenSecondsAllPresets) {
    const double fs = 48000.0;
    const int channels = 2;
    const int block = 512;
    const int totalFrames = static_cast<int>(fs * 10.0);
    std::vector<float> buf(static_cast<size_t>(block) * channels);
    for (int p = 0; p < kEQPresetCount; ++p) {
        EQProcessor eq;
        eq.prepare(fs, channels);
        eq.setSettings(kEQPresets[p].gainsDb, true);
        Noise noise(1234u + p);
        bool finite = true;
        float peak = 0.0f;
        double energy = 0.0;
        for (int done = 0; done < totalFrames; done += block) {
            for (size_t i = 0; i < buf.size(); ++i) buf[i] = noise.next(0.5f);
            eq.process(&buf[0], block);
            if (!ft_test_util::allFinite(&buf[0], buf.size())) finite = false;
            const float pk = ft_test_util::peakAbs(&buf[0], buf.size());
            if (pk > peak) peak = pk;
            energy += ft_test_util::rms(&buf[0], buf.size());
        }
        CHECK(finite);
        CHECK(peak < 4.0f);  // <= +12 dB on a 0.5 peak signal with generous margin
        CHECK(energy > 0.0);
        CHECK_EQ(eq.nanRecoveryCount(), 0);
    }
}

TEST(Stability_ExtremeEqAcrossSampleRates) {
    const double rates[] = {8000.0, 22050.0, 44100.0, 96000.0, 192000.0};
    float maxGains[10] = {12, 12, 12, 12, 12, 12, 12, 12, 12, 12};
    float minGains[10] = {-12, -12, -12, -12, -12, -12, -12, -12, -12, -12};
    for (size_t r = 0; r < sizeof(rates) / sizeof(rates[0]); ++r) {
        for (int pass = 0; pass < 2; ++pass) {
            EQProcessor eq;
            eq.prepare(rates[r], 2);
            eq.setSettings(pass == 0 ? maxGains : minGains, true);
            Noise noise(99u);
            std::vector<float> buf(1024 * 2);
            bool ok = true;
            for (int k = 0; k < 200; ++k) {
                for (size_t i = 0; i < buf.size(); ++i) buf[i] = noise.next(0.25f);
                eq.process(&buf[0], 1024);
                if (!ft_test_util::allFinite(&buf[0], buf.size()) || ft_test_util::peakAbs(&buf[0], buf.size()) > 50.0f)
                    ok = false;
            }
            CHECK(ok);
        }
    }
}

TEST(Stability_RandomSliderDragsNeverBlowUp) {
    EQProcessor eq;
    eq.prepare(48000.0, 2);
    Noise noise(7u), gainNoise(8u);
    std::vector<float> buf(64 * 2);
    bool ok = true;
    for (int k = 0; k < 20000; ++k) {
        if (k % 4 == 0) {
            float g[10];
            for (int b = 0; b < 10; ++b) g[b] = gainNoise.next(14.0f);  // includes out-of-range -> clamped
            eq.setSettings(g, true);
        }
        for (size_t i = 0; i < buf.size(); ++i) buf[i] = noise.next(0.5f);
        eq.process(&buf[0], 64);
        if (!ft_test_util::allFinite(&buf[0], buf.size()) || ft_test_util::peakAbs(&buf[0], buf.size()) > 8.0f) ok = false;
        if (k % 256 == 0) DeferredDeleter::shared().collect();
    }
    CHECK(ok);
}

TEST(Stability_CoefficientSwapDoesNotResetState) {
    // Impulse response of a resonant cascade, split across a re-publish of identical
    // coefficients, must equal the unbroken response (state preserved).
    BiquadCascade c;
    c.sectionCount = 2;
    c.bypass = false;
    c.sections[0] = BiquadMath::peaking(200.0, 4.0, 12.0, 48000.0);
    c.sections[1] = BiquadMath::lowShelf(100.0, 0.707, 6.0, 48000.0);

    BiquadProcessor a, b;
    a.prepare(1);
    b.prepare(1);
    a.setCascade(c);
    b.setCascade(c);
    std::vector<float> x(2048, 0.0f), y(2048, 0.0f);
    x[0] = 1.0f;
    y[0] = 1.0f;
    a.process(&x[0], 2048);          // unbroken
    b.process(&y[0], 1024);
    b.setCascade(c);                  // re-publish mid-stream
    b.process(&y[1024], 1024);
    float maxDiff = 0.0f;
    for (int i = 0; i < 2048; ++i) maxDiff = std::fmax(maxDiff, std::fabs(x[i] - y[i]));
    CHECK(maxDiff == 0.0f);
    CHECK(std::fabs(y[1500]) > 1e-6f);  // tail still ringing after the swap
}

TEST(Stability_NaNRecoveryZeroesStateAndBuffer) {
    EQProcessor eq;
    eq.prepare(48000.0, 2);
    float g[10] = {6, 0, 0, 0, 0, 0, 0, 0, 0, 0};
    eq.setSettings(g, true);
    std::vector<float> buf(256 * 2, 0.25f);
    eq.process(&buf[0], 256);
    buf.assign(buf.size(), 0.25f);
    buf[37] = std::numeric_limits<float>::quiet_NaN();
    eq.process(&buf[0], 256);
    CHECK_EQ(eq.nanRecoveryCount(), 1);
    CHECK_EQ(ft_test_util::peakAbs(&buf[0], buf.size()), 0.0f);

    // Next buffer behaves exactly like a freshly prepared processor.
    EQProcessor fresh;
    fresh.prepare(48000.0, 2);
    fresh.setSettings(g, true);
    std::vector<float> a(256 * 2, 0.25f), b(256 * 2, 0.25f);
    eq.process(&a[0], 256);
    fresh.process(&b[0], 256);
    CHECK(ft_test_util::allFinite(&a[0], a.size()));
    CHECK(std::memcmp(&a[0], &b[0], a.size() * sizeof(float)) == 0);

    // Infinity also triggers recovery.
    a.assign(a.size(), 0.1f);
    a[3] = std::numeric_limits<float>::infinity();
    eq.process(&a[0], 256);
    CHECK_EQ(eq.nanRecoveryCount(), 2);
    CHECK(ft_test_util::allFinite(&a[0], a.size()));
}

TEST(Stability_ExtremeAutoEQProfile) {
    FT_AutoEQProfile p;
    std::memset(&p, 0, sizeof(p));
    p.enabled = 1;
    p.preampEnabled = 1;
    p.preampDb = -30.0f;
    p.optimizedSampleRate = 48000.0f;
    p.filterCount = 10;
    for (int i = 0; i < 10; ++i) {
        p.filters[i].type = i % 3;
        p.filters[i].frequency = 20.0f * std::pow(2.0f, static_cast<float>(i));
        p.filters[i].gainDb = (i % 2 == 0) ? 30.0f : -30.0f;
        p.filters[i].q = (i % 2 == 0) ? 10.0f : 0.1f;
    }
    const double rates[] = {44100.0, 48000.0, 96000.0};
    for (size_t r = 0; r < 3; ++r) {
        AutoEQProcessor aeq;
        aeq.prepare(rates[r], 2);
        aeq.setProfile(&p);
        CHECK(!aeq.isBypassed());
        Noise noise(31u);
        std::vector<float> buf(480 * 2);
        bool ok = true;
        for (int k = 0; k < 1000; ++k) {  // 10 s at 48 kHz
            for (size_t i = 0; i < buf.size(); ++i) buf[i] = noise.next(1.0f);
            aeq.process(&buf[0], 480);
            if (!ft_test_util::allFinite(&buf[0], buf.size())) ok = false;
        }
        CHECK(ok);
        CHECK_EQ(aeq.biquads().nanRecoveryCount(), 0);
    }
}

TEST(Stability_DenormalInputAndLoudnessCascade) {
    ft::loudness::LoudnessCompensator comp;
    comp.prepare(48000.0, 2);
    comp.setEnabled(true);
    comp.setVolume(0.0);  // 20 phon: largest boosts
    CHECK(!comp.isBypassed());
    std::vector<float> buf(512 * 2);
    Noise noise(5u);
    bool ok = true;
    for (int k = 0; k < 940; ++k) {  // ~10 s
        const bool denormalPhase = (k / 100) % 2 == 1;
        for (size_t i = 0; i < buf.size(); ++i) buf[i] = denormalPhase ? 1e-40f : noise.next(0.01f);
        comp.process(&buf[0], 512);
        if (!ft_test_util::allFinite(&buf[0], buf.size()) || ft_test_util::peakAbs(&buf[0], buf.size()) > 2.0f) ok = false;
    }
    CHECK(ok);
}

namespace {
struct Counted {
    static int alive;
    Counted() { ++alive; }
    ~Counted() { --alive; }
};
int Counted::alive = 0;
}  // namespace

TEST(DeferredDeleter_GracePeriodIs500ms) {
    DeferredDeleter d;
    Counted* a = new Counted();
    Counted* b = new Counted();
    CHECK_EQ(Counted::alive, 2);
    d.retireAt(a, 1000);
    d.retireAt(b, 1200);
    CHECK_EQ(d.pendingCount(), static_cast<size_t>(2));
    d.collectAt(1499);
    CHECK_EQ(Counted::alive, 2);
    d.collectAt(1500);
    CHECK_EQ(Counted::alive, 1);
    CHECK_EQ(d.pendingCount(), static_cast<size_t>(1));
    d.collectAt(1700);
    CHECK_EQ(Counted::alive, 0);
    CHECK_EQ(DeferredDeleter::kGracePeriodMs, 500);

    {
        DeferredDeleter d2;
        AtomicSettings<Counted> s(d2);
        for (int i = 0; i < 100; ++i) s.publish(new Counted());
        CHECK(s.acquire() != nullptr);
        CHECK_EQ(Counted::alive, 100);       // 99 retired but within grace + 1 live
        CHECK_EQ(d2.pendingCount(), static_cast<size_t>(99));
        d2.collectAll();
        CHECK_EQ(Counted::alive, 1);
    }
    CHECK_EQ(Counted::alive, 0);
}
