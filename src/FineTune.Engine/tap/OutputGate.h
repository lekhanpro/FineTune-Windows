// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
// 3-phase click-free output gate (spec §3 Stage 1, advanceOutputGate):
//   Armed   (0): gain 0 until the buffer peak exceeds the silence threshold (1e-5).
//   Ramping (1): half-cosine fade-in 0.5 * (1 - cos(pi * progress)) over ~18 ms.
//   Open    (2): gain 1; after 500 ms of continuous silence (including synthetic silence
//                fed while muted) the gate re-arms, so an unmute fades in smoothly.
// RT-owned: all methods except prepare() are RT-safe; no internal synchronization.
#pragma once

namespace ft {
namespace tap {

constexpr float kGateSilenceThreshold = 1e-5f;
constexpr double kGateRampMs = 18.0;          // within the 15–20 ms window of the spec
constexpr double kGateSilenceHoldMs = 500.0;

class OutputGate {
public:
    enum class Phase : int { Armed = 0, Ramping = 1, Open = 2 };

    OutputGate();

    /// Prepare-time: computes ramp / hold lengths in samples and re-arms.
    void prepare(double sampleRate);

    /// Re-arm (gain 0, waiting for signal).
    void reset();

    /// Force the open state (e.g. tests or a hard resync).
    void forceOpen();

    /// Advance the gate for one buffer of `frames` frames whose input peak is `bufferPeak`
    /// (pass 0 when muted). Writes one multiplier per frame into gains[0..frames).
    void advance(float bufferPeak, int frames, float* gains);

    Phase phase() const { return phase_; }
    double progress() const { return static_cast<double>(rampPosition_) / static_cast<double>(rampSamples_); }
    int rampSamples() const { return rampSamples_; }
    int silenceHoldSamples() const { return silenceHoldSamples_; }
    int silentSamples() const { return silentSamples_; }

    /// Half-cosine curve 0.5 * (1 - cos(pi * p)), p clamped to [0, 1].
    static float rampGain(double progress);

private:
    Phase phase_;
    int rampPosition_;
    int rampSamples_;
    int silenceHoldSamples_;
    int silentSamples_;
};

}  // namespace tap
}  // namespace ft
