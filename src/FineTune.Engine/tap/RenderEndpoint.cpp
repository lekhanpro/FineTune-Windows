// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "RenderEndpoint.h"

#include <avrt.h>

#include <algorithm>
#include <cmath>
#include <cstring>

#include "../src/Guids.h"
#include "../src/Log.h"
#include "../src/ThreadName.h"

namespace ft {
namespace tap {

namespace {

inline float sourceSample(const float* frame, int srcChannels, int dstChannel, int dstChannels) {
    if (srcChannels == dstChannels) return frame[dstChannel];
    if (srcChannels == 1) return dstChannel < 2 ? frame[0] : 0.0f;  // mono -> L/R
    if (dstChannels == 1) return 0.5f * (frame[0] + frame[1]);      // stereo+ -> mono
    return dstChannel < srcChannels ? frame[dstChannel] : 0.0f;     // copy min, zero rest
}

inline float clampUnit(float v) { return v > 1.0f ? 1.0f : (v < -1.0f ? -1.0f : v); }

}  // namespace

RenderEndpoint::~RenderEndpoint() { stop(); }

void RenderEndpoint::writeFrames(const float* src, int srcChannels, uint8_t* dst, const wasapi::FormatSummary& fmt,
                                 uint32_t frames) {
    const int dstChannels = fmt.channels;
    const int container = fmt.containerBits;
    for (uint32_t f = 0; f < frames; ++f) {
        const float* in = src + static_cast<size_t>(f) * srcChannels;
        for (int c = 0; c < dstChannels; ++c) {
            const float s = sourceSample(in, srcChannels, c, dstChannels);
            const size_t index = static_cast<size_t>(f) * dstChannels + c;
            if (fmt.isFloat) {
                if (container == 32) {
                    reinterpret_cast<float*>(dst)[index] = s;
                } else {
                    reinterpret_cast<double*>(dst)[index] = s;
                }
                continue;
            }
            const float v = clampUnit(s);
            switch (container) {
                case 16: {
                    const int16_t q = static_cast<int16_t>(std::lrint(v * 32767.0f));
                    std::memcpy(dst + index * 2, &q, 2);
                    break;
                }
                case 24: {
                    const int32_t q = static_cast<int32_t>(std::lrint(static_cast<double>(v) * 8388607.0));
                    uint8_t* p = dst + index * 3;
                    p[0] = static_cast<uint8_t>(q & 0xFF);
                    p[1] = static_cast<uint8_t>((q >> 8) & 0xFF);
                    p[2] = static_cast<uint8_t>((q >> 16) & 0xFF);
                    break;
                }
                case 32: {
                    // 24-in-32 and 32-bit PCM are both left-justified.
                    const int32_t q = static_cast<int32_t>(std::llrint(static_cast<double>(v) * 2147483647.0));
                    std::memcpy(dst + index * 4, &q, 4);
                    break;
                }
                default: break;
            }
        }
    }
}

HRESULT RenderEndpoint::open(IMMDevice* device, const std::wstring& uid, int sourceChannels, double sourceRate,
                             double targetLatencyMs) {
    if (device == nullptr || sourceChannels < 1 || sourceChannels > 32 || !(sourceRate > 0.0)) return E_INVALIDARG;
    stop();
    uid_ = uid;
    sourceChannels_ = sourceChannels;
    failed_.store(false, std::memory_order_release);

    HRESULT hr = device->Activate(guids::IID_AudioClient, CLSCTX_ALL, nullptr, client_.putVoid());
    if (FAILED(hr)) return hr;
    WAVEFORMATEX* mix = nullptr;
    hr = client_->GetMixFormat(&mix);
    if (FAILED(hr) || mix == nullptr) return FAILED(hr) ? hr : E_FAIL;
    std::vector<uint8_t> mixBytes(sizeof(WAVEFORMATEX) + mix->cbSize);
    std::memcpy(mixBytes.data(), mix, mixBytes.size());
    CoTaskMemFree(mix);
    const WAVEFORMATEX* mixFormat = reinterpret_cast<const WAVEFORMATEX*>(mixBytes.data());
    format_ = wasapi::DeviceInspector::summarize(mixFormat);
    if (!format_.valid || !(format_.isFloat || format_.containerBits == 16 || format_.containerBits == 24 ||
                            format_.containerBits == 32)) {
        return AUDCLNT_E_UNSUPPORTED_FORMAT;
    }

    // Low-latency path (Windows 10+): engine minimum period.
    lowLatency_ = false;
    ComPtr<IAudioClient3> client3;
    if (SUCCEEDED(client_.as(guids::IID_AudioClient3, client3)) && client3) {
        UINT32 defaultPeriod = 0, fundamental = 0, minPeriod = 0, maxPeriod = 0;
        if (SUCCEEDED(client3->GetSharedModeEnginePeriod(mixFormat, &defaultPeriod, &fundamental, &minPeriod, &maxPeriod)) &&
            minPeriod > 0 &&
            SUCCEEDED(client3->InitializeSharedAudioStream(AUDCLNT_STREAMFLAGS_EVENTCALLBACK, minPeriod, mixFormat, nullptr))) {
            lowLatency_ = true;
        }
    }
    if (!lowLatency_) {
        client3.reset();
        client_.reset();
        hr = device->Activate(guids::IID_AudioClient, CLSCTX_ALL, nullptr, client_.putVoid());
        if (FAILED(hr)) return hr;
        const REFERENCE_TIME tenMs = 100000;
        hr = client_->Initialize(AUDCLNT_SHAREMODE_SHARED, AUDCLNT_STREAMFLAGS_EVENTCALLBACK | AUDCLNT_STREAMFLAGS_NOPERSIST,
                                 tenMs, 0, mixFormat, nullptr);
        if (FAILED(hr)) return hr;
    }

    sampleEvent_.reset(CreateEventW(nullptr, FALSE, FALSE, nullptr));
    stopEvent_.reset(CreateEventW(nullptr, TRUE, FALSE, nullptr));
    if (!sampleEvent_ || !stopEvent_) return HRESULT_FROM_WIN32(GetLastError());
    hr = client_->SetEventHandle(sampleEvent_.get());
    if (FAILED(hr)) return hr;
    hr = client_->GetBufferSize(&bufferFrames_);
    if (FAILED(hr) || bufferFrames_ == 0) return FAILED(hr) ? hr : E_FAIL;
    hr = client_->GetService(guids::IID_AudioRenderClient, render_.putVoid());
    if (FAILED(hr)) return hr;

    const double latency = std::max(targetLatencyMs, 2.0 * 1000.0 * bufferFrames_ / format_.sampleRate);
    const size_t ringSamples = static_cast<size_t>(std::ceil(sourceRate * kRingSeconds)) * static_cast<size_t>(sourceChannels);
    if (!ring_.prepare(std::max<size_t>(ringSamples, static_cast<size_t>(sourceChannels) * 4096))) return E_OUTOFMEMORY;
    latencyMs_ = latency + 1000.0 * bufferFrames_ / format_.sampleRate;
    drift_.prepare(sourceChannels, sourceRate, static_cast<double>(format_.sampleRate), static_cast<int>(bufferFrames_),
                   latency);
    scratch_.assign(static_cast<size_t>(bufferFrames_) * sourceChannels, 0.0f);
    return S_OK;
}

HRESULT RenderEndpoint::start() {
    if (!client_ || !render_) return E_UNEXPECTED;
    if (thread_.joinable()) return S_OK;
    // Pre-roll one buffer of silence so the first period does not glitch.
    BYTE* data = nullptr;
    if (SUCCEEDED(render_->GetBuffer(bufferFrames_, &data))) render_->ReleaseBuffer(bufferFrames_, AUDCLNT_BUFFERFLAGS_SILENT);
    ResetEvent(stopEvent_.get());
    const HRESULT hr = client_->Start();
    if (FAILED(hr)) return hr;
    thread_ = std::thread([this]() { renderThread(); });
    return S_OK;
}

void RenderEndpoint::stop() {
    if (thread_.joinable()) {
        SetEvent(stopEvent_.get());
        thread_.join();
    }
    if (client_) client_->Stop();
    render_.reset();
    client_.reset();
    sampleEvent_.reset();
    stopEvent_.reset();
}

void RenderEndpoint::renderThread() {
    ComApartment com;
    setCurrentThreadName(L"FineTune.Engine.Render");
    DWORD taskIndex = 0;
    HANDLE mmcss = AvSetMmThreadCharacteristicsW(L"Pro Audio", &taskIndex);
    if (mmcss != nullptr) AvSetMmThreadPriority(mmcss, AVRT_PRIORITY_HIGH);

    HANDLE waits[2] = {stopEvent_.get(), sampleEvent_.get()};
    for (;;) {
        const DWORD w = WaitForMultipleObjects(2, waits, FALSE, 2000);
        if (w == WAIT_OBJECT_0) break;
        if (w != WAIT_OBJECT_0 + 1) continue;  // timeout: device stalled; keep waiting for stop
        UINT32 padding = 0;
        HRESULT hr = client_->GetCurrentPadding(&padding);
        if (FAILED(hr)) {
            failed_.store(true, std::memory_order_release);
            break;
        }
        const UINT32 available = bufferFrames_ > padding ? bufferFrames_ - padding : 0;
        if (available == 0) continue;
        BYTE* data = nullptr;
        hr = render_->GetBuffer(available, &data);
        if (FAILED(hr)) {
            failed_.store(true, std::memory_order_release);
            break;
        }
        drift_.process(ring_, scratch_.data(), static_cast<int>(available));
        writeFrames(scratch_.data(), sourceChannels_, data, format_, available);
        hr = render_->ReleaseBuffer(available, 0);
        if (FAILED(hr)) {
            failed_.store(true, std::memory_order_release);
            break;
        }
    }
    if (mmcss != nullptr) AvRevertMmThreadCharacteristics(mmcss);
}

}  // namespace tap
}  // namespace ft
