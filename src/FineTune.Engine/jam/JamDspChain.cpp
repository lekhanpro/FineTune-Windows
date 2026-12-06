// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0.
#include "JamDspChain.h"

#include <cmath>
#include <cstddef>
#include <cstring>

#include "../dsp/MathConstants.h"
#include "../dsp/SoftLimiter.h"

namespace ft {
namespace jam {

namespace {
float finiteOr(float v, float fallback) { return std::isfinite(v) ? v : fallback; }
}  // namespace

JamDspChain::JamDspChain()
    : sampleRate_(48000.0),
      inChannels_(2),
      maxFrames_(kDefaultMaxFrames),
      rampCoeff_(0.0),
      channelMode_(FT_JAM_INPUT_MONO_LEFT),
      inputGain_(1.0f),
      monitorEnabled_(true),
      monitorLevel_(1.0f),
      tunerEnabled_(false),
      inputPeak_(0.0f),
      outputPeak_(0.0f),
      nanRecoveries_(0),
      currentGain_(1.0),
      currentMonitor_(1.0),
      inputMeter_(0.0f),
      outputMeter_(0.0f),
      countInEndFrame_(-1) {
    prepare(48000.0, 2, kDefaultMaxFrames);
}

void JamDspChain::prepare(double sampleRate, int inChannels, int maxFramesPerChunk) {
    sampleRate_ = sampleRate > 0.0 ? sampleRate : 48000.0;
    inChannels_ = dsp::clampValue(inChannels, 1, 32);
    maxFrames_ = maxFramesPerChunk > 0 ? maxFramesPerChunk : kDefaultMaxFrames;
    rampCoeff_ = std::exp(-1.0 / (kRampMs * 0.001 * sampleRate_));
    work_.assign(static_cast<size_t>(maxFrames_) * kOutChannels, 0.0f);
    gate_.prepare(sampleRate_);
    eq_.prepare(sampleRate_, kOutChannels);
    reverb_.prepare(sampleRate_);
    ducker_.prepare(sampleRate_);
    metronome_.prepare(sampleRate_);
    tunerRing_.prepare(static_cast<size_t>(std::ceil(sampleRate_ * kTunerRingSeconds)));
    currentGain_ = inputGain_.load(std::memory_order_relaxed);
    currentMonitor_ = monitorEnabled_.load(std::memory_order_relaxed) ? monitorLevel_.load(std::memory_order_relaxed) : 0.0;
    inputMeter_ = outputMeter_ = 0.0f;
    inputPeak_.store(0.0f, std::memory_order_relaxed);
    outputPeak_.store(0.0f, std::memory_order_relaxed);
    countInEndFrame_ = -1;
}

void JamDspChain::setChannelMode(int mode) {
    channelMode_.store(mode >= FT_JAM_INPUT_MONO_LEFT && mode <= FT_JAM_INPUT_MONO_SUM ? mode : FT_JAM_INPUT_MONO_LEFT,
                       std::memory_order_relaxed);
}

void JamDspChain::setInputGainDb(float db) {
    db = dsp::clampValue(finiteOr(db, 0.0f), kMinGainDb, kMaxGainDb);
    inputGain_.store(static_cast<float>(dsp::dbToLinear(db)), std::memory_order_relaxed);
}

void JamDspChain::setGate(bool enabled, float thresholdDb) {
    gate_.setThresholdDb(thresholdDb);
    gate_.setEnabled(enabled);
}

void JamDspChain::setEQ(const FT_EQSettings& eq) { eq_.setSettings(eq.bandGainsDb, eq.enabled != 0); }

void JamDspChain::setReverb(bool enabled, float mix01, float room01, float damp01) {
    reverb_.setMix(mix01);
    reverb_.setRoomSize(room01);
    reverb_.setDamping(damp01);
    reverb_.setEnabled(enabled);
}

void JamDspChain::setMonitor(bool enabled, float level01) {
    monitorLevel_.store(dsp::clampValue(finiteOr(level01, 0.0f), 0.0f, 1.0f), std::memory_order_relaxed);
    monitorEnabled_.store(enabled, std::memory_order_relaxed);
}

void JamDspChain::setDuck(bool enabled, float depthDb) {
    ducker_.setDepthDb(depthDb);
    ducker_.setEnabled(enabled);
}

void JamDspChain::applyConfig(const FT_JamConfig& c) {
    setChannelMode(c.inputChannelMode);
    setInputGainDb(c.inputGainDb);
    setGate(c.gateEnabled != 0, c.gateThresholdDb);
    setEQ(c.eq);
    setReverb(c.reverbEnabled != 0, c.reverbMix, c.reverbRoomSize, c.reverbDamping);
    setMonitor(c.monitorEnabled != 0, c.monitorLevel);
    setDuck(c.duckEnabled != 0, c.duckDepthDb);
    metronome_.setTempo(c.metronomeBpm);
    metronome_.setTimeSignature(c.beatsPerBar, c.beatUnit);
    metronome_.setAccentFirstBeat(c.accentFirstBeat != 0);
    metronome_.setLevel(c.metronomeLevel);
    metronome_.setEnabled(c.metronomeEnabled != 0);
    setTunerEnabled(c.tunerEnabled != 0);
}

void JamDspChain::selectChannels(const float* in, int frames) {
    const int mode = channelMode_.load(std::memory_order_relaxed);
    const int ch = inChannels_;
    const int right = ch >= 2 ? 1 : 0;
    float* w = work_.data();
    for (int f = 0; f < frames; ++f) {
        const float* frame = in + static_cast<size_t>(f) * ch;
        float l, r;
        switch (mode) {
            case FT_JAM_INPUT_MONO_RIGHT: l = r = frame[right]; break;
            case FT_JAM_INPUT_MONO_SUM: l = r = 0.5f * (frame[0] + frame[right]); break;
            case FT_JAM_INPUT_STEREO:
                l = frame[0];
                r = frame[right];
                break;
            default: l = r = frame[0]; break;
        }
        w[2 * f] = l;
        w[2 * f + 1] = r;
    }
}

void JamDspChain::process(const float* in, int frames, float* monitorOut, float* dryOut) {
    countInEndFrame_ = -1;
    if (in == nullptr || monitorOut == nullptr || frames <= 0) return;
    int offset = 0;
    while (offset < frames) {
        const int n = frames - offset < maxFrames_ ? frames - offset : maxFrames_;
        processChunk(in + static_cast<size_t>(offset) * inChannels_, n, monitorOut + static_cast<size_t>(offset) * kOutChannels,
                     dryOut != nullptr ? dryOut + static_cast<size_t>(offset) * kOutChannels : nullptr);
        if (countInEndFrame_ < 0 && metronome_.countInEndFrame() >= 0) countInEndFrame_ = offset + metronome_.countInEndFrame();
        offset += n;
    }
}

void JamDspChain::processChunk(const float* in, int frames, float* monitorOut, float* dryOut) {
    const size_t samples = static_cast<size_t>(frames) * kOutChannels;
    float* w = work_.data();
    selectChannels(in, frames);

    // 2. input gain (ramped) + meter + tuner feed
    const double gainTarget = inputGain_.load(std::memory_order_relaxed);
    float blockPeak = 0.0f;
    const bool tuner = tunerEnabled_.load(std::memory_order_relaxed);
    float mono[256];
    int monoCount = 0;
    for (int f = 0; f < frames; ++f) {
        currentGain_ = gainTarget + (currentGain_ - gainTarget) * rampCoeff_;
        const float g = static_cast<float>(currentGain_);
        float& l = w[2 * f];
        float& r = w[2 * f + 1];
        l *= g;
        r *= g;
        const float a = std::fabs(l) > std::fabs(r) ? std::fabs(l) : std::fabs(r);
        if (a > blockPeak && dsp::isFiniteSample(a)) blockPeak = a;
        if (tuner) {
            const float m = 0.5f * (l + r);
            mono[monoCount++] = dsp::isFiniteSample(m) ? m : 0.0f;
            if (monoCount == 256) {
                tunerRing_.write(mono, 256);
                monoCount = 0;
            }
        }
    }
    if (tuner && monoCount > 0) tunerRing_.write(mono, static_cast<size_t>(monoCount));
    inputMeter_ += kMeterAlpha * ((blockPeak > 1.0f ? 1.0f : blockPeak) - inputMeter_);
    inputPeak_.store(inputMeter_, std::memory_order_relaxed);

    // 3..5. gate, EQ, reverb
    gate_.process(w, frames, kOutChannels);
    eq_.process(w, frames);
    reverb_.process(w, frames, kOutChannels);

    // NaN / Inf guard.
    bool finite = true;
    for (size_t i = 0; i < samples; ++i) {
        if (!dsp::isFiniteSample(w[i])) {
            finite = false;
            break;
        }
    }
    if (!finite) {
        std::memset(w, 0, samples * sizeof(float));
        eq_.resetState();
        reverb_.reset();
        nanRecoveries_.fetch_add(1, std::memory_order_relaxed);
    }
    if (dryOut != nullptr) std::memcpy(dryOut, w, samples * sizeof(float));
    ducker_.processSidechain(w, frames, kOutChannels);

    // 6. monitor level (ramped; disabled monitor ramps to silence)
    const double monitorTarget =
        monitorEnabled_.load(std::memory_order_relaxed) ? monitorLevel_.load(std::memory_order_relaxed) : 0.0;
    for (int f = 0; f < frames; ++f) {
        currentMonitor_ = monitorTarget + (currentMonitor_ - monitorTarget) * rampCoeff_;
        const float g = static_cast<float>(currentMonitor_);
        monitorOut[2 * f] = w[2 * f] * g;
        monitorOut[2 * f + 1] = w[2 * f + 1] * g;
    }
    // 7. metronome, 8. limiter + meter
    metronome_.process(monitorOut, frames, kOutChannels);
    dsp::SoftLimiter::process(monitorOut, static_cast<int>(samples));
    float outPeak = 0.0f;
    for (size_t i = 0; i < samples; ++i) {
        const float a = std::fabs(monitorOut[i]);
        if (a > outPeak) outPeak = a;
    }
    outputMeter_ += kMeterAlpha * ((outPeak > 1.0f ? 1.0f : outPeak) - outputMeter_);
    outputPeak_.store(outputMeter_, std::memory_order_relaxed);
}

}  // namespace jam
}  // namespace ft
