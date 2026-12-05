// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. CrossfadeState equal-power envelope.
#include <cmath>
#include <vector>

#include "../../src/FineTune.Engine/tap/CrossfadeState.h"
#include "ft_test.h"

using ft::tap::CrossfadeState;
typedef CrossfadeState::Direction Dir;

TEST(Crossfade_EqualPowerLaw) {
    for (int i = 0; i <= 1000; ++i) {
        const double p = i / 1000.0;
        const double a = CrossfadeState::fadeInGain(p);
        const double b = CrossfadeState::fadeOutGain(p);
        CHECK_NEAR(a * a + b * b, 1.0, 1e-6);
    }
    CHECK_EQ(CrossfadeState::fadeInGain(0.0), 0.0f);
    CHECK_EQ(CrossfadeState::fadeInGain(1.0), 1.0f);
    CHECK_EQ(CrossfadeState::fadeOutGain(0.0), 1.0f);
    CHECK_EQ(CrossfadeState::fadeOutGain(1.0), 0.0f);
    CHECK_NEAR(CrossfadeState::fadeInGain(0.5), std::sqrt(0.5), 1e-6);  // -3 dB midpoint
}

TEST(Crossfade_DefaultIsTransparent) {
    CrossfadeState x;
    x.prepare(48000.0);
    CHECK(!x.isActive());
    for (int i = 0; i < 100; ++i) CHECK_EQ(x.next(), 1.0f);
}

TEST(Crossfade_FadeOutDurationAndHold) {
    CrossfadeState x;
    x.prepare(48000.0);
    x.begin(Dir::FadeOut, 50.0);
    CHECK(x.isActive());
    float prev = 2.0f;
    bool monotonic = true;
    int n = 0;
    float first = x.next();
    ++n;
    CHECK_EQ(first, 1.0f);
    prev = first;
    while (x.isActive() && n < 100000) {
        const float v = x.next();
        if (v > prev) monotonic = false;
        prev = v;
        ++n;
    }
    CHECK(monotonic);
    CHECK_EQ(n, 2400);  // 50 ms @ 48 kHz
    for (int i = 0; i < 10; ++i) CHECK_EQ(x.next(), 0.0f);  // holds silence
    CHECK_EQ(x.multiplier(), 0.0f);
}

TEST(Crossfade_FadeInRestartAndOverlapPower) {
    CrossfadeState out, in;
    out.prepare(48000.0);
    in.prepare(48000.0);
    out.begin(Dir::FadeOut, 20.0);
    in.begin(Dir::FadeIn, 20.0, true);  // new stream starts from silence
    CHECK_EQ(in.multiplier(), 0.0f);
    for (int i = 0; i < 960; ++i) {
        const double a = out.next();
        const double b = in.next();
        CHECK_NEAR(a * a + b * b, 1.0, 1e-5);
    }
    CHECK(!in.isActive());
    CHECK_EQ(in.next(), 1.0f);
    CHECK_EQ(out.next(), 0.0f);
}

TEST(Crossfade_ReversalIsContinuous) {
    CrossfadeState x;
    x.prepare(48000.0);
    x.begin(Dir::FadeOut, 50.0);
    float last = 1.0f;
    for (int i = 0; i < 1200; ++i) last = x.next();
    x.begin(Dir::FadeIn, 50.0);  // continue from the current multiplier
    const float v = x.next();
    CHECK_NEAR(v, last, 2e-3);
    CHECK(x.isActive());
    float prev = v;
    bool rising = true;
    while (x.isActive()) {
        const float y = x.next();
        if (y < prev) rising = false;
        prev = y;
    }
    CHECK(rising);
    CHECK_EQ(x.next(), 1.0f);
}

TEST(Crossfade_InstantAndReset) {
    CrossfadeState x;
    x.prepare(48000.0);
    x.begin(Dir::FadeOut, 0.0);
    CHECK(!x.isActive());
    CHECK_EQ(x.next(), 0.0f);
    x.reset();
    CHECK_EQ(x.next(), 1.0f);
    x.begin(Dir::None, 10.0);
    CHECK_EQ(x.next(), 1.0f);
}
