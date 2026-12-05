// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "MultiDeviceRenderer.h"

#include <algorithm>

#include "../src/Common.h"
#include "../src/Log.h"

namespace ft {
namespace tap {

namespace {
bool containsUid(const std::vector<std::wstring>& list, const std::wstring& uid) {
    return std::find(list.begin(), list.end(), uid) != list.end();
}
}  // namespace

MultiDeviceRenderer::~MultiDeviceRenderer() { stopAll(); }

void MultiDeviceRenderer::configure(int sourceChannels, double sourceRate) {
    sourceChannels_ = std::max(1, std::min(32, sourceChannels));
    sourceRate_ = sourceRate > 0.0 ? sourceRate : 48000.0;
}

RenderEndpoint* MultiDeviceRenderer::find(const std::wstring& uid) const {
    for (const auto& ep : endpoints_) {
        if (ep->uid() == uid) return ep.get();
    }
    return nullptr;
}

bool MultiDeviceRenderer::isOpen(const std::wstring& uid) const { return find(uid) != nullptr; }

HRESULT MultiDeviceRenderer::open(IMMDevice* device, const std::wstring& uid) {
    if (device == nullptr || uid.empty()) return E_INVALIDARG;
    if (find(uid) != nullptr) return S_OK;
    if (static_cast<int>(endpoints_.size()) >= 2 * FT_MAX_MULTI_DEVICES) return E_OUTOFMEMORY;
    auto ep = std::make_unique<RenderEndpoint>();
    HRESULT hr = ep->open(device, uid, sourceChannels_, sourceRate_);
    if (SUCCEEDED(hr)) hr = ep->start();
    if (FAILED(hr)) {
        FT_LOGW(L"render endpoint %ls failed to open: 0x%08lx", uid.c_str(), static_cast<unsigned long>(hr));
        return hr;
    }
    FT_LOGD(L"render endpoint %ls open (%u Hz, %u ch, %ls)", uid.c_str(), ep->deviceRate(),
            static_cast<unsigned>(ep->deviceChannels()), ep->lowLatency() ? L"IAudioClient3" : L"10 ms");
    endpoints_.push_back(std::move(ep));
    return S_OK;
}

bool MultiDeviceRenderer::swapSet(std::unique_ptr<DestinationSet> next) {
    published_.store(next.get(), std::memory_order_seq_cst);
    const uint64_t gen = generation_.fetch_add(1, std::memory_order_seq_cst) + 1;
    // The producer loads the generation before the set: once it is idle, or has
    // acknowledged a write that started with the new generation, it can no longer hold a
    // pointer to the previous set or to endpoints only that set referenced.
    const uint64_t deadline = steadyMs() + kAckTimeoutMs;
    bool safe = true;
    while (inWrite_.load(std::memory_order_seq_cst) && acknowledged_.load(std::memory_order_seq_cst) < gen) {
        if (steadyMs() > deadline) {
            FT_LOGW(L"destination swap: producer did not acknowledge within %u ms; retiring old set", kAckTimeoutMs);
            safe = false;
            break;
        }
        Sleep(1);
    }
    if (current_) {
        if (safe) {
            current_.reset();
        } else {
            retiredSets_.push_back(std::move(current_));
        }
    }
    current_ = std::move(next);
    if (safe) freeRetired();
    return safe;
}

void MultiDeviceRenderer::freeRetired() {
    // Called only after an acknowledged swap: the producer now uses a set that references
    // none of the retired endpoints, and no retired set.
    retiredSets_.clear();
    retiredEndpoints_.clear();
}

std::unique_ptr<MultiDeviceRenderer::DestinationSet> MultiDeviceRenderer::buildSet(const std::vector<std::wstring>& uids,
                                                                                   std::vector<std::wstring>& used) const {
    auto next = std::make_unique<DestinationSet>();
    used.clear();
    for (const auto& uid : uids) {
        RenderEndpoint* ep = find(uid);
        if (ep == nullptr || next->count >= FT_MAX_MULTI_DEVICES || containsUid(used, uid)) continue;
        next->endpoints[next->count++] = ep;
        used.push_back(uid);
    }
    return next;
}

void MultiDeviceRenderer::destroyExcept(const std::vector<std::wstring>& keep, bool safe) {
    for (auto it = endpoints_.begin(); it != endpoints_.end();) {
        if (containsUid(keep, (*it)->uid())) {
            ++it;
            continue;
        }
        (*it)->stop();
        if (!safe) retiredEndpoints_.push_back(std::move(*it));
        it = endpoints_.erase(it);
    }
}

void MultiDeviceRenderer::publish(const std::vector<std::wstring>& uids) {
    std::vector<std::wstring> used;
    auto next = buildSet(uids, used);
    const bool safe = swapSet(std::move(next));
    publishedUids_ = used;
    // Endpoints that are no longer published cannot be reached by the producer now.
    destroyExcept(used, safe);
}

void MultiDeviceRenderer::remove(const std::wstring& uid) {
    std::vector<std::wstring> keepPublished;
    for (const auto& u : publishedUids_) {
        if (u != uid) keepPublished.push_back(u);
    }
    bool safe = true;
    if (keepPublished.size() != publishedUids_.size()) {
        std::vector<std::wstring> used;
        auto next = buildSet(keepPublished, used);
        safe = swapSet(std::move(next));
        publishedUids_ = used;
    }
    // Destroy only `uid`: keep every other open endpoint (e.g. opened for a pending switch).
    std::vector<std::wstring> keepOpen;
    for (const auto& ep : endpoints_) {
        if (ep->uid() != uid) keepOpen.push_back(ep->uid());
    }
    destroyExcept(keepOpen, safe);
}

void MultiDeviceRenderer::stopAll() {
    const bool safe = swapSet(std::make_unique<DestinationSet>());
    publishedUids_.clear();
    destroyExcept(std::vector<std::wstring>(), safe);
    if (!safe) {
        // Last resort (renderer being torn down while a producer is stuck): the owner stops
        // the producer before destroying the renderer, so freeing here is the only option.
        FT_LOGW(L"multi-device renderer: freeing %u retired endpoint(s) after an unacknowledged swap",
                static_cast<unsigned>(retiredEndpoints_.size()));
    }
    freeRetired();
}

std::vector<std::wstring> MultiDeviceRenderer::publishedUids() const { return publishedUids_; }

std::vector<std::wstring> MultiDeviceRenderer::failedUids() const {
    std::vector<std::wstring> failed;
    for (const auto& ep : endpoints_) {
        if (ep->failed()) failed.push_back(ep->uid());
    }
    return failed;
}

void MultiDeviceRenderer::write(const float* interleaved, uint32_t frames) {
    inWrite_.store(true, std::memory_order_seq_cst);
    const uint64_t gen = generation_.load(std::memory_order_seq_cst);
    const DestinationSet* set = published_.load(std::memory_order_seq_cst);
    if (set != nullptr) {
        for (int i = 0; i < set->count; ++i) {
            // A full ring drops the newest frames; the drift compensator re-centers the fill.
            set->endpoints[i]->ring().writeFrames(interleaved, frames, static_cast<size_t>(sourceChannels_));
        }
    }
    acknowledged_.store(gen, std::memory_order_seq_cst);
    inWrite_.store(false, std::memory_order_seq_cst);
}

}  // namespace tap
}  // namespace ft
