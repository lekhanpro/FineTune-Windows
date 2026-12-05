// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. OutputGate 3-phase behavior.
#include <cmath>
#include <limits>
#include <vector>

#include "../../src/FineTune.Engine/dsp/MathConstants.h"
#include "../../src/FineTune.Engine/tap/OutputGate.h"
#include "ft_test.h"

using ft::tap::OutputGate;

TEST(OutputGate_Constants) {
    CHECK_NEAR(ft::tap::kGateSilenceThreshold, 1e-5, 1e-12);
    CHECK(ft::tap::kGateRampMs >= 15.0 && ft::tap::kGateRampMs <= 20.0);
    CHECK_NEAR(ft::tap::kGateSilenceHoldMs, 500.0, 0.0);
    OutputGate g;
    g.prepare(48000.0);
    CHECK_EQ(g.rampSamples(), 864);
    CHECK_EQ(g.silenceHoldSamples(), 24000);
    CHECK_NEAR(OutputGate::rampGain(0.0), 0.0, 1e-7);
    CHECK_NEAR(OutputGate::rampGain(0.5), 0.5, 1e-7);
    CHECK_NEAR(OutputGate::rampGain(1.0), 1.0, 1e-7);
    CHECK_NEAR(OutputGate::rampGain(2.0), 1.0, 1e-7);
}

TEST(OutputGate_ArmedStaysMutedOnSilence) {
    OutputGate g;
    g.prepare(48000.0);
    std::vector<float> gains(512, 7.0f);
    g.advance(0.0f, 512, &gains[0]);
    CHECK(g.phase() == OutputGate::Phase::Armed);
    for (size_t i = 0; i < gains.size(); ++i) CHECK_EQ(gains[i], 0.0f);
    g.advance(1e-5f, 512, &gains[0]);  // exactly at threshold: still silent
    CHECK(g.phase() == OutputGate::Phase::Armed);
    g.advance(std::numeric_limits<float>::quiet_NaN(), 512, &gains[0]);
    CHECK(g.phase() == OutputGate::Phase::Armed);
}

TEST(OutputGate_HalfCosineRampThenOpen) {
    OutputGate g;
    g.prepare(48000.0);
    const int ramp = g.rampSamples();
    std::vector<float> gains(2048);
    g.advance(0.5f, 2048, &gains[0]);
    CHECK(g.phase() == OutputGate::Phase::Open);
    for (int i = 0; i < ramp; ++i) {
        const double expected = 0.5 * (1.0 - std::cos(ft::kPi * static_cast<double>(i) / ramp));
        CHECK_NEAR(gains[i], expected, 1e-5);
    }
    bool monotonic = true;
    for (int i = 1; i < 2048; ++i) {
        if (gains[i] < gains[i - 1]) monotonic = false;
    }
    CHECK(monotonic);
    for (int i = ramp; i < 2048; ++i) CHECK_EQ(gains[i], 1.0f);
    CHECK_EQ(gains[0], 0.0f);
}

TEST(OutputGate_RampSpansBuffers) {
    OutputGate g;
    g.prepare(48000.0);
    std::vector<float> a(256), b(256);
    g.advance(0.2f, 256, &a[0]);
    CHECK(g.phase() == OutputGate::Phase::Ramping);
    g.advance(0.2f, 256, &b[0]);
    CHECK(b[0] > a[255]);
    CHECK_NEAR(b[0], OutputGate::rampGain(256.0 / g.rampSamples()), 1e-5);
}

TEST(OutputGate_RearmsAfter500msSilence) {
    OutputGate g;
    g.prepare(48000.0);
    std::vector<float> gains(480);
    g.advance(0.5f, 480, &gains[0]);
    g.advance(0.5f, 480, &gains[0]);
    CHECK(g.phase() == OutputGate::Phase::Open);
    // 49 x 480 = 23520 silent samples (< 24000): still open.
    for (int k = 0; k < 49; ++k) g.advance(0.0f, 480, &gains[0]);
    CHECK(g.phase() == OutputGate::Phase::Open);
    CHECK_EQ(gains[0], 1.0f);
    // Signal resumes before the hold expires: no new ramp.
    g.advance(0.5f, 480, &gains[0]);
    CHECK(g.phase() == OutputGate::Phase::Open);
    CHECK_EQ(gains[0], 1.0f);
    // 50 x 480 = 24000 silent samples: re-armed.
    for (int k = 0; k < 50; ++k) g.advance(0.0f, 480, &gains[0]);
    CHECK(g.phase() == OutputGate::Phase::Armed);
    CHECK_EQ(gains[479], 0.0f);
    // Next signal fades in again from zero.
    g.advance(0.5f, 480, &gains[0]);
    CHECK(g.phase() == OutputGate::Phase::Ramping);
    CHECK_EQ(gains[0], 0.0f);
    CHECK(gains[479] > 0.0f && gains[479] < 1.0f);
}

TEST(OutputGate_ResetAndForceOpen) {
    OutputGate g;
    g.prepare(44100.0);
    g.forceOpen();
    std::vector<float> gains(64);
    g.advance(0.0f, 64, &gains[0]);
    CHECK(g.phase() == OutputGate::Phase::Open);
    CHECK_EQ(gains[0], 1.0f);
    g.reset();
    CHECK(g.phase() == OutputGate::Phase::Armed);
}
