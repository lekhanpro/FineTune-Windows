// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
#include "SpscRingBuffer.h"

#include <cstring>

namespace ft {
namespace tap {

SpscRingBuffer::SpscRingBuffer() : capacity_(0), mask_(0), writeIndex_(0), readIndex_(0) {
    std::memset(pad0_, 0, sizeof(pad0_));
    std::memset(pad1_, 0, sizeof(pad1_));
    std::memset(pad2_, 0, sizeof(pad2_));
}

size_t SpscRingBuffer::nextPowerOfTwo(size_t v) {
    size_t p = 1;
    while (p < v) {
        const size_t next = p << 1;
        if (next == 0) return p;  // overflow guard
        p = next;
    }
    return p;
}

bool SpscRingBuffer::prepare(size_t minCapacitySamples) {
    if (minCapacitySamples < 2) minCapacitySamples = 2;
    const size_t cap = nextPowerOfTwo(minCapacitySamples);
    if (cap < minCapacitySamples) return false;
    buffer_.assign(cap, 0.0f);
    capacity_ = cap;
    mask_ = cap - 1;
    reset();
    return true;
}

void SpscRingBuffer::reset() {
    writeIndex_.store(0, std::memory_order_relaxed);
    readIndex_.store(0, std::memory_order_release);
}

size_t SpscRingBuffer::availableRead() const {
    const size_t w = writeIndex_.load(std::memory_order_acquire);
    const size_t r = readIndex_.load(std::memory_order_relaxed);
    return w - r;
}

size_t SpscRingBuffer::availableWrite() const {
    const size_t w = writeIndex_.load(std::memory_order_relaxed);
    const size_t r = readIndex_.load(std::memory_order_acquire);
    return capacity_ - (w - r);
}

size_t SpscRingBuffer::write(const float* data, size_t count) {
    if (capacity_ == 0 || count == 0) return 0;
    const size_t w = writeIndex_.load(std::memory_order_relaxed);
    const size_t r = readIndex_.load(std::memory_order_acquire);
    const size_t space = capacity_ - (w - r);
    const size_t n = count < space ? count : space;
    if (n == 0) return 0;
    const size_t start = w & mask_;
    const size_t first = (capacity_ - start) < n ? (capacity_ - start) : n;
    if (data != nullptr) {
        std::memcpy(&buffer_[start], data, first * sizeof(float));
        if (n > first) std::memcpy(&buffer_[0], data + first, (n - first) * sizeof(float));
    } else {
        std::memset(&buffer_[start], 0, first * sizeof(float));
        if (n > first) std::memset(&buffer_[0], 0, (n - first) * sizeof(float));
    }
    writeIndex_.store(w + n, std::memory_order_release);
    return n;
}

size_t SpscRingBuffer::writeFrames(const float* data, size_t frames, size_t channels) {
    if (channels == 0) return 0;
    const size_t fit = availableWrite() / channels;
    const size_t n = frames < fit ? frames : fit;
    if (n == 0) return 0;
    write(data, n * channels);
    return n;
}

size_t SpscRingBuffer::writeSilence(size_t count) { return write(nullptr, count); }

size_t SpscRingBuffer::read(float* dest, size_t count) {
    if (capacity_ == 0 || count == 0) return 0;
    const size_t r = readIndex_.load(std::memory_order_relaxed);
    const size_t w = writeIndex_.load(std::memory_order_acquire);
    const size_t avail = w - r;
    const size_t n = count < avail ? count : avail;
    if (n == 0) return 0;
    const size_t start = r & mask_;
    const size_t first = (capacity_ - start) < n ? (capacity_ - start) : n;
    if (dest != nullptr) {
        std::memcpy(dest, &buffer_[start], first * sizeof(float));
        if (n > first) std::memcpy(dest + first, &buffer_[0], (n - first) * sizeof(float));
    }
    readIndex_.store(r + n, std::memory_order_release);
    return n;
}

size_t SpscRingBuffer::readFrames(float* dest, size_t frames, size_t channels) {
    if (channels == 0) return 0;
    const size_t have = availableRead() / channels;
    const size_t n = frames < have ? frames : have;
    if (n == 0) return 0;
    read(dest, n * channels);
    return n;
}

size_t SpscRingBuffer::discard(size_t count) { return read(nullptr, count); }

}  // namespace tap
}  // namespace ft
