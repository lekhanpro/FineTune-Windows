// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
// Lock-free single-producer / single-consumer float ring buffer.
//   * Capacity is rounded up to a power of two and preallocated in prepare() (non-RT).
//   * write()/writeFrames() may only be called by the one producer thread, read()/
//     readFrames()/discard() only by the one consumer thread; both are wait-free and
//     allocation-free. Indices are free-running unsigned counters (wrap-safe).
//   * The producer publishes with release, the consumer observes with acquire.
#pragma once
#include <atomic>
#include <cstddef>
#include <vector>

namespace ft {
namespace tap {

class SpscRingBuffer {
public:
    SpscRingBuffer();

    SpscRingBuffer(const SpscRingBuffer&) = delete;
    SpscRingBuffer& operator=(const SpscRingBuffer&) = delete;

    /// Non-RT, no concurrent producer/consumer. Allocates max(minCapacity, 2) rounded up
    /// to a power of two samples and empties the buffer. Returns false on bad size.
    bool prepare(size_t minCapacitySamples);

    /// Empty the buffer. Only when producer and consumer are both idle.
    void reset();

    size_t capacity() const { return capacity_; }
    /// Samples readable (consumer view; exact for the consumer, conservative otherwise).
    size_t availableRead() const;
    /// Samples writable (producer view).
    size_t availableWrite() const;

    /// Producer: writes up to `count` samples; returns how many were written.
    size_t write(const float* data, size_t count);
    /// Producer: writes only whole frames; returns frames written.
    size_t writeFrames(const float* data, size_t frames, size_t channels);
    /// Producer: writes `count` zero samples (or fewer if full); returns written.
    size_t writeSilence(size_t count);

    /// Consumer: reads up to `count` samples; returns how many were read.
    size_t read(float* dest, size_t count);
    /// Consumer: reads only whole frames; returns frames read.
    size_t readFrames(float* dest, size_t frames, size_t channels);
    /// Consumer: drops up to `count` samples; returns how many were dropped.
    size_t discard(size_t count);

    /// Utility: smallest power of two >= v (v >= 1).
    static size_t nextPowerOfTwo(size_t v);

private:
    std::vector<float> buffer_;
    size_t capacity_;
    size_t mask_;
    char pad0_[64];
    std::atomic<size_t> writeIndex_;  // producer-owned
    char pad1_[64];
    std::atomic<size_t> readIndex_;   // consumer-owned
    char pad2_[64];
};

}  // namespace tap
}  // namespace ft
