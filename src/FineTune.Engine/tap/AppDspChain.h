// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
//
// Per-app real-time DSP chain — the single entry point the WASAPI tap code calls.
// Stages run in this exact order (spec §3):
//   1. Output gate + crossfade + volume ramp + channel mapping (inCh -> outCh)
//   2. EQProcessor            (10-band graphic EQ)
//   3. AutoEQProcessor        (per-device parametric correction)
//   4. LoudnessEqualizer      (wideband leveler)
//   5. LoudnessCompensator    (ISO 226:2023 spectral compensation)
//      -> NaN/Inf guard: zero all filter state and the buffer
//   6. SoftLimiter
// Threading:
//   * prepare() — control thread, stream stopped. Preallocates every buffer.
//   * set*/beginCrossfade() — one control thread (serialized by the caller); they publish
//     through atomics / atomic pointer swaps only.
//   * process()/peak() — RT thread: no allocation, locks, logging or COM.
#pragma once
#include <atomic>
#include <vector>

#include "../dsp/AutoEQProcessor.h"
#include "../dsp/EQProcessor.h"
#include "../include/FineTuneEngine.h"
#include "../loudness/LoudnessCompensator.h"
#include "../loudness/LoudnessEqualizer.h"
#include "CrossfadeState.h"
#include "OutputGate.h"

namespace ft {
namespace tap {

constexpr int kDefaultMaxFramesPerChunk = 4096;
constexpr double kVuPeakAlpha = 0.35;
constexpr double kVolumeRampMs = 10.0;  // one-pole time constant of the per-sample volume ramp
constexpr int kMaxChainChannels = 32;

/// Stage ids reported to the optional stage observer.
enum class DspStage : int {
    GainAndMapping = 1,
    GraphicEQ = 2,
    AutoEQ = 3,
    LoudnessEqualizer = 4,
    LoudnessCompensator = 5,
    SoftLimiter = 6
};

/// Diagnostics hook invoked on the RT thread after every stage. Must itself be RT-safe.
typedef void (*DspStageObserver)(int stage, const float* buffer, int frames, int channels, void* user);

class AppDspChain {
public:
    AppDspChain();

    AppDspChain(const AppDspChain&) = delete;
    AppDspChain& operator=(const AppDspChain&) = delete;

    /// Control thread, stream stopped. inCh/outCh in [1, 32]. `maxFramesPerChunk` sizes
    /// the scratch buffers; larger process() calls are split into chunks internally.
    void prepare(double sampleRate, int inChannels, int outChannels,
                 int maxFramesPerChunk = kDefaultMaxFramesPerChunk);

    // ---- control thread ----
    /// Raw linear app gain (already slider^2 * boost).
    void setTargetVolume(float linear);
    /// Convenience: gain = min(slider,1)^2 * boost (boost in {1,2,3,4}). Also feeds the
    /// loudness compensator's v = deviceVolume * appSliderGain.
    void setAppVolume(float slider01, float boost);
    void setMuted(bool muted);
    /// Software-tier device gain (device slider^2). Applied ONLY in single routing mode.
    /// Pass 1 for hardware/DDC tier devices.
    void setDeviceSoftwareGain(float linear);
    /// FT_ROUTE_SINGLE or FT_ROUTE_MULTI.
    void setRoutingMode(int routingMode);
    void setEQ(const float gainsDb[dsp::kEQBandCount], bool enabled);
    void setEQ(const FT_EQSettings& settings);
    void setAutoEQ(const FT_AutoEQProfile* profile);
    /// Loudness compensation (stage 5) / equalization (stage 4) toggles and the device
    /// volume scalar (0..1) used for the phon mapping.
    void setLoudness(bool compensation, bool equalization, double deviceVolume);
    /// Preferred stereo pair for 2->N (and 1->N) mapping; invalid pairs fall back to 0/1.
    void setStereoChannelPreference(int left, int right);
    /// Request a crossfade; picked up at the start of the next buffer. `restart` starts
    /// the envelope from its beginning instead of the current multiplier.
    void beginCrossfade(CrossfadeState::Direction direction, double durationMs = kDefaultCrossfadeMs,
                        bool restart = false);
    void setStageObserver(DspStageObserver observer, void* user);
    /// Post-DSP multiplier applied after stage 6 (sleep-timer fade, Jam Room backing level
    /// and ducking), 0..1, ramped like the volume. A single atomic store: callable from any
    /// one thread at a time, including the RT thread that runs process().
    void setPostGain(float linear);
    float postGain() const { return postGain_.load(std::memory_order_relaxed); }

    // ---- RT thread ----
    /// `in`: frames * inChannels, `out`: frames * outChannels. In-place (in == out) is
    /// allowed only when inChannels == outChannels.
    void process(const float* in, float* out, int frames);

    /// Smoothed VU peak (alpha 0.35 per buffer) of the input. Any thread.
    float peak() const { return peak_.load(std::memory_order_relaxed); }

    // ---- introspection ----
    double sampleRate() const { return sampleRate_; }
    int inputChannels() const { return inChannels_; }
    int outputChannels() const { return outChannels_; }
    int maxFramesPerChunk() const { return maxFrames_; }
    float currentVolume() const { return static_cast<float>(currentVolume_); }
    float effectiveTargetVolume() const;
    OutputGate::Phase gatePhase() const { return gate_.phase(); }
    const CrossfadeState& crossfade() const { return crossfade_; }
    int stereoLeft() const { return stereoLeft_.load(std::memory_order_relaxed); }
    int stereoRight() const { return stereoRight_.load(std::memory_order_relaxed); }
    int nanRecoveryCount() const { return nanRecoveries_.load(std::memory_order_relaxed); }
    const dsp::EQProcessor& eq() const { return eq_; }
    const dsp::AutoEQProcessor& autoEQ() const { return autoEq_; }
    const loudness::LoudnessEqualizer& loudnessEqualizer() const { return loudnessEq_; }
    const loudness::LoudnessCompensator& loudnessCompensator() const { return loudnessComp_; }

private:
    void processChunk(const float* in, float* out, int frames);
    void stage1(const float* in, float* out, int frames, float inputPeak);
    void notify(DspStage stage, const float* buffer, int frames);
    void updateCompensatorVolume();

    double sampleRate_;
    int inChannels_;
    int outChannels_;
    int maxFrames_;

    // Control-plane state (atomics read by RT).
    std::atomic<float> targetVolume_;
    std::atomic<float> deviceSoftwareGain_;
    std::atomic<int> routingMode_;
    std::atomic<bool> muted_;
    std::atomic<int> stereoLeft_;
    std::atomic<int> stereoRight_;
    std::atomic<int> pendingCrossfade_;     // -1 none, else Direction (+8 when restart)
    std::atomic<float> pendingCrossfadeMs_;
    std::atomic<DspStageObserver> observer_;
    std::atomic<void*> observerUser_;
    std::atomic<float> peak_;
    std::atomic<int> nanRecoveries_;

    // Control-thread-only bookkeeping.
    double appSliderGain_;
    double deviceVolume_;

    // RT-owned state.
    double currentVolume_;
    double rampCoefficient_;
    OutputGate gate_;
    CrossfadeState crossfade_;
    std::vector<float> gateGains_;
    dsp::EQProcessor eq_;
    dsp::AutoEQProcessor autoEq_;
    loudness::LoudnessEqualizer loudnessEq_;
    loudness::LoudnessCompensator loudnessComp_;
    std::atomic<float> postGain_;
    double currentPostGain_;  // RT
};

}  // namespace tap
}  // namespace ft
