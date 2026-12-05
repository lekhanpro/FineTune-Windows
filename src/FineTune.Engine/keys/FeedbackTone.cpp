// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "FeedbackTone.h"

#include <algorithm>
#include <cmath>
#include <cstring>

#include "../dsp/MathConstants.h"
#include "../src/Common.h"

#include <mmsystem.h>

namespace ft {
namespace keys {

namespace {
void put16(std::vector<uint8_t>& b, size_t at, uint16_t v) {
    b[at] = static_cast<uint8_t>(v & 0xFF);
    b[at + 1] = static_cast<uint8_t>(v >> 8);
}
void put32(std::vector<uint8_t>& b, size_t at, uint32_t v) {
    for (int i = 0; i < 4; ++i) b[at + i] = static_cast<uint8_t>((v >> (8 * i)) & 0xFF);
}
}  // namespace

std::vector<uint8_t> FeedbackTone::synthesize(float gain) {
    if (!std::isfinite(gain)) gain = 0.0f;
    gain = std::min(1.0f, std::max(0.0f, gain));
    const uint32_t frames = kSampleRate * kDurationMs / 1000;
    const uint32_t dataBytes = frames * 2;
    std::vector<uint8_t> wav(44 + dataBytes, 0);
    std::memcpy(&wav[0], "RIFF", 4);
    put32(wav, 4, 36 + dataBytes);
    std::memcpy(&wav[8], "WAVE", 4);
    std::memcpy(&wav[12], "fmt ", 4);
    put32(wav, 16, 16);
    put16(wav, 20, 1);  // PCM
    put16(wav, 22, 1);  // mono
    put32(wav, 24, kSampleRate);
    put32(wav, 28, kSampleRate * 2);
    put16(wav, 32, 2);
    put16(wav, 34, 16);
    std::memcpy(&wav[36], "data", 4);
    put32(wav, 40, dataBytes);

    // Soft "pop": 2 ms raised-cosine attack, exponential decay (tau 9 ms), 1.1 kHz sine with a
    // slight downward chirp; peak level -10 dBFS before gain.
    const double peak = 0.316 * gain;
    const double attack = 0.002 * kSampleRate;
    const double tau = 0.009 * kSampleRate;
    double phase = 0.0;
    for (uint32_t n = 0; n < frames; ++n) {
        const double t = static_cast<double>(n);
        const double env = (t < attack ? 0.5 * (1.0 - std::cos(kPi * t / attack)) : 1.0) * std::exp(-t / tau);
        const double freq = 1100.0 - 300.0 * (t / frames);
        phase += 2.0 * kPi * freq / kSampleRate;
        const double s = peak * env * std::sin(phase);
        const int v = static_cast<int>(std::lround(std::max(-1.0, std::min(1.0, s)) * 32767.0));
        put16(wav, 44 + n * 2, static_cast<uint16_t>(static_cast<int16_t>(v)));
    }
    return wav;
}

FeedbackTone::~FeedbackTone() {
    std::lock_guard<std::mutex> lock(mutex_);
    if (lastPlayMs_ != 0) PlaySoundW(nullptr, nullptr, 0);
}

bool FeedbackTone::play(float gain) {
    std::lock_guard<std::mutex> lock(mutex_);
    const uint64_t now = steadyMs();
    if (lastPlayMs_ != 0 && now - lastPlayMs_ < kThrottleMs) return false;
    lastPlayMs_ = now;
    std::vector<uint8_t>& buffer = buffers_[next_];
    next_ = (next_ + 1) % buffers_.size();
    buffer = synthesize(gain);
    return PlaySoundW(reinterpret_cast<LPCWSTR>(buffer.data()), nullptr, SND_MEMORY | SND_ASYNC | SND_NODEFAULT) != FALSE;
}

}  // namespace keys
}  // namespace ft
