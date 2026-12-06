// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "JamSession.h"

#include <algorithm>
#include <cmath>
#include <cstring>

#include "../dsp/MathConstants.h"
#include "../src/Log.h"
#include "../src/ThreadName.h"
#include "../wasapi/DeviceEnumerator.h"
#include "GainLinks.h"

namespace ft {
namespace jam {

namespace {
std::wstring str(const wchar_t* s) { return s != nullptr ? std::wstring(s) : std::wstring(); }
}  // namespace

JamSession::JamSession(wasapi::DeviceEnumerator& devices, PidResolver pids) : devices_(devices), pids_(std::move(pids)) {
    std::memset(&config_, 0, sizeof(config_));
    config_.inputChannelMode = FT_JAM_INPUT_MONO_LEFT;
    config_.gateThresholdDb = -60.0f;
    config_.reverbMix = 0.25f;
    config_.reverbRoomSize = 0.5f;
    config_.reverbDamping = 0.5f;
    config_.monitorEnabled = 1;
    config_.monitorLevel = 1.0f;
    config_.backingLevel = 1.0f;
    config_.duckDepthDb = 9.0f;
    config_.metronomeBpm = 120.0f;
    config_.beatsPerBar = 4;
    config_.beatUnit = 4;
    config_.accentFirstBeat = 1;
    config_.metronomeLevel = 0.7f;
    config_.tunerA4Hz = 440.0f;
    chain_.applyConfig(config_);
}

JamSession::~JamSession() { stop(); }

// ---------------------------------------------------------------- configuration

FT_RESULT JamSession::configure(const FT_JamConfig& c) {
    const std::wstring capture = str(c.captureDeviceUid);
    const std::wstring monitor = str(c.monitorDeviceUid);
    const std::wstring backing = str(c.backingAppId);
    config_ = c;
    config_.captureDeviceUid = nullptr;
    config_.monitorDeviceUid = nullptr;
    config_.backingAppId = nullptr;
    chain_.applyConfig(config_);
    backingLevel_.store(std::isfinite(c.backingLevel) ? std::min(1.0f, std::max(0.0f, c.backingLevel)) : 1.0f,
                        std::memory_order_relaxed);
    backingMuted_.store(c.backingMuted != 0, std::memory_order_relaxed);
    float a4 = std::isfinite(c.tunerA4Hz) ? c.tunerA4Hz : 440.0f;
    if (a4 < 415.0f || a4 > 466.0f) a4 = std::min(466.0f, std::max(415.0f, a4));
    tunerA4_.store(a4, std::memory_order_relaxed);

    const bool captureChanged = !equalsNoCase(capture, captureUid_);
    const bool monitorChanged = !equalsNoCase(monitor, monitorUid_);
    const bool backingChanged = !equalsNoCase(backing, backingAppId_);
    captureUid_ = capture;
    monitorUid_ = monitor;
    backingAppId_ = backing;
    backingConfigured_.store(!backingAppId_.empty(), std::memory_order_relaxed);
    if (!running()) return FT_OK;
    if (captureChanged) {
        stop();
        return start();
    }
    if (monitorChanged) {
        stopMonitor();
        const HRESULT hr = startMonitor();
        if (FAILED(hr)) lastError_.store(hr, std::memory_order_relaxed);
    }
    if (backingChanged) {
        stopBacking();
        startBacking();
    }
    return FT_OK;
}

// ---------------------------------------------------------------- lifecycle

FT_RESULT JamSession::start() {
    if (running()) return FT_OK;
    const FT_RESULT r = startCapture();
    if (r != FT_OK) {
        state_.store(FT_JAM_ERROR, std::memory_order_release);
        return r;
    }
    const HRESULT mh = startMonitor();
    if (FAILED(mh)) {
        lastError_.store(mh, std::memory_order_relaxed);
        FT_LOGW(L"jam: monitor output unavailable (0x%08lx); continuing without monitoring", static_cast<unsigned long>(mh));
    }
    const HRESULT hr = capture_.start(&JamSession::onCapture, this);
    if (FAILED(hr)) {
        stopMonitor();
        capture_.stop();
        lastError_.store(hr, std::memory_order_relaxed);
        state_.store(FT_JAM_ERROR, std::memory_order_release);
        return hrToFt(hr);
    }
    running_.store(true, std::memory_order_release);
    state_.store(FT_JAM_RUNNING, std::memory_order_release);
    startBacking();
    analysisStop_.reset(CreateEventW(nullptr, TRUE, FALSE, nullptr));
    if (analysisStop_) analysis_ = std::thread([this]() { analysisThread(); });
    FT_LOGI(L"jam started: %u Hz, capture %.1f ms, monitor %.1f ms%ls", sampleRate_.load(),
            static_cast<double>(captureLatencyMs_.load()), static_cast<double>(renderLatencyMs_.load()),
            lowLatency_.load() ? L" (low latency)" : L"");
    return FT_OK;
}

void JamSession::stop() {
    const bool wasRunning = running_.exchange(false, std::memory_order_acq_rel);
    if (analysis_.joinable()) {
        SetEvent(analysisStop_.get());
        analysis_.join();
    }
    analysisStop_.reset();
    stopBacking();
    capture_.stop();  // the capture RT thread is gone after this
    stopMonitor();
    for (auto& s : inputSinks_) s.clear();
    for (auto& s : backingSinks_) s.clear();
    publishBackingGain(false);
    sampleRate_.store(0, std::memory_order_release);
    tunerHz_.store(0.0f, std::memory_order_relaxed);
    tunerNote_.store(-1, std::memory_order_relaxed);
    tunerConfidence_.store(0.0f, std::memory_order_relaxed);
    if (state_.load() != FT_JAM_ERROR || wasRunning) state_.store(FT_JAM_STOPPED, std::memory_order_release);
    if (wasRunning) {
        ++generation_;
        FT_LOGI(L"jam stopped");
    }
}

FT_RESULT JamSession::startCapture() {
    std::wstring uid = captureUid_.empty() ? devices_.defaultId(eCapture, eConsole) : captureUid_;
    if (uid.empty()) return FT_E_INVALIDARG;
    ComPtr<IMMDevice> device = devices_.device(uid);
    if (!device) return captureUid_.empty() ? FT_E_INVALIDARG : FT_E_NOT_FOUND;
    HRESULT hr = capture_.open(device.get());
    if (FAILED(hr)) {
        lastError_.store(hr, std::memory_order_relaxed);
        FT_LOGW(L"jam: capture %ls failed: 0x%08lx", uid.c_str(), static_cast<unsigned long>(hr));
        return hr == AUDCLNT_E_DEVICE_IN_USE ? FT_E_DEVICE_IN_USE : hrToFt(hr);
    }
    openCaptureUid_ = uid;
    const uint32_t rate = capture_.sampleRate();
    const int frames = static_cast<int>(capture_.maxFramesPerCallback());
    chain_.prepare(static_cast<double>(rate), capture_.channels(), frames);
    chain_.applyConfig(config_);
    monitorBuf_.assign(static_cast<size_t>(frames) * JamDspChain::kOutChannels, 0.0f);
    dryBuf_.assign(static_cast<size_t>(frames) * JamDspChain::kOutChannels, 0.0f);
    yin_.prepare(static_cast<double>(rate));
    tunerHistory_.assign(static_cast<size_t>(yin_.requiredSamples()), 0.0f);
    tunerDrain_.assign(4096, 0.0f);
    sampleRate_.store(rate, std::memory_order_release);
    captureLatencyMs_.store(static_cast<float>(capture_.latencyMs()), std::memory_order_relaxed);
    lastError_.store(0, std::memory_order_relaxed);
    return FT_OK;
}

HRESULT JamSession::startMonitor() {
    renderLatencyMs_.store(0.0f, std::memory_order_relaxed);
    lowLatency_.store(capture_.lowLatency(), std::memory_order_relaxed);
    const uint32_t rate = sampleRate_.load(std::memory_order_acquire);
    if (rate == 0) return E_UNEXPECTED;
    std::wstring uid = monitorUid_.empty() ? devices_.defaultPhysicalRender() : monitorUid_;
    if (uid.empty()) return HRESULT_FROM_WIN32(ERROR_NOT_FOUND);
    ComPtr<IMMDevice> device = devices_.device(uid);
    if (!device) return HRESULT_FROM_WIN32(ERROR_NOT_FOUND);
    // Small ring target: monitoring latency matters more than underrun headroom here.
    const double target = std::min(30.0, std::max(4.0, 1.5 * capture_.latencyMs()));
    HRESULT hr = render_.open(device.get(), uid, JamDspChain::kOutChannels, static_cast<double>(rate), target);
    if (SUCCEEDED(hr)) hr = render_.start();
    if (FAILED(hr)) {
        render_.stop();
        return hr;
    }
    openMonitorUid_ = uid;
    renderLatencyMs_.store(static_cast<float>(render_.latencyMs()), std::memory_order_relaxed);
    lowLatency_.store(capture_.lowLatency() && render_.lowLatency(), std::memory_order_relaxed);
    monitorSlot_.publish(&render_);
    monitorOpen_.store(true, std::memory_order_release);
    return S_OK;
}

void JamSession::stopMonitor() {
    monitorSlot_.clear();  // the capture thread no longer writes into the ring
    monitorOpen_.store(false, std::memory_order_release);
    render_.stop();
    openMonitorUid_.clear();
}

void JamSession::startBacking() {
    backingActive_.store(false, std::memory_order_release);
    backingPid_ = 0;
    if (backingAppId_.empty() || !running()) return;
    if (!tap::ProcessLoopbackTap::isSupported()) return;
    const std::vector<DWORD> roots = pids_ ? pids_(backingAppId_) : std::vector<DWORD>();
    if (roots.empty()) return;  // not playing yet: healthCheck() retries
    const uint32_t rate = sampleRate_.load(std::memory_order_acquire);
    for (DWORD pid : roots) {
        HRESULT hr = backing_.open(pid, rate, JamDspChain::kOutChannels);
        if (FAILED(hr)) continue;
        backingBuf_.assign(static_cast<size_t>(backing_.maxFramesPerCallback()) * JamDspChain::kOutChannels, 0.0f);
        backingRampCoeff_ = std::exp(-1.0 / (0.010 * rate));
        backingCurrentGain_ = GainLinks::jamBackingGain().load(std::memory_order_relaxed);
        backingMeter_ = 0.0f;
        hr = backing_.start(&JamSession::onBacking, this);
        if (FAILED(hr)) {
            backing_.stop();
            continue;
        }
        backingPid_ = pid;
        backingActive_.store(true, std::memory_order_release);
        FT_LOGI(L"jam: backing track %ls (pid %lu)", backingAppId_.c_str(), static_cast<unsigned long>(pid));
        return;
    }
}

void JamSession::stopBacking() {
    backing_.stop();  // joins the backing RT thread
    backingActive_.store(false, std::memory_order_release);
    backingPid_ = 0;
    backingPeak_.store(0.0f, std::memory_order_relaxed);
}

void JamSession::healthCheck() {
    if (!running()) return;
    if (capture_.failed()) {
        const HRESULT err = capture_.lastError();
        FT_LOGW(L"jam: capture stream failed (0x%08lx); restarting", static_cast<unsigned long>(err));
        stop();
        lastError_.store(err, std::memory_order_relaxed);
        if (start() != FT_OK) state_.store(FT_JAM_ERROR, std::memory_order_release);
        return;
    }
    if (monitorOpen_.load() && render_.failed()) {
        stopMonitor();
        const HRESULT hr = startMonitor();
        if (FAILED(hr)) lastError_.store(hr, std::memory_order_relaxed);
    } else if (!monitorOpen_.load()) {
        if (SUCCEEDED(startMonitor())) lastError_.store(0, std::memory_order_relaxed);
    }
    if (!backingAppId_.empty()) {
        const bool alive = backingActive_.load() && !backing_.failed() && isProcessAlive(backingPid_);
        if (!alive) {
            stopBacking();
            startBacking();
        }
    }
}

// ---------------------------------------------------------------- recorder hookup

bool JamSession::attachInputSink(RecordSink* sink) {
    for (auto& s : inputSinks_) {
        if (s.empty()) {
            s.publish(sink);
            return true;
        }
    }
    return false;
}

bool JamSession::attachBackingSink(RecordSink* sink) {
    for (auto& s : backingSinks_) {
        if (s.empty()) {
            s.publish(sink);
            return true;
        }
    }
    return false;
}

void JamSession::detachSink(RecordSink* sink) {
    // Only the slots holding `sink` are cleared; clear() waits out an in-flight RT use.
    for (auto& s : inputSinks_) {
        bool mine = false;
        s.use([&](RecordSink& x) { mine = &x == sink; });
        if (mine) s.clear();
    }
    for (auto& s : backingSinks_) {
        bool mine = false;
        s.use([&](RecordSink& x) { mine = &x == sink; });
        if (mine) s.clear();
    }
}

// ---------------------------------------------------------------- RT paths

void JamSession::writeSink(RecordSink& sink, const float* stereo, uint32_t frames) {
    if (frames == 0) return;
    const size_t written = sink.ring.writeFrames(stereo, frames, JamDspChain::kOutChannels);
    if (written < frames) sink.dropped.fetch_add(static_cast<uint32_t>(frames - written), std::memory_order_relaxed);
}

void JamSession::publishBackingGain(bool active) {
    float g = 1.0f;
    if (active) {
        g = backingMuted_.load(std::memory_order_relaxed) ? 0.0f : backingLevel_.load(std::memory_order_relaxed);
        g *= chain_.ducker().gain();
    }
    GainLinks::jamBackingGain().store(g, std::memory_order_relaxed);
}

void JamSession::onCapture(void* context, const float* in, uint32_t frames) {
    JamSession* self = static_cast<JamSession*>(context);
    float* monitor = self->monitorBuf_.data();
    float* dry = self->dryBuf_.data();
    self->chain_.process(in, static_cast<int>(frames), monitor, dry);
    self->monitorSlot_.use([&](tap::RenderEndpoint& r) { r.ring().writeFrames(monitor, frames, JamDspChain::kOutChannels); });

    const int countInEnd = self->chain_.countInEndFrame();
    const bool countingIn = self->chain_.metronome().countingIn();
    for (auto& slot : self->inputSinks_) {
        slot.use([&](RecordSink& s) {
            if (s.armed.load(std::memory_order_relaxed)) {
                writeSink(s, dry, frames);
            } else if (!s.waitForCountIn || (!countingIn && countInEnd < 0)) {
                s.armed.store(true, std::memory_order_relaxed);
                writeSink(s, dry, frames);
            } else if (countInEnd >= 0) {
                s.armed.store(true, std::memory_order_relaxed);
                writeSink(s, dry + static_cast<size_t>(countInEnd) * JamDspChain::kOutChannels,
                          frames - static_cast<uint32_t>(countInEnd));
            }
        });
    }
    self->publishBackingGain(self->backingConfigured_.load(std::memory_order_relaxed));
}

void JamSession::onBacking(void* context, const float* in, uint32_t frames) {
    JamSession* self = static_cast<JamSession*>(context);
    float* out = self->backingBuf_.data();
    const double target = GainLinks::jamBackingGain().load(std::memory_order_relaxed);
    const double c = self->backingRampCoeff_;
    float peak = 0.0f;
    for (uint32_t f = 0; f < frames; ++f) {
        self->backingCurrentGain_ = target + (self->backingCurrentGain_ - target) * c;
        const float g = static_cast<float>(self->backingCurrentGain_);
        for (int ch = 0; ch < JamDspChain::kOutChannels; ++ch) {
            const size_t i = static_cast<size_t>(f) * JamDspChain::kOutChannels + ch;
            float v = in[i] * g;
            if (!dsp::isFiniteSample(v)) v = 0.0f;
            out[i] = v;
            const float a = std::fabs(v);
            if (a > peak) peak = a;
        }
    }
    self->backingMeter_ += JamDspChain::kMeterAlpha * (std::min(1.0f, peak) - self->backingMeter_);
    self->backingPeak_.store(self->backingMeter_, std::memory_order_relaxed);

    const bool countingIn = self->chain_.metronome().countingIn();
    for (auto& slot : self->backingSinks_) {
        slot.use([&](RecordSink& s) {
            if (!s.armed.load(std::memory_order_relaxed)) {
                if (s.waitForCountIn && countingIn) return;
                s.armed.store(true, std::memory_order_relaxed);
            }
            writeSink(s, out, frames);
        });
    }
}

// ---------------------------------------------------------------- tuner

void JamSession::analysisThread() {
    setCurrentThreadName(L"FineTune.Engine.JamAnalysis");
    const size_t n = tunerHistory_.size();
    uint64_t lastVoiced = 0;
    int tick = 0;
    tap::SpscRingBuffer& ring = chain_.tunerRing();
    while (WaitForSingleObject(analysisStop_.get(), kAnalysisTickMs) == WAIT_TIMEOUT) {
        size_t fresh = 0;
        for (;;) {
            const size_t got = ring.read(tunerDrain_.data(), tunerDrain_.size());
            if (got == 0) break;
            fresh += got;
            if (got >= n) {
                std::memcpy(tunerHistory_.data(), tunerDrain_.data() + (got - n), n * sizeof(float));
            } else {
                std::memmove(tunerHistory_.data(), tunerHistory_.data() + got, (n - got) * sizeof(float));
                std::memcpy(tunerHistory_.data() + (n - got), tunerDrain_.data(), got * sizeof(float));
            }
        }
        if (!chain_.tunerEnabled()) {
            tunerHz_.store(0.0f, std::memory_order_relaxed);
            tunerNote_.store(-1, std::memory_order_relaxed);
            tunerConfidence_.store(0.0f, std::memory_order_relaxed);
            continue;
        }
        if (fresh == 0 || (++tick & 1) != 0) continue;  // estimate every 40 ms
        const PitchEstimate e = yin_.detect(tunerHistory_.data(), static_cast<int>(n));
        const uint64_t now = steadyMs();
        if (e.voiced) {
            const NoteEstimate note = YinPitchDetector::toNote(e.frequencyHz, tunerA4_.load(std::memory_order_relaxed));
            tunerHz_.store(static_cast<float>(e.frequencyHz), std::memory_order_relaxed);
            tunerNote_.store(note.midiNote, std::memory_order_relaxed);
            tunerCents_.store(static_cast<float>(note.cents), std::memory_order_relaxed);
            tunerConfidence_.store(static_cast<float>(e.confidence), std::memory_order_relaxed);
            lastVoiced = now;
        } else if (now - lastVoiced > static_cast<uint64_t>(kTunerHoldMs)) {
            tunerHz_.store(0.0f, std::memory_order_relaxed);
            tunerNote_.store(-1, std::memory_order_relaxed);
            tunerCents_.store(0.0f, std::memory_order_relaxed);
            tunerConfidence_.store(static_cast<float>(e.confidence), std::memory_order_relaxed);
        }
    }
}

// ---------------------------------------------------------------- status

void JamSession::status(FT_JamStatus* out) const {
    std::memset(out, 0, sizeof(*out));
    const bool run = running();
    out->state = state_.load(std::memory_order_acquire);
    out->sampleRate = run ? sampleRate_.load(std::memory_order_acquire) : 0;
    out->inputPeak = run ? chain_.inputPeak() : 0.0f;
    out->outputPeak = run ? chain_.outputPeak() : 0.0f;
    out->backingPeak = run && backingActive_.load() ? backingPeak_.load(std::memory_order_relaxed) : 0.0f;
    out->duckGainDb = run ? chain_.ducker().gainDb() : 0.0f;
    out->captureLatencyMs = run ? captureLatencyMs_.load(std::memory_order_relaxed) : 0.0f;
    out->renderLatencyMs = run ? renderLatencyMs_.load(std::memory_order_relaxed) : 0.0f;
    out->totalLatencyMs = out->captureLatencyMs + out->renderLatencyMs;
    out->lowLatency = run && lowLatency_.load(std::memory_order_relaxed) ? 1 : 0;
    const Metronome& m = chain_.metronome();
    out->metronomeBeat = run ? m.beatInBar() : -1;
    out->metronomeBar = run && m.beatInBar() >= 0 ? m.bar() : 0;
    out->countInBeatsRemaining = run ? m.countInBeatsRemaining() : 0;
    out->tunerHz = run ? tunerHz_.load(std::memory_order_relaxed) : 0.0f;
    out->tunerMidiNote = run ? tunerNote_.load(std::memory_order_relaxed) : -1;
    out->tunerCents = run ? tunerCents_.load(std::memory_order_relaxed) : 0.0f;
    out->tunerConfidence = run ? tunerConfidence_.load(std::memory_order_relaxed) : 0.0f;
    out->backingActive = run && backingActive_.load() ? 1 : 0;
    out->lastError = lastError_.load(std::memory_order_relaxed);
}

}  // namespace jam
}  // namespace ft
