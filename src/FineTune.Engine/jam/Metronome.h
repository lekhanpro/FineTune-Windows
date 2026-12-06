// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Jam Room metronome (portable).
//
// Sample-accurate click track. Beat k of the current tempo segment starts exactly at
//     anchorSample + llround((k - anchorBeat) * sampleRate * 60 / bpm)
// samples after the grid started, independent of the host block size (no accumulated
// rounding drift). A tempo change re-anchors the grid at the most recent beat.
// Clicks are synthesized in prepare() (cosine-phase tone burst with an exponential decay:
// accent 1.6 kHz, secondary accent 1.25 kHz, normal 1 kHz) so the first sample of every
// click is non-zero and onsets are measurable.
// Time signatures: beatsPerBar 1..12 over beatUnit 4 or 8. Compound x/8 meters (6, 9, 12
// beats) get a secondary accent every 3 beats.
// Count-in: requestCountIn(bars) restarts the grid; the next bars*beatsPerBar beats are
// count-in beats (audible even when the metronome itself is disabled), reported with a
// negative bar number; countingIn() turns false exactly at the first beat after them.
// Threading: prepare() control thread (allocates); setters/requests one control thread
// (atomics); process() one RT thread; status getters any thread.
#pragma once
#include <atomic>
#include <cstdint>
#include <vector>

namespace ft {
namespace jam {

class Metronome {
public:
    static constexpr float kMinBpm = 30.0f;
    static constexpr float kMaxBpm = 300.0f;
    static constexpr int kMaxBeatsPerBar = 12;
    static constexpr double kClickMs = 40.0;
    static constexpr double kClickDecayMs = 9.0;
    static constexpr double kAccentHz = 1600.0;
    static constexpr double kSecondaryHz = 1250.0;
    static constexpr double kNormalHz = 1000.0;
    static constexpr float kAccentGain = 1.0f;
    static constexpr float kSecondaryGain = 0.75f;
    static constexpr float kNormalGain = 0.6f;

    enum class ClickKind : int { Normal = 0, Secondary = 1, Accent = 2 };

    Metronome();

    /// Control thread, stream stopped: synthesizes the click tables and resets the grid.
    void prepare(double sampleRate);

    void setEnabled(bool enabled);
    void setTempo(float bpm);                         // clamped to [30, 300]
    void setTimeSignature(int beatsPerBar, int beatUnit);
    void setAccentFirstBeat(bool accent) { accent_.store(accent, std::memory_order_relaxed); }
    void setLevel(float level01);                     // 0..1 linear
    /// Restart the grid at the next process() call (beat 0 of bar 0 at its first sample).
    void requestRestart() { restartRequest_.fetch_add(1, std::memory_order_acq_rel); }
    /// Restart with `bars` count-in bars (0 cancels a pending/running count-in).
    void requestCountIn(int bars);

    /// RT: adds the click into `interleaved` (all channels) and advances the grid when the
    /// metronome is enabled or a count-in runs. Silent otherwise.
    void process(float* interleaved, int frames, int channels);

    // ---- status (any thread) ----
    bool enabled() const { return enabled_.load(std::memory_order_relaxed); }
    /// Beat within the bar (0-based) of the most recent beat; -1 when idle.
    int beatInBar() const { return beatOut_.load(std::memory_order_relaxed); }
    /// Bar of the most recent beat; negative during count-in (-bars .. -1).
    int bar() const { return barOut_.load(std::memory_order_relaxed); }
    int countInBeatsRemaining() const { return countInOut_.load(std::memory_order_relaxed); }
    bool countingIn() const { return countInOut_.load(std::memory_order_relaxed) > 0; }
    /// Grid sample of the most recent beat onset (-1 when idle). RT thread (or after
    /// process() returned on the same thread) only.
    int64_t lastBeatSample() const { return lastBeatSample_; }
    /// Frame index within the last process() block at which a count-in ended (the first
    /// real beat), -1 when it did not end in that block. RT thread only.
    int countInEndFrame() const { return countInEndFrame_; }
    float tempo() const { return bpm_.load(std::memory_order_relaxed); }
    int beatsPerBar() const { return beatsPerBar_.load(std::memory_order_relaxed); }
    double sampleRate() const { return sampleRate_; }

    // ---- pure helpers ----
    static double samplesPerBeat(double sampleRate, double bpm) { return sampleRate * 60.0 / bpm; }
    /// Onset of beat k (k >= 0) for a constant tempo starting at sample 0.
    static int64_t beatOnset(int64_t k, double sampleRate, double bpm);
    static ClickKind kindFor(int beatInBar, int beatsPerBar, int beatUnit, bool accentFirst);

private:
    void restartGrid(int countInBeats);
    void startBeat();
    int64_t onsetOf(int64_t beat) const;

    double sampleRate_;
    std::vector<float> clicks_[3];

    std::atomic<bool> enabled_;
    std::atomic<float> bpm_;
    std::atomic<int> beatsPerBar_;
    std::atomic<int> beatUnit_;
    std::atomic<bool> accent_;
    std::atomic<float> level_;
    std::atomic<int> restartRequest_;
    std::atomic<int> countInRequest_;   // -1 none, else bars
    std::atomic<int> beatOut_;
    std::atomic<int> barOut_;
    std::atomic<int> countInOut_;

    // RT state
    int restartSeen_;
    bool running_;
    int64_t position_;       // grid samples elapsed
    int64_t beat_;           // index of the next beat to start
    int64_t anchorSample_;
    int64_t anchorBeat_;
    double period_;          // samples per beat for the current segment
    float activeBpm_;
    int countInBeats_;       // count-in beats of the current grid (beats [0, countInBeats_))
    int clickKind_;          // click being played (-1 none)
    int clickPos_;
    int barBeat_;            // beat-in-bar counter (handles time-signature changes mid-run)
    int barNumber_;
    int64_t lastBeatSample_;
    int countInEndFrame_;
};

}  // namespace jam
}  // namespace ft
