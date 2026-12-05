// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
// ISO 226:2023 normal equal-loudness-level contours: Table 1 (29 one-third-octave bands,
// 20 Hz .. 12.5 kHz) and normative Formula (1). The 20 Hz hearing threshold Tf = 78.1 dB
// follows ISO 389-7:2019; alpha_r = 0.300.
#pragma once

namespace ft {
namespace loudness {

constexpr int kISO226BandCount = 29;
constexpr int kISO226ReferenceIndex = 17;      // 1000 Hz
constexpr double kISO226AlphaR = 0.300;        // exponent for loudness perception at 1 kHz
constexpr double kISO226ThresholdAt1kHz = 2.4; // T_r: hearing threshold at 1 kHz, dB SPL
constexpr double kISO226MinPhon = 20.0;
constexpr double kISO226MaxPhon = 90.0;

constexpr double kISO226Frequencies[kISO226BandCount] = {
    20.0,   25.0,   31.5,   40.0,   50.0,   63.0,   80.0,   100.0,  125.0,  160.0,
    200.0,  250.0,  315.0,  400.0,  500.0,  630.0,  800.0,  1000.0, 1250.0, 1600.0,
    2000.0, 2500.0, 3150.0, 4000.0, 5000.0, 6300.0, 8000.0, 10000.0, 12500.0};

/// alpha_f: exponent for loudness perception.
constexpr double kISO226AlphaF[kISO226BandCount] = {
    0.635, 0.602, 0.569, 0.537, 0.509, 0.482, 0.456, 0.433, 0.412, 0.391,
    0.373, 0.357, 0.343, 0.330, 0.320, 0.311, 0.303, 0.300, 0.295, 0.292,
    0.290, 0.290, 0.289, 0.289, 0.289, 0.293, 0.303, 0.323, 0.354};

/// L_U: magnitude of the linear transfer function normalized at 1 kHz, dB.
constexpr double kISO226LU[kISO226BandCount] = {
    -31.5, -27.2, -23.1, -19.3, -16.1, -13.1, -10.4, -8.2, -6.3, -4.6,
    -3.2,  -2.1,  -1.2,  -0.5,  0.0,   0.4,   0.5,   0.0,  -2.7, -4.2,
    -1.2,  1.4,   2.3,   1.0,   -2.3,  -7.2,  -11.2, -10.9, -3.5};

/// T_f: threshold of hearing, dB SPL (20 Hz value per ISO 389-7:2019).
constexpr double kISO226Tf[kISO226BandCount] = {
    78.1, 68.7, 59.5, 51.1, 44.0, 37.5, 31.5, 26.5, 22.1, 17.9,
    14.4, 11.4, 8.6,  6.2,  4.4,  3.0,  2.2,  2.4,  3.5,  1.7,
    -1.3, -4.2, -6.0, -5.4, -1.5, 6.0,  12.6, 13.9, 12.3};

class ISO226Contours {
public:
    /// Formula (1): sound pressure level L_f (dB SPL) of a pure tone in band `band`
    /// that is as loud as `phon` (loudness level L_N). Out-of-range bands return 0.
    static double soundPressureLevel(int band, double phon);

    /// Full contour for `phon` into out[29].
    static void contour(double phon, double out[kISO226BandCount]);

    /// Spectral correction needed at `band` when listening at `phon` instead of `refPhon`,
    /// normalized at 1 kHz:  dG = (Lp(f) - Lp(1k)) - (Lref(f) - Lref(1k)).
    static double deltaGainDb(int band, double phon, double refPhon);

    /// dG for all 29 bands.
    static void deltaGainsDb(double phon, double refPhon, double out[kISO226BandCount]);

    /// Linear interpolation of a 29-band curve on a log-frequency axis. Frequencies outside
    /// [20 Hz, 12.5 kHz] are clamped to the end values.
    static double interpolate(const double values[kISO226BandCount], double frequency);
};

}  // namespace loudness
}  // namespace ft
