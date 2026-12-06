// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// Adversarial inputs: NaN / Inf / denormal / huge samples through every processor,
// zero-length / 1-frame / null buffers, channel counts 1..8, and the RT invariant
// "no heap allocation inside process()" (checked with a counting global operator new).
#include <atomic>
#include <cfloat>
#include <cmath>
#include <cstdlib>
#include <cstring>
#include <new>
#include <vector>

#include "../../src/FineTune.Engine/dsp/AutoEQProcessor.h"
#include "../../src/FineTune.Engine/dsp/BiquadMath.h"
#include "../../src/FineTune.Engine/dsp/DeferredDeleter.h"
#include "../../src/FineTune.Engine/dsp/EQPresets.h"
#include "../../src/FineTune.Engine/dsp/EQProcessor.h"
#include "../../src/FineTune.Engine/dsp/SoftLimiter.h"
#include "../../src/FineTune.Engine/loudness/GainSmoother.h"
#include "../../src/FineTune.Engine/loudness/KWeightingFilter.h"
#include "../../src/FineTune.Engine/loudness/LoudnessCompensator.h"
#include "../../src/FineTune.Engine/loudness/LoudnessDetector.h"
#include "../../src/FineTune.Engine/loudness/LoudnessEqualizer.h"
#include "../../src/FineTune.Engine/jam/JamDspChain.h"
#include "../../src/FineTune.Engine/jam/RtPointerSlot.h"
#include "../../src/FineTune.Engine/jam/SpectrumAnalyzer.h"
#include "../../src/FineTune.Engine/tap/AppDspChain.h"
#include "../../src/FineTune.Engine/tap/CrossfadeState.h"
#include "../../src/FineTune.Engine/tap/DriftCompensator.h"
#include "../../src/FineTune.Engine/tap/OutputGate.h"
#include "../../src/FineTune.Engine/tap/SpscRingBuffer.h"
#include "ft_test.h"
#include "test_adversarial_util.h"
#include "test_util.h"

// ---- counting global allocator (affects the whole test binary; behaviour unchanged) ----
namespace {
std::atomic<long> g_allocations(0);
}  // namespace

void* operator new(std::size_t n) {
    g_allocations.fetch_add(1, std::memory_order_relaxed);
    void* p = std::malloc(n == 0 ? 1 : n);
    if (p == nullptr) throw std::bad_alloc();
    return p;
}
void* operator new[](std::size_t n) {
    g_allocations.fetch_add(1, std::memory_order_relaxed);
    void* p = std::malloc(n == 0 ? 1 : n);
    if (p == nullptr) throw std::bad_alloc();
    return p;
}
void operator delete(void* p) noexcept { std::free(p); }
void operator delete[](void* p) noexcept { std::free(p); }
void operator delete(void* p, std::size_t) noexcept { std::free(p); }
void operator delete[](void* p, std::size_t) noexcept { std::free(p); }

using namespace ft::dsp;
using namespace ft_adv;
using ft::tap::AppDspChain;

namespace {

const float kDenorm = 1e-40f;  // subnormal float

/// Poison pattern: NaN, +Inf, -Inf, denormals, FLT_MAX, -FLT_MAX, 0, -0, ordinary values.
void fillPoison(std::vector<float>& b, unsigned seed) {
    const float pool[] = {qnan(), pinf(), -pinf(), kDenorm, -kDenorm, FLT_MAX, -FLT_MAX, 0.0f, -0.0f,
                          0.5f,   -0.7f,  1e30f,   FLT_MIN, 2.0f};
    ft_test_util::Noise n(seed);
    for (size_t i = 0; i < b.size(); ++i) {
        const float r = n.next(1.0f);
        b[i] = (r > 0.6f) ? pool[static_cast<size_t>((r + 1.0f) * 1000.0f) % (sizeof(pool) / sizeof(pool[0]))] : r * 0.5f;
    }
}

void fillGains(float* g, float v) {
    for (int i = 0; i < kEQBandCount; ++i) g[i] = v;
}

FT_AutoEQProfile makeProfile(float preampDb) {
    FT_AutoEQProfile p;
    std::memset(&p, 0, sizeof(p));
    p.enabled = 1;
    p.preampEnabled = 1;
    p.preampDb = preampDb;
    p.optimizedSampleRate = 48000.0f;
    p.filterCount = 10;
    const float fr[10] = {25, 60, 150, 400, 1000, 2500, 5000, 9000, 14000, 19000};
    for (int i = 0; i < 10; ++i) {
        p.filters[i].type = i == 0 ? FT_FILTER_LOWSHELF : (i == 9 ? FT_FILTER_HIGHSHELF : FT_FILTER_PEAKING);
        p.filters[i].frequency = fr[i];
        p.filters[i].gainDb = (i % 2 ? -1.0f : 1.0f) * (3.0f + static_cast<float>(i));
        p.filters[i].q = 0.5f + 0.4f * static_cast<float>(i);
    }
    return p;
}

bool clean(const std::vector<float>& b) { return ft_test_util::allFinite(&b[0], b.size()); }

}  // namespace

TEST(Adv_BiquadProcessorsSurvivePoisonThenRecover) {
    for (int ch = 1; ch <= 8; ++ch) {
        EQProcessor eq;
        eq.prepare(48000.0, ch);
        float g[kEQBandCount];
        fillGains(g, 12.0f);
        eq.setSettings(g, true);
        AutoEQProcessor aeq;
        aeq.prepare(44100.0, ch);
        const FT_AutoEQProfile prof = makeProfile(-6.0f);
        aeq.setProfile(&prof);
        ft::loudness::LoudnessCompensator lc;
        lc.prepare(48000.0, ch);
        lc.setEnabled(true);
        lc.setVolume(0.05);

        std::vector<float> buf(static_cast<size_t>(ch) * 256);
        for (int round = 0; round < 6; ++round) {
            fillPoison(buf, 17u + round + ch);
            eq.process(&buf[0], 256);
            CHECK(clean(buf));
            fillPoison(buf, 91u + round + ch);
            aeq.process(&buf[0], 256);
            CHECK(clean(buf));
            fillPoison(buf, 7u + round + ch);
            lc.process(&buf[0], 256);
            CHECK(clean(buf));
        }
        // After poison, a clean sine must come out clean and non-silent (state recovered).
        ft_test_util::fillSine(buf, 4800, ch, 1000.0, 48000.0, 0.1);
        eq.process(&buf[0], 4800);
        aeq.process(&buf[0], 4800);
        lc.process(&buf[0], 4800);
        CHECK(clean(buf));
        CHECK(ft_test_util::peakAbs(&buf[buf.size() / 2], buf.size() / 2) > 0.01f);
    }
}

TEST(Adv_SoftLimiterPoisonBoundedAndNoNaN) {
    std::vector<float> buf(4096);
    for (unsigned s = 1; s < 20; ++s) {
        fillPoison(buf, s);
        SoftLimiter::process(&buf[0], static_cast<int>(buf.size()));
        CHECK(clean(buf));
        CHECK(ft_test_util::peakAbs(&buf[0], buf.size()) <= 1.0f);
    }
    CHECK_EQ(SoftLimiter::processSample(qnan()), 0.0f);
    CHECK_EQ(SoftLimiter::processSample(pinf()), 1.0f);
    CHECK_EQ(SoftLimiter::processSample(-pinf()), -1.0f);
    CHECK_EQ(SoftLimiter::processSample(kDenorm), kDenorm);
    SoftLimiter::process(nullptr, 100);
    SoftLimiter::process(&buf[0], 0);
    SoftLimiter::process(&buf[0], -5);
}

TEST(Adv_LimiterMonotonicAndBoundedOverFloatRange) {
    // Walk positive floats from 0.9 to FLT_MAX by bit pattern (every 997th float).
    float x = 0.9f;
    uint32_t bits;
    std::memcpy(&bits, &x, 4);
    float prevOut = SoftLimiter::processSample(x);
    bool mono = true, bounded = true, odd = true;
    long n = 0;
    while (true) {
        bits += 997;
        float v;
        std::memcpy(&v, &bits, 4);
        if (!(v <= FLT_MAX)) break;
        const float y = SoftLimiter::processSample(v);
        if (y < prevOut) mono = false;
        if (!(y <= 1.0f && y >= 0.0f)) bounded = false;
        if (SoftLimiter::processSample(-v) != -y) odd = false;
        prevOut = y;
        ++n;
    }
    CHECK(n > 100000);
    CHECK(mono);
    CHECK(bounded);
    CHECK(odd);
}

TEST(Adv_LoudnessEqualizerPoisonAndRecovery) {
    for (int ch = 1; ch <= 8; ++ch) {
        ft::loudness::LoudnessEqualizer le;
        le.prepare(48000.0, ch);
        le.setEnabled(true);
        std::vector<float> buf(static_cast<size_t>(ch) * 480);
        for (int k = 0; k < 40; ++k) {
            fillPoison(buf, 300u + k);
            le.process(&buf[0], 480);
            CHECK(std::isfinite(le.currentGainDb()));
            CHECK(le.currentGainDb() <= 6.0 + 1e-6 && le.currentGainDb() >= -4.0 - 1e-6);
        }
        // Finite outputs once input is finite again.
        for (int k = 0; k < 20; ++k) {
            ft_test_util::fillSine(buf, 480, ch, 440.0, 48000.0, 0.2, 480L * k);
            le.process(&buf[0], 480);
        }
        CHECK(clean(buf));
        CHECK(std::isfinite(le.smoothedLevelDb()));
    }
}

TEST(Adv_LoudnessPartsHugeAndNaN) {
    ft::loudness::KWeightingFilter k;
    k.prepare(48000.0);
    for (int i = 0; i < 100; ++i) k.process(i % 2 ? 1e300 : -1e300);
    k.sanitize();
    CHECK(std::isfinite(k.process(0.1)));
    ft::loudness::LoudnessDetector d;
    d.prepare(48000.0);
    for (int i = 0; i < 48000; ++i) d.push(i % 3 ? std::numeric_limits<double>::infinity() : std::nan(""));
    CHECK(std::isfinite(d.smoothedLevelDb()));
    ft::loudness::GainSmoother s;
    s.update(std::nan(""));
    s.update(std::numeric_limits<double>::infinity());
    CHECK(std::isfinite(s.currentDb()));
}

TEST(Adv_GateAndCrossfadeEdgeInputs) {
    ft::tap::OutputGate gate;
    gate.prepare(48000.0);
    float g[8];
    gate.advance(qnan(), 8, g);  // NaN peak counts as silence
    CHECK(gate.phase() == ft::tap::OutputGate::Phase::Armed);
    gate.advance(pinf(), 8, g);  // Inf counts as signal -> ramps, gains finite and in [0, 1]
    for (int i = 0; i < 8; ++i) CHECK(g[i] >= 0.0f && g[i] <= 1.0f);
    gate.advance(1.0f, 0, nullptr);   // zero length: no write, no crash
    gate.advance(1.0f, -3, nullptr);
    gate.advance(1.0f, 1, g);
    CHECK(g[0] >= 0.0f && g[0] <= 1.0f);
    gate.prepare(-1.0);  // invalid rate falls back
    CHECK(gate.rampSamples() > 0);
    gate.prepare(std::nan(""));
    CHECK(gate.rampSamples() > 0);

    ft::tap::CrossfadeState x;
    x.prepare(48000.0);
    x.begin(ft::tap::CrossfadeState::Direction::FadeOut, std::nan(""));
    CHECK(std::isfinite(x.next()));
    x.begin(ft::tap::CrossfadeState::Direction::FadeIn, std::numeric_limits<double>::infinity());
    CHECK(std::isfinite(x.next()));
    x.begin(ft::tap::CrossfadeState::Direction::FadeOut, -50.0);
    CHECK_EQ(x.next(), 0.0f);
    x.begin(ft::tap::CrossfadeState::Direction::FadeIn, 1e-9);
    CHECK_EQ(x.next(), 1.0f);
}

TEST(Adv_ChainPoisonAllChannelCombos) {
    for (int inCh = 1; inCh <= 8; ++inCh) {
        for (int outCh = 1; outCh <= 8; ++outCh) {
            AppDspChain chain;
            chain.prepare(48000.0, inCh, outCh, 256);
            chain.setAppVolume(1.0f, 4.0f);
            float g[kEQBandCount];
            fillGains(g, 12.0f);
            chain.setEQ(g, true);
            const FT_AutoEQProfile prof = makeProfile(20.0f);
            chain.setAutoEQ(&prof);
            chain.setLoudness(true, true, 0.2);
            std::vector<float> in(static_cast<size_t>(inCh) * 700), out(static_cast<size_t>(outCh) * 700, 123.0f);
            bool ok = true;
            for (int k = 0; k < 4; ++k) {
                fillPoison(in, 1000u + 31u * inCh + outCh + k);
                chain.process(&in[0], &out[0], 700);  // 700 > 256: exercises chunking too
                if (!clean(out) || ft_test_util::peakAbs(&out[0], out.size()) > 1.0f) ok = false;
            }
            CHECK(ok);
            CHECK(std::isfinite(chain.peak()));
            CHECK(chain.peak() >= 0.0f);
            // Recovers on clean input.
            for (int k = 0; k < 10; ++k) {
                for (size_t i = 0; i < in.size(); ++i) in[i] = 0.1f * std::sin(0.05f * static_cast<float>(i));
                chain.process(&in[0], &out[0], 700);
            }
            CHECK(clean(out));
            CHECK(ft_test_util::peakAbs(&out[0], out.size()) > 0.0f);
            CHECK(ft_test_util::peakAbs(&out[0], out.size()) <= 1.0f);
        }
    }
}

TEST(Adv_ChainZeroOneFrameAndNullBuffers) {
    AppDspChain chain;
    chain.prepare(48000.0, 2, 2, 64);
    std::vector<float> in(2, 0.5f), out(2, 9.0f);
    chain.process(&in[0], &out[0], 0);
    CHECK_EQ(out[0], 9.0f);  // untouched
    chain.process(&in[0], &out[0], -1);
    CHECK_EQ(out[0], 9.0f);
    chain.process(&in[0], nullptr, 1);
    chain.process(nullptr, &out[0], 1);  // null input => silence
    CHECK_EQ(out[0], 0.0f);
    CHECK_EQ(out[1], 0.0f);
    // 1-frame buffers for 2 seconds: gate opens, volume settles, output follows input.
    for (int i = 0; i < 96000; ++i) {
        in[0] = 0.25f;
        in[1] = -0.25f;
        chain.process(&in[0], &out[0], 1);
    }
    CHECK_NEAR(out[0], 0.25f, 1e-4);
    CHECK_NEAR(out[1], -0.25f, 1e-4);
    // Processors with 0 / 1 frames and nullptr.
    EQProcessor eq;
    eq.prepare(48000.0, 2);
    float g[kEQBandCount];
    fillGains(g, 6.0f);
    eq.setSettings(g, true);
    eq.process(nullptr, 10);
    eq.process(&out[0], 0);
    eq.process(&out[0], 1);
    CHECK(std::isfinite(out[0]));
    ft::loudness::LoudnessEqualizer le;
    le.prepare(48000.0, 2);
    le.setEnabled(true);
    le.process(nullptr, 5);
    le.process(&out[0], 0);
    le.process(&out[0], 1);
    CHECK(std::isfinite(out[0]));
    // Unprepared processors must be harmless.
    EQProcessor raw;
    raw.setSettings(g, true);
    raw.process(&out[0], 1);
    AppDspChain unprepared;
    unprepared.process(&in[0], &out[0], 1);
    CHECK(std::isfinite(out[0]));
}

TEST(Adv_ChainPrepareClampsChannelCounts) {
    AppDspChain chain;
    chain.prepare(48000.0, 0, -4, 0);
    CHECK_EQ(chain.inputChannels(), 1);
    CHECK_EQ(chain.outputChannels(), 1);
    CHECK(chain.maxFramesPerChunk() > 0);
    chain.prepare(std::nan(""), 99, 99, 16);
    CHECK_EQ(chain.inputChannels(), ft::tap::kMaxChainChannels);
    CHECK(chain.sampleRate() > 0.0);
    std::vector<float> in(32 * 40, 0.1f), out(32 * 40);
    chain.process(&in[0], &out[0], 40);
    CHECK(clean(out));
}

TEST(Adv_ChannelMappingRules1to8) {
    for (int inCh = 1; inCh <= 8; ++inCh) {
        for (int outCh = 1; outCh <= 8; ++outCh) {
            AppDspChain chain;
            chain.prepare(48000.0, inCh, outCh, 512);
            std::vector<float> in(static_cast<size_t>(inCh) * 512), out(static_cast<size_t>(outCh) * 512);
            for (int i = 0; i < 512; ++i)
                for (int c = 0; c < inCh; ++c) in[static_cast<size_t>(i) * inCh + c] = 0.01f * static_cast<float>(c + 1);
            for (int k = 0; k < 20; ++k) chain.process(&in[0], &out[0], 512);  // gate fully open
            const float* last = &out[static_cast<size_t>(511) * outCh];
            bool ok = true;
            for (int c = 0; c < outCh; ++c) {
                float expect;
                if (inCh == outCh) expect = 0.01f * static_cast<float>(c + 1);
                else if (inCh == 2 && outCh > 2) expect = c < 2 ? 0.01f * static_cast<float>(c + 1) : 0.0f;
                else if (inCh == 1 && outCh > 1) expect = c < 2 ? 0.01f : 0.0f;
                else expect = c < inCh ? 0.01f * static_cast<float>(c + 1) : 0.0f;
                if (std::fabs(last[c] - expect) > 1e-6f) ok = false;
            }
            CHECK(ok);
        }
    }
    // Preferred stereo pair on 2 -> 8 and invalid pair fallback.
    AppDspChain chain;
    chain.prepare(48000.0, 2, 8, 512);
    chain.setStereoChannelPreference(4, 5);
    std::vector<float> in(2 * 512), out(8 * 512);
    for (int i = 0; i < 512; ++i) { in[2 * i] = 0.1f; in[2 * i + 1] = 0.2f; }
    for (int k = 0; k < 20; ++k) chain.process(&in[0], &out[0], 512);
    CHECK_NEAR(out[8 * 511 + 4], 0.1f, 1e-6);
    CHECK_NEAR(out[8 * 511 + 5], 0.2f, 1e-6);
    CHECK_EQ(out[8 * 511 + 0], 0.0f);
    chain.setStereoChannelPreference(3, 3);  // invalid -> 0/1
    chain.process(&in[0], &out[0], 512);
    CHECK_NEAR(out[8 * 511 + 0], 0.1f, 1e-6);
    CHECK_NEAR(out[8 * 511 + 1], 0.2f, 1e-6);
    chain.setStereoChannelPreference(-1, 99);
    chain.process(&in[0], &out[0], 512);
    CHECK_NEAR(out[8 * 511 + 1], 0.2f, 1e-6);
}

TEST(Adv_ProcessPathsDoNotAllocate) {
    AppDspChain chain;
    chain.prepare(48000.0, 2, 6, 512);
    chain.setAppVolume(0.8f, 2.0f);
    float g[kEQBandCount];
    fillGains(g, 4.0f);
    chain.setEQ(g, true);
    const FT_AutoEQProfile prof = makeProfile(-3.0f);
    chain.setAutoEQ(&prof);
    chain.setLoudness(true, true, 0.3);
    chain.beginCrossfade(ft::tap::CrossfadeState::Direction::FadeIn, 30.0, true);
    std::vector<float> in(2 * 2000), out(6 * 2000);
    ft_test_util::Noise n(5);
    for (size_t i = 0; i < in.size(); ++i) in[i] = n.next(0.9f);
    in[100] = qnan();  // also exercise the recovery path

    ft::loudness::LoudnessEqualizer le;
    le.prepare(48000.0, 6);
    le.setEnabled(true);
    ft::tap::SpscRingBuffer ring;
    ring.prepare(1 << 14);
    ft::tap::DriftCompensator drift;
    drift.prepare(2, 48000.0, 44100.0, 512, 20.0);
    std::vector<float> dout(2 * 512);

    const long before = g_allocations.load();
    for (int k = 0; k < 20; ++k) {
        chain.process(&in[0], &out[0], 2000);  // includes chunking (2000 > 512)
        le.process(&out[0], 2000);
        SoftLimiter::process(&out[0], static_cast<int>(out.size()));
        ring.write(&in[0], 1024);
        drift.process(ring, &dout[0], 512);
        (void)chain.peak();
    }
    const long after = g_allocations.load();
    CHECK_EQ(after - before, 0L);
    // Sanity: the counter does see control-thread allocations.
    const long c0 = g_allocations.load();
    chain.setEQ(g, true);
    CHECK(g_allocations.load() > c0);
    DeferredDeleter::shared().collect();
}

// Jam Room / recorder / spectrum RT paths (ABI 2): JamDspChain::process with every stage,
// count-in and tuner feed active, SpectrumAnalyzer::push, RtPointerSlot::use, frame-wise
// SPSC ring writes and the AppDspChain post-gain ramp must not touch the heap.
TEST(Adv_JamProcessPathsDoNotAllocate) {
    FT_JamConfig c;
    std::memset(&c, 0, sizeof(c));
    c.inputChannelMode = FT_JAM_INPUT_STEREO;
    c.inputGainDb = 6.0f;
    c.gateEnabled = 1;
    c.gateThresholdDb = -50.0f;
    c.eq.enabled = 1;
    for (int b = 0; b < FT_EQ_BANDS; ++b) c.eq.bandGainsDb[b] = (b % 2 == 0) ? 4.0f : -3.0f;
    c.reverbEnabled = 1;
    c.reverbMix = 0.4f;
    c.reverbRoomSize = 0.7f;
    c.reverbDamping = 0.3f;
    c.monitorEnabled = 1;
    c.monitorLevel = 0.8f;
    c.duckEnabled = 1;
    c.duckDepthDb = 12.0f;
    c.metronomeEnabled = 1;
    c.metronomeBpm = 180.0f;
    c.beatsPerBar = 6;
    c.beatUnit = 8;
    c.accentFirstBeat = 1;
    c.metronomeLevel = 0.6f;
    c.tunerEnabled = 1;
    c.tunerA4Hz = 440.0f;

    ft::jam::JamDspChain jam;
    jam.prepare(48000.0, 2, 480);
    jam.applyConfig(c);  // control thread (the EQ coefficient swap allocates here, not below)
    jam.metronome().requestCountIn(1);

    ft::jam::SpectrumAnalyzer spectrum;
    spectrum.prepare(48000.0);
    spectrum.setEnabled(true);

    ft::tap::SpscRingBuffer sinkRing;
    sinkRing.prepare(1 << 16);
    ft::tap::SpscRingBuffer target;
    target.prepare(1 << 16);
    ft::jam::RtPointerSlot<ft::tap::SpscRingBuffer> slot;
    slot.publish(&target);

    AppDspChain app;
    app.prepare(48000.0, 2, 2, 512);
    app.setAppVolume(0.9f, 1.0f);

    const int frames = 1000;  // > maxFramesPerChunk: exercises chunking in both chains
    std::vector<float> in(2 * frames), monitor(2 * frames), dry(2 * frames), out(2 * frames), drainBuf(1 << 16);
    ft_test_util::Noise n(11);
    for (size_t i = 0; i < in.size(); ++i) in[i] = n.next(0.5f);
    in[37] = qnan();  // NaN-guard path

    const long before = g_allocations.load();
    for (int k = 0; k < 40; ++k) {
        jam.process(&in[0], frames, &monitor[0], &dry[0]);
        (void)jam.countInEndFrame();
        (void)jam.metronome().countingIn();
        spectrum.push(&monitor[0], frames, 2);
        sinkRing.writeFrames(&dry[0], static_cast<size_t>(frames), 2);
        slot.use([&](ft::tap::SpscRingBuffer& r) { r.writeFrames(&monitor[0], static_cast<size_t>(frames), 2); });
        app.setPostGain((k % 2 == 0) ? 0.25f : 1.0f);  // RT-side store, as AppTap::onPacket does
        app.process(&in[0], &out[0], frames);
        // Consumers keep the rings from filling up (other threads in the engine).
        sinkRing.read(&drainBuf[0], drainBuf.size());
        target.read(&drainBuf[0], drainBuf.size());
        jam.tunerRing().read(&drainBuf[0], drainBuf.size());
        (void)jam.inputPeak();
        (void)jam.outputPeak();
        (void)jam.ducker().gain();
    }
    const long after = g_allocations.load();
    CHECK_EQ(after - before, 0L);
    bool finite = true;
    for (size_t i = 0; i < monitor.size(); ++i) finite = finite && std::isfinite(monitor[i]);
    for (size_t i = 0; i < out.size(); ++i) finite = finite && std::isfinite(out[i]);
    CHECK(finite);
    slot.clear();
    DeferredDeleter::shared().collect();
}

TEST(Adv_DeferredDeleteHonours500msGrace) {
    struct Tracked {
        static int& alive() { static int a = 0; return a; }
        Tracked() { ++alive(); }
        ~Tracked() { --alive(); }
    };
    DeferredDeleter d;
    {
        AtomicSettings<Tracked> s(d);
        s.publish(new Tracked());
        const Tracked* first = s.acquire();
        const int64_t t0 = DeferredDeleter::nowMs();
        s.publish(new Tracked());  // first is retired now
        CHECK(s.acquire() != first);
        CHECK_EQ(Tracked::alive(), 2);
        d.collectAt(t0 + 400);
        CHECK_EQ(Tracked::alive(), 2);  // still inside the grace period
        d.collectAt(t0 + 10000);
        CHECK_EQ(Tracked::alive(), 1);
        // Many rapid publishes: nothing is freed early, everything is freed eventually.
        for (int i = 0; i < 200; ++i) s.publish(new Tracked());
        CHECK_EQ(Tracked::alive(), 201);
        d.collectAt(DeferredDeleter::nowMs() + 1000);
        CHECK_EQ(Tracked::alive(), 1);
    }
    CHECK_EQ(Tracked::alive(), 0);
    CHECK_EQ(d.pendingCount(), static_cast<size_t>(0));
}
