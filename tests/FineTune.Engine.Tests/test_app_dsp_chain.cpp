// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. AppDspChain: stage order, channel mapping, volume,
// mute/gate, device software gain, VU, limiter, crossfade, chunking.
#include <cmath>
#include <cstring>
#include <limits>
#include <vector>

#include "../../src/FineTune.Engine/dsp/VolumeMapping.h"
#include "../../src/FineTune.Engine/tap/AppDspChain.h"
#include "ft_test.h"
#include "test_util.h"

using namespace ft::tap;

namespace {

struct StageLog {
    std::vector<int> stages;
    std::vector<float> peaks;
};

void logStage(int stage, const float* buffer, int frames, int channels, void* user) {
    StageLog* log = static_cast<StageLog*>(user);
    log->stages.push_back(stage);
    log->peaks.push_back(ft_test_util::peakAbs(buffer, static_cast<size_t>(frames) * channels));
}

// Process constant-valued frames; returns the last output frame.
std::vector<float> runConstant(AppDspChain& chain, const std::vector<float>& frameValues, int frames, int repeats) {
    const int inCh = chain.inputChannels();
    const int outCh = chain.outputChannels();
    std::vector<float> in(static_cast<size_t>(frames) * inCh), out(static_cast<size_t>(frames) * outCh);
    for (int i = 0; i < frames; ++i)
        for (int c = 0; c < inCh; ++c) in[static_cast<size_t>(i) * inCh + c] = frameValues[c];
    for (int r = 0; r < repeats; ++r) chain.process(&in[0], &out[0], frames);
    return std::vector<float>(out.end() - outCh, out.end());
}

}  // namespace

TEST(Chain_StageOrderIsExactlyOneToSix) {
    AppDspChain chain;
    chain.prepare(48000.0, 2, 2, 1024);
    StageLog log;
    chain.setStageObserver(&logStage, &log);
    std::vector<float> in(512 * 2, 0.1f), out(512 * 2);
    chain.process(&in[0], &out[0], 512);
    const int expected[6] = {1, 2, 3, 4, 5, 6};
    REQUIRE(log.stages.size() == 6u);
    for (int i = 0; i < 6; ++i) CHECK_EQ(log.stages[i], expected[i]);
    CHECK_EQ(static_cast<int>(DspStage::GainAndMapping), 1);
    CHECK_EQ(static_cast<int>(DspStage::SoftLimiter), 6);

    // Chunking: 3000 frames with 1024-frame chunks -> 3 full stage sequences.
    log.stages.clear();
    std::vector<float> in2(3000 * 2, 0.1f), out2(3000 * 2);
    chain.process(&in2[0], &out2[0], 3000);
    REQUIRE(log.stages.size() == 18u);
    for (int i = 0; i < 18; ++i) CHECK_EQ(log.stages[i], expected[i % 6]);
    chain.setStageObserver(nullptr, nullptr);
}

TEST(Chain_StagesActInOrder) {
    // EQ (+12 dB @ 1 kHz) acts after mapping and before the limiter, which bounds the result.
    AppDspChain chain;
    chain.prepare(48000.0, 2, 2, 8192);
    float g[10] = {0, 0, 0, 0, 0, 12, 0, 0, 0, 0};
    chain.setEQ(g, true);
    StageLog log;
    std::vector<float> in;
    ft_test_util::fillSine(in, 4800, 2, 1000.0, 48000.0, 0.5);
    std::vector<float> out(in.size());
    chain.process(&in[0], &out[0], 4800);   // gate ramp
    chain.setStageObserver(&logStage, &log);
    ft_test_util::fillSine(in, 4800, 2, 1000.0, 48000.0, 0.5, 4800);
    chain.process(&in[0], &out[0], 4800);
    chain.setStageObserver(nullptr, nullptr);
    REQUIRE(log.peaks.size() == 6u);
    CHECK_NEAR(log.peaks[0], 0.5, 0.01);          // after stage 1
    CHECK(log.peaks[1] > 1.5f);                     // EQ boosted (~ +12 dB)
    CHECK_NEAR(log.peaks[2], log.peaks[1], 1e-6);   // AutoEQ bypassed
    CHECK_NEAR(log.peaks[4], log.peaks[1], 1e-6);   // loudness stages bypassed
    CHECK(log.peaks[5] <= 1.0f);                    // limiter last
    CHECK(ft_test_util::peakAbs(&out[0], out.size()) <= 1.0f);
}

TEST(Chain_ChannelMappingSameAndStereoToMulti) {
    {
        AppDspChain chain;
        chain.prepare(48000.0, 2, 2);
        std::vector<float> v(2);
        v[0] = 0.3f;
        v[1] = -0.2f;
        const std::vector<float> last = runConstant(chain, v, 1024, 3);
        CHECK_NEAR(last[0], 0.3, 1e-6);
        CHECK_NEAR(last[1], -0.2, 1e-6);
    }
    {
        AppDspChain chain;
        chain.prepare(48000.0, 2, 6);
        chain.setStereoChannelPreference(2, 3);
        std::vector<float> v(2);
        v[0] = 0.3f;
        v[1] = -0.2f;
        const std::vector<float> last = runConstant(chain, v, 1024, 3);
        CHECK_EQ(last[0], 0.0f);
        CHECK_EQ(last[1], 0.0f);
        CHECK_NEAR(last[2], 0.3, 1e-6);
        CHECK_NEAR(last[3], -0.2, 1e-6);
        CHECK_EQ(last[4], 0.0f);
        CHECK_EQ(last[5], 0.0f);
    }
    {
        AppDspChain chain;
        chain.prepare(48000.0, 2, 6);
        chain.setStereoChannelPreference(7, 8);  // invalid -> 0/1
        std::vector<float> v(2);
        v[0] = 0.3f;
        v[1] = -0.2f;
        const std::vector<float> last = runConstant(chain, v, 1024, 3);
        CHECK_NEAR(last[0], 0.3, 1e-6);
        CHECK_NEAR(last[1], -0.2, 1e-6);
        for (int c = 2; c < 6; ++c) CHECK_EQ(last[c], 0.0f);
    }
}

TEST(Chain_ChannelMappingMonoAndGeneral) {
    {
        AppDspChain chain;
        chain.prepare(48000.0, 1, 2);
        std::vector<float> v(1, 0.4f);
        const std::vector<float> last = runConstant(chain, v, 1024, 3);
        CHECK_NEAR(last[0], 0.4, 1e-6);
        CHECK_NEAR(last[1], 0.4, 1e-6);
    }
    {
        AppDspChain chain;
        chain.prepare(48000.0, 1, 8);
        chain.setStereoChannelPreference(4, 5);
        std::vector<float> v(1, 0.4f);
        const std::vector<float> last = runConstant(chain, v, 1024, 3);
        for (int c = 0; c < 8; ++c) CHECK_NEAR(last[c], (c == 4 || c == 5) ? 0.4 : 0.0, 1e-6);
    }
    {
        AppDspChain chain;
        chain.prepare(48000.0, 6, 2);
        std::vector<float> v(6);
        for (int c = 0; c < 6; ++c) v[c] = 0.1f * static_cast<float>(c + 1);
        const std::vector<float> last = runConstant(chain, v, 1024, 3);
        CHECK_NEAR(last[0], 0.1, 1e-6);
        CHECK_NEAR(last[1], 0.2, 1e-6);
    }
    {
        AppDspChain chain;
        chain.prepare(48000.0, 4, 3);
        std::vector<float> v(4);
        for (int c = 0; c < 4; ++c) v[c] = 0.1f * static_cast<float>(c + 1);
        const std::vector<float> last = runConstant(chain, v, 1024, 3);
        CHECK_NEAR(last[0], 0.1, 1e-6);
        CHECK_NEAR(last[1], 0.2, 1e-6);
        CHECK_NEAR(last[2], 0.3, 1e-6);
    }
    {
        AppDspChain chain;
        chain.prepare(48000.0, 3, 5);
        std::vector<float> v(3);
        for (int c = 0; c < 3; ++c) v[c] = 0.1f * static_cast<float>(c + 1);
        const std::vector<float> last = runConstant(chain, v, 1024, 3);
        CHECK_NEAR(last[2], 0.3, 1e-6);
        CHECK_EQ(last[3], 0.0f);
        CHECK_EQ(last[4], 0.0f);
    }
}

TEST(Chain_VolumeMappingAndSmoothRamp) {
    CHECK_NEAR(ft::dsp::VolumeMapping::sliderToGain(0.5), 0.25, 1e-12);
    CHECK_NEAR(ft::dsp::VolumeMapping::gainToSlider(0.25), 0.5, 1e-12);
    CHECK_NEAR(ft::dsp::VolumeMapping::sliderToGain(1.7), 1.0, 1e-12);
    CHECK_NEAR(ft::dsp::VolumeMapping::gainToSlider(4.0), 1.0, 1e-12);

    AppDspChain chain;
    chain.prepare(48000.0, 2, 2);
    std::vector<float> v(2, 0.5f);
    runConstant(chain, v, 1024, 3);
    chain.setAppVolume(0.5f, 1.0f);  // 0.25
    CHECK_NEAR(chain.effectiveTargetVolume(), 0.25, 1e-7);
    std::vector<float> in(256 * 2, 0.5f), out(256 * 2);
    chain.process(&in[0], &out[0], 256);
    CHECK(out[0] > 0.49f);                  // no step: ramp starts near the old gain
    bool decreasing = true;
    for (int i = 1; i < 256; ++i) {
        if (out[2 * i] > out[2 * (i - 1)]) decreasing = false;
    }
    CHECK(decreasing);
    const std::vector<float> last = runConstant(chain, v, 4800, 2);
    CHECK_NEAR(last[0], 0.125, 1e-4);
    chain.setAppVolume(0.5f, 4.0f);         // boost x4 -> 1.0
    CHECK_NEAR(chain.effectiveTargetVolume(), 1.0, 1e-7);
}

TEST(Chain_DeviceSoftwareGainOnlyInSingleMode) {
    AppDspChain chain;
    chain.prepare(48000.0, 2, 2);
    chain.setTargetVolume(0.8f);
    chain.setDeviceSoftwareGain(0.25f);
    chain.setRoutingMode(FT_ROUTE_SINGLE);
    CHECK_NEAR(chain.effectiveTargetVolume(), 0.2, 1e-7);
    std::vector<float> v(2, 0.5f);
    std::vector<float> last = runConstant(chain, v, 4800, 3);
    CHECK_NEAR(last[0], 0.1, 1e-4);
    chain.setRoutingMode(FT_ROUTE_MULTI);
    CHECK_NEAR(chain.effectiveTargetVolume(), 0.8, 1e-7);
    last = runConstant(chain, v, 4800, 3);
    CHECK_NEAR(last[0], 0.4, 1e-4);
}

TEST(Chain_MuteGateAndUnmuteFadeIn) {
    AppDspChain chain;
    chain.prepare(48000.0, 2, 2, 4096);
    std::vector<float> in(480 * 2, 0.5f), out(480 * 2);
    // First buffer: gate armed -> fades in from 0.
    chain.process(&in[0], &out[0], 480);
    CHECK_EQ(out[0], 0.0f);
    CHECK(out[2 * 479] > 0.0f);
    for (int k = 0; k < 5; ++k) chain.process(&in[0], &out[0], 480);
    CHECK(chain.gatePhase() == OutputGate::Phase::Open);
    CHECK_NEAR(out[0], 0.5, 1e-5);

    chain.setMuted(true);
    for (int k = 0; k < 10; ++k) chain.process(&in[0], &out[0], 480);
    CHECK(ft_test_util::peakAbs(&out[0], out.size()) < 1e-3f);
    // 600 ms of (synthetic) silence re-arms the gate even though input is loud.
    for (int k = 0; k < 60; ++k) chain.process(&in[0], &out[0], 480);
    CHECK(chain.gatePhase() == OutputGate::Phase::Armed);
    CHECK(chain.peak() > 0.4f);  // VU still shows the app's input while muted

    chain.setMuted(false);
    chain.process(&in[0], &out[0], 480);
    CHECK(chain.gatePhase() == OutputGate::Phase::Ramping);
    CHECK_EQ(out[0], 0.0f);                  // smooth fade-in after a long mute
    CHECK(out[2 * 479] < 0.25f);
}

TEST(Chain_VuPeakSmoothing) {
    AppDspChain chain;
    chain.prepare(48000.0, 2, 2);
    std::vector<float> in(256 * 2, 0.0f), out(256 * 2);
    in[10] = 0.8f;
    in[11] = -0.6f;
    chain.process(&in[0], &out[0], 256);
    CHECK_NEAR(chain.peak(), 0.35 * 0.8, 1e-6);
    chain.process(&in[0], &out[0], 256);
    CHECK_NEAR(chain.peak(), 0.28 + 0.35 * (0.8 - 0.28), 1e-6);
    std::vector<float> zero(256 * 2, 0.0f);
    chain.process(&zero[0], &out[0], 256);
    CHECK_NEAR(chain.peak(), 0.65 * (0.28 + 0.35 * 0.52), 1e-6);
    CHECK_NEAR(kVuPeakAlpha, 0.35, 0.0);
}

TEST(Chain_BoostIsLimitedAndGarbageSanitized) {
    AppDspChain chain;
    chain.prepare(48000.0, 2, 2);
    chain.setAppVolume(1.0f, 4.0f);
    std::vector<float> in;
    ft_test_util::fillSine(in, 9600, 2, 200.0, 48000.0, 0.9);
    in[100] = std::numeric_limits<float>::quiet_NaN();
    in[101] = std::numeric_limits<float>::infinity();
    std::vector<float> out(in.size());
    chain.process(&in[0], &out[0], 9600);
    CHECK(ft_test_util::allFinite(&out[0], out.size()));
    CHECK(ft_test_util::peakAbs(&out[0], out.size()) <= 1.0f);
    CHECK(ft_test_util::peakAbs(&out[0], out.size()) > 0.97f);
    CHECK_EQ(chain.nanRecoveryCount(), 0);  // sanitized before the filters
}

TEST(Chain_CrossfadeRequests) {
    AppDspChain chain;
    chain.prepare(48000.0, 2, 2);
    std::vector<float> v(2, 0.5f);
    runConstant(chain, v, 4800, 2);
    chain.beginCrossfade(CrossfadeState::Direction::FadeOut, 10.0);
    std::vector<float> last = runConstant(chain, v, 960, 1);
    CHECK_EQ(last[0], 0.0f);
    CHECK(!chain.crossfade().isActive());
    chain.beginCrossfade(CrossfadeState::Direction::FadeIn, 10.0, true);
    last = runConstant(chain, v, 960, 1);
    CHECK_NEAR(last[0], 0.5, 1e-5);
}

TEST(Chain_LoudnessWiring) {
    AppDspChain chain;
    chain.prepare(48000.0, 2, 2);
    chain.setAppVolume(1.0f, 1.0f);
    chain.setLoudness(true, true, 1.0);     // 80 phon -> compensation bypassed
    CHECK(chain.loudnessCompensator().isEnabled());
    CHECK(chain.loudnessCompensator().isBypassed());
    CHECK(chain.loudnessEqualizer().isEnabled());
    chain.setLoudness(true, false, 0.1);    // v = 0.1 -> ~39 phon
    CHECK(!chain.loudnessCompensator().isBypassed());
    CHECK_NEAR(chain.loudnessCompensator().currentPhon(), 20.0 + 60.0 * std::sqrt(0.1), 1e-9);
    CHECK(!chain.loudnessEqualizer().isEnabled());
    chain.setAppVolume(0.5f, 2.0f);         // appSliderGain 0.25 (boost excluded) -> v = 0.025
    CHECK_NEAR(chain.loudnessCompensator().currentPhon(), 20.0 + 60.0 * std::sqrt(0.025), 1e-9);
    // Runs cleanly with every stage active.
    float g[10] = {3, 2, 1, 0, 0, 0, 1, 2, 3, 4};
    chain.setEQ(g, true);
    chain.setLoudness(true, true, 0.1);
    std::vector<float> in;
    ft_test_util::fillSine(in, 48000, 2, 100.0, 48000.0, 0.3);
    std::vector<float> out(in.size());
    chain.process(&in[0], &out[0], 48000);
    CHECK(ft_test_util::allFinite(&out[0], out.size()));
    CHECK(ft_test_util::peakAbs(&out[0], out.size()) <= 1.0f);
}

TEST(Chain_EqSettingsStructOverload) {
    AppDspChain chain;
    chain.prepare(44100.0, 2, 2);
    FT_EQSettings s;
    std::memset(&s, 0, sizeof(s));
    s.enabled = 1;
    s.bandGainsDb[0] = 6.0f;
    chain.setEQ(s);
    CHECK(!chain.eq().isBypassed());
    s.enabled = 0;
    chain.setEQ(s);
    CHECK(chain.eq().isBypassed());
    FT_AutoEQProfile p;
    std::memset(&p, 0, sizeof(p));
    p.enabled = 1;
    p.preampEnabled = 1;
    p.preampDb = -6.0f;
    chain.setAutoEQ(&p);
    CHECK(!chain.autoEQ().isBypassed());
    chain.setAutoEQ(nullptr);
    CHECK(chain.autoEQ().isBypassed());
}
