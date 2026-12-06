// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0.
#include "YinPitchDetector.h"

#include <cmath>
#include <cstddef>

namespace ft {
namespace jam {

YinPitchDetector::YinPitchDetector() : sampleRate_(48000.0), threshold_(kDefaultThreshold), minLag_(2), maxLag_(800) {
    prepare(48000.0);
}

void YinPitchDetector::prepare(double sampleRate, double minHz, double maxHz) {
    sampleRate_ = sampleRate > 0.0 ? sampleRate : 48000.0;
    if (!(minHz > 0.0)) minHz = kDefaultMinHz;
    if (!(maxHz > minHz)) maxHz = minHz * 20.0;
    maxLag_ = static_cast<int>(std::ceil(sampleRate_ / minHz)) + 2;
    minLag_ = static_cast<int>(std::floor(sampleRate_ / maxHz));
    if (minLag_ < 2) minLag_ = 2;
    if (maxLag_ < minLag_ + 4) maxLag_ = minLag_ + 4;
    diff_.assign(static_cast<size_t>(maxLag_) + 2, 0.0);
    cmnd_.assign(static_cast<size_t>(maxLag_) + 2, 0.0);
    frame_.assign(static_cast<size_t>(2 * maxLag_) + 2, 0.0);
}

PitchEstimate YinPitchDetector::detect(const float* mono, int count) {
    PitchEstimate result;
    const int needed = requiredSamples();
    if (mono == nullptr || count < needed) return result;
    const float* x = mono + (count - needed);
    const int w = maxLag_;

    // Remove DC and check the level.
    double mean = 0.0;
    for (int i = 0; i < needed; ++i) mean += x[i];
    mean /= needed;
    double energy = 0.0;
    for (int i = 0; i < needed; ++i) {
        const double v = static_cast<double>(x[i]) - mean;
        if (!std::isfinite(v)) return result;
        frame_[static_cast<size_t>(i)] = v;
        energy += v * v;
    }
    if (std::sqrt(energy / needed) < kMinLevel) return result;

    // Step 2: difference function d(tau), tau in [0, maxLag].
    const double* f = frame_.data();
    diff_[0] = 0.0;
    for (int tau = 1; tau <= maxLag_; ++tau) {
        double s = 0.0;
        const double* a = f;
        const double* b = f + tau;
        for (int j = 0; j < w; ++j) {
            const double d = a[j] - b[j];
            s += d * d;
        }
        diff_[static_cast<size_t>(tau)] = s;
    }
    // Step 3: cumulative mean normalized difference d'(tau).
    cmnd_[0] = 1.0;
    double running = 0.0;
    for (int tau = 1; tau <= maxLag_; ++tau) {
        running += diff_[static_cast<size_t>(tau)];
        cmnd_[static_cast<size_t>(tau)] = running > 0.0 ? diff_[static_cast<size_t>(tau)] * tau / running : 1.0;
    }
    // Step 4: absolute threshold -> first dip, then walk to its local minimum.
    int best = -1;
    for (int tau = minLag_; tau < maxLag_; ++tau) {
        if (cmnd_[static_cast<size_t>(tau)] < threshold_) {
            while (tau + 1 < maxLag_ && cmnd_[static_cast<size_t>(tau + 1)] < cmnd_[static_cast<size_t>(tau)]) ++tau;
            best = tau;
            break;
        }
    }
    if (best < 0) {
        // No dip below the threshold: global minimum (low confidence).
        double m = 1e300;
        for (int tau = minLag_; tau < maxLag_; ++tau) {
            if (cmnd_[static_cast<size_t>(tau)] < m) {
                m = cmnd_[static_cast<size_t>(tau)];
                best = tau;
            }
        }
        if (best < 0) return result;
    }
    // Step 5: parabolic interpolation of d(tau) around the minimum.
    double lag = static_cast<double>(best);
    if (best > 1 && best < maxLag_) {
        const double y0 = diff_[static_cast<size_t>(best - 1)];
        const double y1 = diff_[static_cast<size_t>(best)];
        const double y2 = diff_[static_cast<size_t>(best + 1)];
        const double denom = y0 - 2.0 * y1 + y2;
        if (denom > 0.0) {
            const double delta = 0.5 * (y0 - y2) / denom;
            if (delta > -1.0 && delta < 1.0) lag += delta;
        }
    }
    if (!(lag > 0.0)) return result;
    const double confidence = 1.0 - cmnd_[static_cast<size_t>(best)];
    result.confidence = confidence < 0.0 ? 0.0 : (confidence > 1.0 ? 1.0 : confidence);
    result.voiced = result.confidence >= kVoicedConfidence;
    result.frequencyHz = result.voiced ? sampleRate_ / lag : 0.0;
    return result;
}

NoteEstimate YinPitchDetector::toNote(double hz, double a4Hz) {
    NoteEstimate n;
    if (!(hz > 0.0) || !std::isfinite(hz)) return n;
    if (!(a4Hz > 0.0)) a4Hz = 440.0;
    const double midi = 69.0 + 12.0 * std::log2(hz / a4Hz);
    const double nearest = std::floor(midi + 0.5);
    if (nearest < 0.0 || nearest > 127.0) return n;
    n.midiNote = static_cast<int>(nearest);
    n.cents = (midi - nearest) * 100.0;
    return n;
}

double YinPitchDetector::noteFrequency(int midiNote, double a4Hz) {
    if (!(a4Hz > 0.0)) a4Hz = 440.0;
    return a4Hz * std::pow(2.0, (midiNote - 69) / 12.0);
}

}  // namespace jam
}  // namespace ft
