// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Spectrum analyser: 48 log bands 20 Hz..20 kHz, Hann
// window, radix-2 FFT, ring/fresh-data semantics.
#include <cmath>
#include <vector>

#include "../../src/FineTune.Engine/jam/SpectrumAnalyzer.h"
#include "ft_test.h"
#include "test_util.h"

using ft::jam::SpectrumAnalyzer;

namespace {
int argmax(const float* b, int n) {
    int best = 0;
    for (int i = 1; i < n; ++i) {
        if (b[i] > b[best]) best = i;
    }
    return best;
}
void feedSine(SpectrumAnalyzer& s, double f, double fs, double amp, int frames, int channels) {
    std::vector<float> x;
    ft_test_util::fillSine(x, frames, channels, f, fs, amp);
    s.push(&x[0], frames, channels);
}
}  // namespace

TEST(Analysis_Spectrum48BandEdgesAreLogSpaced) {
    const double ratio = std::pow(1000.0, 1.0 / 48.0);  // 20k/20 = 1000
    for (int i = 0; i < 48; ++i) {
        const double lo = SpectrumAnalyzer::bandEdge(i, 48, 20.0, 20000.0);
        const double hi = SpectrumAnalyzer::bandEdge(i + 1, 48, 20.0, 20000.0);
        CHECK_NEAR(hi / lo, ratio, 1e-9);
    }
    CHECK_NEAR(SpectrumAnalyzer::bandEdge(0, 48, 20.0, 20000.0), 20.0, 1e-12);
    CHECK_NEAR(SpectrumAnalyzer::bandEdge(48, 48, 20.0, 20000.0), 20000.0, 1e-6);
    CHECK_NEAR(SpectrumAnalyzer::bandEdge(16, 48, 20.0, 20000.0), 200.0, 1e-6);
    CHECK_NEAR(SpectrumAnalyzer::bandEdge(32, 48, 20.0, 20000.0), 2000.0, 1e-6);
    CHECK_NEAR(SpectrumAnalyzer::bandEdge(0, 0, 20.0, 20000.0), 20.0, 0.0);
}

TEST(Analysis_SpectrumEveryBandCentreSineLandsInItsBand) {
    // A full-scale sine at the geometric centre of each band peaks in that band. Bands much
    // narrower than the FFT resolution (low end) can only be localized to within a bin.
    const double rates[] = {44100.0, 48000.0};
    for (double fs : rates) {
        SpectrumAnalyzer s;
        s.prepare(fs);
        s.setEnabled(true);
        const double binHz = fs / s.fftSize();
        for (int b = 0; b < 48; ++b) {
            const double lo = SpectrumAnalyzer::bandEdge(b, 48, 20.0, 20000.0);
            const double hi = SpectrumAnalyzer::bandEdge(b + 1, 48, 20.0, 20000.0);
            const double f = std::sqrt(lo * hi);
            feedSine(s, f, fs, 1.0, s.fftSize() * 2, 1);
            float bins[48];
            CHECK(s.compute(bins, 48));
            const int best = argmax(bins, 48);
            if (hi - lo >= 4.0 * binHz) {
                CHECK_EQ(best, b);
                CHECK(bins[b] > 0.95f);  // ~0 dBFS within Hann scalloping
            } else {
                // Resolution-limited: the winning band lies within one FFT bin of the tone.
                const double c = std::sqrt(SpectrumAnalyzer::bandEdge(best, 48, 20.0, 20000.0) *
                                           SpectrumAnalyzer::bandEdge(best + 1, 48, 20.0, 20000.0));
                CHECK(std::fabs(c - f) <= binHz);
                CHECK(bins[best] > 0.9f);
            }
        }
    }
}

TEST(Analysis_SpectrumHannSidelobesStayLow) {
    // Hann window: a 1 kHz full-scale tone leaves bands one decade away > 60 dB down,
    // i.e. below 1/3 of the [-90, 0] dB range.
    const double fs = 48000.0;
    SpectrumAnalyzer s;
    s.prepare(fs);
    s.setEnabled(true);
    feedSine(s, 1000.0, fs, 1.0, s.fftSize(), 2);
    float bins[48];
    CHECK(s.compute(bins, 48));
    const int best = argmax(bins, 48);
    CHECK(bins[best] > 0.95f);
    for (int b = 0; b < 48; ++b) {
        const double hi = SpectrumAnalyzer::bandEdge(b + 1, 48, 20.0, 20000.0);
        const double lo = SpectrumAnalyzer::bandEdge(b, 48, 20.0, 20000.0);
        if (hi < 100.0 || lo > 10000.0) CHECK(bins[b] < 0.34f);
    }
}

TEST(Analysis_SpectrumFreshFlagAndDiscardStale) {
    const double fs = 48000.0;
    SpectrumAnalyzer s;
    s.prepare(fs, 1024);
    CHECK_EQ(s.fftSize(), 1024);
    s.setEnabled(true);
    CHECK(s.enabled());
    float bins[48];
    CHECK(!s.compute(bins, 48));  // nothing pushed yet
    for (float v : bins) CHECK_NEAR(v, 0.0, 0.0);
    feedSine(s, 300.0, fs, 1.0, 2048, 1);
    CHECK(s.compute(bins, 48));
    const int lowBand = argmax(bins, 48);
    CHECK(!s.compute(bins, 48));        // no new audio
    CHECK_EQ(argmax(bins, 48), lowBand);  // history retained
    // Queue a stale 8 kHz block, then discard it: the next compute must not be fresh and
    // still show the previous history.
    feedSine(s, 8000.0, fs, 1.0, 1024, 1);
    CHECK(!s.compute(bins, 48, true));
    CHECK_EQ(argmax(bins, 48), lowBand);
    // New audio replaces the history.
    feedSine(s, 8000.0, fs, 1.0, 2048, 1);
    CHECK(s.compute(bins, 48));
    const int highBand = argmax(bins, 48);
    CHECK(highBand > lowBand + 10);
}

TEST(Analysis_SpectrumPrepareSizesAndClamps) {
    SpectrumAnalyzer s;
    float bins[300];
    // Unprepared: zeros, not fresh.
    CHECK(!s.compute(bins, 48));
    CHECK_NEAR(bins[0], 0.0, 0.0);
    s.prepare(44100.0);
    CHECK_EQ(s.fftSize(), 2048);
    s.prepare(96000.0);
    CHECK_EQ(s.fftSize(), 4096);
    s.prepare(192000.0);
    CHECK_EQ(s.fftSize(), 8192);
    s.prepare(48000.0, 1000);  // rounded up to a power of two
    CHECK_EQ(s.fftSize(), 1024);
    s.prepare(48000.0, 3);
    CHECK_EQ(s.fftSize(), 64);
    s.prepare(0.0);
    CHECK_NEAR(s.sampleRate(), 48000.0, 0.0);
    s.setEnabled(true);
    feedSine(s, 1000.0, 48000.0, 0.5, 4096, 1);
    // binCount above kMaxBins is clamped (only kMaxBins written); bins in [0, 1].
    for (float& v : bins) v = -7.0f;
    s.compute(bins, 300);
    for (int i = 0; i < SpectrumAnalyzer::kMaxBins; ++i) CHECK(bins[i] >= 0.0f && bins[i] <= 1.0f);
    CHECK_NEAR(bins[SpectrumAnalyzer::kMaxBins], -7.0, 0.0);
    CHECK(!s.compute(nullptr, 48));
    CHECK(!s.compute(bins, 0));
}

TEST(Analysis_SpectrumPushRejectsBadInputAndDownmixes) {
    const double fs = 48000.0;
    SpectrumAnalyzer s;
    s.prepare(fs);
    s.setEnabled(true);
    s.push(nullptr, 100, 2);
    std::vector<float> x(64, 0.5f);
    s.push(&x[0], 0, 2);
    s.push(&x[0], 32, 0);
    float bins[48];
    CHECK(!s.compute(bins, 48));
    // NaN/Inf samples become silence; output stays finite.
    std::vector<float> poison(static_cast<size_t>(s.fftSize()) * 2, std::nanf(""));
    for (size_t i = 0; i < poison.size(); i += 3) poison[i] = INFINITY;
    s.push(&poison[0], s.fftSize(), 2);
    CHECK(s.compute(bins, 48));
    for (float v : bins) CHECK(std::isfinite(v) && v >= 0.0f && v <= 1.0f);
    // Out-of-phase stereo cancels in the mono downmix.
    std::vector<float> st(static_cast<size_t>(s.fftSize()) * 2);
    for (int i = 0; i < s.fftSize(); ++i) {
        const float v = static_cast<float>(std::sin(ft::kTwoPi * 1000.0 * i / fs));
        st[static_cast<size_t>(i) * 2] = v;
        st[static_cast<size_t>(i) * 2 + 1] = -v;
    }
    s.push(&st[0], s.fftSize(), 2);
    CHECK(s.compute(bins, 48));
    for (float v : bins) CHECK_NEAR(v, 0.0, 0.0);
    // Pushing far more than the ring holds never blocks or crashes; latest data wins.
    SpectrumAnalyzer big;
    big.prepare(fs, 1024);
    big.setEnabled(true);
    feedSine(big, 5000.0, fs, 1.0, 1024 * 20, 2);
    CHECK(big.compute(bins, 48));
    CHECK(bins[argmax(bins, 48)] > 0.9f);
}
