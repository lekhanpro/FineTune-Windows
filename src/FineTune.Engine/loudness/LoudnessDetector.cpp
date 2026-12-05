// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
#include "LoudnessDetector.h"

#include <cmath>

#include "../dsp/MathConstants.h"

namespace ft {
namespace loudness {

LoudnessDetector::LoudnessDetector()
    : blockCount_(4), blockIndex_(0), blocksFilled_(0), hopSamples_(4800), samplesInBlock_(0),
      accumulator_(0.0), windowLevelDb_(dsp::kMinusInfinityDb), smoothedLevelDb_(dsp::kMinusInfinityDb),
      attackAlpha_(dsp::smoothingAlpha(kAnalysisHopMs, kDetectorAttackMs)),
      releaseAlpha_(dsp::smoothingAlpha(kAnalysisHopMs, kDetectorReleaseMs)) {
    for (int i = 0; i < kDetectorMaxBlocks; ++i) blockEnergy_[i] = 0.0;
}

void LoudnessDetector::prepare(double sampleRate) {
    if (!(sampleRate > 0.0)) sampleRate = 48000.0;
    hopSamples_ = static_cast<int>(std::floor(sampleRate * kAnalysisHopMs / 1000.0 + 0.5));
    if (hopSamples_ < 1) hopSamples_ = 1;
    blockCount_ = static_cast<int>(std::floor(kAnalysisWindowMs / kAnalysisHopMs + 0.5));
    if (blockCount_ < 1) blockCount_ = 1;
    if (blockCount_ > kDetectorMaxBlocks) blockCount_ = kDetectorMaxBlocks;
    attackAlpha_ = dsp::smoothingAlpha(kAnalysisHopMs, kDetectorAttackMs);
    releaseAlpha_ = dsp::smoothingAlpha(kAnalysisHopMs, kDetectorReleaseMs);
    reset();
}

void LoudnessDetector::reset() {
    for (int i = 0; i < kDetectorMaxBlocks; ++i) blockEnergy_[i] = 0.0;
    blockIndex_ = 0;
    blocksFilled_ = 0;
    samplesInBlock_ = 0;
    accumulator_ = 0.0;
    windowLevelDb_ = dsp::kMinusInfinityDb;
    smoothedLevelDb_ = dsp::kMinusInfinityDb;
}

void LoudnessDetector::completeHop() {
    double energy = accumulator_;
    if (!std::isfinite(energy) || energy < 0.0) energy = 0.0;
    blockEnergy_[blockIndex_] = energy;
    blockIndex_ = (blockIndex_ + 1) % blockCount_;
    if (blocksFilled_ < blockCount_) ++blocksFilled_;
    accumulator_ = 0.0;
    samplesInBlock_ = 0;

    double sum = 0.0;
    for (int i = 0; i < blockCount_; ++i) sum += blockEnergy_[i];
    const double meanSquare = sum / (static_cast<double>(blocksFilled_) * hopSamples_);
    windowLevelDb_ = dsp::powerToDb(meanSquare);

    const double alpha = windowLevelDb_ > smoothedLevelDb_ ? attackAlpha_ : releaseAlpha_;
    smoothedLevelDb_ += alpha * (windowLevelDb_ - smoothedLevelDb_);
}

}  // namespace loudness
}  // namespace ft
