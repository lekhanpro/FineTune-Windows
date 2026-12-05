// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
#pragma once

namespace ft {
namespace dsp {

/// Normalized biquad coefficients (a0 == 1):
///   H(z) = (b0 + b1 z^-1 + b2 z^-2) / (1 + a1 z^-1 + a2 z^-2)
struct BiquadCoeffs {
    double b0;
    double b1;
    double b2;
    double a1;
    double a2;

    /// Pass-through section [1, 0, 0, 0, 0].
    static BiquadCoeffs unity() {
        BiquadCoeffs c;
        c.b0 = 1.0;
        c.b1 = 0.0;
        c.b2 = 0.0;
        c.a1 = 0.0;
        c.a2 = 0.0;
        return c;
    }

    bool isUnity() const {
        return b0 == 1.0 && b1 == 0.0 && b2 == 0.0 && a1 == 0.0 && a2 == 0.0;
    }
};

}  // namespace dsp
}  // namespace ft
