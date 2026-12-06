// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "CaptureEndpoint.h"

#include <avrt.h>

#include <algorithm>
#include <cstring>

#include "../src/Guids.h"
#include "../src/Log.h"
#include "../src/ThreadName.h"

namespace ft {
namespace jam {

CaptureEndpoint::~CaptureEndpoint() { stop(); }

void CaptureEndpoint::toFloat(const uint8_t* src, const wasapi::FormatSummary& fmt, float* dst, uint32_t frames) {
    const size_t samples = static_cast<size_t>(frames) * fmt.channels;
    if (fmt.isFloat) {
        if (fmt.containerBits == 64) {
            const double* in = reinterpret_cast<const double*>(src);
            for (size_t i = 0; i < samples; ++i) dst[i] = static_cast<float>(in[i]);
        } else {
            std::memcpy(dst, src, samples * sizeof(float));
        }
        return;
    }
    switch (fmt.containerBits) {
        case 16:
            for (size_t i = 0; i < samples; ++i) {
                int16_t v;
                std::memcpy(&v, src + i * 2, 2);
                dst[i] = static_cast<float>(v) * (1.0f / 32768.0f);
            }
            break;
        case 24:
            for (size_t i = 0; i < samples; ++i) {
                const uint8_t* p = src + i * 3;
                int32_t v = static_cast<int32_t>(static_cast<uint32_t>(p[0]) << 8 | static_cast<uint32_t>(p[1]) << 16 |
                                                 static_cast<uint32_t>(p[2]) << 24);
                dst[i] = static_cast<float>(static_cast<double>(v) * (1.0 / 2147483648.0));
            }
            break;
        case 32:
            for (size_t i = 0; i < samples; ++i) {
                int32_t v;
                std::memcpy(&v, src + i * 4, 4);
                dst[i] = static_cast<float>(static_cast<double>(v) * (1.0 / 2147483648.0));
            }
            break;
        default: std::memset(dst, 0, samples * sizeof(float)); break;
    }
}

HRESULT CaptureEndpoint::open(IMMDevice* device) {
    if (device == nullptr) return E_INVALIDARG;
    stop();
    failed_.store(false, std::memory_order_release);
    lastError_.store(S_OK, std::memory_order_release);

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
    if (!format_.valid || format_.channels == 0 ||
        !(format_.isFloat || format_.containerBits == 16 || format_.containerBits == 24 || format_.containerBits == 32)) {
        return AUDCLNT_E_UNSUPPORTED_FORMAT;
    }

    lowLatency_ = false;
    UINT32 periodFrames = 0;
    ComPtr<IAudioClient3> client3;
    if (SUCCEEDED(client_.as(guids::IID_AudioClient3, client3)) && client3) {
        UINT32 defaultPeriod = 0, fundamental = 0, minPeriod = 0, maxPeriod = 0;
        if (SUCCEEDED(client3->GetSharedModeEnginePeriod(mixFormat, &defaultPeriod, &fundamental, &minPeriod, &maxPeriod)) &&
            minPeriod > 0 &&
            SUCCEEDED(client3->InitializeSharedAudioStream(AUDCLNT_STREAMFLAGS_EVENTCALLBACK, minPeriod, mixFormat, nullptr))) {
            lowLatency_ = true;
            periodFrames = minPeriod;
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
        periodFrames = format_.sampleRate / 100;
    }

    sampleEvent_.reset(CreateEventW(nullptr, FALSE, FALSE, nullptr));
    stopEvent_.reset(CreateEventW(nullptr, TRUE, FALSE, nullptr));
    if (!sampleEvent_ || !stopEvent_) return HRESULT_FROM_WIN32(GetLastError());
    hr = client_->SetEventHandle(sampleEvent_.get());
    if (FAILED(hr)) return hr;
    hr = client_->GetService(guids::IID_AudioCaptureClient, capture_.putVoid());
    if (FAILED(hr)) return hr;
    UINT32 bufferFrames = 0;
    client_->GetBufferSize(&bufferFrames);
    REFERENCE_TIME streamLatency = 0;
    client_->GetStreamLatency(&streamLatency);
    latencyMs_ = 1000.0 * periodFrames / format_.sampleRate + static_cast<double>(streamLatency) / 10000.0;

    chunkFrames_ = std::max<uint32_t>(bufferFrames, 1024);
    scratch_.assign(static_cast<size_t>(chunkFrames_) * format_.channels, 0.0f);
    return S_OK;
}

HRESULT CaptureEndpoint::start(PacketHandler handler, void* context) {
    if (!client_ || !capture_ || handler == nullptr) return E_UNEXPECTED;
    if (thread_.joinable()) return S_OK;
    handler_ = handler;
    context_ = context;
    ResetEvent(stopEvent_.get());
    const HRESULT hr = client_->Start();
    if (FAILED(hr)) return hr;
    thread_ = std::thread([this]() { captureThread(); });
    return S_OK;
}

void CaptureEndpoint::stop() {
    if (thread_.joinable()) {
        SetEvent(stopEvent_.get());
        thread_.join();
    }
    if (client_) client_->Stop();
    capture_.reset();
    client_.reset();
    sampleEvent_.reset();
    stopEvent_.reset();
}

void CaptureEndpoint::captureThread() {
    ComApartment com;
    setCurrentThreadName(L"FineTune.Engine.JamCapture");
    DWORD taskIndex = 0;
    HANDLE mmcss = AvSetMmThreadCharacteristicsW(L"Pro Audio", &taskIndex);
    if (mmcss != nullptr) AvSetMmThreadPriority(mmcss, AVRT_PRIORITY_CRITICAL);

    const size_t bytesPerFrame = static_cast<size_t>(format_.channels) * (format_.containerBits / 8);
    HANDLE waits[2] = {stopEvent_.get(), sampleEvent_.get()};
    bool running = true;
    while (running) {
        const DWORD w = WaitForMultipleObjects(2, waits, FALSE, 2000);
        if (w == WAIT_OBJECT_0) break;
        if (w != WAIT_OBJECT_0 + 1) continue;
        for (;;) {
            UINT32 packet = 0;
            HRESULT hr = capture_->GetNextPacketSize(&packet);
            if (FAILED(hr)) {
                lastError_.store(hr, std::memory_order_release);
                failed_.store(true, std::memory_order_release);
                running = false;
                break;
            }
            if (packet == 0) break;
            BYTE* data = nullptr;
            UINT32 frames = 0;
            DWORD flags = 0;
            hr = capture_->GetBuffer(&data, &frames, &flags, nullptr, nullptr);
            if (FAILED(hr)) {
                lastError_.store(hr, std::memory_order_release);
                failed_.store(true, std::memory_order_release);
                running = false;
                break;
            }
            const bool silent = (flags & AUDCLNT_BUFFERFLAGS_SILENT) != 0 || data == nullptr;
            uint32_t offset = 0;
            while (offset < frames) {
                const uint32_t n = std::min(chunkFrames_, frames - offset);
                float* out = scratch_.data();
                if (silent) {
                    std::memset(out, 0, static_cast<size_t>(n) * format_.channels * sizeof(float));
                } else {
                    toFloat(data + offset * bytesPerFrame, format_, out, n);
                }
                handler_(context_, out, n);
                offset += n;
            }
            capture_->ReleaseBuffer(frames);
        }
    }
    if (mmcss != nullptr) AvRevertMmThreadCharacteristics(mmcss);
}

}  // namespace jam
}  // namespace ft
