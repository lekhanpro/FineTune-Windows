// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
// Square-law perceptual slider <-> linear gain mapping (spec §3 Stage 1).
#pragma once
#include <cmath>

namespace ft {
namespace dsp {
namespace VolumeMapping {

/// appGain = min(s, 1)^2 (negative / NaN slider -> 0).
inline double sliderToGain(double slider) {
    if (!(slider > 0.0)) return 0.0;
    const double s = slider < 1.0 ? slider : 1.0;
    return s * s;
}

/// s = sqrt(min(g, 1)).
inline double gainToSlider(double gain) {
    if (!(gain > 0.0)) return 0.0;
    return std::sqrt(gain < 1.0 ? gain : 1.0);
}

/// Boost multipliers allowed by the UI (1x, 2x, 3x, 4x). Anything else snaps to the
/// nearest valid value.
inline double sanitizeBoost(double boost) {
    if (!(boost >= 1.0)) return 1.0;
    if (boost >= 4.0) return 4.0;
    return std::floor(boost + 0.5);
}

}  // namespace VolumeMapping
}  // namespace dsp
}  // namespace ft
