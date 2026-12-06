// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Jam Room input noise gate (portable).
//
// Peak detector (instant attack, 10 ms release) -> open/close decision with 6 dB hysteresis
// and a 50 ms hold -> gain smoothed with a 1 ms attack and 100 ms release towards 1 (open)
// or the floor (closed, -80 dB). All channels share one gain (linked stereo).
// Threading: prepare() on the control thread (stream stopped); setters from one control
// thread (atomics); process() on the RT thread (no allocation, locks or I/O).
#pragma once
#include <atomic>

namespace ft {
namespace jam {

class NoiseGate {
public:
    static constexpr double kDetectorReleaseMs = 10.0;
    static constexpr double kAttackMs = 1.0;
    static constexpr double kHoldMs = 50.0;
    static constexpr double kReleaseMs = 100.0;
    static constexpr double kHysteresisDb = 6.0;
    static constexpr double kFloorDb = -80.0;
    static constexpr float kMinThresholdDb = -80.0f;
    static constexpr float kMaxThresholdDb = 0.0f;

    NoiseGate();

    void prepare(double sampleRate);
    /// Clears detector / gain state (gate starts closed when enabled).
    void reset();

    void setEnabled(bool enabled) { enabled_.store(enabled, std::memory_order_relaxed); }
    /// Clamped to [-80, 0] dBFS; non-finite -> -60.
    void setThresholdDb(float db);

    bool enabled() const { return enabled_.load(std::memory_order_relaxed); }
    float thresholdDb() const { return thresholdDb_.load(std::memory_order_relaxed); }

    /// RT. In place on interleaved frames.
    void process(float* interleaved, int frames, int channels);

    /// Current smoothed gain (linear). Any thread (relaxed).
    float currentGain() const { return gainOut_.load(std::memory_order_relaxed); }
    bool isOpen() const { return openOut_.load(std::memory_order_relaxed); }

private:
    double sampleRate_;
    double detectorCoeff_;
    double attackCoeff_;
    double releaseCoeff_;
    int holdSamples_;
    double floorGain_;

    std::atomic<bool> enabled_;
    std::atomic<float> thresholdDb_;
    std::atomic<float> gainOut_;
    std::atomic<bool> openOut_;

    // RT state
    double envelope_;
    double gain_;
    int holdCounter_;
    bool open_;
};

}  // namespace jam
}  // namespace ft
