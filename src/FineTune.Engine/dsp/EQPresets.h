// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
// The 20 built-in 10-band EQ presets (spec §3 Stage 2), grouped in 5 categories.
#pragma once

namespace ft {
namespace dsp {

enum class EQPresetCategory : int {
    Utility = 0,
    Speech = 1,
    Listening = 2,
    Music = 3,
    Media = 4
};

struct EQPresetDefinition {
    const char* id;          // stable persistence id (matches the C# EQPreset enum raw value)
    const char* name;        // display name
    EQPresetCategory category;
    float gainsDb[10];       // 31.25 Hz .. 16 kHz
};

constexpr int kEQPresetCount = 20;

constexpr EQPresetDefinition kEQPresets[kEQPresetCount] = {
    // Utility
    {"flat", "Flat", EQPresetCategory::Utility, {0, 0, 0, 0, 0, 0, 0, 0, 0, 0}},
    {"bassBoost", "Bass Boost", EQPresetCategory::Utility, {6, 6, 5, -1, 0, 0, 0, 0, 0, 0}},
    {"bassCut", "Bass Cut", EQPresetCategory::Utility, {-6, -5, -4, -2, 0, 0, 0, 0, 0, 0}},
    {"trebleBoost", "Treble Boost", EQPresetCategory::Utility, {0, 0, 0, 0, 0, 0, 2, 4, 5, 6}},
    // Speech
    {"vocalClarity", "Vocal Clarity", EQPresetCategory::Speech, {-4, -2, -1, -3, 0, 2, 4, 4, 1, 0}},
    {"podcast", "Podcast", EQPresetCategory::Speech, {-6, -4, -2, -1, 0, 2, 4, 3, 1, 0}},
    {"spokenWord", "Spoken Word", EQPresetCategory::Speech, {-8, -6, -3, -2, 0, 2, 4, 4, 2, 0}},
    // Listening
    {"loudness", "Loudness", EQPresetCategory::Listening, {5, 4, 2, 0, -2, -2, 0, 2, 4, 5}},
    {"lateNight", "Late Night", EQPresetCategory::Listening, {-6, -4, -2, 0, 0, 1, 2, 2, 1, 0}},
    {"smallSpeakers", "Small Speakers", EQPresetCategory::Listening, {3, 4, 5, 2, 0, 1, 2, 2, 1, 0}},
    // Music
    {"rock", "Rock", EQPresetCategory::Music, {4, 3, 2, 0, -1, 0, 2, 3, 2, 1}},
    {"pop", "Pop", EQPresetCategory::Music, {3, 3, 2, 0, -1, 1, 2, 3, 3, 4}},
    {"electronic", "Electronic", EQPresetCategory::Music, {7, 6, 4, 0, -2, -2, 1, 3, 4, 3}},
    {"jazz", "Jazz", EQPresetCategory::Music, {3, 2, 1, 0, 0, 0, 1, 2, 2, 1}},
    {"classical", "Classical", EQPresetCategory::Music, {0, 0, 0, 0, 0, 0, 1, 2, 2, 2}},
    {"hipHop", "Hip-Hop", EQPresetCategory::Music, {6, 5, 4, 0, -1, 0, 2, 3, 4, 3}},
    {"rnb", "R&B", EQPresetCategory::Music, {4, 4, 3, 1, -1, 0, 2, 3, 3, 2}},
    {"deep", "Deep", EQPresetCategory::Music, {5, 6, 4, 1, -2, -2, 0, 1, 2, 1}},
    {"acoustic", "Acoustic", EQPresetCategory::Music, {0, 1, 2, 2, 1, 0, 1, 2, 2, 1}},
    // Media
    {"movie", "Movie", EQPresetCategory::Media, {4, 4, 3, -1, -1, 1, 3, 3, 2, 1}},
};

inline const char* eqPresetCategoryName(EQPresetCategory c) {
    switch (c) {
        case EQPresetCategory::Utility: return "Utility";
        case EQPresetCategory::Speech: return "Speech";
        case EQPresetCategory::Listening: return "Listening";
        case EQPresetCategory::Music: return "Music";
        case EQPresetCategory::Media: return "Media";
    }
    return "Utility";
}

}  // namespace dsp
}  // namespace ft
