// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Tuner (YIN), spectrum analyser (FFT / log bins), WAV writer.
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>
#include <vector>

#include "../../src/FineTune.Engine/jam/SpectrumAnalyzer.h"
#include "../../src/FineTune.Engine/jam/WavWriter.h"
#include "../../src/FineTune.Engine/jam/YinPitchDetector.h"
#include "ft_test.h"
#include "test_util.h"

using ft::jam::NoteEstimate;
using ft::jam::PitchEstimate;
using ft::jam::SpectrumAnalyzer;
using ft::jam::WavWriter;
using ft::jam::YinPitchDetector;

namespace {
double centsBetween(double a, double b) { return 1200.0 * std::log2(a / b); }

std::vector<float> tone(double hz, double fs, int n, double amp, bool harmonics) {
    std::vector<float> x(static_cast<size_t>(n));
    for (int i = 0; i < n; ++i) {
        const double t = i / fs;
        double v = std::sin(ft::kTwoPi * hz * t + 0.3);
        if (harmonics) v = 0.6 * v + 0.3 * std::sin(ft::kTwoPi * 2 * hz * t + 1.1) + 0.1 * std::sin(ft::kTwoPi * 3 * hz * t + 2.0);
        x[static_cast<size_t>(i)] = static_cast<float>(amp * v);
    }
    return x;
}
}  // namespace

// ------------------------------------------------------------------ YIN

TEST(Yin_TwoCentAccuracyAcrossGuitarRange) {
    // E2 (82.41 Hz) .. E6 (1318.5 Hz), including off-grid frequencies.
    const double freqs[] = {82.41, 87.3, 98.0, 110.0, 123.47, 146.83, 164.81, 196.0, 220.0, 246.94,
                            261.63, 293.66, 329.63, 392.0, 440.0, 493.88, 523.25, 659.26, 698.46,
                            783.99, 880.0, 987.77, 1046.5, 1174.66, 1318.51, 101.7, 333.3, 777.7};
    const double rates[2] = {44100.0, 48000.0};
    for (double fs : rates) {
        YinPitchDetector yin;
        yin.prepare(fs);
        double worst = 0.0;
        for (double f : freqs) {
            const std::vector<float> x = tone(f, fs, yin.requiredSamples() + 100, 0.5, false);
            const PitchEstimate e = yin.detect(&x[0], static_cast<int>(x.size()));
            CHECK(e.voiced);
            if (!e.voiced) continue;
            const double c = std::fabs(centsBetween(e.frequencyHz, f));
            if (c > worst) worst = c;
            CHECK(c <= 2.0);
            CHECK(e.confidence > 0.9);
        }
        CHECK(worst <= 2.0);
    }
}

TEST(Yin_HarmonicRichToneNoOctaveError) {
    const double fs = 48000.0;
    YinPitchDetector yin;
    yin.prepare(fs);
    const double freqs[] = {82.41, 110.0, 196.0, 440.0, 880.0, 1318.51};
    for (double f : freqs) {
        const std::vector<float> x = tone(f, fs, yin.requiredSamples(), 0.3, true);
        const PitchEstimate e = yin.detect(&x[0], static_cast<int>(x.size()));
        CHECK(e.voiced);
        CHECK(std::fabs(centsBetween(e.frequencyHz, f)) <= 2.0);
    }
}

TEST(Yin_SilenceAndNoiseAreUnvoiced) {
    const double fs = 48000.0;
    YinPitchDetector yin;
    yin.prepare(fs);
    std::vector<float> silence(static_cast<size_t>(yin.requiredSamples()), 0.0f);
    CHECK(!yin.detect(&silence[0], static_cast<int>(silence.size())).voiced);
    ft_test_util::Noise n(5u);
    std::vector<float> noise(static_cast<size_t>(yin.requiredSamples()));
    for (float& v : noise) v = n.next(0.5f);
    const PitchEstimate e = yin.detect(&noise[0], static_cast<int>(noise.size()));
    CHECK(!e.voiced);
    CHECK_NEAR(e.frequencyHz, 0.0, 0.0);
    // Too few samples.
    CHECK(!yin.detect(&noise[0], 10).voiced);
}

TEST(Yin_NoteNamesCentsAndConcertPitch) {
    NoteEstimate a = YinPitchDetector::toNote(440.0, 440.0);
    CHECK_EQ(a.midiNote, 69);
    CHECK_NEAR(a.cents, 0.0, 1e-9);
    NoteEstimate e2 = YinPitchDetector::toNote(82.4069, 440.0);
    CHECK_EQ(e2.midiNote, 40);  // E2
    CHECK_NEAR(e2.cents, 0.0, 0.01);
    NoteEstimate sharp = YinPitchDetector::toNote(440.0 * std::pow(2.0, 20.0 / 1200.0), 440.0);
    CHECK_EQ(sharp.midiNote, 69);
    CHECK_NEAR(sharp.cents, 20.0, 1e-6);
    NoteEstimate flat = YinPitchDetector::toNote(440.0 * std::pow(2.0, -45.0 / 1200.0), 440.0);
    CHECK_EQ(flat.midiNote, 69);
    CHECK_NEAR(flat.cents, -45.0, 1e-6);
    // A4 = 415 Hz (baroque): 415 Hz reads as A exactly; 440 Hz is ~ +1 semitone.
    CHECK_EQ(YinPitchDetector::toNote(415.0, 415.0).midiNote, 69);
    CHECK_EQ(YinPitchDetector::toNote(440.0, 415.0).midiNote, 70);
    CHECK_NEAR(YinPitchDetector::noteFrequency(69, 466.0), 466.0, 1e-9);
    CHECK_NEAR(YinPitchDetector::noteFrequency(81, 440.0), 880.0, 1e-9);
    CHECK_EQ(YinPitchDetector::toNote(0.0, 440.0).midiNote, -1);
}

TEST(Yin_DetectsAt96kHz) {
    const double fs = 96000.0;
    YinPitchDetector yin;
    yin.prepare(fs);
    const double freqs[] = {82.41, 440.0, 1318.51};
    for (double f : freqs) {
        const std::vector<float> x = tone(f, fs, yin.requiredSamples(), 0.5, false);
        const PitchEstimate e = yin.detect(&x[0], static_cast<int>(x.size()));
        CHECK(e.voiced);
        CHECK(std::fabs(centsBetween(e.frequencyHz, f)) <= 2.0);
    }
}

// ------------------------------------------------------------------ FFT / spectrum

TEST(Spectrum_FftMatchesDft) {
    const int n = 64;
    std::vector<float> re(n), im(n, 0.0f);
    ft_test_util::Noise noise(17u);
    for (float& v : re) v = noise.next(1.0f);
    std::vector<float> r2 = re, i2 = im;
    SpectrumAnalyzer::fft(&r2[0], &i2[0], n);
    double maxErr = 0.0;
    for (int k = 0; k < n; ++k) {
        double sr = 0.0, si = 0.0;
        for (int t = 0; t < n; ++t) {
            sr += re[static_cast<size_t>(t)] * std::cos(-ft::kTwoPi * k * t / n);
            si += re[static_cast<size_t>(t)] * std::sin(-ft::kTwoPi * k * t / n);
        }
        maxErr = std::fmax(maxErr, std::fabs(sr - r2[static_cast<size_t>(k)]));
        maxErr = std::fmax(maxErr, std::fabs(si - i2[static_cast<size_t>(k)]));
    }
    CHECK(maxErr < 1e-4);
}

TEST(Spectrum_SinePeaksInItsLogBin) {
    const double rates[3] = {44100.0, 48000.0, 96000.0};
    const double freqs[4] = {100.0, 1000.0, 5000.0, 12000.0};
    for (double fs : rates) {
        for (double f : freqs) {
            SpectrumAnalyzer s;
            s.prepare(fs);
            s.setEnabled(true);
            std::vector<float> x;
            ft_test_util::fillSine(x, s.fftSize() * 2, 2, f, fs, 1.0);
            s.push(&x[0], s.fftSize() * 2, 2);
            float bins[48];
            CHECK(s.compute(bins, 48));
            int best = 0;
            for (int b = 1; b < 48; ++b) {
                if (bins[b] > bins[best]) best = b;
            }
            const double maxHz = std::fmin(20000.0, fs * 0.5 * 0.999);
            const double lo = SpectrumAnalyzer::bandEdge(best, 48, 20.0, maxHz);
            const double hi = SpectrumAnalyzer::bandEdge(best + 1, 48, 20.0, maxHz);
            CHECK(f >= lo * 0.97 && f <= hi * 1.03);
            CHECK(bins[best] > 0.93f);  // full-scale sine ~ 0 dBFS (Hann scalloping <= 1.5 dB)
            // Far-away bands are > 50 dB down.
            const int far = best > 24 ? 0 : 47;
            CHECK(bins[far] < bins[best] - 0.55f);
        }
    }
}

TEST(Spectrum_DisabledPushIsIgnoredAndLevelsMapToUnit) {
    SpectrumAnalyzer s;
    s.prepare(48000.0);
    std::vector<float> x;
    ft_test_util::fillSine(x, 4096, 1, 1000.0, 48000.0, 1.0);
    s.push(&x[0], 4096, 1);  // disabled
    float bins[16];
    CHECK(!s.compute(bins, 16));
    for (int b = 0; b < 16; ++b) CHECK_NEAR(bins[b], 0.0, 0.0);
    CHECK_NEAR(SpectrumAnalyzer::dbToUnit(0.0), 1.0, 0.0);
    CHECK_NEAR(SpectrumAnalyzer::dbToUnit(-45.0), 0.5, 1e-6);
    CHECK_NEAR(SpectrumAnalyzer::dbToUnit(-120.0), 0.0, 0.0);
    CHECK_NEAR(SpectrumAnalyzer::bandEdge(0, 48, 20.0, 20000.0), 20.0, 1e-9);
    CHECK_NEAR(SpectrumAnalyzer::bandEdge(48, 48, 20.0, 20000.0), 20000.0, 1e-6);
    CHECK_NEAR(SpectrumAnalyzer::bandEdge(24, 48, 20.0, 20000.0), std::sqrt(20.0 * 20000.0), 1e-6);
}

TEST(Spectrum_HalfScaleSineReadsMinus6dB) {
    SpectrumAnalyzer s;
    s.prepare(48000.0, 4096);
    s.setEnabled(true);
    std::vector<float> x;
    // Bin-centred frequency: no scalloping loss.
    const double f = 48000.0 / 4096.0 * 100.0;
    ft_test_util::fillSine(x, 8192, 1, f, 48000.0, 0.5);
    s.push(&x[0], 8192, 1);
    float bins[48];
    s.compute(bins, 48);
    float best = 0.0f;
    for (float b : bins) best = b > best ? b : best;
    CHECK_NEAR(best, (90.0 - 6.0206) / 90.0, 0.01);
}

// ------------------------------------------------------------------ WAV

namespace {
uint32_t rd32(const uint8_t* p) {
    return static_cast<uint32_t>(p[0]) | (static_cast<uint32_t>(p[1]) << 8) | (static_cast<uint32_t>(p[2]) << 16) |
           (static_cast<uint32_t>(p[3]) << 24);
}
uint32_t rd16(const uint8_t* p) { return static_cast<uint32_t>(p[0]) | (static_cast<uint32_t>(p[1]) << 8); }
std::string tempWavPath() {
    const char* dir = std::getenv("TEMP");
    if (dir == nullptr) dir = std::getenv("TMPDIR");
    std::string p = dir != nullptr ? std::string(dir) + "/" : std::string();
    return p + "finetune_wavwriter_test.wav";
}
}  // namespace

TEST(WavWriter_HeaderBytesExact) {
    uint8_t h[WavWriter::kHeaderBytes];
    WavWriter::buildHeader(h, 2, 48000, 1000);
    CHECK(std::memcmp(h + 0, "RIFF", 4) == 0);
    CHECK_EQ(rd32(h + 4), 50u + 8000u);
    CHECK(std::memcmp(h + 8, "WAVE", 4) == 0);
    CHECK(std::memcmp(h + 12, "fmt ", 4) == 0);
    CHECK_EQ(rd32(h + 16), 18u);
    CHECK_EQ(rd16(h + 20), 3u);       // IEEE float
    CHECK_EQ(rd16(h + 22), 2u);       // channels
    CHECK_EQ(rd32(h + 24), 48000u);   // rate
    CHECK_EQ(rd32(h + 28), 384000u);  // bytes/s
    CHECK_EQ(rd16(h + 32), 8u);       // block align
    CHECK_EQ(rd16(h + 34), 32u);      // bits
    CHECK_EQ(rd16(h + 36), 0u);       // cbSize
    CHECK(std::memcmp(h + 38, "fact", 4) == 0);
    CHECK_EQ(rd32(h + 42), 4u);
    CHECK_EQ(rd32(h + 46), 1000u);    // sample frames
    CHECK(std::memcmp(h + 50, "data", 4) == 0);
    CHECK_EQ(rd32(h + 54), 8000u);
    // Exact bytes of the first 24 bytes for 1 channel, 44100 Hz, 0 frames.
    const uint8_t golden[24] = {'R', 'I', 'F', 'F', 50, 0, 0, 0, 'W', 'A', 'V', 'E',
                                'f', 'm', 't', ' ', 18, 0, 0, 0, 3, 0, 1, 0};
    WavWriter::buildHeader(h, 1, 44100, 0);
    CHECK(std::memcmp(h, golden, 24) == 0);
    CHECK_EQ(rd32(h + 24), 44100u);
    CHECK_EQ(rd32(h + 28), 176400u);
}

TEST(WavWriter_FileRoundTrip) {
    const std::string path = tempWavPath();
    {
        WavWriter w;
        REQUIRE(w.open(path.c_str(), 2, 96000));
        std::vector<float> x(2 * 1500);
        for (size_t i = 0; i < x.size(); ++i) x[i] = static_cast<float>(i) / static_cast<float>(x.size()) - 0.5f;
        CHECK(w.write(&x[0], 1000));
        CHECK(w.updateHeader());
        CHECK(w.write(&x[2000], 500));
        CHECK_EQ(static_cast<int>(w.framesWritten()), 1500);
        CHECK(w.close());
        CHECK(w.close());  // idempotent
        CHECK(!w.isOpen());
    }
    std::FILE* f = std::fopen(path.c_str(), "rb");
    REQUIRE(f != nullptr);
    std::vector<uint8_t> bytes;
    uint8_t chunk[4096];
    size_t got;
    while ((got = std::fread(chunk, 1, sizeof(chunk), f)) > 0) bytes.insert(bytes.end(), chunk, chunk + got);
    std::fclose(f);
    std::remove(path.c_str());
    REQUIRE(bytes.size() == WavWriter::kHeaderBytes + 1500u * 8u);
    CHECK_EQ(rd32(&bytes[4]), static_cast<uint32_t>(bytes.size() - 8));
    CHECK_EQ(rd32(&bytes[46]), 1500u);
    CHECK_EQ(rd32(&bytes[54]), 12000u);
    CHECK_EQ(rd32(&bytes[24]), 96000u);
    float first, last;
    std::memcpy(&first, &bytes[WavWriter::kHeaderBytes], 4);
    std::memcpy(&last, &bytes[bytes.size() - 4], 4);
    CHECK_NEAR(first, -0.5, 1e-7);
    CHECK_NEAR(last, 2999.0 / 3000.0 - 0.5, 1e-6);
}

TEST(WavWriter_RejectsBadArguments) {
    WavWriter w;
    CHECK(!w.open(static_cast<const char*>(nullptr), 2, 48000));
    CHECK(!w.open(tempWavPath().c_str(), 0, 48000));
    CHECK(!w.open(tempWavPath().c_str(), 2, 0));
    CHECK(!w.write(nullptr, 10));
    CHECK(!w.isOpen());
}
