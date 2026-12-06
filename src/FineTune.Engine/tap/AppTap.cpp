// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "AppTap.h"

#include <algorithm>
#include <cstring>

#include "../jam/GainLinks.h"
#include "../src/Log.h"

namespace ft {
namespace tap {

namespace {
bool sameEq(const FT_EQSettings& a, const FT_EQSettings& b) { return std::memcmp(&a, &b, sizeof(a)) == 0; }
bool sameAutoEq(const TapSettings& a, const TapSettings& b) {
    if (a.hasAutoEQ != b.hasAutoEQ) return false;
    return !a.hasAutoEQ || std::memcmp(&a.autoEQ, &b.autoEQ, sizeof(a.autoEQ)) == 0;
}
std::vector<std::wstring> uidsOf(const std::vector<Destination>& d) {
    std::vector<std::wstring> out;
    for (const auto& x : d) out.push_back(x.uid);
    return out;
}
}  // namespace

AppTap::AppTap(WorkerThread& worker, std::wstring appId, DWORD pid) : worker_(worker), appId_(std::move(appId)), pid_(pid) {}

AppTap::~AppTap() { stop(); }

void AppTap::onPacket(void* context, const float* interleaved, uint32_t frames) {
    AppTap* self = static_cast<AppTap*>(context);
    // Post-DSP multiplier: sleep-timer fade x Jam Room backing gain (atomics only).
    float post = jam::GainLinks::sleepFade().load(std::memory_order_relaxed);
    if (self->backingLinked_.load(std::memory_order_relaxed)) post *= jam::GainLinks::jamBackingGain().load(std::memory_order_relaxed);
    self->chain_.setPostGain(post);
    const uint32_t capacity = static_cast<uint32_t>(self->processed_.size() / static_cast<size_t>(self->chain_.outputChannels()));
    uint32_t offset = 0;
    while (offset < frames) {
        const uint32_t n = std::min(capacity, frames - offset);
        self->chain_.process(interleaved + static_cast<size_t>(offset) * self->chain_.inputChannels(), self->processed_.data(),
                             static_cast<int>(n));
        self->spectrum_.push(self->processed_.data(), static_cast<int>(n), self->chain_.outputChannels());
        self->renderer_.write(self->processed_.data(), n);
        offset += n;
    }
}

void AppTap::computeSpectrum(float* bins, int count) {
    const uint64_t now = steadyMs();
    const bool stale = !spectrum_.enabled() || now - spectrumLastRequest_ > 500;
    spectrumLastRequest_ = now;
    spectrum_.setEnabled(true);
    spectrum_.compute(bins, count, stale);
}

void AppTap::spectrumIdleCheck(uint64_t nowMs, uint64_t idleMs) {
    if (spectrum_.enabled() && nowMs - spectrumLastRequest_ > idleMs) spectrum_.setEnabled(false);
}

HRESULT AppTap::start(const std::vector<Destination>& destinations, const TapSettings& settings, uint32_t captureRate,
                      uint16_t captureChannels) {
    stop();
    if (destinations.empty()) return E_INVALIDARG;
    HRESULT hr = capture_.open(pid_, captureRate, captureChannels);
    if (FAILED(hr)) {
        FT_LOGW(L"process loopback for %ls (pid %lu) failed: 0x%08lx", appId_.c_str(), static_cast<unsigned long>(pid_),
                static_cast<unsigned long>(hr));
        return hr;
    }
    renderer_.configure(captureChannels, static_cast<double>(captureRate));
    std::vector<std::wstring> opened;
    for (const auto& d : destinations) {
        if (!d.device) continue;
        if (SUCCEEDED(renderer_.open(d.device.get(), d.uid))) opened.push_back(d.uid);
    }
    if (opened.empty()) {
        capture_.stop();
        return AUDCLNT_E_DEVICE_INVALIDATED;
    }
    renderer_.publish(opened);
    target_ = opened;

    chain_.prepare(static_cast<double>(captureRate), captureChannels, captureChannels);
    processed_.assign(static_cast<size_t>(capture_.maxFramesPerCallback()) * captureChannels, 0.0f);
    spectrum_.setEnabled(false);
    spectrum_.prepare(static_cast<double>(captureRate));
    hasApplied_ = false;
    applyInternal(settings, true);

    hr = capture_.start(&AppTap::onPacket, this);
    if (FAILED(hr)) {
        renderer_.stopAll();
        capture_.stop();
        return hr;
    }
    running_ = true;
    FT_LOGI(L"tap started: %ls pid %lu -> %u destination(s), %u Hz %u ch", appId_.c_str(), static_cast<unsigned long>(pid_),
            static_cast<unsigned>(opened.size()), captureRate, static_cast<unsigned>(captureChannels));
    return S_OK;
}

void AppTap::stop() {
    if (switchTimer_ != 0) {
        worker_.cancel(switchTimer_);
        switchTimer_ = 0;
    }
    capture_.stop();  // the RT producer is gone after this returns
    renderer_.stopAll();
    running_ = false;
}

void AppTap::applyInternal(const TapSettings& s, bool force) {
    const TapSettings& a = applied_;
    const bool all = force || !hasApplied_;
    if (all || a.slider != s.slider || a.boost != s.boost) chain_.setAppVolume(s.slider, s.boost);
    if (all || a.muted != s.muted) chain_.setMuted(s.muted);
    if (all || a.routingMode != s.routingMode) chain_.setRoutingMode(s.routingMode);
    if (all || a.deviceSoftwareGain != s.deviceSoftwareGain) chain_.setDeviceSoftwareGain(s.deviceSoftwareGain);
    if (all || !sameEq(a.eq, s.eq)) chain_.setEQ(s.eq);
    if (all || !sameAutoEq(a, s)) chain_.setAutoEQ(s.hasAutoEQ ? &s.autoEQ : nullptr);
    if (all || a.loudnessCompensation != s.loudnessCompensation || a.loudnessEqualization != s.loudnessEqualization ||
        a.deviceVolume != s.deviceVolume) {
        chain_.setLoudness(s.loudnessCompensation, s.loudnessEqualization, s.deviceVolume);
    }
    applied_ = s;
    hasApplied_ = true;
}

void AppTap::apply(const TapSettings& settings) {
    if (switchTimer_ != 0) {
        pendingSettings_ = settings;  // applied when the pending switch completes
        // Volume / mute must still respond immediately.
        TapSettings immediate = applied_;
        immediate.slider = settings.slider;
        immediate.boost = settings.boost;
        immediate.muted = settings.muted;
        immediate.eq = settings.eq;
        applyInternal(immediate, false);
        return;
    }
    applyInternal(settings, false);
}

void AppTap::switchTo(const std::vector<Destination>& destinations, const TapSettings& settings) {
    const std::vector<std::wstring> wanted = uidsOf(destinations);
    if (wanted == target_ && switchTimer_ == 0) {
        apply(settings);
        return;
    }
    // Open new destinations while the old ones keep playing (they prime with silence).
    std::vector<std::wstring> next;
    for (const auto& d : destinations) {
        if (renderer_.isOpen(d.uid) || (d.device && SUCCEEDED(renderer_.open(d.device.get(), d.uid)))) next.push_back(d.uid);
    }
    if (next.empty()) {
        FT_LOGW(L"tap %ls: no requested destination could be opened; keeping current routing", appId_.c_str());
        apply(settings);
        return;
    }
    if (next == target_ && switchTimer_ == 0) {
        // A requested destination is unavailable but the openable subset is what already
        // plays: no crossfade (reconcile runs often; it must not cause audible dips).
        apply(settings);
        return;
    }
    target_ = next;
    pendingSettings_ = settings;
    chain_.beginCrossfade(CrossfadeState::Direction::FadeOut, kSwitchFadeMs);
    if (switchTimer_ != 0) worker_.cancel(switchTimer_);
    const uint64_t token = ++switchToken_;
    std::weak_ptr<AppTap> weak = weak_from_this();
    switchTimer_ = worker_.postDelayed(kSwitchSettleMs, [weak, token]() {
        if (auto self = weak.lock()) self->completeSwitch(token);
    });
    if (switchTimer_ == 0) completeSwitch(token);
}

void AppTap::completeSwitch(uint64_t token) {
    if (token != switchToken_) return;
    switchTimer_ = 0;
    renderer_.publish(target_);
    // An endpoint may have been dropped (invalidated) while the switch was pending.
    target_ = renderer_.publishedUids();
    applyInternal(pendingSettings_, false);
    chain_.beginCrossfade(CrossfadeState::Direction::FadeIn, kSwitchFadeMs);
    FT_LOGD(L"tap %ls switched to %u destination(s)", appId_.c_str(), static_cast<unsigned>(target_.size()));
}

size_t AppTap::dropDestination(const std::wstring& uid) {
    target_.erase(std::remove(target_.begin(), target_.end(), uid), target_.end());
    renderer_.remove(uid);
    if (switchTimer_ == 0) target_ = renderer_.publishedUids();
    return target_.size();
}

}  // namespace tap
}  // namespace ft
