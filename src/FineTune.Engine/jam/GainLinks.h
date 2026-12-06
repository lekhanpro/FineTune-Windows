// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Process-wide gain links read by RT threads (portable).
//
//   sleepFade()       — FT_SetSleepFade global post-DSP multiplier (1 = off).
//   jamBackingGain()  — Jam Room backing-track gain (level * mute * duck), written by the jam
//                       capture RT thread, read by the RT thread of the backing app's tap.
// Plain atomics with process lifetime: safe to read from any RT thread at any time.
#pragma once
#include <atomic>

namespace ft {
namespace jam {

struct GainLinks {
    static std::atomic<float>& sleepFade() {
        static std::atomic<float> value(1.0f);
        return value;
    }
    static std::atomic<float>& jamBackingGain() {
        static std::atomic<float> value(1.0f);
        return value;
    }
};

}  // namespace jam
}  // namespace ft
