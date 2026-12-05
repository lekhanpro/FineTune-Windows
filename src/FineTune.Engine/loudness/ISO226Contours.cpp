// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
#include "ISO226Contours.h"

#include <cmath>

namespace ft {
namespace loudness {

double ISO226Contours::soundPressureLevel(int band, double phon) {
    if (band < 0 || band >= kISO226BandCount || !std::isfinite(phon)) return 0.0;
    const double af = kISO226AlphaF[band];
    const double lu = kISO226LU[band];
    const double tf = kISO226Tf[band];
    const double ar = kISO226AlphaR;
    // L_f = (10/af) lg{ (4e-10)^(ar-af) [10^(ar LN/10) - 10^(ar Tr/10)] + 10^(af (Tf+LU)/10) } - LU
    double loudnessTerm = std::pow(10.0, ar * phon / 10.0) - std::pow(10.0, ar * kISO226ThresholdAt1kHz / 10.0);
    if (loudnessTerm < 0.0) loudnessTerm = 0.0;  // below threshold: contour collapses onto Tf
    const double inner = std::pow(4e-10, ar - af) * loudnessTerm + std::pow(10.0, af * (tf + lu) / 10.0);
    return (10.0 / af) * std::log10(inner) - lu;
}

void ISO226Contours::contour(double phon, double out[kISO226BandCount]) {
    for (int i = 0; i < kISO226BandCount; ++i) out[i] = soundPressureLevel(i, phon);
}

double ISO226Contours::deltaGainDb(int band, double phon, double refPhon) {
    const int r = kISO226ReferenceIndex;
    const double lp = soundPressureLevel(band, phon) - soundPressureLevel(r, phon);
    const double lref = soundPressureLevel(band, refPhon) - soundPressureLevel(r, refPhon);
    return lp - lref;
}

void ISO226Contours::deltaGainsDb(double phon, double refPhon, double out[kISO226BandCount]) {
    for (int i = 0; i < kISO226BandCount; ++i) out[i] = deltaGainDb(i, phon, refPhon);
}

double ISO226Contours::interpolate(const double values[kISO226BandCount], double frequency) {
    if (!(frequency > kISO226Frequencies[0])) return values[0];
    if (frequency >= kISO226Frequencies[kISO226BandCount - 1]) return values[kISO226BandCount - 1];
    int hi = 1;
    while (hi < kISO226BandCount - 1 && kISO226Frequencies[hi] < frequency) ++hi;
    const int lo = hi - 1;
    const double x0 = std::log(kISO226Frequencies[lo]);
    const double x1 = std::log(kISO226Frequencies[hi]);
    const double t = (std::log(frequency) - x0) / (x1 - x0);
    return values[lo] + (values[hi] - values[lo]) * t;
}

}  // namespace loudness
}  // namespace ft
