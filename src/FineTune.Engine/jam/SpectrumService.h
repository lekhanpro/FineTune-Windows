// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// Live spectrum for apps that have no Tier-A tap (Tier B, or a process the tap could not
// serve): a dedicated tap::ProcessLoopbackTap per app feeds a SpectrumAnalyzer. Captures
// start on the first request and stop kIdleMs after the last one (sweep()), so nothing
// runs while the EQ panel is closed. Engine worker thread only (the FFT runs on the worker,
// never on the loopback RT thread).
#pragma once
#include <cstdint>
#include <map>
#include <memory>
#include <string>
#include <vector>

#include "../include/FineTuneEngine.h"
#include "../src/Common.h"
#include "../tap/ProcessLoopbackTap.h"
#include "SpectrumAnalyzer.h"

namespace ft {
namespace jam {

class SpectrumService {
public:
    static constexpr uint64_t kIdleMs = 2000;
    static constexpr uint64_t kStaleMs = 500;
    static constexpr uint64_t kRetryMs = 3000;

    SpectrumService() = default;
    ~SpectrumService() { shutdown(); }
    SpectrumService(const SpectrumService&) = delete;
    SpectrumService& operator=(const SpectrumService&) = delete;

    /// Computes `count` bins for appId from its loopback capture (opened on demand at
    /// `sampleRate`). Returns FT_E_NOT_FOUND without pids, FT_E_UNSUPPORTED below build
    /// 20348; bins are zero until audio arrives.
    FT_RESULT compute(const std::wstring& appId, const std::vector<DWORD>& rootPids, uint32_t sampleRate, float* bins,
                      int32_t count);
    /// Stops captures that were not polled for kIdleMs.
    void sweep();
    void shutdown();

private:
    struct Entry {
        tap::ProcessLoopbackTap tap;
        SpectrumAnalyzer analyzer;
        DWORD pid = 0;
        bool running = false;
        uint64_t lastRequest = 0;
        uint64_t retryAfter = 0;
    };
    static void onPacket(void* context, const float* interleaved, uint32_t frames);

    std::map<std::wstring, std::unique_ptr<Entry>> entries_;  // by lowercase app id
};

}  // namespace jam
}  // namespace ft
