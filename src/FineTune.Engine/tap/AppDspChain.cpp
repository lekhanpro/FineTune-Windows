// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
#include "AppDspChain.h"

#include <cmath>
#include <cstring>

#include "../dsp/MathConstants.h"
#include "../dsp/SoftLimiter.h"
#include "../dsp/VolumeMapping.h"

namespace ft {
namespace tap {

namespace {
constexpr int kRestartFlag = 8;
}  // namespace

AppDspChain::AppDspChain()
    : sampleRate_(48000.0), inChannels_(2), outChannels_(2), maxFrames_(kDefaultMaxFramesPerChunk),
      targetVolume_(1.0f), deviceSoftwareGain_(1.0f), routingMode_(FT_ROUTE_SINGLE), muted_(false),
      stereoLeft_(0), stereoRight_(1), pendingCrossfade_(-1), pendingCrossfadeMs_(0.0f), observer_(nullptr),
      observerUser_(nullptr), peak_(0.0f), nanRecoveries_(0), appSliderGain_(1.0), deviceVolume_(1.0),
      currentVolume_(1.0), rampCoefficient_(1.0), postGain_(1.0f), currentPostGain_(1.0) {}

void AppDspChain::prepare(double sampleRate, int inChannels, int outChannels, int maxFramesPerChunk) {
    sampleRate_ = sampleRate > 0.0 ? sampleRate : 48000.0;
    inChannels_ = dsp::clampValue(inChannels, 1, kMaxChainChannels);
    outChannels_ = dsp::clampValue(outChannels, 1, kMaxChainChannels);
    maxFrames_ = maxFramesPerChunk > 0 ? maxFramesPerChunk : kDefaultMaxFramesPerChunk;

    gateGains_.assign(static_cast<size_t>(maxFrames_), 0.0f);
    rampCoefficient_ = 1.0 - std::exp(-1.0 / (sampleRate_ * kVolumeRampMs / 1000.0));

    gate_.prepare(sampleRate_);
    crossfade_.prepare(sampleRate_);
    eq_.prepare(sampleRate_, outChannels_);
    autoEq_.prepare(sampleRate_, outChannels_);
    loudnessEq_.prepare(sampleRate_, outChannels_);
    loudnessComp_.prepare(sampleRate_, outChannels_);

    currentVolume_ = effectiveTargetVolume();
    currentPostGain_ = postGain_.load(std::memory_order_relaxed);
    peak_.store(0.0f, std::memory_order_relaxed);
    pendingCrossfade_.store(-1, std::memory_order_relaxed);
}

float AppDspChain::effectiveTargetVolume() const {
    if (muted_.load(std::memory_order_acquire)) return 0.0f;
    float v = targetVolume_.load(std::memory_order_acquire);
    if (routingMode_.load(std::memory_order_acquire) == FT_ROUTE_SINGLE) {
        v *= deviceSoftwareGain_.load(std::memory_order_acquire);
    }
    return v;
}

void AppDspChain::setTargetVolume(float linear) {
    if (!std::isfinite(linear) || linear < 0.0f) linear = 0.0f;
    if (linear > 16.0f) linear = 16.0f;
    targetVolume_.store(linear, std::memory_order_release);
}

void AppDspChain::setAppVolume(float slider01, float boost) {
    const double gain = dsp::VolumeMapping::sliderToGain(slider01);
    const double b = dsp::VolumeMapping::sanitizeBoost(boost);
    appSliderGain_ = gain;
    setTargetVolume(static_cast<float>(gain * b));
    updateCompensatorVolume();
}

void AppDspChain::setMuted(bool muted) { muted_.store(muted, std::memory_order_release); }

void AppDspChain::setDeviceSoftwareGain(float linear) {
    if (!std::isfinite(linear) || linear < 0.0f) linear = 0.0f;
    if (linear > 1.0f) linear = 1.0f;
    deviceSoftwareGain_.store(linear, std::memory_order_release);
}

void AppDspChain::setRoutingMode(int routingMode) {
    routingMode_.store(routingMode == FT_ROUTE_MULTI ? FT_ROUTE_MULTI : FT_ROUTE_SINGLE, std::memory_order_release);
}

void AppDspChain::setEQ(const float gainsDb[dsp::kEQBandCount], bool enabled) { eq_.setSettings(gainsDb, enabled); }

void AppDspChain::setEQ(const FT_EQSettings& settings) { eq_.setSettings(settings.bandGainsDb, settings.enabled != 0); }

void AppDspChain::setAutoEQ(const FT_AutoEQProfile* profile) { autoEq_.setProfile(profile); }

void AppDspChain::setLoudness(bool compensation, bool equalization, double deviceVolume) {
    if (std::isfinite(deviceVolume)) deviceVolume_ = dsp::clampValue(deviceVolume, 0.0, 1.0);
    loudnessEq_.setEnabled(equalization);
    loudnessComp_.setEnabled(compensation);
    updateCompensatorVolume();
}

void AppDspChain::updateCompensatorVolume() { loudnessComp_.setVolume(deviceVolume_ * appSliderGain_); }

void AppDspChain::setStereoChannelPreference(int left, int right) {
    stereoLeft_.store(left, std::memory_order_relaxed);
    stereoRight_.store(right, std::memory_order_relaxed);
}

void AppDspChain::beginCrossfade(CrossfadeState::Direction direction, double durationMs, bool restart) {
    pendingCrossfadeMs_.store(static_cast<float>(durationMs), std::memory_order_relaxed);
    pendingCrossfade_.store(static_cast<int>(direction) + (restart ? kRestartFlag : 0), std::memory_order_release);
}

void AppDspChain::setStageObserver(DspStageObserver observer, void* user) {
    observerUser_.store(user, std::memory_order_relaxed);
    observer_.store(observer, std::memory_order_release);
}

void AppDspChain::notify(DspStage stage, const float* buffer, int frames) {
    const DspStageObserver obs = observer_.load(std::memory_order_acquire);
    if (obs != nullptr) {
        obs(static_cast<int>(stage), buffer, frames, outChannels_, observerUser_.load(std::memory_order_relaxed));
    }
}

void AppDspChain::process(const float* in, float* out, int frames) {
    if (out == nullptr || frames <= 0) return;
    if (gateGains_.empty()) {
        // Not prepared yet (no scratch buffers): emit silence instead of touching state.
        std::memset(out, 0, static_cast<size_t>(frames) * static_cast<size_t>(outChannels_) * sizeof(float));
        return;
    }
    const int total = frames * inChannels_;

    // VU: input peak of the whole buffer, smoothed once per buffer.
    float inputPeak = 0.0f;
    if (in != nullptr) {
        for (int i = 0; i < total; ++i) {
            const float a = std::fabs(in[i]);
            if (a > inputPeak && a <= 3.4028234e38f) inputPeak = a;
        }
    }
    const float prev = peak_.load(std::memory_order_relaxed);
    float smoothed = static_cast<float>(kVuPeakAlpha * inputPeak + (1.0 - kVuPeakAlpha) * prev);
    if (smoothed < 1e-9f) smoothed = 0.0f;
    peak_.store(smoothed, std::memory_order_relaxed);

    // Crossfade requests from the control thread.
    const int req = pendingCrossfade_.exchange(-1, std::memory_order_acq_rel);
    if (req >= 0) {
        const bool restart = (req & kRestartFlag) != 0;
        const CrossfadeState::Direction dir = static_cast<CrossfadeState::Direction>(req & ~kRestartFlag);
        crossfade_.begin(dir, static_cast<double>(pendingCrossfadeMs_.load(std::memory_order_relaxed)), restart);
    }

    int done = 0;
    while (done < frames) {
        const int n = (frames - done) < maxFrames_ ? (frames - done) : maxFrames_;
        processChunk(in != nullptr ? in + static_cast<size_t>(done) * inChannels_ : nullptr,
                     out + static_cast<size_t>(done) * outChannels_, n);
        done += n;
    }
}

void AppDspChain::processChunk(const float* in, float* out, int frames) {
    float chunkPeak = 0.0f;
    if (in != nullptr) {
        const int total = frames * inChannels_;
        for (int i = 0; i < total; ++i) {
            const float a = std::fabs(in[i]);
            if (a > chunkPeak && a <= 3.4028234e38f) chunkPeak = a;
        }
    }

    // ---- Stage 1: gate, crossfade, volume ramp, channel mapping ----
    stage1(in, out, frames, chunkPeak);
    notify(DspStage::GainAndMapping, out, frames);

    // ---- Stage 2: graphic EQ ----
    eq_.process(out, frames);
    notify(DspStage::GraphicEQ, out, frames);

    // ---- Stage 3: AutoEQ ----
    autoEq_.process(out, frames);
    notify(DspStage::AutoEQ, out, frames);

    // ---- Stage 4: loudness equalization ----
    loudnessEq_.process(out, frames);
    notify(DspStage::LoudnessEqualizer, out, frames);

    // ---- Stage 5: loudness compensation ----
    loudnessComp_.process(out, frames);

    // NaN/Inf guard after the biquad stages.
    const int total = frames * outChannels_;
    bool finite = true;
    for (int i = 0; i < total; ++i) {
        if (!dsp::isFiniteSample(out[i])) {
            finite = false;
            break;
        }
    }
    if (!finite) {
        eq_.resetState();
        autoEq_.resetState();
        loudnessEq_.resetState();
        loudnessComp_.resetState();
        std::memset(out, 0, static_cast<size_t>(total) * sizeof(float));
        nanRecoveries_.fetch_add(1, std::memory_order_relaxed);
    }
    notify(DspStage::LoudnessCompensator, out, frames);

    // ---- Stage 6: soft limiter ----
    dsp::SoftLimiter::process(out, total);
    notify(DspStage::SoftLimiter, out, frames);

    // Post-DSP multiplier (sleep fade / Jam Room backing level): ramped, bypassed at unity.
    const double postTarget = postGain_.load(std::memory_order_relaxed);
    if (postTarget != 1.0 || currentPostGain_ != 1.0) {
        for (int f = 0; f < frames; ++f) {
            currentPostGain_ += rampCoefficient_ * (postTarget - currentPostGain_);
            if (std::fabs(currentPostGain_ - postTarget) < 1e-6) currentPostGain_ = postTarget;
            const float g = static_cast<float>(currentPostGain_);
            float* frame = out + static_cast<size_t>(f) * outChannels_;
            for (int c = 0; c < outChannels_; ++c) frame[c] *= g;
        }
    }
}

void AppDspChain::setPostGain(float linear) {
    if (!std::isfinite(linear) || linear < 0.0f) linear = 0.0f;
    if (linear > 1.0f) linear = 1.0f;
    postGain_.store(linear, std::memory_order_relaxed);
}

void AppDspChain::stage1(const float* in, float* out, int frames, float inputPeak) {
    const bool muted = muted_.load(std::memory_order_acquire);
    // Synthetic silence while muted so the gate re-arms and unmute fades in.
    gate_.advance(muted ? 0.0f : inputPeak, frames, &gateGains_[0]);

    const double target = static_cast<double>(effectiveTargetVolume());
    const double coeff = rampCoefficient_;
    double vol = currentVolume_;

    const int inCh = inChannels_;
    const int outCh = outChannels_;
    int left = stereoLeft_.load(std::memory_order_relaxed);
    int right = stereoRight_.load(std::memory_order_relaxed);
    if (left < 0 || right < 0 || left >= outCh || right >= outCh || left == right) {
        left = 0;
        right = outCh > 1 ? 1 : 0;
    }

    enum Mode { Same, StereoToMulti, MonoBroadcast, General };
    Mode mode = General;
    if (inCh == outCh) mode = Same;
    else if (inCh == 2 && outCh > 2) mode = StereoToMulti;
    else if (inCh == 1 && outCh > 1) mode = MonoBroadcast;
    const int copyCh = inCh < outCh ? inCh : outCh;

    for (int i = 0; i < frames; ++i) {
        vol += (target - vol) * coeff;
        const float g = static_cast<float>(vol) * crossfade_.next() * gateGains_[i];
        const float* src = in != nullptr ? in + static_cast<size_t>(i) * inCh : nullptr;
        float* dst = out + static_cast<size_t>(i) * outCh;
        if (src == nullptr) {
            for (int c = 0; c < outCh; ++c) dst[c] = 0.0f;
            continue;
        }
        switch (mode) {
            case Same:
                for (int c = 0; c < outCh; ++c) {
                    const float x = src[c];
                    dst[c] = dsp::isFiniteSample(x) ? x * g : 0.0f;
                }
                break;
            case StereoToMulti: {
                const float l = dsp::isFiniteSample(src[0]) ? src[0] * g : 0.0f;
                const float r = dsp::isFiniteSample(src[1]) ? src[1] * g : 0.0f;
                for (int c = 0; c < outCh; ++c) dst[c] = 0.0f;
                dst[left] = l;
                dst[right] = r;
                break;
            }
            case MonoBroadcast: {
                const float m = dsp::isFiniteSample(src[0]) ? src[0] * g : 0.0f;
                for (int c = 0; c < outCh; ++c) dst[c] = 0.0f;
                dst[left] = m;
                dst[right] = m;
                break;
            }
            case General: {
                // Read all inputs first so that in-place use stays well-defined.
                for (int c = 0; c < copyCh; ++c) {
                    const float x = src[c];
                    dst[c] = dsp::isFiniteSample(x) ? x * g : 0.0f;
                }
                for (int c = copyCh; c < outCh; ++c) dst[c] = 0.0f;
                break;
            }
        }
    }
    if (std::fabs(vol - target) < 1e-7) vol = target;
    currentVolume_ = vol;
}

}  // namespace tap
}  // namespace ft
