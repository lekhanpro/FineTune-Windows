// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Jam Room monitoring DSP chain (portable).
//
// Per capture block (always processed as stereo internally):
//   1. channel selection (mono L / mono R / mono sum -> centred, or stereo pair)
//   2. input gain (-24..+24 dB, 10 ms ramp)            -> input peak meter, tuner feed (mono)
//   3. NoiseGate
//   4. EQProcessor (10-band, shared with the per-app chain)
//   5. FreeverbReverb ("room", wet mix 0..100 %)
//      -> NaN/Inf guard (zeroes the block and the filter state)
//      -> `dry` output (what "record input" writes) and the Ducker sidechain
//   6. monitor = monitorEnabled ? dry * monitorLevel (10 ms ramp) : 0
//   7. + Metronome click (sample-accurate, also during count-in)
//   8. SoftLimiter -> output peak meter
// Threading: prepare() control thread, stream stopped (allocates everything); set*() one
// control thread (atomics / EQProcessor's atomic coefficient swap); process() the capture
// RT thread; tunerRing() consumer = one analysis thread; meters any thread.
#pragma once
#include <atomic>
#include <vector>

#include "../dsp/EQProcessor.h"
#include "../include/FineTuneEngine.h"
#include "../tap/SpscRingBuffer.h"
#include "Ducker.h"
#include "FreeverbReverb.h"
#include "Metronome.h"
#include "NoiseGate.h"

namespace ft {
namespace jam {

class JamDspChain {
public:
    static constexpr int kOutChannels = 2;
    static constexpr int kDefaultMaxFrames = 2048;
    static constexpr float kMinGainDb = -24.0f;
    static constexpr float kMaxGainDb = 24.0f;
    static constexpr double kRampMs = 10.0;
    static constexpr double kTunerRingSeconds = 1.0;
    static constexpr float kMeterAlpha = 0.35f;

    JamDspChain();
    JamDspChain(const JamDspChain&) = delete;
    JamDspChain& operator=(const JamDspChain&) = delete;

    /// Control thread, stream stopped. inChannels in [1, 32].
    void prepare(double sampleRate, int inChannels, int maxFramesPerChunk = kDefaultMaxFrames);

    // ---- control thread ----
    void setChannelMode(int mode);                 // FT_JamChannelMode
    void setInputGainDb(float db);
    void setGate(bool enabled, float thresholdDb);
    void setEQ(const FT_EQSettings& eq);
    void setReverb(bool enabled, float mix01, float room01, float damp01);
    void setMonitor(bool enabled, float level01);
    void setDuck(bool enabled, float depthDb);
    void setTunerEnabled(bool enabled) { tunerEnabled_.store(enabled, std::memory_order_relaxed); }
    bool tunerEnabled() const { return tunerEnabled_.load(std::memory_order_relaxed); }
    /// Applies every DSP field of an FT_JamConfig (devices/backing are the session's job).
    void applyConfig(const FT_JamConfig& config);

    Metronome& metronome() { return metronome_; }
    const Metronome& metronome() const { return metronome_; }
    const Ducker& ducker() const { return ducker_; }
    const NoiseGate& gate() const { return gate_; }
    const FreeverbReverb& reverb() const { return reverb_; }

    /// Mono post-gain input for the tuner (consumer: analysis thread).
    tap::SpscRingBuffer& tunerRing() { return tunerRing_; }

    // ---- RT ----
    /// `in`: frames * inChannels. `monitorOut` (required) and `dryOut` (optional): frames * 2.
    void process(const float* in, int frames, float* monitorOut, float* dryOut);
    /// Frame (within the last process() call) where a metronome count-in ended, else -1.
    int countInEndFrame() const { return countInEndFrame_; }

    // ---- meters / introspection (any thread) ----
    float inputPeak() const { return inputPeak_.load(std::memory_order_relaxed); }
    float outputPeak() const { return outputPeak_.load(std::memory_order_relaxed); }
    int nanRecoveryCount() const { return nanRecoveries_.load(std::memory_order_relaxed); }
    double sampleRate() const { return sampleRate_; }
    int inputChannels() const { return inChannels_; }
    int maxFramesPerChunk() const { return maxFrames_; }

private:
    void processChunk(const float* in, int frames, float* monitorOut, float* dryOut);
    void selectChannels(const float* in, int frames);

    double sampleRate_;
    int inChannels_;
    int maxFrames_;
    double rampCoeff_;

    std::atomic<int> channelMode_;
    std::atomic<float> inputGain_;     // linear target
    std::atomic<bool> monitorEnabled_;
    std::atomic<float> monitorLevel_;  // linear target
    std::atomic<bool> tunerEnabled_;
    std::atomic<float> inputPeak_;
    std::atomic<float> outputPeak_;
    std::atomic<int> nanRecoveries_;

    // RT state
    double currentGain_;
    double currentMonitor_;
    float inputMeter_;
    float outputMeter_;
    int countInEndFrame_;
    std::vector<float> work_;
    NoiseGate gate_;
    dsp::EQProcessor eq_;
    FreeverbReverb reverb_;
    Ducker ducker_;
    Metronome metronome_;
    tap::SpscRingBuffer tunerRing_;
};

}  // namespace jam
}  // namespace ft
