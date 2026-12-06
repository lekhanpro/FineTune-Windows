// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. JamDspChain stage order, channel modes, meters, tuner feed,
// RtPointerSlot hand-over.
#include <cmath>
#include <cstring>
#include <limits>
#include <vector>

#include "../../src/FineTune.Engine/jam/JamDspChain.h"
#include "../../src/FineTune.Engine/jam/RtPointerSlot.h"
#include "../../src/FineTune.Engine/tap/AppDspChain.h"
#include "ft_test.h"
#include "test_util.h"

using ft::jam::JamDspChain;

namespace {
FT_JamConfig neutralConfig() {
    FT_JamConfig c;
    std::memset(&c, 0, sizeof(c));
    c.inputChannelMode = FT_JAM_INPUT_MONO_LEFT;
    c.inputGainDb = 0.0f;
    c.gateThresholdDb = -60.0f;
    c.reverbMix = 0.3f;
    c.reverbRoomSize = 0.5f;
    c.reverbDamping = 0.5f;
    c.monitorEnabled = 1;
    c.monitorLevel = 1.0f;
    c.backingLevel = 1.0f;
    c.duckDepthDb = 12.0f;
    c.metronomeBpm = 120.0f;
    c.beatsPerBar = 4;
    c.beatUnit = 4;
    c.accentFirstBeat = 1;
    c.metronomeLevel = 0.5f;
    c.tunerA4Hz = 440.0f;
    return c;
}
}  // namespace

TEST(JamChain_NeutralConfigPassesMonoLeftCentred) {
    JamDspChain chain;
    chain.prepare(48000.0, 2, 512);
    chain.applyConfig(neutralConfig());
    std::vector<float> in(2 * 4800), mon(2 * 4800), dry(2 * 4800);
    for (int i = 0; i < 4800; ++i) {
        in[static_cast<size_t>(2 * i)] = static_cast<float>(0.25 * std::sin(ft::kTwoPi * 440.0 * i / 48000.0));
        in[static_cast<size_t>(2 * i + 1)] = 0.9f;  // right channel must be ignored in mono-left mode
    }
    chain.process(&in[0], 4800, &mon[0], &dry[0]);
    bool ok = true;
    for (int i = 0; i < 4800; ++i) {
        const float l = in[static_cast<size_t>(2 * i)];
        ok = ok && std::fabs(dry[static_cast<size_t>(2 * i)] - l) < 1e-5f && std::fabs(dry[static_cast<size_t>(2 * i + 1)] - l) < 1e-5f;
        ok = ok && std::fabs(mon[static_cast<size_t>(2 * i)] - l) < 1e-5f;
    }
    CHECK(ok);
    CHECK(chain.inputPeak() > 0.2f);
    CHECK(chain.outputPeak() > 0.2f);
}

TEST(JamChain_InputGainRampsToTarget) {
    JamDspChain chain;
    chain.prepare(48000.0, 1, 256);
    FT_JamConfig c = neutralConfig();
    c.inputGainDb = 12.0f;
    chain.applyConfig(c);
    std::vector<float> in(9600, 0.1f), mon(2 * 9600), dry(2 * 9600);
    chain.process(&in[0], 9600, &mon[0], &dry[0]);
    // prepare() snapped to unity before the config; 10 ms ramp -> settled after 200 ms.
    CHECK_NEAR(dry[2 * 9599], 0.1 * std::pow(10.0, 12.0 / 20.0), 1e-4);
    CHECK(dry[0] < 0.11f);
}

TEST(JamChain_MonitorOffKeepsDryAndMetronome) {
    JamDspChain chain;
    chain.prepare(48000.0, 2, 1024);
    FT_JamConfig c = neutralConfig();
    c.monitorEnabled = 0;
    c.metronomeEnabled = 1;
    c.inputChannelMode = FT_JAM_INPUT_STEREO;
    chain.applyConfig(c);
    std::vector<float> warm(2 * 4800, 0.0f), wm(2 * 4800);
    chain.process(&warm[0], 4800, &wm[0], nullptr);  // let the monitor ramp settle at 0
    chain.metronome().requestRestart();
    std::vector<float> in(2 * 4800), mon(2 * 4800), dry(2 * 4800);
    for (int i = 0; i < 4800; ++i) {
        in[static_cast<size_t>(2 * i)] = 0.2f;
        in[static_cast<size_t>(2 * i + 1)] = -0.2f;
    }
    chain.process(&in[0], 4800, &mon[0], &dry[0]);
    CHECK_NEAR(dry[2 * 4000], 0.2, 1e-5);
    CHECK_NEAR(dry[2 * 4000 + 1], -0.2, 1e-5);
    // Monitor carries only the click (accent gain 1.0 * level 0.5 at frame 0).
    CHECK_NEAR(mon[0], 0.5, 1e-3);
    CHECK_NEAR(mon[2 * 3000], 0.0, 1e-6);  // after the 40 ms click
}

TEST(JamChain_TunerFeedAndNaNGuard) {
    JamDspChain chain;
    chain.prepare(48000.0, 1, 512);
    FT_JamConfig c = neutralConfig();
    c.tunerEnabled = 1;
    c.reverbEnabled = 1;
    c.eq.enabled = 0;  // the EQ has its own NaN recovery; exercise the chain guard
    chain.applyConfig(c);
    std::vector<float> in(1000, 0.1f), mon(2000), dry(2000);
    chain.process(&in[0], 1000, &mon[0], &dry[0]);
    CHECK_EQ(static_cast<int>(chain.tunerRing().availableRead()), 1000);
    in[10] = std::numeric_limits<float>::quiet_NaN();
    chain.process(&in[0], 1000, &mon[0], &dry[0]);
    CHECK_EQ(chain.nanRecoveryCount(), 1);
    CHECK(ft_test_util::allFinite(&mon[0], mon.size()));
    in[10] = 0.1f;
    chain.process(&in[0], 1000, &mon[0], &dry[0]);
    CHECK(ft_test_util::allFinite(&mon[0], mon.size()));
    CHECK(ft_test_util::allFinite(&dry[0], dry.size()));
}

TEST(JamChain_DuckerFollowsProcessedInput) {
    JamDspChain chain;
    chain.prepare(48000.0, 1, 480);
    FT_JamConfig c = neutralConfig();
    c.duckEnabled = 1;
    c.duckDepthDb = 9.0f;
    chain.applyConfig(c);
    std::vector<float> in(4800), mon(9600);
    ft_test_util::fillSine(in, 4800, 1, 196.0, 48000.0, 0.5);
    chain.process(&in[0], 4800, &mon[0], nullptr);
    CHECK_NEAR(chain.ducker().gainDb(), -9.0, 1e-3);
}

TEST(JamChain_CountInEndFrameAcrossChunks) {
    JamDspChain chain;
    chain.prepare(48000.0, 1, 100);  // small chunks: the end frame must be block-relative
    FT_JamConfig c = neutralConfig();
    c.metronomeBpm = 300.0f;  // 9600 samples per beat
    c.beatsPerBar = 1;
    chain.applyConfig(c);
    chain.metronome().requestCountIn(1);  // one beat
    std::vector<float> in(9650, 0.0f), mon(2 * 9650);
    chain.process(&in[0], 9650, &mon[0], nullptr);
    CHECK_EQ(chain.countInEndFrame(), 9600);
}

TEST(RtPointerSlot_PublishUseClear) {
    ft::jam::RtPointerSlot<int> slot;
    int value = 5;
    int seen = 0;
    CHECK(!slot.use([&](int& v) { seen = v; }));
    slot.publish(&value);
    CHECK(slot.use([&](int& v) { seen = v; }));
    CHECK_EQ(seen, 5);
    slot.clear();
    CHECK(slot.empty());
    CHECK(!slot.use([&](int& v) { seen = v + 1; }));
    CHECK_EQ(seen, 5);
}

TEST(AppDspChain_PostGainRampsAndUnityIsBitExact) {
    const double fs = 48000.0;
    ft::tap::AppDspChain a, b;
    a.prepare(fs, 2, 2, 512);
    b.prepare(fs, 2, 2, 512);
    std::vector<float> in;
    ft_test_util::fillSine(in, 9600, 2, 500.0, fs, 0.3);
    std::vector<float> oa(in.size()), ob(in.size());
    // Unity post gain: identical to a chain that never touched it.
    b.setPostGain(1.0f);
    a.process(&in[0], &oa[0], 9600);
    b.process(&in[0], &ob[0], 9600);
    CHECK(std::memcmp(&oa[0], &ob[0], oa.size() * sizeof(float)) == 0);
    // 0.25 (sleep fade): ramps (10 ms one-pole) and settles at exactly a quarter.
    b.setPostGain(0.25f);
    a.process(&in[0], &oa[0], 9600);
    b.process(&in[0], &ob[0], 9600);
    CHECK(std::fabs(ob[2]) > 0.9f * std::fabs(oa[2]) || std::fabs(oa[2]) < 1e-3f);  // not a jump
    bool settled = true;
    for (size_t i = 2 * 4800; i < oa.size(); ++i) settled = settled && std::fabs(ob[i] - 0.25f * oa[i]) < 1e-5f;
    CHECK(settled);
    b.setPostGain(-3.0f);
    CHECK_NEAR(b.postGain(), 0.0, 0.0);
    b.setPostGain(std::numeric_limits<float>::quiet_NaN());
    CHECK_NEAR(b.postGain(), 0.0, 0.0);
    b.setPostGain(7.0f);
    CHECK_NEAR(b.postGain(), 1.0, 0.0);
}
