// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "ProcessLoopbackTap.h"

#include <avrt.h>

#include <algorithm>
#include <cstring>

#include "../src/Guids.h"
#include "../src/Log.h"
#include "../src/ThreadName.h"

namespace ft {
namespace tap {

namespace {

const wchar_t kProcessLoopbackDevice[] = L"VAD\\Process_Loopback";  // VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK

typedef HRESULT(WINAPI* ActivateAudioInterfaceAsyncFn)(LPCWSTR, REFIID, PROPVARIANT*,
                                                       IFtActivateAudioInterfaceCompletionHandler*,
                                                       IFtActivateAudioInterfaceAsyncOperation**);

ActivateAudioInterfaceAsyncFn activateFn() {
    static const ActivateAudioInterfaceAsyncFn fn = []() -> ActivateAudioInterfaceAsyncFn {
        HMODULE m = LoadLibraryExW(L"mmdevapi.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (m == nullptr) return nullptr;
        return reinterpret_cast<ActivateAudioInterfaceAsyncFn>(
            reinterpret_cast<void*>(GetProcAddress(m, "ActivateAudioInterfaceAsync")));
    }();
    return fn;
}

/// Agile completion handler: signals an event and keeps the activation result.
class CompletionHandler final : public IFtActivateAudioInterfaceCompletionHandler {
public:
    CompletionHandler() : done_(CreateEventW(nullptr, TRUE, FALSE, nullptr)) {}

    ULONG STDMETHODCALLTYPE AddRef() override { return InterlockedIncrement(&refs_); }
    ULONG STDMETHODCALLTYPE Release() override {
        const ULONG r = InterlockedDecrement(&refs_);
        if (r == 0) delete this;
        return r;
    }
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** out) override {
        if (out == nullptr) return E_POINTER;
        if (IsEqualIID(riid, guids::IID_Unknown) || IsEqualIID(riid, guids::IID_ActivateAudioInterfaceCompletionHandler) ||
            IsEqualIID(riid, guids::IID_AgileObject)) {
            // IAgileObject is a marker interface (no methods): any IUnknown-compatible pointer works.
            *out = static_cast<IFtActivateAudioInterfaceCompletionHandler*>(this);
            AddRef();
            return S_OK;
        }
        *out = nullptr;
        return E_NOINTERFACE;
    }
    HRESULT STDMETHODCALLTYPE ActivateCompleted(IFtActivateAudioInterfaceAsyncOperation* operation) override {
        HRESULT activateResult = E_UNEXPECTED;
        IUnknown* unknown = nullptr;
        HRESULT hr = operation != nullptr ? operation->GetActivateResult(&activateResult, &unknown) : E_POINTER;
        if (SUCCEEDED(hr)) hr = activateResult;
        if (SUCCEEDED(hr) && unknown != nullptr) {
            hr = unknown->QueryInterface(guids::IID_AudioClient, client_.putVoid());
        }
        if (unknown != nullptr) unknown->Release();
        result_ = hr;
        SetEvent(done_.get());
        return S_OK;
    }

    HANDLE doneEvent() const { return done_.get(); }
    HRESULT result() const { return result_; }
    ComPtr<IAudioClient> client() const { return client_; }

private:
    ~CompletionHandler() = default;
    volatile LONG refs_ = 1;
    UniqueHandle done_;
    HRESULT result_ = E_PENDING;
    ComPtr<IAudioClient> client_;
};

}  // namespace

ProcessLoopbackTap::~ProcessLoopbackTap() { stop(); }

bool ProcessLoopbackTap::isSupported() { return windowsBuildNumber() >= kMinimumBuild && activateFn() != nullptr; }

HRESULT ProcessLoopbackTap::activate(DWORD pid, ComPtr<IAudioClient>& client) {
    ActivateAudioInterfaceAsyncFn fn = activateFn();
    if (fn == nullptr || windowsBuildNumber() < kMinimumBuild) return E_NOTIMPL;

    FtAudioClientActivationParams params = {};
    params.activationType = FtActivationTypeProcessLoopback;
    params.processLoopbackParams.targetProcessId = pid;
    params.processLoopbackParams.processLoopbackMode = FtLoopbackIncludeTargetProcessTree;

    PROPVARIANT pv;
    PropVariantInit(&pv);
    pv.vt = VT_BLOB;
    pv.blob.cbSize = sizeof(params);
    pv.blob.pBlobData = reinterpret_cast<BYTE*>(&params);

    ComPtr<CompletionHandler> handler;
    handler.attach(new CompletionHandler());
    if (handler->doneEvent() == nullptr) return E_OUTOFMEMORY;
    ComPtr<IFtActivateAudioInterfaceAsyncOperation> operation;
    HRESULT hr = fn(kProcessLoopbackDevice, guids::IID_AudioClient, &pv, handler.get(), operation.put());
    // pv points at stack memory: never PropVariantClear it.
    if (FAILED(hr)) return hr;
    if (WaitForSingleObject(handler->doneEvent(), kActivationTimeoutMs) != WAIT_OBJECT_0) return HRESULT_FROM_WIN32(ERROR_TIMEOUT);
    if (FAILED(handler->result())) return handler->result();
    client = handler->client();
    return client ? S_OK : E_NOINTERFACE;
}

HRESULT ProcessLoopbackTap::open(DWORD pid, uint32_t sampleRate, uint16_t channels) {
    stop();
    if (pid == 0 || sampleRate < 8000 || sampleRate > 384000 || channels == 0 || channels > 8) return E_INVALIDARG;
    pid_ = pid;
    sampleRate_ = sampleRate;
    channels_ = channels;
    failed_.store(false, std::memory_order_release);

    // Process loopback clients do not implement GetMixFormat: the engine converts to the
    // requested format (AUTOCONVERTPCM). Prefer float; fall back to 16-bit PCM.
    const DWORD flags = AUDCLNT_STREAMFLAGS_LOOPBACK | AUDCLNT_STREAMFLAGS_EVENTCALLBACK | AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM |
                        AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY;
    const REFERENCE_TIME bufferDuration = 200000;  // 20 ms
    HRESULT hr = E_FAIL;
    for (int attempt = 0; attempt < 2; ++attempt) {
        floatFormat_ = attempt == 0;
        WAVEFORMATEX fmt = {};
        fmt.wFormatTag = floatFormat_ ? WAVE_FORMAT_IEEE_FLOAT : WAVE_FORMAT_PCM;
        fmt.nChannels = channels;
        fmt.nSamplesPerSec = sampleRate;
        fmt.wBitsPerSample = floatFormat_ ? 32 : 16;
        fmt.nBlockAlign = static_cast<WORD>(fmt.nChannels * fmt.wBitsPerSample / 8);
        fmt.nAvgBytesPerSec = fmt.nSamplesPerSec * fmt.nBlockAlign;
        fmt.cbSize = 0;
        client_.reset();
        hr = activate(pid, client_);
        if (FAILED(hr)) return hr;  // activation failures are not format related
        hr = client_->Initialize(AUDCLNT_SHAREMODE_SHARED, flags, bufferDuration, 0, &fmt, nullptr);
        if (SUCCEEDED(hr)) break;
    }
    if (FAILED(hr)) return hr;

    sampleEvent_.reset(CreateEventW(nullptr, FALSE, FALSE, nullptr));
    stopEvent_.reset(CreateEventW(nullptr, TRUE, FALSE, nullptr));
    if (!sampleEvent_ || !stopEvent_) return HRESULT_FROM_WIN32(GetLastError());
    hr = client_->SetEventHandle(sampleEvent_.get());
    if (FAILED(hr)) return hr;
    hr = client_->GetService(guids::IID_AudioCaptureClient, capture_.putVoid());
    if (FAILED(hr)) return hr;
    // 500 ms of scratch: larger packets are delivered in chunks.
    scratch_.assign(static_cast<size_t>(sampleRate / 2) * channels, 0.0f);
    return S_OK;
}

HRESULT ProcessLoopbackTap::start(PacketHandler handler, void* context) {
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

void ProcessLoopbackTap::stop() {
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

void ProcessLoopbackTap::captureThread() {
    ComApartment com;
    setCurrentThreadName(L"FineTune.Engine.Capture");
    DWORD taskIndex = 0;
    HANDLE mmcss = AvSetMmThreadCharacteristicsW(L"Pro Audio", &taskIndex);
    if (mmcss != nullptr) AvSetMmThreadPriority(mmcss, AVRT_PRIORITY_HIGH);

    const uint32_t chunkFrames = maxFramesPerCallback();
    HANDLE waits[2] = {stopEvent_.get(), sampleEvent_.get()};
    bool running = true;
    while (running) {
        const DWORD w = WaitForMultipleObjects(2, waits, FALSE, 2000);
        if (w == WAIT_OBJECT_0) break;
        if (w != WAIT_OBJECT_0 + 1) continue;  // idle app: process loopback delivers no packets
        for (;;) {
            UINT32 packet = 0;
            HRESULT hr = capture_->GetNextPacketSize(&packet);
            if (FAILED(hr)) {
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
                failed_.store(true, std::memory_order_release);
                running = false;
                break;
            }
            const bool silent = (flags & AUDCLNT_BUFFERFLAGS_SILENT) != 0 || data == nullptr;
            uint32_t offset = 0;
            while (offset < frames) {
                const uint32_t n = std::min(chunkFrames, frames - offset);
                const size_t samples = static_cast<size_t>(n) * channels_;
                float* out = scratch_.data();
                if (silent) {
                    std::memset(out, 0, samples * sizeof(float));
                } else if (floatFormat_) {
                    std::memcpy(out, reinterpret_cast<const float*>(data) + static_cast<size_t>(offset) * channels_,
                                samples * sizeof(float));
                } else {
                    const int16_t* in = reinterpret_cast<const int16_t*>(data) + static_cast<size_t>(offset) * channels_;
                    for (size_t i = 0; i < samples; ++i) out[i] = static_cast<float>(in[i]) * (1.0f / 32768.0f);
                }
                handler_(context_, out, n);
                offset += n;
            }
            capture_->ReleaseBuffer(frames);
        }
    }
    if (mmcss != nullptr) AvRevertMmThreadCharacteristics(mmcss);
}

}  // namespace tap
}  // namespace ft
