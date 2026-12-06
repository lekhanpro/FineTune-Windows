// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0.
#include "SpectrumAnalyzer.h"

#include <cmath>
#include <cstddef>

#include "../dsp/MathConstants.h"

namespace ft {
namespace jam {

SpectrumAnalyzer::SpectrumAnalyzer() : sampleRate_(48000.0), fftSize_(0), enabled_(false), historyPos_(0) {}

void SpectrumAnalyzer::prepare(double sampleRate, int fftSize) {
    sampleRate_ = sampleRate > 0.0 ? sampleRate : 48000.0;
    if (fftSize <= 0) {
        fftSize = sampleRate_ <= 48000.0 ? 2048 : (sampleRate_ <= 96000.0 ? 4096 : 8192);
    }
    fftSize = dsp::clampValue(fftSize, 64, 32768);
    fftSize_ = static_cast<int>(tap::SpscRingBuffer::nextPowerOfTwo(static_cast<size_t>(fftSize)));
    ring_.prepare(static_cast<size_t>(fftSize_) * 4);
    history_.assign(static_cast<size_t>(fftSize_), 0.0f);
    historyPos_ = 0;
    window_.resize(static_cast<size_t>(fftSize_));
    for (int i = 0; i < fftSize_; ++i) {
        window_[static_cast<size_t>(i)] = static_cast<float>(0.5 - 0.5 * std::cos(kTwoPi * i / fftSize_));
    }
    re_.assign(static_cast<size_t>(fftSize_), 0.0f);
    im_.assign(static_cast<size_t>(fftSize_), 0.0f);
    magnitude_.assign(static_cast<size_t>(fftSize_ / 2 + 1), 0.0f);
    drain_.assign(static_cast<size_t>(fftSize_), 0.0f);
}

void SpectrumAnalyzer::push(const float* x, int frames, int channels) {
    if (!enabled_.load(std::memory_order_relaxed) || x == nullptr || frames <= 0 || channels <= 0 || fftSize_ == 0) {
        return;
    }
    float mono[kChunk];
    const float scale = 1.0f / static_cast<float>(channels);
    int offset = 0;
    while (offset < frames) {
        const int n = frames - offset < kChunk ? frames - offset : kChunk;
        for (int i = 0; i < n; ++i) {
            const float* frame = x + static_cast<size_t>(offset + i) * channels;
            float s = 0.0f;
            for (int c = 0; c < channels; ++c) s += frame[c];
            s *= scale;
            mono[i] = dsp::isFiniteSample(s) ? s : 0.0f;
        }
        if (ring_.write(mono, static_cast<size_t>(n)) < static_cast<size_t>(n)) return;  // full: drop the rest
        offset += n;
    }
}

void SpectrumAnalyzer::fft(float* re, float* im, int n) {
    if (n < 2) return;
    // Bit-reversal permutation.
    for (int i = 1, j = 0; i < n; ++i) {
        int bit = n >> 1;
        for (; j & bit; bit >>= 1) j ^= bit;
        j ^= bit;
        if (i < j) {
            float t = re[i];
            re[i] = re[j];
            re[j] = t;
            t = im[i];
            im[i] = im[j];
            im[j] = t;
        }
    }
    // Danielson-Lanczos butterflies (twiddles in double for accuracy at large n).
    for (int len = 2; len <= n; len <<= 1) {
        const double angle = -kTwoPi / len;
        const int half = len >> 1;
        for (int k = 0; k < half; ++k) {
            const float wr = static_cast<float>(std::cos(angle * k));
            const float wi = static_cast<float>(std::sin(angle * k));
            for (int i = k; i < n; i += len) {
                const int j = i + half;
                const float tr = re[j] * wr - im[j] * wi;
                const float ti = re[j] * wi + im[j] * wr;
                re[j] = re[i] - tr;
                im[j] = im[i] - ti;
                re[i] += tr;
                im[i] += ti;
            }
        }
    }
}

double SpectrumAnalyzer::bandEdge(int index, int binCount, double minHz, double maxHz) {
    if (binCount <= 0) return minHz;
    return minHz * std::pow(maxHz / minHz, static_cast<double>(index) / binCount);
}

float SpectrumAnalyzer::dbToUnit(double db) {
    if (!(db > kFloorDb)) return 0.0f;
    if (db >= 0.0) return 1.0f;
    return static_cast<float>((db - kFloorDb) / -kFloorDb);
}

bool SpectrumAnalyzer::compute(float* bins, int binCount, bool discardStale) {
    if (bins == nullptr || binCount <= 0) return false;
    if (binCount > kMaxBins) binCount = kMaxBins;
    if (fftSize_ == 0) {
        for (int b = 0; b < binCount; ++b) bins[b] = 0.0f;
        return false;
    }
    if (discardStale) ring_.discard(ring_.availableRead());

    // Drain into the circular history.
    bool fresh = false;
    for (;;) {
        const size_t got = ring_.read(drain_.data(), drain_.size());
        if (got == 0) break;
        fresh = true;
        for (size_t i = 0; i < got; ++i) {
            history_[static_cast<size_t>(historyPos_)] = drain_[i];
            if (++historyPos_ >= fftSize_) historyPos_ = 0;
        }
    }
    // Window the most recent fftSize_ samples (oldest first).
    for (int i = 0; i < fftSize_; ++i) {
        const int src = (historyPos_ + i) % fftSize_;
        re_[static_cast<size_t>(i)] = history_[static_cast<size_t>(src)] * window_[static_cast<size_t>(i)];
        im_[static_cast<size_t>(i)] = 0.0f;
    }
    fft(re_.data(), im_.data(), fftSize_);
    // Full-scale sine through a Hann window peaks at N/4.
    const double norm = 4.0 / fftSize_;
    const int half = fftSize_ / 2;
    for (int k = 0; k <= half; ++k) {
        const double r = re_[static_cast<size_t>(k)];
        const double m = im_[static_cast<size_t>(k)];
        magnitude_[static_cast<size_t>(k)] = static_cast<float>(std::sqrt(r * r + m * m) * norm);
    }
    const double nyquist = sampleRate_ * 0.5;
    const double maxHz = kMaxHz < nyquist * 0.999 ? kMaxHz : nyquist * 0.999;
    const double binHz = sampleRate_ / fftSize_;
    for (int b = 0; b < binCount; ++b) {
        const double lo = bandEdge(b, binCount, kMinHz, maxHz);
        const double hi = bandEdge(b + 1, binCount, kMinHz, maxHz);
        int k0 = static_cast<int>(std::ceil(lo / binHz));
        int k1 = static_cast<int>(std::floor(hi / binHz));
        double peak = 0.0;
        if (k1 >= k0) {
            if (k0 < 1) k0 = 1;
            if (k1 > half) k1 = half;
            for (int k = k0; k <= k1; ++k) {
                if (magnitude_[static_cast<size_t>(k)] > peak) peak = magnitude_[static_cast<size_t>(k)];
            }
        } else {
            // Band narrower than a bin: interpolate at the (geometric) centre.
            const double pos = std::sqrt(lo * hi) / binHz;
            int k = static_cast<int>(std::floor(pos));
            const double frac = pos - k;
            if (k < 0) k = 0;
            if (k >= half) k = half - 1;
            peak = magnitude_[static_cast<size_t>(k)] * (1.0 - frac) + magnitude_[static_cast<size_t>(k + 1)] * frac;
        }
        bins[b] = dbToUnit(dsp::linearToDb(peak));
    }
    return fresh;
}

}  // namespace jam
}  // namespace ft
