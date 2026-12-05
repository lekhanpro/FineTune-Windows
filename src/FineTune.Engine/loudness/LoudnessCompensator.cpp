// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
#include "LoudnessCompensator.h"

#include <cmath>
#include <cstring>

#include "../dsp/BiquadMath.h"
#include "../dsp/MathConstants.h"
#include "ISO226Contours.h"

namespace ft {
namespace loudness {

namespace {

constexpr int N = kLoudnessSectionCount;

/// Solve A x = b (n x n, n <= 4) by Gauss-Jordan elimination with partial pivoting.
/// Returns false if the system is singular.
bool gaussJordan(double A[N][N], double b[N], int n, double x[N]) {
    double M[N][N + 1];
    for (int r = 0; r < n; ++r) {
        for (int c = 0; c < n; ++c) M[r][c] = A[r][c];
        M[r][n] = b[r];
    }
    for (int col = 0; col < n; ++col) {
        int pivot = col;
        double best = std::fabs(M[col][col]);
        for (int r = col + 1; r < n; ++r) {
            if (std::fabs(M[r][col]) > best) {
                best = std::fabs(M[r][col]);
                pivot = r;
            }
        }
        if (!(best > 1e-12)) return false;
        if (pivot != col) {
            for (int c = 0; c <= n; ++c) {
                const double t = M[col][c];
                M[col][c] = M[pivot][c];
                M[pivot][c] = t;
            }
        }
        const double inv = 1.0 / M[col][col];
        for (int c = col; c <= n; ++c) M[col][c] *= inv;
        for (int r = 0; r < n; ++r) {
            if (r == col) continue;
            const double f = M[r][col];
            if (f == 0.0) continue;
            for (int c = col; c <= n; ++c) M[r][c] -= f * M[col][c];
        }
    }
    for (int r = 0; r < n; ++r) x[r] = M[r][n];
    return true;
}

}  // namespace

LoudnessCompensator::LoudnessCompensator()
    : sampleRate_(48000.0), enabled_(false), volume_(1.0), currentPhon_(kLoudnessReferencePhon),
      hasFit_(false), fitCount_(0) {
    std::memset(&fit_, 0, sizeof(fit_));
    fit_.phon = kLoudnessReferencePhon;
    fit_.bypass = true;
}

double LoudnessCompensator::phonForVolume(double v) {
    if (!std::isfinite(v)) v = 1.0;
    const double c = dsp::clampValue(v, 0.0, 1.0);
    return kLoudnessMinPhon + (kLoudnessReferencePhon - kLoudnessMinPhon) * std::sqrt(c);
}

double LoudnessCompensator::fitFrequency(int index) {
    const double t = static_cast<double>(index) / static_cast<double>(kLoudnessFitPointCount - 1);
    return kLoudnessFitMinFrequency * std::pow(kLoudnessFitMaxFrequency / kLoudnessFitMinFrequency, t);
}

double LoudnessCompensator::targetDb(double frequency, double phon) {
    double curve[kISO226BandCount];
    ISO226Contours::deltaGainsDb(phon, kLoudnessReferencePhon, curve);
    return ISO226Contours::interpolate(curve, frequency);
}

dsp::BiquadCoeffs LoudnessCompensator::sectionCoeffs(int section, double gainDb, double sampleRate) {
    if (section < 0 || section >= N) return dsp::BiquadCoeffs::unity();
    const CompensationSection& s = kLoudnessSections[section];
    switch (s.type) {
        case CompensationSectionType::LowShelf:
            return dsp::BiquadMath::lowShelf(s.frequency, s.q, gainDb, sampleRate);
        case CompensationSectionType::Peaking:
            return dsp::BiquadMath::peaking(s.frequency, s.q, gainDb, sampleRate);
        case CompensationSectionType::HighShelf:
            return dsp::BiquadMath::highShelf(s.frequency, s.q, gainDb, sampleRate);
    }
    return dsp::BiquadCoeffs::unity();
}

LoudnessFitResult LoudnessCompensator::fit(double phon, double sampleRate) {
    LoudnessFitResult r;
    std::memset(&r, 0, sizeof(r));
    r.phon = phon;
    if (!(sampleRate > 0.0)) sampleRate = 48000.0;

    // Target curve on the 96 log points (points at/above Nyquist are excluded).
    double target[kLoudnessFitPointCount];
    double freq[kLoudnessFitPointCount];
    double curve[kISO226BandCount];
    ISO226Contours::deltaGainsDb(phon, kLoudnessReferencePhon, curve);
    int m = 0;
    for (int i = 0; i < kLoudnessFitPointCount; ++i) {
        const double f = fitFrequency(i);
        if (f >= sampleRate * 0.5) continue;
        freq[m] = f;
        target[m] = ISO226Contours::interpolate(curve, f);
        ++m;
    }

    int active[N];
    int nActive = 0;
    for (int j = 0; j < N; ++j) {
        r.sectionActive[j] = dsp::BiquadMath::isBelowNyquist(kLoudnessSections[j].frequency, sampleRate);
        if (r.sectionActive[j]) active[nActive++] = j;
        r.gainsDb[j] = 0.0;
    }

    // Gauss-Newton: the dB response is (nearly) linear in each section's gain, so three
    // linearized least-squares solves converge to well below 0.01 dB.
    const double h = 0.05;  // dB, central-difference step for the Jacobian
    for (int iter = 0; iter < kLoudnessFitIterations && nActive > 0 && m > 0; ++iter) {
        double JtJ[N][N];
        double Jtr[N];
        for (int a = 0; a < N; ++a) {
            Jtr[a] = 0.0;
            for (int b = 0; b < N; ++b) JtJ[a][b] = 0.0;
        }
        dsp::BiquadCoeffs cur[N], plus[N], minus[N];
        for (int k = 0; k < nActive; ++k) {
            const int j = active[k];
            cur[k] = sectionCoeffs(j, r.gainsDb[j], sampleRate);
            plus[k] = sectionCoeffs(j, r.gainsDb[j] + h, sampleRate);
            minus[k] = sectionCoeffs(j, r.gainsDb[j] - h, sampleRate);
        }
        for (int i = 0; i < m; ++i) {
            double model = 0.0;
            double jac[N];
            for (int k = 0; k < nActive; ++k) {
                model += dsp::BiquadMath::magnitudeDb(cur[k], freq[i], sampleRate);
                jac[k] = (dsp::BiquadMath::magnitudeDb(plus[k], freq[i], sampleRate) -
                          dsp::BiquadMath::magnitudeDb(minus[k], freq[i], sampleRate)) / (2.0 * h);
            }
            const double res = target[i] - model;
            for (int a = 0; a < nActive; ++a) {
                Jtr[a] += jac[a] * res;
                for (int b = 0; b < nActive; ++b) JtJ[a][b] += jac[a] * jac[b];
            }
        }
        // Tiny Tikhonov term keeps the normal equations well conditioned.
        for (int a = 0; a < nActive; ++a) JtJ[a][a] += 1e-9 + 1e-9 * JtJ[a][a];
        double delta[N];
        if (!gaussJordan(JtJ, Jtr, nActive, delta)) break;
        for (int k = 0; k < nActive; ++k) {
            const int j = active[k];
            double g = r.gainsDb[j] + (std::isfinite(delta[k]) ? delta[k] : 0.0);
            r.gainsDb[j] = dsp::clampValue(g, -kLoudnessMaxSectionGainDb, kLoudnessMaxSectionGainDb);
        }
    }

    // Error statistics of the final fit.
    double sumSq = 0.0, maxErr = 0.0;
    for (int i = 0; i < m; ++i) {
        double model = 0.0;
        for (int k = 0; k < nActive; ++k) {
            const int j = active[k];
            model += dsp::BiquadMath::magnitudeDb(sectionCoeffs(j, r.gainsDb[j], sampleRate), freq[i], sampleRate);
        }
        const double e = std::fabs(target[i] - model);
        sumSq += e * e;
        if (e > maxErr) maxErr = e;
    }
    r.rmsErrorDb = m > 0 ? std::sqrt(sumSq / m) : 0.0;
    r.maxErrorDb = maxErr;

    bool allSmall = true;
    for (int j = 0; j < N; ++j) {
        if (std::fabs(r.gainsDb[j]) >= kLoudnessBypassGainDb) allSmall = false;
    }
    r.bypass = allSmall;
    return r;
}

dsp::BiquadCascade LoudnessCompensator::designCascade(const LoudnessFitResult& f, double sampleRate) {
    dsp::BiquadCascade c;
    if (f.bypass) {
        c.bypass = true;
        return c;
    }
    // Positional slots (section j -> slot j, unity when inactive) keep each section's delay
    // state attached to the same filter while the volume sweeps and gains cross 0 dB.
    int n = 0;
    for (int j = 0; j < N; ++j) {
        c.sections[j] = f.sectionActive[j] ? sectionCoeffs(j, f.gainsDb[j], sampleRate) : dsp::BiquadCoeffs::unity();
        if (!c.sections[j].isUnity()) ++n;
    }
    // A section whose fitted gain is exactly 0 dB keeps its poles (neutral, H = 1) instead
    // of becoming unity, so its delay state is not dropped while the cascade is active.
    if (n > 0) {
        for (int j = 0; j < N; ++j) {
            if (f.sectionActive[j] && c.sections[j].isUnity()) {
                c.sections[j] = dsp::BiquadMath::neutral(kLoudnessSections[j].frequency, kLoudnessSections[j].q, sampleRate);
            }
        }
    }
    c.sectionCount = n == 0 ? 0 : N;
    c.preGain = 1.0;
    c.bypass = (n == 0);
    return c;
}

void LoudnessCompensator::prepare(double sampleRate, int channels) {
    sampleRate_ = sampleRate > 0.0 ? sampleRate : 48000.0;
    biquads_.prepare(channels);
    refit(true);
}

void LoudnessCompensator::setEnabled(bool enabled) {
    if (enabled == enabled_) return;
    enabled_ = enabled;
    refit(true);
}

void LoudnessCompensator::setVolume(double v) {
    if (!std::isfinite(v)) return;
    volume_ = dsp::clampValue(v, 0.0, 1.0);
    refit(false);
}

void LoudnessCompensator::refit(bool force) {
    if (!enabled_) {
        hasFit_ = false;
        fit_.bypass = true;
        biquads_.setBypass();
        return;
    }
    const double phon = phonForVolume(volume_);
    if (!force && hasFit_ && std::fabs(phon - currentPhon_) < kLoudnessPhonSkipThreshold) return;
    fit_ = fit(phon, sampleRate_);
    currentPhon_ = phon;
    hasFit_ = true;
    ++fitCount_;
    biquads_.setCascade(designCascade(fit_, sampleRate_));
}

}  // namespace loudness
}  // namespace ft
