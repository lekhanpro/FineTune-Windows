// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
//
// Multi-channel cascade of Direct Form I biquads (double-precision state) operating in
// place on interleaved float buffers. DF-I is used (not TDF-II) because its state is the
// plain input/output history, which remains valid when coefficients are swapped while
// audio runs; TDF-II state is coefficient-dependent and swapping produced clicks.
//   * prepare() (control thread, stream stopped) allocates and zeroes the delay lines.
//   * setCascade()/setBypass() (control thread) publish an immutable coefficient snapshot
//     through an atomic pointer swap; the previous snapshot is freed after 500 ms.
//     Delay lines are NOT reset on coefficient changes (click-free slider drags); while
//     bypassed the last input frames are remembered so re-activation is click-free too.
//   * process() (RT thread) performs no allocation, locking or logging. If any output
//     sample is NaN/Inf, the delay lines and the whole buffer are zeroed (NaN recovery).
#pragma once
#include <atomic>
#include <vector>

#include "BiquadCoeffs.h"
#include "DeferredDeleter.h"

namespace ft {
namespace dsp {

/// Immutable coefficient snapshot.
struct BiquadCascade {
    static constexpr int kMaxSections = 16;

    int sectionCount;   // number of valid entries in sections[]
    double preGain;     // linear gain applied before the first section (AutoEQ preamp)
    bool bypass;        // true => process() leaves the buffer untouched
    BiquadCoeffs sections[kMaxSections];

    BiquadCascade() : sectionCount(0), preGain(1.0), bypass(true) {
        for (int i = 0; i < kMaxSections; ++i) sections[i] = BiquadCoeffs::unity();
    }
};

class BiquadProcessor {
public:
    BiquadProcessor();

    BiquadProcessor(const BiquadProcessor&) = delete;
    BiquadProcessor& operator=(const BiquadProcessor&) = delete;

    /// Control thread, while no RT thread runs process(). Allocates channels x 16 x 4
    /// delay elements and zeroes them.
    void prepare(int channels);

    /// Control thread. Copies the cascade (sections beyond kMaxSections are ignored) and
    /// publishes it atomically. Slot positions are preserved: slot i always owns delay
    /// line i; unity slots are skipped by process() and their state is held at zero.
    void setCascade(const BiquadCascade& cascade);

    /// Control thread. Publishes a bypass snapshot.
    void setBypass();

    /// RT thread. In-place processing of `frames` interleaved frames with the channel
    /// count given to prepare(). Returns false if a NaN/Inf recovery happened.
    bool process(float* interleaved, int frames);

    /// Zero the delay lines. RT-safe (no allocation); must not run concurrently with
    /// process() on another thread.
    void resetState();

    int channels() const { return channels_; }
    bool isBypassed() const;
    /// Latest published snapshot (may be nullptr before the first publish).
    const BiquadCascade* currentCascade() const { return settings_.acquire(); }
    /// Number of NaN/Inf recoveries performed since prepare().
    int nanRecoveryCount() const { return nanRecoveries_.load(std::memory_order_relaxed); }

private:
    AtomicSettings<BiquadCascade> settings_;
    std::vector<double> state_;  // [channel][section][4] = x1, x2, y1, y2 (DF-I)
    int channels_;
    bool wasBypassed_;           // RT-owned
    std::atomic<int> nanRecoveries_;
};

}  // namespace dsp
}  // namespace ft
