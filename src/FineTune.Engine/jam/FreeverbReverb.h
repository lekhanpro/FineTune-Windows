// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Jam Room "room" reverb (portable).
//
// Schroeder/Moorer reverb after Jezar at Dreampoint's public-domain "Freeverb": 8 parallel
// lowpass-feedback comb filters + 4 series allpass filters per channel, right channel
// offset by a 23-sample stereo spread. Delay lengths are the original 44.1 kHz tunings
// scaled to the running sample rate. Feedback = 0.7 + 0.28 * roomSize < 1 and the damping
// lowpass is a convex combination, so every comb is strictly stable (bounded output).
// Mono or stereo interleaved input; mono input is processed and written back mono (the
// sum of both reverb channels).
// Threading: prepare() on the control thread (allocates); setters from one control thread
// (atomics); process() on the RT thread.
#pragma once
#include <atomic>
#include <vector>

namespace ft {
namespace jam {

class FreeverbReverb {
public:
    static constexpr int kCombCount = 8;
    static constexpr int kAllpassCount = 4;
    static constexpr int kStereoSpread = 23;
    static constexpr float kFixedGain = 0.015f;
    static constexpr float kScaleWet = 3.0f;
    static constexpr float kScaleDamp = 0.4f;
    static constexpr float kScaleRoom = 0.28f;
    static constexpr float kOffsetRoom = 0.7f;
    static constexpr float kAllpassFeedback = 0.5f;

    FreeverbReverb();

    /// Control thread, stream stopped. Allocates the delay lines for `sampleRate`.
    void prepare(double sampleRate);
    /// Clears every delay line (control thread or RT; no allocation).
    void reset();

    void setEnabled(bool enabled) { enabled_.store(enabled, std::memory_order_relaxed); }
    /// 0..1 wet amount (0 = dry only, 1 = fully wet). Clamped; non-finite -> 0.
    void setMix(float mix01);
    /// 0..1 (default 0.5). Clamped.
    void setRoomSize(float room01);
    /// 0..1 (default 0.5). Clamped.
    void setDamping(float damp01);
    /// 0..1 stereo width (default 1).
    void setWidth(float width01);

    bool enabled() const { return enabled_.load(std::memory_order_relaxed); }
    float mix() const { return mix_.load(std::memory_order_relaxed); }
    float roomSize() const { return room_.load(std::memory_order_relaxed); }
    float damping() const { return damp_.load(std::memory_order_relaxed); }
    double sampleRate() const { return sampleRate_; }

    /// RT. In place; channels 1 or 2 (>2: only the first two are processed).
    void process(float* interleaved, int frames, int channels);

    /// Comb feedback for a room size (pure).
    static float feedbackFor(float room01) { return room01 * kScaleRoom + kOffsetRoom; }

private:
    struct Comb {
        std::vector<float> buffer;
        int index = 0;
        float store = 0.0f;
    };
    struct Allpass {
        std::vector<float> buffer;
        int index = 0;
    };

    static float processComb(Comb& c, float input, float feedback, float damp1, float damp2);
    static float processAllpass(Allpass& a, float input);

    double sampleRate_;
    std::atomic<bool> enabled_;
    std::atomic<float> mix_;
    std::atomic<float> room_;
    std::atomic<float> damp_;
    std::atomic<float> width_;

    Comb combL_[kCombCount];
    Comb combR_[kCombCount];
    Allpass allpassL_[kAllpassCount];
    Allpass allpassR_[kAllpassCount];
    bool wasEnabled_;
};

}  // namespace jam
}  // namespace ft
