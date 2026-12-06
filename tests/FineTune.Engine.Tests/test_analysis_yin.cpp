// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Tuner end-to-end: YIN detection -> note / octave / cents
// with adjustable concert pitch (A4 = 415..466 Hz), detuned tones, buffer handling.
#include <cmath>
#include <vector>

#include "../../src/FineTune.Engine/jam/YinPitchDetector.h"
#include "ft_test.h"
#include "test_util.h"

using ft::jam::NoteEstimate;
using ft::jam::PitchEstimate;
using ft::jam::YinPitchDetector;

namespace {
std::vector<float> sineTone(double hz, double fs, int n, double amp, double phase) {
    std::vector<float> x(static_cast<size_t>(n));
    for (int i = 0; i < n; ++i) x[static_cast<size_t>(i)] = static_cast<float>(amp * std::sin(ft::kTwoPi * hz * i / fs + phase));
    return x;
}
// Scientific pitch notation octave of a MIDI note (C4 = 60 -> 4).
int octaveOf(int midi) { return midi / 12 - 1; }
int pitchClassOf(int midi) { return midi % 12; }
}  // namespace

TEST(Analysis_YinConcertPitchSweep415To466) {
    // For every concert pitch in the supported range, tones generated relative to that A4
    // (E2..E6, exact and detuned by up to +-40 cents) must read back the right note and
    // cents within +-2 cents.
    const double fs = 48000.0;
    YinPitchDetector yin;
    yin.prepare(fs);
    const double a4s[] = {415.0, 427.0, 432.0, 440.0, 442.0, 446.0, 452.0, 466.0};
    const int notes[] = {40, 45, 50, 55, 59, 64, 69, 76, 81, 88};  // E2 A2 D3 G3 B3 E4 A4 E5 A5 E6
    const double detunes[] = {0.0, 17.0, -23.0, 40.0, -40.0};
    double worst = 0.0;
    int checked = 0;
    for (double a4 : a4s) {
        for (int m : notes) {
            for (double d : detunes) {
                const double hz = YinPitchDetector::noteFrequency(m, a4) * std::pow(2.0, d / 1200.0);
                if (hz < 82.0 || hz > 1320.0) continue;
                const std::vector<float> x = sineTone(hz, fs, yin.requiredSamples(), 0.4, 0.7);
                const PitchEstimate e = yin.detect(&x[0], static_cast<int>(x.size()));
                CHECK(e.voiced);
                CHECK(e.confidence > 0.9);
                const NoteEstimate n = YinPitchDetector::toNote(e.frequencyHz, a4);
                CHECK_EQ(n.midiNote, m);
                const double err = std::fabs(n.cents - d);
                if (err > worst) worst = err;
                ++checked;
            }
        }
    }
    CHECK(checked > 300);
    CHECK(worst <= 2.0);
}

TEST(Analysis_YinOctaveAndPitchClassDerivation) {
    // Guitar open strings at A4 = 440 Hz.
    const double fs = 44100.0;
    YinPitchDetector yin;
    yin.prepare(fs);
    struct Case {
        double hz;
        int midi;
        int pitchClass;  // C = 0
        int octave;
    };
    const Case cases[] = {{82.4069, 40, 4, 2}, {110.0, 45, 9, 2}, {146.832, 50, 2, 3},
                          {195.998, 55, 7, 3}, {246.942, 59, 11, 3}, {329.628, 64, 4, 4},
                          {261.626, 60, 0, 4}, {1318.51, 88, 4, 6}};
    for (const Case& c : cases) {
        const std::vector<float> x = sineTone(c.hz, fs, yin.requiredSamples() + 333, 0.25, 0.1);
        const PitchEstimate e = yin.detect(&x[0], static_cast<int>(x.size()));
        CHECK(e.voiced);
        const NoteEstimate n = YinPitchDetector::toNote(e.frequencyHz, 440.0);
        CHECK_EQ(n.midiNote, c.midi);
        CHECK_EQ(pitchClassOf(n.midiNote), c.pitchClass);
        CHECK_EQ(octaveOf(n.midiNote), c.octave);
        CHECK(std::fabs(n.cents) <= 2.0);
    }
}

TEST(Analysis_YinCentsBoundaryAndRange) {
    // Cents always fall in [-50, +50]; a quarter-tone-plus flips to the next note.
    for (double a4 = 415.0; a4 <= 466.0; a4 += 3.0) {
        for (int m = 40; m <= 88; ++m) {
            const double base = YinPitchDetector::noteFrequency(m, a4);
            const NoteEstimate up = YinPitchDetector::toNote(base * std::pow(2.0, 51.0 / 1200.0), a4);
            CHECK_EQ(up.midiNote, m + 1);
            CHECK_NEAR(up.cents, -49.0, 1e-6);
            const NoteEstimate dn = YinPitchDetector::toNote(base * std::pow(2.0, -49.0 / 1200.0), a4);
            CHECK_EQ(dn.midiNote, m);
            CHECK_NEAR(dn.cents, -49.0, 1e-6);
        }
    }
    CHECK_EQ(YinPitchDetector::toNote(-5.0, 440.0).midiNote, -1);
    CHECK_EQ(YinPitchDetector::toNote(1e9, 440.0).midiNote, -1);  // beyond MIDI range
    // Invalid concert pitch falls back to 440 Hz.
    CHECK_EQ(YinPitchDetector::toNote(440.0, 0.0).midiNote, 69);
    CHECK_NEAR(YinPitchDetector::noteFrequency(69, -1.0), 440.0, 1e-9);
}

TEST(Analysis_YinUsesMostRecentSamples) {
    // detect() analyses the trailing requiredSamples(): a buffer that starts with one pitch
    // and ends with another must report the latest one.
    const double fs = 48000.0;
    YinPitchDetector yin;
    yin.prepare(fs);
    const int need = yin.requiredSamples();
    std::vector<float> a = sineTone(110.0, fs, need, 0.5, 0.0);
    std::vector<float> b = sineTone(659.255, fs, need, 0.5, 0.0);
    std::vector<float> both(a);
    both.insert(both.end(), b.begin(), b.end());
    const PitchEstimate e = yin.detect(&both[0], static_cast<int>(both.size()));
    CHECK(e.voiced);
    CHECK(std::fabs(1200.0 * std::log2(e.frequencyHz / 659.255)) <= 2.0);
}

TEST(Analysis_YinAmplitudeDcAndNoiseRobustness) {
    const double fs = 48000.0;
    YinPitchDetector yin;
    yin.prepare(fs);
    const int need = yin.requiredSamples();
    const double freqs[] = {82.41, 220.0, 587.33, 1318.51};
    const double amps[] = {0.002, 0.05, 0.99};
    for (double f : freqs) {
        for (double amp : amps) {
            std::vector<float> x = sineTone(f, fs, need, amp, 1.3);
            ft_test_util::Noise n(static_cast<uint32_t>(f * 10 + amp * 1000));
            for (float& v : x) v += 0.2f + n.next(static_cast<float>(amp * 0.01));  // DC offset + -40 dB noise
            const PitchEstimate e = yin.detect(&x[0], need);
            CHECK(e.voiced);
            CHECK(std::fabs(1200.0 * std::log2(e.frequencyHz / f)) <= 2.0);
        }
    }
    // Non-finite input is rejected, not propagated.
    std::vector<float> bad = sineTone(440.0, fs, need, 0.5, 0.0);
    bad[static_cast<size_t>(need / 2)] = std::nanf("");
    const PitchEstimate e = yin.detect(&bad[0], need);
    CHECK(!e.voiced);
    CHECK_NEAR(e.frequencyHz, 0.0, 0.0);
    CHECK(!yin.detect(nullptr, need).voiced);
}

TEST(Analysis_YinPrepareRangeAndRates) {
    YinPitchDetector yin;
    // Default construction is usable (48 kHz).
    CHECK_NEAR(yin.sampleRate(), 48000.0, 0.0);
    CHECK(yin.requiredSamples() >= 2 * static_cast<int>(48000.0 / YinPitchDetector::kDefaultMinHz));
    // Invalid arguments fall back to sane values.
    yin.prepare(-1.0, -3.0, 0.0);
    CHECK_NEAR(yin.sampleRate(), 48000.0, 0.0);
    CHECK(yin.requiredSamples() > 0);
    yin.setThreshold(5.0);  // out of range -> default
    const double rates[] = {22050.0, 32000.0, 44100.0, 88200.0, 192000.0};
    for (double fs : rates) {
        yin.prepare(fs);
        const double freqs[] = {82.41, 329.63, 1318.51};
        for (double f : freqs) {
            const std::vector<float> x = sineTone(f, fs, yin.requiredSamples(), 0.5, 0.4);
            const PitchEstimate e = yin.detect(&x[0], yin.requiredSamples());
            CHECK(e.voiced);
            CHECK(std::fabs(1200.0 * std::log2(e.frequencyHz / f)) <= 2.0);
        }
    }
}
