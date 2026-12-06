// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Jam Room sidechain ducker (portable).
//
// "Duck backing while I play": the sidechain (processed jam input) drives a peak detector
// (instant attack, 10 ms release). While the detector is above the threshold the ducking
// gain moves linearly in dB towards -depth, reaching it exactly kAttackMs (50 ms) after the
// onset; when the sidechain falls silent it returns linearly to 0 dB over kReleaseMs
// (400 ms) for a full-depth recovery. The resulting gain is published atomically so the
// threads that render the backing track (tap RT threads, loopback capture) can apply it.
// Threading: prepare() control thread; setters one control thread (atomics);
// processSidechain() on one RT thread; gain()/gainDb() any thread.
#pragma once
#include <atomic>

namespace ft {
namespace jam {

class Ducker {
public:
    static constexpr double kAttackMs = 50.0;
    static constexpr double kReleaseMs = 400.0;
    static constexpr double kDetectorReleaseMs = 10.0;
    static constexpr float kMaxDepthDb = 18.0f;
    static constexpr float kDefaultThresholdDb = -40.0f;

    Ducker();

    void prepare(double sampleRate);
    void reset();

    void setEnabled(bool enabled) { enabled_.store(enabled, std::memory_order_relaxed); }
    /// Attenuation in dB, clamped to [0, 18].
    void setDepthDb(float depthDb);
    /// Sidechain threshold (dBFS), clamped to [-80, 0].
    void setThresholdDb(float db);

    bool enabled() const { return enabled_.load(std::memory_order_relaxed); }
    float depthDb() const { return depthDb_.load(std::memory_order_relaxed); }

    /// RT: advances the detector and the gain over `frames` sidechain frames. When
    /// `gainsOut` is non-null it receives the linear gain per frame. Returns the final gain.
    float processSidechain(const float* interleaved, int frames, int channels, float* gainsOut = nullptr);

    /// Current ducking gain (linear, 0 < g <= 1) / in dB (<= 0). Any thread.
    float gain() const { return gainOut_.load(std::memory_order_relaxed); }
    float gainDb() const { return gainDbOut_.load(std::memory_order_relaxed); }

private:
    double sampleRate_;
    double detectorCoeff_;
    std::atomic<bool> enabled_;
    std::atomic<float> depthDb_;
    std::atomic<float> thresholdDb_;
    std::atomic<float> gainOut_;
    std::atomic<float> gainDbOut_;

    double envelope_;
    double currentDb_;
};

}  // namespace jam
}  // namespace ft
