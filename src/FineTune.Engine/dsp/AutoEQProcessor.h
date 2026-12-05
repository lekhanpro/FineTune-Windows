// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
// Stage 3: per-device AutoEQ parametric EQ (preamp + up to 10 PK/LS/HS RBJ biquads,
// bilinear pre-warped when the profile was optimized for a different sample rate).
#pragma once
#include "../include/FineTuneEngine.h"
#include "BiquadProcessor.h"

namespace ft {
namespace dsp {

constexpr int kAutoEQMaxFilters = 10;
constexpr double kAutoEQMaxPreampDb = 30.0;
constexpr double kAutoEQMaxFilterGainDb = 30.0;
constexpr double kAutoEQDefaultSampleRate = 48000.0;
constexpr double kAutoEQPrewarpToleranceHz = 1.0;

class AutoEQProcessor {
public:
    AutoEQProcessor();

    /// Control thread, stream stopped.
    void prepare(double sampleRate, int channels);

    /// Control thread. nullptr or profile->enabled == 0 => bypass. The profile is copied.
    void setProfile(const FT_AutoEQProfile* profile);

    /// RT thread.
    void process(float* interleaved, int frames) { biquads_.process(interleaved, frames); }

    void resetState() { biquads_.resetState(); }

    /// A filter is valid when frequency > 0, Q > 0, |gain| <= 30 dB, type is PK/LS/HS
    /// and all fields are finite.
    static bool isValidFilter(const FT_AutoEQFilter& f);

    /// Pure design function used by setProfile().
    static BiquadCascade designCascade(const FT_AutoEQProfile* profile, double deviceSampleRate);

    bool isBypassed() const { return biquads_.isBypassed(); }
    double sampleRate() const { return sampleRate_; }
    const BiquadProcessor& biquads() const { return biquads_; }

private:
    BiquadProcessor biquads_;
    double sampleRate_;
    FT_AutoEQProfile profile_;
    bool hasProfile_;
};

}  // namespace dsp
}  // namespace ft
