// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0.
#include "Metronome.h"

#include <cmath>
#include <cstddef>

#include "../dsp/MathConstants.h"

namespace ft {
namespace jam {

Metronome::Metronome()
    : sampleRate_(48000.0),
      enabled_(false),
      bpm_(120.0f),
      beatsPerBar_(4),
      beatUnit_(4),
      accent_(true),
      level_(0.7f),
      restartRequest_(0),
      countInRequest_(-1),
      beatOut_(-1),
      barOut_(0),
      countInOut_(0),
      restartSeen_(0),
      running_(false),
      position_(0),
      beat_(0),
      anchorSample_(0),
      anchorBeat_(0),
      period_(24000.0),
      activeBpm_(120.0f),
      countInBeats_(0),
      clickKind_(-1),
      clickPos_(0),
      barBeat_(0),
      barNumber_(0),
      lastBeatSample_(-1),
      countInEndFrame_(-1) {
    prepare(48000.0);
}

void Metronome::prepare(double sampleRate) {
    sampleRate_ = sampleRate > 0.0 ? sampleRate : 48000.0;
    const double hz[3] = {kNormalHz, kSecondaryHz, kAccentHz};
    const float gains[3] = {kNormalGain, kSecondaryGain, kAccentGain};
    const int length = static_cast<int>(std::lround(kClickMs * 0.001 * sampleRate_));
    const int fade = static_cast<int>(std::lround(0.002 * sampleRate_));
    const double decaySamples = kClickDecayMs * 0.001 * sampleRate_;
    for (int k = 0; k < 3; ++k) {
        clicks_[k].assign(static_cast<size_t>(length > 1 ? length : 1), 0.0f);
        for (int i = 0; i < length; ++i) {
            double v = std::cos(kTwoPi * hz[k] * i / sampleRate_) * std::exp(-i / decaySamples);
            const int fromEnd = length - 1 - i;
            if (fade > 0 && fromEnd < fade) v *= static_cast<double>(fromEnd) / fade;
            clicks_[k][static_cast<size_t>(i)] = static_cast<float>(v * gains[k]);
        }
        // Never let the onset sample be zero (onsets are detected as the first non-zero sample).
        if (clicks_[k][0] == 0.0f) clicks_[k][0] = gains[k];
    }
    running_ = false;
    clickKind_ = -1;
    beatOut_.store(-1, std::memory_order_relaxed);
    countInOut_.store(0, std::memory_order_relaxed);
    lastBeatSample_ = -1;
}

void Metronome::setEnabled(bool enabled) { enabled_.store(enabled, std::memory_order_relaxed); }

void Metronome::setTempo(float bpm) {
    if (!std::isfinite(bpm)) bpm = 120.0f;
    bpm_.store(dsp::clampValue(bpm, kMinBpm, kMaxBpm), std::memory_order_relaxed);
}

void Metronome::setTimeSignature(int beatsPerBar, int beatUnit) {
    beatsPerBar_.store(dsp::clampValue(beatsPerBar, 1, kMaxBeatsPerBar), std::memory_order_relaxed);
    beatUnit_.store(beatUnit == 8 ? 8 : 4, std::memory_order_relaxed);
}

void Metronome::setLevel(float level01) {
    if (!std::isfinite(level01)) level01 = 0.0f;
    level_.store(dsp::clampValue(level01, 0.0f, 1.0f), std::memory_order_relaxed);
}

void Metronome::requestCountIn(int bars) {
    bars = dsp::clampValue(bars, 0, 16);
    const int beats = bars * beatsPerBar_.load(std::memory_order_relaxed);
    // Visible immediately so a recorder armed right now already sees "counting in".
    countInOut_.store(beats, std::memory_order_relaxed);
    countInRequest_.store(bars, std::memory_order_release);
}

int64_t Metronome::beatOnset(int64_t k, double sampleRate, double bpm) {
    return static_cast<int64_t>(std::llround(static_cast<double>(k) * samplesPerBeat(sampleRate, bpm)));
}

Metronome::ClickKind Metronome::kindFor(int beatInBar, int beatsPerBar, int beatUnit, bool accentFirst) {
    if (beatInBar == 0 && accentFirst) return ClickKind::Accent;
    const bool compound = beatUnit == 8 && beatsPerBar >= 6 && beatsPerBar % 3 == 0;
    if (compound && beatInBar % 3 == 0) return ClickKind::Secondary;
    return ClickKind::Normal;
}

int64_t Metronome::onsetOf(int64_t beat) const {
    return anchorSample_ + static_cast<int64_t>(std::llround(static_cast<double>(beat - anchorBeat_) * period_));
}

void Metronome::restartGrid(int countInBeats) {
    const float bpm = bpm_.load(std::memory_order_relaxed);
    const int bpb = beatsPerBar_.load(std::memory_order_relaxed);
    running_ = true;
    position_ = 0;
    beat_ = 0;
    anchorSample_ = 0;
    anchorBeat_ = 0;
    activeBpm_ = bpm;
    period_ = samplesPerBeat(sampleRate_, bpm);
    countInBeats_ = countInBeats > 0 ? countInBeats : 0;
    clickKind_ = -1;
    clickPos_ = 0;
    const int startBar = countInBeats_ > 0 ? -((countInBeats_ + bpb - 1) / bpb) : 0;
    barBeat_ = bpb - 1;  // the first beat advances to beat 0 of startBar
    barNumber_ = startBar - 1;
    lastBeatSample_ = -1;
    countInOut_.store(countInBeats_, std::memory_order_relaxed);
}

void Metronome::startBeat() {
    const int bpb = beatsPerBar_.load(std::memory_order_relaxed);
    const int unit = beatUnit_.load(std::memory_order_relaxed);
    const int64_t index = beat_;
    if (index == countInBeats_) {
        // First real beat after a count-in (or the very first beat without one).
        barBeat_ = 0;
        barNumber_ = 0;
    } else {
        if (++barBeat_ >= bpb) {
            barBeat_ = 0;
            ++barNumber_;
        }
    }
    const bool countIn = index < countInBeats_;
    const bool audible = countIn || enabled_.load(std::memory_order_relaxed);
    if (audible) {
        clickKind_ = static_cast<int>(kindFor(barBeat_, bpb, unit, countIn || accent_.load(std::memory_order_relaxed)));
        clickPos_ = 0;
    }
    lastBeatSample_ = position_;
    ++beat_;
    const int remaining = countInBeats_ > index ? static_cast<int>(countInBeats_ - index) : 0;
    countInOut_.store(remaining, std::memory_order_relaxed);
    beatOut_.store(barBeat_, std::memory_order_relaxed);
    barOut_.store(barNumber_, std::memory_order_relaxed);
}

void Metronome::process(float* x, int frames, int channels) {
    countInEndFrame_ = -1;
    if (frames <= 0) return;
    // ---- control requests ----
    const int restart = restartRequest_.load(std::memory_order_acquire);
    const int countInBars = countInRequest_.exchange(-1, std::memory_order_acq_rel);
    if (countInBars >= 0) {
        restartSeen_ = restart;
        restartGrid(countInBars * beatsPerBar_.load(std::memory_order_relaxed));
    } else if (restart != restartSeen_) {
        restartSeen_ = restart;
        restartGrid(0);
    }
    const bool enabled = enabled_.load(std::memory_order_relaxed);
    const bool countInRunning = running_ && beat_ <= countInBeats_ && countInBeats_ > 0 &&
                                countInOut_.load(std::memory_order_relaxed) > 0;
    if (!enabled && !countInRunning) {
        if (running_) {
            running_ = false;
            beatOut_.store(-1, std::memory_order_relaxed);
            countInOut_.store(0, std::memory_order_relaxed);
        }
        if (clickKind_ < 0) return;  // let a ringing click finish, then go idle
    } else if (!running_) {
        restartGrid(0);
    }
    // ---- tempo change: re-anchor at the most recent beat ----
    const float bpm = bpm_.load(std::memory_order_relaxed);
    if (running_ && bpm != activeBpm_) {
        if (beat_ > 0) {
            anchorSample_ = onsetOf(beat_ - 1);
            anchorBeat_ = beat_ - 1;
        }
        activeBpm_ = bpm;
        period_ = samplesPerBeat(sampleRate_, bpm);
    }
    const float level = level_.load(std::memory_order_relaxed);
    int64_t next = running_ ? onsetOf(beat_) : INT64_MAX;
    for (int f = 0; f < frames; ++f) {
        if (running_ && position_ >= next) {
            const bool endsCountIn = countInBeats_ > 0 && beat_ == countInBeats_;
            startBeat();
            if (endsCountIn) countInEndFrame_ = f;
            if (!enabled && beat_ > countInBeats_) {
                // Count-in finished and the metronome itself is off: stop the grid.
                running_ = false;
                beatOut_.store(-1, std::memory_order_relaxed);
            }
            next = running_ ? onsetOf(beat_) : INT64_MAX;
        }
        if (clickKind_ >= 0) {
            const std::vector<float>& table = clicks_[clickKind_];
            const float v = table[static_cast<size_t>(clickPos_)] * level;
            float* frame = x + static_cast<size_t>(f) * channels;
            for (int c = 0; c < channels; ++c) frame[c] += v;
            if (++clickPos_ >= static_cast<int>(table.size())) clickKind_ = -1;
        }
        if (running_) ++position_;
    }
}

}  // namespace jam
}  // namespace ft
