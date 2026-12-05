// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// WASAPI process-loopback capture of one process tree (spec §2 Tier A step 3), following
// the design of Windows-classic-samples "ApplicationLoopback" (MIT):
//   ActivateAudioInterfaceAsync(VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK, IID_IAudioClient,
//       AUDIOCLIENT_ACTIVATION_PARAMS{ PROCESS_LOOPBACK, { pid, INCLUDE_TARGET_PROCESS_TREE } })
//   with an agile (IAgileObject) completion handler, then
//   IAudioClient::Initialize(shared, LOOPBACK | EVENTCALLBACK | AUTOCONVERTPCM) in 32-bit
//   float (16-bit PCM fallback), and an MMCSS "Pro Audio" capture thread.
// Requires Windows build 20348+. The activation structs and the async-activation
// interfaces are declared locally (layout-identical to audioclientactivationparams.h /
// mmdeviceapi.h) and ActivateAudioInterfaceAsync is resolved from mmdevapi.dll at run
// time, so the same code builds with the MSVC SDK and mingw-w64.
#pragma once
#include <atomic>
#include <cstdint>
#include <thread>
#include <vector>

#include "../src/Common.h"

namespace ft {
namespace tap {

// ---- audioclientactivationparams.h equivalents ----
enum FtAudioClientActivationType : int { FtActivationTypeDefault = 0, FtActivationTypeProcessLoopback = 1 };
enum FtProcessLoopbackMode : int { FtLoopbackIncludeTargetProcessTree = 0, FtLoopbackExcludeTargetProcessTree = 1 };
struct FtProcessLoopbackParams {
    DWORD targetProcessId;
    FtProcessLoopbackMode processLoopbackMode;
};
struct FtAudioClientActivationParams {
    FtAudioClientActivationType activationType;
    FtProcessLoopbackParams processLoopbackParams;
};
static_assert(sizeof(FtAudioClientActivationParams) == 12, "AUDIOCLIENT_ACTIVATION_PARAMS layout");

// ---- mmdeviceapi.h async activation interfaces ----
struct IFtActivateAudioInterfaceAsyncOperation : public IUnknown {
    virtual HRESULT STDMETHODCALLTYPE GetActivateResult(HRESULT* activateResult, IUnknown** activatedInterface) = 0;
};
struct IFtActivateAudioInterfaceCompletionHandler : public IUnknown {
    virtual HRESULT STDMETHODCALLTYPE ActivateCompleted(IFtActivateAudioInterfaceAsyncOperation* operation) = 0;
};

class ProcessLoopbackTap {
public:
    /// RT callback: `frames` interleaved float frames (`channels()` wide). Silent packets
    /// are delivered as zeros so downstream timing stays continuous.
    using PacketHandler = void (*)(void* context, const float* interleaved, uint32_t frames);

    static constexpr uint32_t kMinimumBuild = 20348;
    static constexpr uint32_t kActivationTimeoutMs = 5000;

    ProcessLoopbackTap() = default;
    ~ProcessLoopbackTap();
    ProcessLoopbackTap(const ProcessLoopbackTap&) = delete;
    ProcessLoopbackTap& operator=(const ProcessLoopbackTap&) = delete;

    static bool isSupported();

    /// Control thread (MTA): activate + initialize. Blocks up to kActivationTimeoutMs.
    HRESULT open(DWORD pid, uint32_t sampleRate, uint16_t channels);
    HRESULT start(PacketHandler handler, void* context);
    void stop();

    DWORD pid() const { return pid_; }
    uint32_t sampleRate() const { return sampleRate_; }
    uint16_t channels() const { return channels_; }
    bool failed() const { return failed_.load(std::memory_order_acquire); }
    uint32_t maxFramesPerCallback() const { return static_cast<uint32_t>(scratch_.size() / (channels_ ? channels_ : 1)); }

private:
    HRESULT activate(DWORD pid, ComPtr<IAudioClient>& client);
    void captureThread();

    DWORD pid_ = 0;
    uint32_t sampleRate_ = 48000;
    uint16_t channels_ = 2;
    bool floatFormat_ = true;
    ComPtr<IAudioClient> client_;
    ComPtr<IAudioCaptureClient> capture_;
    UniqueHandle sampleEvent_;
    UniqueHandle stopEvent_;
    std::thread thread_;
    PacketHandler handler_ = nullptr;
    void* context_ = nullptr;
    std::vector<float> scratch_;
    std::atomic<bool> failed_{false};
};

}  // namespace tap
}  // namespace ft
