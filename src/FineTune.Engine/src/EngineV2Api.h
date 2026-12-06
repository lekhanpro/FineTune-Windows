// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// FineTune for Windows — internal C++ interface behind the ABI-2 exports
// (FT_Jam*, FT_*Recording*, FT_GetAppSpectrum, FT_SetSleepFade; see include/FineTuneEngine.h).
//
// Exports.cpp -> ft::Engine (src/Engine.h, worker-thread marshalling) -> the classes below.
// This umbrella header names the whole v2 surface in one place:
//
//   Windows (COM / WASAPI, engine worker thread for control, own RT threads for audio)
//     ft::jam::JamSession        jam/JamSession.h        FT_JamConfigure / Start / Stop / GetStatus
//     ft::jam::RecordingManager  jam/RecordingManager.h  FT_StartRecording / StopRecording / GetRecordingStatus
//     ft::jam::SpectrumHub       = SpectrumService       FT_GetAppSpectrum (Tier B / untapped apps;
//                                                         Tier-A taps own a SpectrumAnalyzer post-EQ)
//     ft::jam::SleepFade         (below)                 FT_SetSleepFade
//     ft::jam::CaptureEndpoint   jam/CaptureEndpoint.h   low-latency capture stream for the jam
//
//   Portable DSP (no Windows headers; MSVC C++20 and g++ -std=c++1z; RT-safe process())
//     JamDspChain, NoiseGate, FreeverbReverb, Ducker, Metronome, YinPitchDetector,
//     SpectrumAnalyzer, WavWriter, RtPointerSlot, GainLinks       (all in jam/, namespace ft::jam)
//
// Threading contract (applies to every class listed):
//   * Control methods (configure/start/stop/startJam/startApp/compute/...) run on the engine
//     worker thread only (COM MTA). Exports never call them directly.
//   * status()/query methods are lock-free or take a non-RT mutex; safe from any non-RT thread.
//   * Nothing here allocates, locks, logs or touches COM on an RT audio thread; parameters
//     reach RT threads through atomics / RtPointerSlot, recordings through SPSC rings.
#pragma once
#include <atomic>
#include <cmath>

#include "../include/FineTuneEngine.h"
#include "../jam/Ducker.h"
#include "../jam/FreeverbReverb.h"
#include "../jam/GainLinks.h"
#include "../jam/JamDspChain.h"
#include "../jam/Metronome.h"
#include "../jam/NoiseGate.h"
#include "../jam/RtPointerSlot.h"
#include "../jam/SpectrumAnalyzer.h"
#include "../jam/WavWriter.h"
#include "../jam/YinPitchDetector.h"

#if defined(_WIN32)
#include "../jam/CaptureEndpoint.h"
#include "../jam/JamSession.h"
#include "../jam/RecordingManager.h"
#include "../jam/SpectrumService.h"
#endif

namespace ft {
namespace jam {

#if defined(_WIN32)
/// Per-app live spectrum provider for FT_GetAppSpectrum (on-demand process-loopback capture,
/// stopped SpectrumService::kIdleMs after the last poll). Name used by the design spec.
using SpectrumHub = SpectrumService;
#endif

/// Sleep-timer fade (FT_SetSleepFade): one process-wide post-DSP multiplier applied by every
/// Tier-A tap per packet (ramped by the tap) and multiplied into Tier-B session volumes by
/// the engine. 1 = off, 0 = silent. Backed by GainLinks::sleepFade(); safe on any thread.
class SleepFade {
public:
    SleepFade() = delete;

    /// Clamps to [0, 1]; non-finite values map to 1 (off). Returns the stored value.
    static float set(float gain01) noexcept {
        float g = std::isfinite(gain01) ? gain01 : 1.0f;
        if (g < 0.0f) g = 0.0f;
        if (g > 1.0f) g = 1.0f;
        GainLinks::sleepFade().store(g, std::memory_order_relaxed);
        return g;
    }

    /// Current multiplier (RT-safe relaxed load).
    static float get() noexcept { return GainLinks::sleepFade().load(std::memory_order_relaxed); }

    /// True while a fade is in effect (gain < 1).
    static bool active() noexcept { return get() < 1.0f; }
};

}  // namespace jam
}  // namespace ft
