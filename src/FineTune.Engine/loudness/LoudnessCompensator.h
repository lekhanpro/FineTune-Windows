// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
// Stage 5: ISO 226:2023 loudness compensation.
//   phon(v) = 20 + 60 * sqrt(clamp(v, 0, 1)),  v = deviceVolume * appSliderGain
//   target(f) = ISO 226 dG(f, phon, 80 phon), log-interpolated onto 96 log-spaced points
//   (20 Hz .. 20 kHz) and least-squares fitted (3 Gauss-Newton iterations, each solved by
//   Gauss-Jordan elimination) onto a fixed 4-section cascade:
//     80 Hz low shelf Q 0.707 | 180 Hz peaking Q 0.7 | 3200 Hz peaking Q 0.7 | 10 kHz high shelf Q 0.85
// Re-fit is skipped while active when |phon - currentPhon| < 1; bypass when all fitted
// gains are below 0.1 dB.
#pragma once
#include <atomic>

#include "../dsp/BiquadProcessor.h"

namespace ft {
namespace loudness {

constexpr double kLoudnessReferencePhon = 80.0;
constexpr double kLoudnessMinPhon = 20.0;
constexpr double kLoudnessPhonSkipThreshold = 1.0;
constexpr double kLoudnessBypassGainDb = 0.1;
constexpr int kLoudnessFitPointCount = 96;
constexpr int kLoudnessFitIterations = 3;
constexpr int kLoudnessSectionCount = 4;
constexpr double kLoudnessMaxSectionGainDb = 30.0;
constexpr double kLoudnessFitMinFrequency = 20.0;
constexpr double kLoudnessFitMaxFrequency = 20000.0;

enum class CompensationSectionType : int { LowShelf = 0, Peaking = 1, HighShelf = 2 };

struct CompensationSection {
    CompensationSectionType type;
    double frequency;
    double q;
};

constexpr CompensationSection kLoudnessSections[kLoudnessSectionCount] = {
    {CompensationSectionType::LowShelf, 80.0, 0.707},
    {CompensationSectionType::Peaking, 180.0, 0.7},
    {CompensationSectionType::Peaking, 3200.0, 0.7},
    {CompensationSectionType::HighShelf, 10000.0, 0.85},
};

struct LoudnessFitResult {
    double phon;
    double gainsDb[kLoudnessSectionCount];
    bool sectionActive[kLoudnessSectionCount];  // false when the section is above Nyquist
    double rmsErrorDb;                           // over the fitted points
    double maxErrorDb;
    bool bypass;                                 // all |gain| < 0.1 dB
};

class LoudnessCompensator {
public:
    LoudnessCompensator();

    /// Control thread, stream stopped.
    void prepare(double sampleRate, int channels);

    /// Control thread.
    void setEnabled(bool enabled);

    /// Control thread. v = deviceVolume * appSliderGain (0..1).
    void setVolume(double v);

    /// RT thread.
    void process(float* interleaved, int frames) { biquads_.process(interleaved, frames); }

    void resetState() { biquads_.resetState(); }

    bool isEnabled() const { return enabled_; }
    bool isBypassed() const { return biquads_.isBypassed(); }
    double currentPhon() const { return currentPhon_; }
    const LoudnessFitResult& currentFit() const { return fit_; }
    int fitCount() const { return fitCount_; }

    // ---- pure helpers (unit-testable) ----
    static double phonForVolume(double v);
    /// The 96 log-spaced fit frequencies, 20 Hz .. 20 kHz.
    static double fitFrequency(int index);
    /// ISO 226 target correction (dB) at an arbitrary frequency for `phon` vs 80 phon.
    static double targetDb(double frequency, double phon);
    /// Section design for a given gain.
    static dsp::BiquadCoeffs sectionCoeffs(int section, double gainDb, double sampleRate);
    /// Full least-squares fit.
    static LoudnessFitResult fit(double phon, double sampleRate);
    static dsp::BiquadCascade designCascade(const LoudnessFitResult& fit, double sampleRate);

private:
    void refit(bool force);

    dsp::BiquadProcessor biquads_;
    double sampleRate_;
    bool enabled_;
    double volume_;
    double currentPhon_;
    bool hasFit_;
    int fitCount_;
    LoudnessFitResult fit_;
};

}  // namespace loudness
}  // namespace ft
