// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
// Sliding-window RMS detector on K-weighted samples: 400 ms window, updated every 100 ms
// hop. The window is a ring of per-hop energy sums (4 x 100 ms), which is exactly the
// 400 ms sliding mean evaluated at hop boundaries, with no per-sample ring storage.
// The level is smoothed in dB with asymmetric one-pole coefficients
//   alpha = 1 - exp(-hopMs / timeMs), attack 25 ms (rising), release 600 ms (falling).
#pragma once

namespace ft {
namespace loudness {

constexpr double kAnalysisWindowMs = 400.0;
constexpr double kAnalysisHopMs = 100.0;
constexpr double kDetectorAttackMs = 25.0;
constexpr double kDetectorReleaseMs = 600.0;
constexpr int kDetectorMaxBlocks = 16;

class LoudnessDetector {
public:
    LoudnessDetector();

    /// Control thread / prepare-time.
    void prepare(double sampleRate);
    /// RT-safe.
    void reset();

    /// RT-safe. Feed one squared K-weighted sample. Returns true when a hop completed
    /// and windowLevelDb()/smoothedLevelDb() were updated.
    bool push(double squaredSample) {
        accumulator_ += squaredSample;
        if (++samplesInBlock_ < hopSamples_) return false;
        completeHop();
        return true;
    }

    double windowLevelDb() const { return windowLevelDb_; }
    double smoothedLevelDb() const { return smoothedLevelDb_; }
    int hopSamples() const { return hopSamples_; }
    int windowBlocks() const { return blockCount_; }
    double attackAlpha() const { return attackAlpha_; }
    double releaseAlpha() const { return releaseAlpha_; }

private:
    void completeHop();

    double blockEnergy_[kDetectorMaxBlocks];
    int blockCount_;
    int blockIndex_;
    int blocksFilled_;
    int hopSamples_;
    int samplesInBlock_;
    double accumulator_;
    double windowLevelDb_;
    double smoothedLevelDb_;
    double attackAlpha_;
    double releaseAlpha_;
};

}  // namespace loudness
}  // namespace ft
