// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// Engine: owns every subsystem behind the C-ABI (include/FineTuneEngine.h).
// Threads:
//   * worker (COM MTA)      — all control-plane COM work; every API call is marshalled here,
//   * callback dispatcher   — the ONLY thread that invokes app callbacks (queue),
//   * per-tap capture/render RT threads (MMCSS), the DDC bus thread, the media-key hook
//     thread, and audio-service COM notification threads (which only post to the worker).
// Lifecycle: Stopped -> Running -> Stopping -> Stopped. API calls are counted while in
// flight so Shutdown never tears subsystems down under a running call.
#pragma once
#include <atomic>
#include <cstdint>
#include <map>
#include <memory>
#include <mutex>
#include <string>
#include <vector>

#include "../include/FineTuneEngine.h"
#include "CallbackDispatcher.h"
#include "Common.h"
#include "EngineTypes.h"
#include "WorkerThread.h"

namespace ft {

namespace wasapi {
class DeviceEnumerator;
class PolicyConfig;
class AudioPolicyConfig;
class DeviceVolumeMonitor;
class AudioSessionMonitor;
class SystemSoundsSession;
class NotificationClient;
struct DeviceNotification;
}  // namespace wasapi
namespace ddc {
class DdcController;
}
namespace keys {
class MediaKeyHook;
class FeedbackTone;
}  // namespace keys
namespace tap {
class CrashGuard;
class TapManager;
}  // namespace tap
namespace jam {
class JamSession;
class RecordingManager;
class SpectrumService;
}  // namespace jam

class Engine {
public:
    static constexpr uint32_t kHealthIntervalMs = 1000;
    static constexpr uint32_t kSessionSweepMs = 2000;
    static constexpr uint32_t kPeakPollMs = 33;
    static constexpr uint64_t kPeakIdleMs = 2000;
    static constexpr float kPeakAlpha = 0.35f;

    static Engine& instance();

    FT_RESULT initialize(const FT_EngineCallbacks* callbacks, const wchar_t* journalPath);
    FT_RESULT shutdown();
    int32_t tier() const { return tier_.load(std::memory_order_acquire); }
    FT_RESULT runOrphanCleanup();

    // Devices
    FT_RESULT enumerateDevices(int32_t flow, FT_DeviceCallback cb, void* user);
    FT_RESULT setDefaultDevice(const wchar_t* uid, int32_t flow);
    FT_RESULT getDeviceVolume(const wchar_t* uid, float* volume01, int32_t* muted);
    FT_RESULT setDeviceVolume(const wchar_t* uid, float volume01);
    FT_RESULT setDeviceMute(const wchar_t* uid, int32_t muted);
    FT_RESULT setDeviceVolumeTierOverride(const wchar_t* uid, int32_t tier);
    int32_t getEffectiveVolumeTier(const wchar_t* uid);
    FT_RESULT flushDdc();
    FT_RESULT getSupportedSampleRates(const wchar_t* uid, uint32_t* rates, int32_t* count);
    FT_RESULT setDeviceSampleRate(const wchar_t* uid, uint32_t sampleRate);
    FT_RESULT setDeviceAutoEQ(const wchar_t* uid, const FT_AutoEQProfile* profile);

    // Sessions / apps
    FT_RESULT enumerateSessions(FT_SessionCallback cb, void* user);
    FT_RESULT setAppState(const FT_AppState* state);
    FT_RESULT setAppIgnored(const wchar_t* appId, int32_t ignored);
    FT_RESULT getAppPeak(const wchar_t* appId, float* peak01);
    FT_RESULT getDevicePeak(const wchar_t* uid, float* peak01);
    FT_RESULT setGlobalDspSettings(const FT_GlobalDspSettings* settings);
    FT_RESULT setSystemSoundsVolume(float volume01);
    FT_RESULT getSystemSoundsVolume(float* volume01);

    // Media keys
    FT_RESULT enableMediaKeyHook(int32_t enabled);
    int32_t isMediaKeyHookActive();
    FT_RESULT playVolumeFeedback(float volume01);

    // Driver
    int32_t isVirtualSinkInstalled();

    // ABI 2: Jam Room, recorder, spectrum, sleep fade
    FT_RESULT jamConfigure(const FT_JamConfig* config);
    FT_RESULT jamStart();
    FT_RESULT jamStop();
    FT_RESULT jamGetStatus(FT_JamStatus* status);
    FT_RESULT startRecording(const FT_RecordingRequest* request, int32_t* recordingId);
    FT_RESULT stopRecording(int32_t recordingId);
    FT_RESULT getRecordingStatus(int32_t recordingId, FT_RecordingStatus* status);
    FT_RESULT getAppSpectrum(const wchar_t* appId, float* bins, int32_t binCount);
    FT_RESULT setSleepFade(float gain01);

private:
    enum class State : int { Stopped = 0, Running = 1, Stopping = 2 };

    /// RAII in-flight counter; ok() is false unless the engine is Running.
    class CallScope {
    public:
        explicit CallScope(Engine& e);
        ~CallScope();
        bool ok() const { return ok_; }

    private:
        Engine& e_;
        bool ok_;
    };

    Engine();
    ~Engine() = delete;  // process-lifetime singleton (never destroyed under the loader lock)

    template <typename F>
    FT_RESULT onWorker(F&& fn);

    // ---- worker-thread internals ----
    FT_RESULT startOnWorker(const std::wstring& journalPath);
    void stopOnWorker();
    std::vector<DWORD> pidsOnSink();
    void refreshDevices();
    void updateTier();
    void handleDeviceNotification(const wasapi::DeviceNotification& n);
    void handleExternalVolume(const std::wstring& uid);
    void handleDdcRefreshed();
    void scheduleHealth();
    void scheduleSessionSweep();
    void ensurePeakPolling();
    void pollPeaks();
    bool lookupDevice(const std::wstring& uid, DeviceRecord& out);
    void syncJamLinks();
    void ensureGainFollow();
    bool gainFollowNeeded() const;
    uint32_t renderRateFor(const std::wstring& appId);

    // ---- callbacks (any thread -> dispatcher) ----
    void emitDevice(int32_t evt, const DeviceRecord& rec);
    void emitSession(int32_t evt, const SessionRecord& rec);

    std::mutex lifecycleMutex_;
    std::atomic<State> state_{State::Stopped};
    std::atomic<int> inflight_{0};
    FT_EngineCallbacks callbacks_{};

    WorkerThread worker_;
    CallbackDispatcher dispatcher_;

    std::unique_ptr<wasapi::DeviceEnumerator> devices_;
    std::unique_ptr<wasapi::PolicyConfig> policyConfig_;
    std::unique_ptr<wasapi::AudioPolicyConfig> audioPolicy_;
    std::unique_ptr<ddc::DdcController> ddc_;
    std::unique_ptr<wasapi::DeviceVolumeMonitor> volumes_;
    std::unique_ptr<wasapi::AudioSessionMonitor> sessions_;
    std::unique_ptr<wasapi::SystemSoundsSession> systemSounds_;
    std::unique_ptr<tap::CrashGuard> crashGuard_;
    std::unique_ptr<tap::TapManager> taps_;
    wasapi::NotificationClient* notifications_ = nullptr;  // COM ref held while registered
    std::unique_ptr<jam::JamSession> jam_;
    std::unique_ptr<jam::RecordingManager> recordings_;
    std::unique_ptr<jam::SpectrumService> spectrum_;
    bool gainFollow_ = false;  // worker: 50 ms multiplier follower scheduled

    std::mutex keysMutex_;
    std::unique_ptr<keys::MediaKeyHook> mediaKeys_;
    std::unique_ptr<keys::FeedbackTone> tone_;

    std::atomic<int32_t> tier_{FT_TIER_DRIVERLESS};
    std::atomic<bool> sinkPresent_{false};
    std::atomic<bool> defaultRenderSoftware_{false};
    bool suppressSessionEvents_ = false;
    std::map<std::wstring, DeviceRecord> deviceCache_;  // worker only: last known records (all flows)

    // Peak cache (read by API threads without touching the worker).
    std::mutex peakMutex_;
    std::map<std::wstring, float> appPeaks_;
    std::map<std::wstring, float> devicePeaks_;
    std::map<std::wstring, uint64_t> appPeakRequests_;
    std::map<std::wstring, uint64_t> devicePeakRequests_;
    std::atomic<bool> peakPolling_{false};
};

}  // namespace ft
