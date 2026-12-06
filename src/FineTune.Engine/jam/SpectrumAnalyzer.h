// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Live spectrum analyser (portable).
//
// RT side: push() down-mixes to mono and copies into a lock-free SPSC ring — nothing else
// (and nothing at all while disabled). Analysis side (one non-RT thread at a time; the
// caller serializes): compute() drains the ring into a history window, applies a Hann
// window, runs an in-place iterative radix-2 FFT and folds the magnitude spectrum into
// log-spaced bands between 20 Hz and min(20 kHz, Nyquist). Each band is the peak bin
// magnitude in dBFS (a full-scale sine reads 0 dB) mapped linearly from [-90, 0] to [0, 1];
// bands narrower than one FFT bin read the interpolated magnitude at their centre.
#pragma once
#include <atomic>
#include <vector>

#include "../tap/SpscRingBuffer.h"

namespace ft {
namespace jam {

class SpectrumAnalyzer {
public:
    static constexpr double kMinHz = 20.0;
    static constexpr double kMaxHz = 20000.0;
    static constexpr double kFloorDb = -90.0;
    static constexpr int kMaxBins = 256;
    static constexpr int kChunk = 256;

    SpectrumAnalyzer();

    /// Control thread, producer and consumer idle. fftSize = 0 picks 2048 (<= 48 kHz),
    /// 4096 (<= 96 kHz) or 8192; otherwise rounded up to a power of two in [64, 32768].
    void prepare(double sampleRate, int fftSize = 0);

    void setEnabled(bool enabled) { enabled_.store(enabled, std::memory_order_relaxed); }
    bool enabled() const { return enabled_.load(std::memory_order_relaxed); }

    /// RT producer.
    void push(const float* interleaved, int frames, int channels);

    /// Analysis thread. Writes binCount (1..kMaxBins) values. Returns true when new audio
    /// arrived since the previous call. `discardStale` drops everything queued before the
    /// call (use after a long pause between calls) before reading fresh data.
    bool compute(float* bins, int binCount, bool discardStale = false);

    int fftSize() const { return fftSize_; }
    double sampleRate() const { return sampleRate_; }

    // ---- pure helpers (unit tested) ----
    /// In-place iterative radix-2 complex FFT; n must be a power of two.
    static void fft(float* re, float* im, int n);
    /// Lower edge of band `index` of `binCount` bands spanning [minHz, maxHz] (log spaced);
    /// index == binCount gives the upper edge.
    static double bandEdge(int index, int binCount, double minHz, double maxHz);
    static float dbToUnit(double db);

private:
    double sampleRate_;
    int fftSize_;
    std::atomic<bool> enabled_;
    tap::SpscRingBuffer ring_;
    std::vector<float> history_;    // circular, fftSize_
    int historyPos_;
    std::vector<float> window_;
    std::vector<float> re_;
    std::vector<float> im_;
    std::vector<float> magnitude_;  // fftSize_/2 + 1
    std::vector<float> drain_;
};

}  // namespace jam
}  // namespace ft
