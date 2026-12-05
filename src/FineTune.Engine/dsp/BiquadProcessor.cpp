// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
#include "BiquadProcessor.h"

#include <cmath>
#include <cstring>

#include "MathConstants.h"

namespace ft {
namespace dsp {

namespace {
// Direct Form I state per (channel, slot): x[n-1], x[n-2], y[n-1], y[n-2].
const int kStateStride = 4;

inline double finiteOrZero(double v) { return std::isfinite(v) ? v : 0.0; }
}  // namespace

BiquadProcessor::BiquadProcessor() : channels_(0), wasBypassed_(true), nanRecoveries_(0) {
    settings_.publish(new BiquadCascade());
}

void BiquadProcessor::prepare(int channels) {
    if (channels < 0) channels = 0;
    channels_ = channels;
    state_.assign(static_cast<size_t>(channels) * BiquadCascade::kMaxSections * kStateStride, 0.0);
    wasBypassed_ = true;
    nanRecoveries_.store(0, std::memory_order_relaxed);
}

void BiquadProcessor::setCascade(const BiquadCascade& cascade) {
    // Sections keep their POSITION (slot i always owns delay line i). Compacting unity
    // sections away would hand one filter's delay state to a different filter whenever a
    // band crosses 0 dB during a slider drag, producing an audible click. Unity slots are
    // skipped by process(); their history tracks the signal passing through them so they
    // resume without a transient when they become active again.
    BiquadCascade* fresh = new BiquadCascade();
    const int maxSections = BiquadCascade::kMaxSections;
    int count = cascade.sectionCount;
    if (count < 0) count = 0;
    if (count > maxSections) count = maxSections;
    int active = 0;
    for (int i = 0; i < count; ++i) {
        const BiquadCoeffs& c = cascade.sections[i];
        fresh->sections[i] = c;
        if (!c.isUnity()) ++active;
    }
    fresh->sectionCount = count;
    fresh->preGain = std::isfinite(cascade.preGain) ? cascade.preGain : 1.0;
    fresh->bypass = cascade.bypass || (active == 0 && fresh->preGain == 1.0);
    settings_.publish(fresh);
}

void BiquadProcessor::setBypass() { settings_.publish(new BiquadCascade()); }

bool BiquadProcessor::isBypassed() const {
    const BiquadCascade* s = settings_.acquire();
    return s == nullptr || s->bypass;
}

void BiquadProcessor::resetState() {
    if (!state_.empty()) std::memset(&state_[0], 0, state_.size() * sizeof(double));
}

bool BiquadProcessor::process(float* interleaved, int frames) {
    const BiquadCascade* s = settings_.acquire();
    const int kMax = BiquadCascade::kMaxSections;
    const size_t chStride = static_cast<size_t>(kMax) * kStateStride;
    if (s == nullptr || s->bypass || interleaved == nullptr || frames <= 0 || channels_ <= 0) {
        // While bypassed the cascade is the identity: remember the last two input frames
        // (slot 0 input history) so that re-activation starts from the real signal history
        // instead of silence, which would act like a step input (click). O(channels).
        if (interleaved != nullptr && frames > 0 && channels_ > 0 && !state_.empty()) {
            const int ch = channels_;
            for (int c = 0; c < ch; ++c) {
                double* st = &state_[static_cast<size_t>(c) * chStride];
                const double x1 = finiteOrZero(interleaved[static_cast<size_t>(frames - 1) * ch + c]);
                const double x2 = frames > 1 ? finiteOrZero(interleaved[static_cast<size_t>(frames - 2) * ch + c]) : st[0];
                st[0] = x1;
                st[1] = x2;
            }
        }
        wasBypassed_ = true;
        return true;
    }

    const int ch = channels_;
    int nSec = s->sectionCount;
    if (nSec < 0) nSec = 0;
    if (nSec > kMax) nSec = kMax;
    const double pre = s->preGain;
    const BiquadCoeffs* sec = s->sections;

    if (wasBypassed_) {
        // Seed every slot with the recorded pass-through history (scaled by the preamp).
        for (int c = 0; c < ch; ++c) {
            double* st = &state_[static_cast<size_t>(c) * chStride];
            const double x1 = st[0] * pre;
            const double x2 = st[1] * pre;
            for (int k = 0; k < kMax; ++k) {
                double* z = st + kStateStride * k;
                z[0] = x1;
                z[1] = x2;
                z[2] = x1;
                z[3] = x2;
            }
        }
        wasBypassed_ = false;
    }

    // Active (non-unity) slots of this snapshot; stack array, RT-safe.
    int activeIdx[BiquadCascade::kMaxSections];
    bool slotActive[BiquadCascade::kMaxSections];
    int nActive = 0;
    for (int k = 0; k < kMax; ++k) {
        slotActive[k] = k < nSec && !sec[k].isUnity();
        if (slotActive[k]) activeIdx[nActive++] = k;
    }

    for (int c = 0; c < ch; ++c) {
        double* st = &state_[static_cast<size_t>(c) * chStride];
        // Direct Form I: the state is the actual input/output history, which stays valid
        // when coefficients change, so slider drags do not produce transients. (Transposed
        // DF-II state depends on the coefficients that produced it; swapping coefficients
        // under it produced audible clicks.) Double-precision state.
        // Slot 0's input history is always the cascade input history (slot 0 is either
        // active, or a pass-through whose history is maintained below).
        double in1 = st[0];
        double in2 = st[1];
        float* p = interleaved + c;
        for (int i = 0; i < frames; ++i, p += ch) {
            double x = static_cast<double>(*p) * pre;
            in2 = in1;
            in1 = x;
            for (int a = 0; a < nActive; ++a) {
                const BiquadCoeffs& q = sec[activeIdx[a]];
                double* z = st + kStateStride * activeIdx[a];
                const double y = q.b0 * x + q.b1 * z[0] + q.b2 * z[1] - q.a1 * z[2] - q.a2 * z[3];
                z[1] = z[0];
                z[0] = x;
                z[3] = z[2];
                z[2] = y;
                x = y;
            }
            *p = static_cast<float>(x);
        }
        // Inactive (pass-through) slots get the history of the signal at their position in
        // the chain: the output of the preceding active slot, or the cascade input.
        double h1 = in1;
        double h2 = in2;
        for (int k = 0; k < kMax; ++k) {
            double* z = st + kStateStride * k;
            if (slotActive[k]) {
                h1 = z[2];
                h2 = z[3];
            } else {
                z[0] = h1;
                z[1] = h2;
                z[2] = h1;
                z[3] = h2;
            }
        }
        // Flush denormal-range state once per buffer (cheap, keeps the FPU on the fast path).
        for (int k = 0; k < kStateStride * kMax; ++k) {
            if (std::fabs(st[k]) < 1e-30) st[k] = 0.0;
        }
    }

    // NaN / Inf guard on the produced output.
    const int total = frames * ch;
    bool ok = true;
    for (int i = 0; i < total; ++i) {
        if (!isFiniteSample(interleaved[i])) {
            ok = false;
            break;
        }
    }
    if (!ok) {
        resetState();
        std::memset(interleaved, 0, static_cast<size_t>(total) * sizeof(float));
        nanRecoveries_.fetch_add(1, std::memory_order_relaxed);
    }
    return ok;
}

}  // namespace dsp
}  // namespace ft
