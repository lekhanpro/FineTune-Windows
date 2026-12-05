// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
#include "AutoEQProcessor.h"

#include <cmath>
#include <cstring>

#include "BiquadMath.h"
#include "MathConstants.h"

namespace ft {
namespace dsp {

AutoEQProcessor::AutoEQProcessor() : sampleRate_(48000.0), hasProfile_(false) {
    std::memset(&profile_, 0, sizeof(profile_));
}

void AutoEQProcessor::prepare(double sampleRate, int channels) {
    sampleRate_ = sampleRate > 0.0 ? sampleRate : 48000.0;
    biquads_.prepare(channels);
    biquads_.setCascade(designCascade(hasProfile_ ? &profile_ : nullptr, sampleRate_));
}

void AutoEQProcessor::setProfile(const FT_AutoEQProfile* profile) {
    if (profile != nullptr) {
        profile_ = *profile;
        hasProfile_ = true;
    } else {
        std::memset(&profile_, 0, sizeof(profile_));
        hasProfile_ = false;
    }
    biquads_.setCascade(designCascade(hasProfile_ ? &profile_ : nullptr, sampleRate_));
}

bool AutoEQProcessor::isValidFilter(const FT_AutoEQFilter& f) {
    if (!std::isfinite(f.frequency) || !std::isfinite(f.gainDb) || !std::isfinite(f.q)) return false;
    if (!(f.frequency > 0.0f) || !(f.q > 0.0f)) return false;
    if (std::fabs(static_cast<double>(f.gainDb)) > kAutoEQMaxFilterGainDb) return false;
    return f.type == FT_FILTER_PEAKING || f.type == FT_FILTER_LOWSHELF || f.type == FT_FILTER_HIGHSHELF;
}

BiquadCascade AutoEQProcessor::designCascade(const FT_AutoEQProfile* profile, double deviceSampleRate) {
    BiquadCascade c;
    if (profile == nullptr || profile->enabled == 0 || !(deviceSampleRate > 0.0)) {
        c.bypass = true;
        return c;
    }

    double preGain = 1.0;
    if (profile->preampEnabled != 0 && std::isfinite(profile->preampDb)) {
        const double db = clampValue(static_cast<double>(profile->preampDb), -kAutoEQMaxPreampDb, kAutoEQMaxPreampDb);
        preGain = dbToLinear(db);
    }

    double profileRate = profile->optimizedSampleRate;
    if (!std::isfinite(profileRate) || profileRate <= 0.0) profileRate = kAutoEQDefaultSampleRate;
    const bool needsPrewarp = std::fabs(profileRate - deviceSampleRate) > kAutoEQPrewarpToleranceHz;

    int count = profile->filterCount;
    if (count < 0) count = 0;
    if (count > kAutoEQMaxFilters) count = kAutoEQMaxFilters;

    int n = 0;
    for (int i = 0; i < count; ++i) {
        const FT_AutoEQFilter& f = profile->filters[i];
        if (!isValidFilter(f)) continue;
        double freq = f.frequency;
        if (needsPrewarp) {
            freq = BiquadMath::prewarp(freq, profileRate, deviceSampleRate);
            if (freq <= 0.0 || freq >= deviceSampleRate * 0.5) continue;  // unity bypass
        }
        BiquadCoeffs coeffs = BiquadCoeffs::unity();
        switch (f.type) {
            case FT_FILTER_PEAKING:
                coeffs = BiquadMath::peaking(freq, f.q, f.gainDb, deviceSampleRate);
                break;
            case FT_FILTER_LOWSHELF:
                coeffs = BiquadMath::lowShelf(freq, f.q, f.gainDb, deviceSampleRate);
                break;
            case FT_FILTER_HIGHSHELF:
                coeffs = BiquadMath::highShelf(freq, f.q, f.gainDb, deviceSampleRate);
                break;
            default:
                break;
        }
        if (!coeffs.isUnity()) c.sections[n++] = coeffs;
    }
    c.sectionCount = n;
    c.preGain = preGain;
    c.bypass = (n == 0 && preGain == 1.0);
    return c;
}

}  // namespace dsp
}  // namespace ft
