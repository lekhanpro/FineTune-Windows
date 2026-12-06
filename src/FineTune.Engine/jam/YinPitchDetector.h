// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Jam Room tuner: YIN fundamental-frequency estimator (portable).
//
// de Cheveigné & Kawahara, "YIN, a fundamental frequency estimator for speech and music"
// (JASA 2002): difference function d(tau), cumulative-mean-normalized difference d'(tau),
// absolute threshold (first dip below 0.15, then its local minimum), and sub-sample
// refinement by parabolic interpolation of d(tau) around the chosen lag. The detector
// window W equals the largest lag (one period of minHz), so analysis needs 2*W samples.
// Runs on a non-RT analysis thread (O(W^2) per estimate); detect() itself allocates nothing.
#pragma once
#include <vector>

namespace ft {
namespace jam {

struct PitchEstimate {
    double frequencyHz = 0.0;   // 0 when unvoiced
    double confidence = 0.0;    // 1 - d'(tau) at the chosen lag, clamped to [0, 1]
    bool voiced = false;
};

struct NoteEstimate {
    int midiNote = -1;          // nearest equal-tempered note (A4 = 69); -1 if none
    double cents = 0.0;         // [-50, +50] deviation from midiNote
};

class YinPitchDetector {
public:
    static constexpr double kDefaultThreshold = 0.15;
    static constexpr double kDefaultMinHz = 60.0;
    static constexpr double kDefaultMaxHz = 1500.0;
    static constexpr double kVoicedConfidence = 0.5;  // below: reported unvoiced
    static constexpr double kMinLevel = 1e-4;         // RMS below: silent -> unvoiced

    YinPitchDetector();

    /// Control/analysis thread: sizes buffers for the rate and range.
    void prepare(double sampleRate, double minHz = kDefaultMinHz, double maxHz = kDefaultMaxHz);
    void setThreshold(double t) { threshold_ = t > 0.01 && t < 1.0 ? t : kDefaultThreshold; }

    /// Number of mono samples detect() needs (2 * maxLag).
    int requiredSamples() const { return 2 * maxLag_; }
    double sampleRate() const { return sampleRate_; }

    /// Estimates the pitch of the most recent requiredSamples() samples of `mono`
    /// (`count` >= requiredSamples(); extra leading samples are ignored).
    PitchEstimate detect(const float* mono, int count);

    /// Nearest note / cents for `hz` with the given concert pitch.
    static NoteEstimate toNote(double hz, double a4Hz);
    /// Frequency of a MIDI note for the given concert pitch.
    static double noteFrequency(int midiNote, double a4Hz);

private:
    double sampleRate_;
    double threshold_;
    int minLag_;
    int maxLag_;
    std::vector<double> diff_;
    std::vector<double> cmnd_;
    std::vector<double> frame_;
};

}  // namespace jam
}  // namespace ft
