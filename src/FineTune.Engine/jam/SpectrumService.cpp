// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "SpectrumService.h"

#include <algorithm>

#include "../src/Log.h"

namespace ft {
namespace jam {

void SpectrumService::onPacket(void* context, const float* interleaved, uint32_t frames) {
    Entry* e = static_cast<Entry*>(context);
    e->analyzer.push(interleaved, static_cast<int>(frames), static_cast<int>(e->tap.channels()));
}

FT_RESULT SpectrumService::compute(const std::wstring& appId, const std::vector<DWORD>& rootPids, uint32_t sampleRate,
                                   float* bins, int32_t count) {
    std::fill(bins, bins + count, 0.0f);
    if (!tap::ProcessLoopbackTap::isSupported()) return FT_E_UNSUPPORTED;
    const std::wstring key = toLower(appId);
    auto it = entries_.find(key);
    if (rootPids.empty()) {
        if (it != entries_.end()) entries_.erase(it);
        return FT_E_NOT_FOUND;
    }
    const uint64_t now = steadyMs();
    if (it == entries_.end()) it = entries_.emplace(key, std::make_unique<Entry>()).first;
    Entry& e = *it->second;
    // The captured process group went away (or changed): reopen on the current root.
    if (e.running && (e.tap.failed() || std::find(rootPids.begin(), rootPids.end(), e.pid) == rootPids.end())) {
        e.tap.stop();
        e.running = false;
    }
    if (!e.running && now >= e.retryAfter) {
        const uint32_t rate = sampleRate >= 8000 && sampleRate <= 384000 ? sampleRate : 48000;
        for (DWORD pid : rootPids) {
            if (FAILED(e.tap.open(pid, rate, 2))) continue;
            e.analyzer.prepare(static_cast<double>(rate));
            e.analyzer.setEnabled(true);
            if (FAILED(e.tap.start(&SpectrumService::onPacket, &e))) {
                e.tap.stop();
                continue;
            }
            e.pid = pid;
            e.running = true;
            break;
        }
        if (!e.running) {
            e.retryAfter = now + kRetryMs;
            FT_LOGD(L"spectrum: loopback for %ls unavailable", appId.c_str());
        }
    }
    const bool stale = e.lastRequest == 0 || now - e.lastRequest > kStaleMs;
    e.lastRequest = now;
    if (e.running) e.analyzer.compute(bins, count, stale);
    return FT_OK;
}

void SpectrumService::sweep() {
    const uint64_t now = steadyMs();
    for (auto it = entries_.begin(); it != entries_.end();) {
        if (now - it->second->lastRequest > kIdleMs) {
            it->second->tap.stop();
            it = entries_.erase(it);
        } else {
            ++it;
        }
    }
}

void SpectrumService::shutdown() {
    for (auto& kv : entries_) kv.second->tap.stop();
    entries_.clear();
}

}  // namespace jam
}  // namespace ft
