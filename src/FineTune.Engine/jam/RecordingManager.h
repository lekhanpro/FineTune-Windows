// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// Recorder (Windows): WAV (32-bit float, stereo) recordings of
//   * Jam Room sources — processed input, backing track, or their mix (JamSession sinks),
//   * any app — its own tap::ProcessLoopbackTap (Tier A and Tier B).
// Every recording owns SPSC rings that exactly one RT thread fills; a single writer thread
// drains them every 20 ms into a WavWriter (no file I/O ever happens on an RT thread) and
// rewrites the header every 2 s so an interrupted file stays playable. Stop finalizes
// synchronously. The 16 most recent finished recordings stay queryable.
// Control methods run on the engine worker; status() on any thread.
#pragma once
#include <atomic>
#include <condition_variable>
#include <cstdint>
#include <memory>
#include <mutex>
#include <string>
#include <thread>
#include <vector>

#include "../include/FineTuneEngine.h"
#include "../src/Common.h"
#include "../tap/ProcessLoopbackTap.h"
#include "JamSession.h"
#include "WavWriter.h"

namespace ft {
namespace jam {

class RecordingManager {
public:
    static constexpr int kKeepFinished = 16;
    static constexpr double kRingSeconds = 4.0;
    static constexpr uint32_t kWriterTickMs = 20;
    static constexpr uint64_t kHeaderRefreshMs = 2000;
    static constexpr double kMixMaxSkewSeconds = 0.25;
    static constexpr int kMaxCountInBars = 4;

    RecordingManager();
    ~RecordingManager();
    RecordingManager(const RecordingManager&) = delete;
    RecordingManager& operator=(const RecordingManager&) = delete;

    /// Jam source (FT_REC_SOURCE_JAM_*); the jam must be running.
    FT_RESULT startJam(JamSession& jam, int32_t source, int32_t countInBars, const std::wstring& path, int32_t* id);
    /// App source: process loopback of the first capturable root pid at `sampleRate`.
    FT_RESULT startApp(const std::wstring& appId, const std::vector<DWORD>& rootPids, uint32_t sampleRate,
                       const std::wstring& path, int32_t* id);
    FT_RESULT stop(int32_t id);
    FT_RESULT status(int32_t id, FT_RecordingStatus* out);

    /// Worker, periodically and after jam changes: finalizes recordings whose source is gone
    /// (jam stopped/restarted, loopback failed) or whose writer failed.
    void reconcile(JamSession* jam);
    /// Finalizes every active recording (engine shutdown).
    void shutdown();

    /// %USERPROFILE%\Music\FineTune Jams\FineTune <label> yyyy-MM-dd HH-mm-ss.wav (folder
    /// created; " (n)" appended when the name exists). Empty on failure.
    static std::wstring defaultPath(const std::wstring& label);

private:
    struct Recording {
        int32_t id = 0;
        int32_t source = 0;
        std::wstring path;
        uint32_t sampleRate = 0;
        RecordSink input;    // jam input, or the app loopback
        RecordSink backing;  // jam backing (backing / mix)
        bool usesInput = false;
        bool usesBacking = false;
        JamSession* jam = nullptr;
        uint64_t jamGeneration = 0;
        std::unique_ptr<tap::ProcessLoopbackTap> app;
        WavWriter wav;
        bool active = false;   // guarded by mutex_
        uint64_t lastHeaderMs = 0;
        std::vector<float> a, b;  // writer scratch
        std::atomic<int32_t> state{FT_REC_STATE_RECORDING};
        std::atomic<uint64_t> frames{0};
        std::atomic<float> peak{0.0f};
        std::atomic<int32_t> error{0};
        std::atomic<bool> writerFailed{false};
    };

    static void onAppPacket(void* context, const float* interleaved, uint32_t frames);
    FT_RESULT begin(std::unique_ptr<Recording> rec, int32_t* id);
    void ensureWriter();
    void writerThread();
    /// mutex_ held. Drains what is queued; `final` also flushes the unmatched mix remainder.
    void drain(Recording& r, bool final);
    void writeFrames(Recording& r, const float* x, size_t frames);
    /// mutex_ held. Detaches the producers, drains, closes the file.
    void finalize(Recording& r, int32_t endState, int32_t error);
    void prune();
    Recording* find(int32_t id);

    std::mutex mutex_;
    std::vector<std::unique_ptr<Recording>> recordings_;
    int32_t nextId_ = 1;
    std::thread writer_;
    UniqueHandle writerStop_;
};

}  // namespace jam
}  // namespace ft
