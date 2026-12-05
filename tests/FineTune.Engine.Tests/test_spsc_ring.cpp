// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. SpscRingBuffer (single-threaded interleaving simulation;
// std::thread is unavailable in the local toolchain, the CI build covers the same API).
#include <vector>

#include "../../src/FineTune.Engine/tap/SpscRingBuffer.h"
#include "ft_test.h"
#include "test_util.h"

using ft::tap::SpscRingBuffer;

TEST(SpscRing_PowerOfTwoCapacity) {
    SpscRingBuffer r;
    CHECK(r.prepare(1000));
    CHECK_EQ(r.capacity(), static_cast<size_t>(1024));
    CHECK(r.prepare(1024));
    CHECK_EQ(r.capacity(), static_cast<size_t>(1024));
    CHECK(r.prepare(1));
    CHECK_EQ(r.capacity(), static_cast<size_t>(2));
    CHECK_EQ(SpscRingBuffer::nextPowerOfTwo(3), static_cast<size_t>(4));
    CHECK_EQ(SpscRingBuffer::nextPowerOfTwo(65537), static_cast<size_t>(131072));
    CHECK_EQ(r.availableRead(), static_cast<size_t>(0));
    CHECK_EQ(r.availableWrite(), static_cast<size_t>(2));
}

TEST(SpscRing_FullEmptyAndPartial) {
    SpscRingBuffer r;
    r.prepare(8);
    float data[12];
    for (int i = 0; i < 12; ++i) data[i] = static_cast<float>(i);
    CHECK_EQ(r.write(data, 12), static_cast<size_t>(8));  // only 8 fit
    CHECK_EQ(r.availableWrite(), static_cast<size_t>(0));
    CHECK_EQ(r.write(data, 1), static_cast<size_t>(0));
    float out[12] = {0};
    CHECK_EQ(r.read(out, 5), static_cast<size_t>(5));
    for (int i = 0; i < 5; ++i) CHECK_EQ(out[i], static_cast<float>(i));
    CHECK_EQ(r.write(data + 8, 4), static_cast<size_t>(4));  // wraps around
    CHECK_EQ(r.read(out, 12), static_cast<size_t>(7));
    const float expected[7] = {5, 6, 7, 8, 9, 10, 11};
    for (int i = 0; i < 7; ++i) CHECK_EQ(out[i], expected[i]);
    CHECK_EQ(r.read(out, 1), static_cast<size_t>(0));
    // Silence + discard.
    CHECK_EQ(r.writeSilence(3), static_cast<size_t>(3));
    CHECK_EQ(r.discard(2), static_cast<size_t>(2));
    CHECK_EQ(r.read(out, 4), static_cast<size_t>(1));
    CHECK_EQ(out[0], 0.0f);
    r.write(data, 4);
    r.reset();
    CHECK_EQ(r.availableRead(), static_cast<size_t>(0));
}

TEST(SpscRing_WholeFramesOnly) {
    SpscRingBuffer r;
    r.prepare(16);
    float frames[20];
    for (int i = 0; i < 20; ++i) frames[i] = static_cast<float>(i);
    CHECK_EQ(r.writeFrames(frames, 10, 3), static_cast<size_t>(5));  // 15 of 16 samples
    CHECK_EQ(r.availableRead(), static_cast<size_t>(15));
    float out[20];
    CHECK_EQ(r.readFrames(out, 10, 2), static_cast<size_t>(7));       // 14 samples
    CHECK_EQ(r.availableRead(), static_cast<size_t>(1));
    CHECK_EQ(out[13], 13.0f);
}

TEST(SpscRing_InterleavedProducerConsumerPreservesSequence) {
    SpscRingBuffer r;
    r.prepare(4096);
    ft_test_util::Noise sizes(77u);
    std::vector<float> in(1500), out(1500);
    unsigned long produced = 0, consumed = 0;
    bool inOrder = true;
    for (int iter = 0; iter < 20000; ++iter) {
        const size_t w = static_cast<size_t>((sizes.next(0.5f) + 0.5f) * 1499.0f) + 1;
        for (size_t i = 0; i < w; ++i) in[i] = static_cast<float>((produced + i) % 1000003);
        produced += r.write(&in[0], w);
        const size_t want = static_cast<size_t>((sizes.next(0.5f) + 0.5f) * 1499.0f) + 1;
        const size_t got = r.read(&out[0], want);
        for (size_t i = 0; i < got; ++i) {
            if (out[i] != static_cast<float>((consumed + i) % 1000003)) inOrder = false;
        }
        consumed += got;
        if (r.availableRead() + r.availableWrite() != r.capacity()) inOrder = false;
    }
    CHECK(inOrder);
    CHECK(consumed > 1000000ul);
    CHECK_EQ(produced - consumed, static_cast<unsigned long>(r.availableRead()));
}
