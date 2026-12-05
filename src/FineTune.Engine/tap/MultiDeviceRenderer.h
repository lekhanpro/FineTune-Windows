// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// Fan-out of one processed app stream to 1..FT_MAX_MULTI_DEVICES render endpoints
// (spec §2 Tier A step 3, Single and Multi mode). Each destination owns an SPSC ring and a
// DriftCompensator (inside RenderEndpoint), so USB/BT/built-in DACs with independent
// clocks never drift out of sync or glitch.
//
// Destination-set publication (control thread -> RT producer) is lock-free: an immutable
// DestinationSet is published with an atomic pointer swap plus a generation counter; the
// producer acknowledges the generation it used, and the control thread only destroys a
// removed endpoint (and the previous set) after the producer is provably no longer
// touching it. If the producer does not acknowledge in time, removed endpoints and sets
// are retired (stopped, but kept allocated) and freed after the next acknowledged swap or
// in stopAll(), so the RT thread can never touch freed memory.
#pragma once
#include <atomic>
#include <cstdint>
#include <memory>
#include <string>
#include <vector>

#include "../include/FineTuneEngine.h"
#include "RenderEndpoint.h"

namespace ft {
namespace tap {

class MultiDeviceRenderer {
public:
    static constexpr uint32_t kAckTimeoutMs = 500;

    MultiDeviceRenderer() = default;
    ~MultiDeviceRenderer();
    MultiDeviceRenderer(const MultiDeviceRenderer&) = delete;
    MultiDeviceRenderer& operator=(const MultiDeviceRenderer&) = delete;

    /// Control thread: format of the producer stream (fixed for the renderer's lifetime).
    void configure(int sourceChannels, double sourceRate);

    /// Control thread: opens + starts a destination (it renders silence until published).
    /// No-op when already open.
    HRESULT open(IMMDevice* device, const std::wstring& uid);
    /// Control thread: atomically switches the producer to exactly `uids` (must be open),
    /// then stops and destroys every open endpoint not in `uids`.
    void publish(const std::vector<std::wstring>& uids);
    /// Control thread: unpublishes, stops and destroys one endpoint (e.g. failed). Other
    /// endpoints - published, or opened for a pending switch - are left untouched.
    void remove(const std::wstring& uid);
    /// Control thread: unpublishes and destroys everything. Call after the producer stopped
    /// (or accept that a still-running producer simply writes nowhere).
    void stopAll();

    bool isOpen(const std::wstring& uid) const;
    std::vector<std::wstring> publishedUids() const;
    std::vector<std::wstring> failedUids() const;
    int sourceChannels() const { return sourceChannels_; }
    double sourceRate() const { return sourceRate_; }

    /// RT producer: writes `frames` interleaved frames to every published destination.
    void write(const float* interleaved, uint32_t frames);

private:
    struct DestinationSet {
        int count = 0;
        RenderEndpoint* endpoints[FT_MAX_MULTI_DEVICES] = {};
    };

    /// Publishes `next`. Returns true when the producer provably no longer uses the
    /// previous set (it is then freed); false when it was retired instead.
    bool swapSet(std::unique_ptr<DestinationSet> next);
    std::unique_ptr<DestinationSet> buildSet(const std::vector<std::wstring>& uids, std::vector<std::wstring>& used) const;
    /// Stops and destroys every endpoint whose uid is not in `keep`; retires them instead
    /// of freeing when `safe` is false.
    void destroyExcept(const std::vector<std::wstring>& keep, bool safe);
    void freeRetired();
    RenderEndpoint* find(const std::wstring& uid) const;

    int sourceChannels_ = 2;
    double sourceRate_ = 48000.0;
    std::vector<std::unique_ptr<RenderEndpoint>> endpoints_;  // control-thread owned
    std::unique_ptr<DestinationSet> current_;                  // owner of the published set
    std::vector<std::wstring> publishedUids_;
    std::vector<std::unique_ptr<DestinationSet>> retiredSets_;       // possibly still seen by the producer
    std::vector<std::unique_ptr<RenderEndpoint>> retiredEndpoints_;  // stopped, possibly still written

    std::atomic<DestinationSet*> published_{nullptr};
    std::atomic<uint64_t> generation_{0};
    std::atomic<uint64_t> acknowledged_{0};
    std::atomic<bool> inWrite_{false};
};

}  // namespace tap
}  // namespace ft
