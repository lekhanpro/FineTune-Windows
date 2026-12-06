// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Metronome sample accuracy, accents, count-in.
#include <algorithm>
#include <cmath>
#include <cstdint>
#include <vector>

#include "../../src/FineTune.Engine/jam/Metronome.h"
#include "ft_test.h"
#include "test_util.h"

using ft::jam::Metronome;

namespace {

// Renders `total` frames (stereo) with an irregular block-size pattern.
std::vector<float> render(Metronome& m, int total, int channels = 2) {
    std::vector<float> out(static_cast<size_t>(total) * channels, 0.0f);
    const int pattern[7] = {1, 31, 480, 1024, 7, 333, 4096};
    int off = 0, k = 0;
    while (off < total) {
        int n = pattern[k++ % 7];
        if (n > total - off) n = total - off;
        m.process(&out[static_cast<size_t>(off) * channels], n, channels);
        off += n;
    }
    return out;
}

// Onsets = first non-zero sample after at least `gap` zero samples (channel 0).
std::vector<int64_t> onsets(const std::vector<float>& x, int channels, int gap) {
    std::vector<int64_t> out;
    int zeros = gap;
    const size_t frames = x.size() / channels;
    for (size_t i = 0; i < frames; ++i) {
        const float v = x[i * channels];
        if (v != 0.0f) {
            if (zeros >= gap) out.push_back(static_cast<int64_t>(i));
            zeros = 0;
        } else {
            ++zeros;
        }
    }
    return out;
}

}  // namespace

TEST(Metronome_SampleAccurateAt44_48_96kHz) {
    const double rates[3] = {44100.0, 48000.0, 96000.0};
    const float tempos[4] = {137.3f, 60.0f, 300.0f, 31.7f};
    for (double fs : rates) {
        for (float bpm : tempos) {
            Metronome m;
            m.prepare(fs);
            m.setTempo(bpm);
            m.setTimeSignature(4, 4);
            m.setLevel(1.0f);
            m.setEnabled(true);
            const int beats = bpm > 100.0f ? 40 : 12;
            const int total = static_cast<int>(Metronome::beatOnset(beats, fs, bpm)) + 10;
            const std::vector<float> out = render(m, total);
            const std::vector<int64_t> found = onsets(out, 2, 64);
            CHECK_EQ(static_cast<int>(found.size()), beats + 1);
            bool exact = true;
            for (size_t k = 0; k < found.size(); ++k) {
                const int64_t expected = Metronome::beatOnset(static_cast<int64_t>(k), fs, bpm);
                if (found[k] != expected) {
                    exact = false;
                    break;
                }
            }
            CHECK(exact);
        }
    }
}

TEST(Metronome_NoDriftOverLongRuns) {
    // 10 minutes at a tempo whose period is not an integer number of samples.
    const double fs = 44100.0;
    const float bpm = 123.4f;
    Metronome m;
    m.prepare(fs);
    m.setTempo(bpm);
    m.setEnabled(true);
    const int64_t total = static_cast<int64_t>(fs * 600.0);
    std::vector<float> buf(2 * 4096);
    int64_t lastOnset = -1, done = 0;
    while (done < total) {
        const int n = static_cast<int>(total - done < 4096 ? total - done : 4096);
        std::fill(buf.begin(), buf.end(), 0.0f);
        m.process(&buf[0], n, 2);
        lastOnset = m.lastBeatSample();
        done += n;
    }
    // The most recent onset must sit exactly on the ideal grid.
    const double period = Metronome::samplesPerBeat(fs, bpm);
    const int64_t k = static_cast<int64_t>(std::floor((total - 1) / period));
    int64_t expected = Metronome::beatOnset(k, fs, bpm);
    if (expected > total - 1) expected = Metronome::beatOnset(k - 1, fs, bpm);
    CHECK_EQ(lastOnset, expected);
}

TEST(Metronome_AccentAndBeatCounters) {
    const double fs = 48000.0;
    Metronome m;
    m.prepare(fs);
    m.setTempo(120.0f);  // 24000 samples per beat
    m.setTimeSignature(3, 4);
    m.setAccentFirstBeat(true);
    m.setLevel(1.0f);
    m.setEnabled(true);
    std::vector<float> out = render(m, 24000 * 6 + 100);
    const std::vector<int64_t> found = onsets(out, 2, 64);
    REQUIRE(found.size() == 7u);
    // Beat 0 of each bar uses the accent click (gain 1.0), others the normal click (0.6).
    CHECK_NEAR(out[static_cast<size_t>(found[0]) * 2], Metronome::kAccentGain, 1e-6);
    CHECK_NEAR(out[static_cast<size_t>(found[1]) * 2], Metronome::kNormalGain, 1e-6);
    CHECK_NEAR(out[static_cast<size_t>(found[2]) * 2], Metronome::kNormalGain, 1e-6);
    CHECK_NEAR(out[static_cast<size_t>(found[3]) * 2], Metronome::kAccentGain, 1e-6);
    CHECK_EQ(m.beatInBar(), 0);  // beat 6 = bar 2 beat 0
    CHECK_EQ(m.bar(), 2);
    // Both channels carry the click.
    CHECK_NEAR(out[static_cast<size_t>(found[0]) * 2 + 1], out[static_cast<size_t>(found[0]) * 2], 0.0);
}

TEST(Metronome_CompoundMeterSecondaryAccent) {
    CHECK(Metronome::kindFor(0, 6, 8, true) == Metronome::ClickKind::Accent);
    CHECK(Metronome::kindFor(3, 6, 8, true) == Metronome::ClickKind::Secondary);
    CHECK(Metronome::kindFor(1, 6, 8, true) == Metronome::ClickKind::Normal);
    CHECK(Metronome::kindFor(0, 6, 8, false) == Metronome::ClickKind::Secondary);
    CHECK(Metronome::kindFor(3, 4, 4, true) == Metronome::ClickKind::Normal);
    CHECK(Metronome::kindFor(0, 4, 4, false) == Metronome::ClickKind::Normal);
    CHECK(Metronome::kindFor(6, 9, 8, true) == Metronome::ClickKind::Secondary);
}

TEST(Metronome_CountInEndsExactlyOnTheFirstRealBeat) {
    const double fs = 48000.0;
    Metronome m;
    m.prepare(fs);
    m.setTempo(100.0f);  // 28800 samples per beat
    m.setTimeSignature(4, 4);
    m.setLevel(1.0f);
    m.setEnabled(false);  // count-in clicks are audible even with the metronome off
    m.requestCountIn(1);
    CHECK(m.countingIn());
    CHECK_EQ(m.countInBeatsRemaining(), 4);
    std::vector<float> buf(2 * 1000, 0.0f);
    int64_t pos = 0;
    int endAt = -1;
    int64_t endSample = -1;
    std::vector<int64_t> clicks;
    int zeros = 64;
    while (pos < 28800 * 6) {
        std::fill(buf.begin(), buf.end(), 0.0f);
        m.process(&buf[0], 1000, 2);
        if (m.countInEndFrame() >= 0 && endAt < 0) {
            endAt = m.countInEndFrame();
            endSample = pos + endAt;
        }
        if (pos < 28800 * 3) CHECK(m.countingIn());
        if (pos == 28800 * 2) CHECK_EQ(m.bar(), -1);
        for (int i = 0; i < 1000; ++i) {
            if (buf[static_cast<size_t>(i) * 2] != 0.0f) {
                if (zeros >= 64) clicks.push_back(pos + i);
                zeros = 0;
            } else {
                ++zeros;
            }
        }
        pos += 1000;
    }
    CHECK_EQ(endSample, static_cast<int64_t>(28800 * 4));
    CHECK(!m.countingIn());
    CHECK_EQ(static_cast<int>(clicks.size()), 4);  // only the 4 count-in clicks
    CHECK_EQ(m.beatInBar(), -1);                   // metronome off after the count-in
}

TEST(Metronome_CountInWithRunningMetronomeContinuesIntoBarZero) {
    const double fs = 44100.0;
    Metronome m;
    m.prepare(fs);
    m.setTempo(120.0f);
    m.setTimeSignature(2, 4);
    m.setEnabled(true);
    m.requestCountIn(2);
    std::vector<float> buf(2 * 22050, 0.0f);  // exactly one beat per block
    m.process(&buf[0], 22050, 2);
    CHECK_EQ(m.bar(), -2);
    CHECK_EQ(m.countInBeatsRemaining(), 4);
    for (int i = 0; i < 3; ++i) m.process(&buf[0], 22050, 2);
    CHECK_EQ(m.bar(), -1);
    CHECK_EQ(m.beatInBar(), 1);
    CHECK_EQ(m.countInBeatsRemaining(), 1);
    m.process(&buf[0], 22050, 2);
    CHECK_EQ(m.countInEndFrame(), 0);
    CHECK_EQ(m.bar(), 0);
    CHECK_EQ(m.beatInBar(), 0);
    CHECK(!m.countingIn());
    m.process(&buf[0], 22050, 2);
    CHECK_EQ(m.beatInBar(), 1);
}

TEST(Metronome_DisabledIsSilentAndClampsParameters) {
    Metronome m;
    m.prepare(48000.0);
    std::vector<float> buf(2 * 48000, 0.0f);
    m.process(&buf[0], 48000, 2);
    CHECK_NEAR(ft_test_util::peakAbs(&buf[0], buf.size()), 0.0, 0.0);
    CHECK_EQ(m.beatInBar(), -1);
    m.setTempo(5.0f);
    CHECK_NEAR(m.tempo(), 30.0, 0.0);
    m.setTempo(1000.0f);
    CHECK_NEAR(m.tempo(), 300.0, 0.0);
    m.setTimeSignature(40, 3);
    CHECK_EQ(m.beatsPerBar(), 12);
}

TEST(Metronome_TempoChangeReanchorsAtLastBeat) {
    const double fs = 48000.0;
    Metronome m;
    m.prepare(fs);
    m.setTempo(120.0f);  // 24000
    m.setEnabled(true);
    std::vector<float> a = render(m, 30000);
    m.setTempo(60.0f);  // 48000 from the beat at 24000 -> next onset 72000
    std::vector<float> b = render(m, 50000);
    a.insert(a.end(), b.begin(), b.end());
    const std::vector<int64_t> found = onsets(a, 2, 64);
    REQUIRE(found.size() == 3u);
    CHECK_EQ(found[0], 0);
    CHECK_EQ(found[1], 24000);
    CHECK_EQ(found[2], 72000);
}
