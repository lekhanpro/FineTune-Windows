// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. SoftLimiter bounds and adversarial inputs.
#include <cfloat>
#include <cmath>
#include <cstring>
#include <limits>
#include <vector>

#include "../../src/FineTune.Engine/dsp/SoftLimiter.h"
#include "ft_test.h"
#include "test_util.h"

using ft::dsp::SoftLimiter;

TEST(SoftLimiter_ConstantsAndExactFormula) {
    CHECK_NEAR(SoftLimiter::kThreshold, 0.95, 1e-7);
    CHECK_NEAR(SoftLimiter::kCeiling, 1.0, 0.0);
    CHECK_NEAR(SoftLimiter::kHeadroom, 0.05, 1e-7);
    // out(1.0) = 0.95 + 0.05 * 0.05 / 0.10 = 0.975
    CHECK_NEAR(SoftLimiter::processSample(1.0f), 0.975, 1e-6);
    // out(2.0) = 0.95 + 0.05 * 1.05 / 1.10
    CHECK_NEAR(SoftLimiter::processSample(2.0f), 0.95 + 0.05 * 1.05 / 1.10, 1e-6);
    CHECK_NEAR(SoftLimiter::processSample(-2.0f), -(0.95 + 0.05 * 1.05 / 1.10), 1e-6);
    // Below / at threshold: untouched.
    CHECK_EQ(SoftLimiter::processSample(0.95f), 0.95f);
    CHECK_EQ(SoftLimiter::processSample(-0.5f), -0.5f);
    CHECK_EQ(SoftLimiter::processSample(0.0f), 0.0f);
}

TEST(SoftLimiter_SkipsBuffersAtOrBelowThreshold) {
    ft_test_util::Noise n(42u);
    std::vector<float> a(4096), b;
    for (size_t i = 0; i < a.size(); ++i) a[i] = n.next(0.95f);
    a[100] = 0.95f;
    a[101] = -0.95f;
    b = a;
    CHECK(!SoftLimiter::needsLimiting(&a[0], static_cast<int>(a.size())));
    SoftLimiter::process(&a[0], static_cast<int>(a.size()));
    CHECK(std::memcmp(&a[0], &b[0], a.size() * sizeof(float)) == 0);
}

TEST(SoftLimiter_AdversarialInputsBounded) {
    const float inf = std::numeric_limits<float>::infinity();
    const float nan = std::numeric_limits<float>::quiet_NaN();
    const float inputs[] = {1e30f, -1e30f, FLT_MAX, -FLT_MAX, inf, -inf, nan, 1e-40f, -1e-40f, FLT_MIN,
                            -0.0f, 0.9500001f, -0.9500001f, 1.0f, 1.0000001f, 10.0f, 1000.0f, 3.0e38f, 1e10f};
    const int n = static_cast<int>(sizeof(inputs) / sizeof(inputs[0]));
    for (int i = 0; i < n; ++i) {
        const float y = SoftLimiter::processSample(inputs[i]);
        CHECK(std::isfinite(y));
        CHECK(std::fabs(y) <= 1.0f);
        if (std::isfinite(inputs[i]) && inputs[i] != 0.0f) CHECK((y > 0.0f) == (inputs[i] > 0.0f) || y == 0.0f);
    }
    CHECK_EQ(SoftLimiter::processSample(nan), 0.0f);
    CHECK_EQ(SoftLimiter::processSample(inf), 1.0f);
    CHECK_EQ(SoftLimiter::processSample(-inf), -1.0f);
    CHECK_EQ(SoftLimiter::processSample(1e-40f), 1e-40f);  // denormal passes through untouched
    CHECK(SoftLimiter::processSample(1e30f) <= 1.0f);
    CHECK(SoftLimiter::processSample(1e30f) > 0.999f);

    // Whole-buffer path with mixed garbage.
    std::vector<float> buf(inputs, inputs + n);
    buf.push_back(0.3f);
    SoftLimiter::process(&buf[0], static_cast<int>(buf.size()));
    for (size_t i = 0; i < buf.size(); ++i) {
        CHECK(std::isfinite(buf[i]));
        CHECK(std::fabs(buf[i]) <= 1.0f);
    }
    CHECK_EQ(buf.back(), 0.3f);  // sub-threshold samples untouched even when limiting
}

TEST(SoftLimiter_MonotonicContinuousOdd) {
    float prev = 0.0f;
    bool monotonic = true, odd = true;
    for (int i = 0; i <= 200000; ++i) {
        const float x = static_cast<float>(i) * 0.0005f;  // 0 .. 100
        const float y = SoftLimiter::processSample(x);
        if (y < prev) monotonic = false;
        if (SoftLimiter::processSample(-x) != -y) odd = false;
        prev = y;
    }
    CHECK(monotonic);
    CHECK(odd);
    // Continuity (slope 1) at the threshold.
    const float eps = 1e-4f;
    CHECK_NEAR(SoftLimiter::processSample(0.95f + eps), 0.95f + eps, 2e-6);
    // Random large buffers are always bounded.
    ft_test_util::Noise n(9u);
    std::vector<float> buf(1 << 16);
    for (size_t i = 0; i < buf.size(); ++i) buf[i] = n.next(1e6f);
    SoftLimiter::process(&buf[0], static_cast<int>(buf.size()));
    CHECK(ft_test_util::peakAbs(&buf[0], buf.size()) <= 1.0f);
}
