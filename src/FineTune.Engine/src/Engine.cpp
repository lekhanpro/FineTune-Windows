// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "Engine.h"

#include <algorithm>
#include <cmath>
#include <set>

#include "../ddc/DdcController.h"
#include "../dsp/DeferredDeleter.h"
#include "../dsp/VolumeMapping.h"
#include "../jam/GainLinks.h"
#include "../jam/JamSession.h"
#include "../jam/RecordingManager.h"
#include "../jam/SpectrumService.h"
#include "../keys/FeedbackTone.h"
#include "../keys/MediaKeyHook.h"
#include "../tap/CrashGuard.h"
#include "../tap/ProcessLoopbackTap.h"
#include "../tap/TapManager.h"
#include "../tap/VirtualSinkDetector.h"
#include "../wasapi/AudioPolicyConfig.h"
#include "../wasapi/AudioSessionMonitor.h"
#include "../wasapi/DeviceEnumerator.h"
#include "../wasapi/DeviceInspector.h"
#include "../wasapi/DeviceVolumeMonitor.h"
#include "../wasapi/NotificationClient.h"
#include "../wasapi/PolicyConfig.h"
#include "../wasapi/ProcessTree.h"
#include "../wasapi/SystemSoundsSession.h"
#include "Guids.h"
#include "Log.h"

namespace ft {

// ---------------------------------------------------------------- lifecycle plumbing

Engine& Engine::instance() {
    static Engine* engine = new Engine();
    return *engine;
}

Engine::Engine() = default;

Engine::CallScope::CallScope(Engine& e) : e_(e), ok_(false) {
    e_.inflight_.fetch_add(1, std::memory_order_acq_rel);
    ok_ = e_.state_.load(std::memory_order_acquire) == State::Running;
}

Engine::CallScope::~CallScope() { e_.inflight_.fetch_sub(1, std::memory_order_acq_rel); }

template <typename F>
FT_RESULT Engine::onWorker(F&& fn) {
    CallScope scope(*this);
    if (!scope.ok()) return FT_E_NOT_INITIALIZED;
    return worker_.invoke([&fn]() -> FT_RESULT {
        try {
            return fn();
        } catch (const std::bad_alloc&) {
            return static_cast<FT_RESULT>(E_OUTOFMEMORY);
        } catch (const std::exception& e) {
            FT_LOGE(L"engine call threw: %hs", e.what());
            return FT_E_FAIL;
        }
    });
}

FT_RESULT Engine::initialize(const FT_EngineCallbacks* callbacks, const wchar_t* journalPath) {
    std::lock_guard<std::mutex> lifecycle(lifecycleMutex_);
    if (state_.load() == State::Running) return FT_OK;
    if (journalPath == nullptr || journalPath[0] == L'\0') return FT_E_INVALIDARG;

    callbacks_ = callbacks != nullptr ? *callbacks : FT_EngineCallbacks{};
    dispatcher_.start();
    if (callbacks_.onLog != nullptr) {
        const FT_LogCallback onLog = callbacks_.onLog;
        void* user = callbacks_.user;
        log::setSink([this, onLog, user](int level, const std::wstring& msg) {
            dispatcher_.post([onLog, user, level, msg]() { onLog(level, msg.c_str(), user); });
        });
    }
    if (!worker_.start(L"FineTune.Engine.Worker")) {
        log::setSink(nullptr);
        dispatcher_.stop(false);
        return static_cast<FT_RESULT>(CO_E_NOTINITIALIZED);
    }
    const std::wstring journal(journalPath);
    FT_RESULT result = FT_E_FAIL;
    try {
        result = worker_.invoke([this, &journal]() { return startOnWorker(journal); });
    } catch (...) {
        result = FT_E_FAIL;
    }
    if (result != FT_OK) {
        try {
            worker_.invoke([this]() { stopOnWorker(); });
        } catch (...) {
        }
        worker_.stop();
        log::setSink(nullptr);
        dispatcher_.stop(false);
        return result;
    }
    state_.store(State::Running, std::memory_order_release);
    try {
        worker_.invoke([this]() {
            scheduleHealth();
            scheduleSessionSweep();
        });
    } catch (...) {
    }
    FT_LOGI(L"engine initialized (tier %d, build %u)", tier(), windowsBuildNumber());
    return FT_OK;
}

FT_RESULT Engine::shutdown() {
    std::lock_guard<std::mutex> lifecycle(lifecycleMutex_);
    if (state_.load() != State::Running) return FT_E_NOT_INITIALIZED;
    if (dispatcher_.isDispatcherThread() || worker_.isCurrentThread()) {
        return FT_E_FAIL;  // must not be called from an engine callback
    }
    state_.store(State::Stopping, std::memory_order_release);
    // Wait for API calls already in flight (they hold no lifecycle lock).
    const uint64_t deadline = steadyMs() + 10000;
    while (inflight_.load(std::memory_order_acquire) > 0 && steadyMs() < deadline) Sleep(1);

    {
        std::lock_guard<std::mutex> lock(keysMutex_);
        if (mediaKeys_) mediaKeys_->disable();
    }
    try {
        worker_.invoke([this]() { stopOnWorker(); });
    } catch (...) {
    }
    worker_.stop();
    FT_LOGI(L"engine shut down");
    log::setSink(nullptr);
    dispatcher_.stop(true);
    {
        std::lock_guard<std::mutex> lock(peakMutex_);
        appPeaks_.clear();
        devicePeaks_.clear();
        appPeakRequests_.clear();
        devicePeakRequests_.clear();
    }
    peakPolling_.store(false);
    tier_.store(FT_TIER_DRIVERLESS);
    state_.store(State::Stopped, std::memory_order_release);
    return FT_OK;
}

std::vector<DWORD> Engine::pidsOnSink() {
    std::vector<DWORD> pids;
    if (!devices_ || devices_->sinkId().empty()) return pids;
    ComPtr<IMMDevice> sink = devices_->device(devices_->sinkId());
    if (!sink) return pids;
    ComPtr<IAudioSessionManager2> manager;
    if (FAILED(sink->Activate(guids::IID_AudioSessionManager2, CLSCTX_ALL, nullptr, manager.putVoid())) || !manager) return pids;
    ComPtr<IAudioSessionEnumerator> list;
    if (FAILED(manager->GetSessionEnumerator(list.put())) || !list) return pids;
    int count = 0;
    list->GetCount(&count);
    std::set<DWORD> unique;
    for (int i = 0; i < count; ++i) {
        ComPtr<IAudioSessionControl> control;
        if (FAILED(list->GetSession(i, control.put())) || !control) continue;
        ComPtr<IAudioSessionControl2> control2;
        if (FAILED(control.as(guids::IID_AudioSessionControl2, control2)) || !control2) continue;
        DWORD pid = 0;
        control2->GetProcessId(&pid);
        if (pid != 0 && pid != GetCurrentProcessId()) unique.insert(pid);
    }
    return std::vector<DWORD>(unique.begin(), unique.end());
}

FT_RESULT Engine::startOnWorker(const std::wstring& journalPath) {
    devices_ = std::make_unique<wasapi::DeviceEnumerator>();
    HRESULT hr = devices_->initialize();
    if (FAILED(hr)) return hrToFt(hr);
    policyConfig_ = std::make_unique<wasapi::PolicyConfig>();
    policyConfig_->initialize();
    audioPolicy_ = std::make_unique<wasapi::AudioPolicyConfig>();
    audioPolicy_->initialize();

    // CrashGuard: orphaned sink routing is cleared BEFORE anything else touches routing.
    crashGuard_ = std::make_unique<tap::CrashGuard>(*audioPolicy_);
    crashGuard_->setJournalPath(journalPath);
    crashGuard_->setSinkId(devices_->sinkId());
    {
        wasapi::ProcessTree tree;
        tree.refresh();
        crashGuard_->orphanCleanup(tree, pidsOnSink());
    }

    ddc_ = std::make_unique<ddc::DdcController>();
    ddc_->start([this]() { worker_.post([this]() { handleDdcRefreshed(); }); });

    volumes_ = std::make_unique<wasapi::DeviceVolumeMonitor>(*devices_, *ddc_, [this](const std::wstring& uid) {
        worker_.post([this, uid]() { handleExternalVolume(uid); });
    });
    sessions_ = std::make_unique<wasapi::AudioSessionMonitor>(
        *devices_,
        [this](uint32_t delayMs, std::function<void()> task) { worker_.postDelayed(delayMs, std::move(task)); },
        [this](int32_t evt, const SessionRecord& rec) {
            if (!suppressSessionEvents_) emitSession(evt, rec);
            // Reconcile after the rescan finished (never re-entrantly).
            worker_.post([this]() {
                if (taps_) taps_->reconcileAll();
            });
        });
    systemSounds_ = std::make_unique<wasapi::SystemSoundsSession>(*devices_);
    taps_ = std::make_unique<tap::TapManager>(worker_, *devices_, *sessions_, *audioPolicy_, *crashGuard_, *volumes_);
    sessions_->setRouteResolver([this](DWORD rootPid) { return taps_ ? taps_->primaryDestinationFor(rootPid) : std::wstring(); });
    jam_ = std::make_unique<jam::JamSession>(*devices_, [this](const std::wstring& appId) {
        return sessions_ ? sessions_->rootPids(appId) : std::vector<DWORD>();
    });
    recordings_ = std::make_unique<jam::RecordingManager>();
    spectrum_ = std::make_unique<jam::SpectrumService>();

    notifications_ = new wasapi::NotificationClient([this](const wasapi::DeviceNotification& n) {
        worker_.post([this, n]() { handleDeviceNotification(n); });
    });
    hr = devices_->raw()->RegisterEndpointNotificationCallback(notifications_);
    if (FAILED(hr)) FT_LOGW(L"RegisterEndpointNotificationCallback failed: 0x%08lx", static_cast<unsigned long>(hr));

    suppressSessionEvents_ = true;
    refreshDevices();
    suppressSessionEvents_ = false;
    return FT_OK;
}

void Engine::stopOnWorker() {
    if (notifications_ != nullptr) {
        notifications_->detach();
        if (devices_ && devices_->raw()) devices_->raw()->UnregisterEndpointNotificationCallback(notifications_);
        notifications_->Release();
        notifications_ = nullptr;
    }
    // ABI 2 subsystems first: recorders finalize their files, the jam stops its streams.
    if (recordings_) recordings_->shutdown();
    if (jam_) jam_->stop();
    recordings_.reset();
    jam_.reset();
    spectrum_.reset();
    gainFollow_ = false;
    jam::GainLinks::jamBackingGain().store(1.0f);
    jam::GainLinks::sleepFade().store(1.0f);  // a restarted engine never inherits a fade
    if (taps_) taps_->setBackingApp(std::wstring());
    if (taps_) taps_->shutdown();  // stops taps and restores every redirected app synchronously
    if (crashGuard_ && audioPolicy_) {
        wasapi::ProcessTree tree;
        crashGuard_->restoreAll(tree);  // entries of processes that exited while tapped
    }
    taps_.reset();
    if (ddc_) {
        ddc_->flushSync();
        ddc_->stop();
    }
    sessions_.reset();
    volumes_.reset();
    systemSounds_.reset();
    crashGuard_.reset();
    ddc_.reset();
    if (audioPolicy_) audioPolicy_->shutdown();
    if (policyConfig_) policyConfig_->shutdown();
    audioPolicy_.reset();
    policyConfig_.reset();
    if (devices_) devices_->shutdown();
    devices_.reset();
    deviceCache_.clear();
    // Every RT stream is stopped: settings snapshots awaiting their grace period can go.
    dsp::DeferredDeleter::shared().collectAll();
}

FT_RESULT Engine::runOrphanCleanup() {
    return onWorker([this]() -> FT_RESULT {
        // Never clear routing of apps that are tapped right now.
        std::vector<DWORD> candidates = pidsOnSink();
        std::vector<DWORD> orphans;
        for (DWORD pid : candidates) {
            if (crashGuard_->isRouted(pid)) continue;
            orphans.push_back(pid);
        }
        if (audioPolicy_->available() && !devices_->sinkId().empty()) {
            for (DWORD pid : orphans) {
                std::wstring current;
                if (SUCCEEDED(audioPolicy_->getPersistedDefault(pid, eRender, eMultimedia, &current)) &&
                    equalsNoCase(current, devices_->sinkId())) {
                    audioPolicy_->setPersistedDefault(pid, eRender, std::wstring());
                }
            }
        }
        sessions_->requestRescan();
        return FT_OK;
    });
}

// ---------------------------------------------------------------- device state

void Engine::updateTier() {
    const bool sink = !devices_->sinkId().empty();
    sinkPresent_.store(sink, std::memory_order_release);
    crashGuard_->setSinkId(devices_->sinkId());
    sessions_->setSinkId(devices_->sinkId());
    const int32_t tier = (sink && audioPolicy_->available() && tap::ProcessLoopbackTap::isSupported()) ? FT_TIER_FULL_DSP
                                                                                                    : FT_TIER_DRIVERLESS;
    tier_.store(tier, std::memory_order_release);
    taps_->setTier(tier);
}

void Engine::refreshDevices() {
    devices_->refreshSink();
    std::vector<DeviceRecord> render = devices_->enumerate(FT_FLOW_RENDER, true, true);
    std::vector<DeviceRecord> capture = devices_->enumerate(FT_FLOW_CAPTURE, false, true);

    std::vector<DeviceRecord> all;
    all.insert(all.end(), render.begin(), render.end());
    all.insert(all.end(), capture.begin(), capture.end());
    volumes_->sync(all);
    for (auto& rec : all) rec.volumeTier = volumes_->autoTier(rec);

    std::vector<std::wstring> renderIds;
    std::vector<DeviceRecord> physicalRender;
    for (const auto& rec : all) {
        deviceCache_[rec.uid] = rec;
        if (rec.flow != FT_FLOW_RENDER) continue;
        renderIds.push_back(rec.uid);  // includes the sink: tapped apps' sessions live there
        if (!rec.isVirtualSink) physicalRender.push_back(rec);
    }
    const std::wstring defaultRender = devices_->defaultId(eRender, eMultimedia);
    defaultRenderSoftware_.store(!defaultRender.empty() && volumes_->effectiveTier(defaultRender) == FT_VOLTIER_SOFTWARE,
                                 std::memory_order_release);
    taps_->setDeviceSnapshot(physicalRender, defaultRender);
    sessions_->syncEndpoints(renderIds);
    updateTier();
}

bool Engine::lookupDevice(const std::wstring& uid, DeviceRecord& out) {
    if (devices_->describe(uid, out, true)) {
        if (out.state & DEVICE_STATE_ACTIVE) out.volumeTier = volumes_->autoTier(out);
        deviceCache_[uid] = out;
        return true;
    }
    auto it = deviceCache_.find(uid);
    if (it == deviceCache_.end()) return false;
    out = it->second;
    return true;
}

void Engine::handleDeviceNotification(const wasapi::DeviceNotification& n) {
    if (!devices_) return;
    // Snapshot the record BEFORE refreshing (removed devices cannot be described afterwards).
    DeviceRecord before;
    const bool knownBefore = !n.uid.empty() && deviceCache_.count(n.uid) != 0;
    if (knownBefore) before = deviceCache_[n.uid];

    switch (n.event) {
        case FT_DEVEVT_ADDED:
        case FT_DEVEVT_REMOVED:
        case FT_DEVEVT_STATE_CHANGED:
        case FT_DEVEVT_DEFAULT_CHANGED:
        case FT_DEVEVT_PROPERTY_CHANGED:
            refreshDevices();
            break;
        case FT_DEVEVT_FORMAT_CHANGED:
            refreshDevices();
            taps_->onDeviceFormatChanged(n.uid);
            break;
        default: break;
    }

    if (n.event == FT_DEVEVT_DEFAULT_CHANGED) {
        // Windows raises one notification per role; report multimedia and communications.
        if (n.role != eMultimedia && n.role != eCommunications) return;
        if (n.uid.empty()) return;
    }

    DeviceRecord rec;
    if (n.event == FT_DEVEVT_REMOVED) {
        rec = knownBefore ? before : DeviceRecord();
        rec.uid = n.uid;
        if (rec.name.empty()) rec.name = n.uid;
        rec.state = DEVICE_STATE_NOTPRESENT;
        deviceCache_.erase(n.uid);
    } else if (!lookupDevice(n.uid, rec)) {
        return;
    }
    if (rec.isVirtualSink || devices_->isSinkId(rec.uid)) return;  // never surfaced to the app

    const bool displayAudio = rec.transport == FT_TRANSPORT_HDMI || rec.transport == FT_TRANSPORT_DISPLAYPORT;
    if (displayAudio && (n.event == FT_DEVEVT_ADDED || n.event == FT_DEVEVT_REMOVED || n.event == FT_DEVEVT_STATE_CHANGED)) {
        ddc_->refreshAsync();
    }
    emitDevice(n.event, rec);
    taps_->reconcileAll();
    sessions_->requestRescan();
}

void Engine::handleExternalVolume(const std::wstring& uid) {
    if (!volumes_) return;
    volumes_->noteExternalChange(uid);
    taps_->reconcileAll();  // loudness compensation follows the device volume
    auto it = deviceCache_.find(uid);
    if (it == deviceCache_.end()) {
        DeviceRecord rec;
        if (!lookupDevice(uid, rec)) return;
        it = deviceCache_.find(uid);
        if (it == deviceCache_.end()) return;
    }
    if (it->second.isVirtualSink) return;
    emitDevice(FT_DEVEVT_VOLUME_CHANGED, it->second);
}

void Engine::handleDdcRefreshed() {
    if (!volumes_) return;
    volumes_->invalidateDdcMatches();
    for (auto& kv : deviceCache_) {
        DeviceRecord& rec = kv.second;
        if (rec.transport != FT_TRANSPORT_HDMI && rec.transport != FT_TRANSPORT_DISPLAYPORT) continue;
        if ((rec.state & DEVICE_STATE_ACTIVE) == 0) continue;
        const int32_t tier = volumes_->autoTier(rec);
        if (tier != rec.volumeTier) {
            rec.volumeTier = tier;
            emitDevice(FT_DEVEVT_PROPERTY_CHANGED, rec);
        }
    }
}

void Engine::scheduleHealth() {
    worker_.postDelayed(kHealthIntervalMs, [this]() {
        if (state_.load() != State::Running || !taps_) return;
        taps_->healthCheck();
        if (jam_) {
            jam_->healthCheck();
            taps_->setBackingApp(jam_->activeBackingAppId());
        }
        if (recordings_) recordings_->reconcile(jam_.get());
        if (spectrum_) spectrum_->sweep();
        taps_->sweepSpectrum(jam::SpectrumService::kIdleMs);
        scheduleHealth();
    });
}

void Engine::scheduleSessionSweep() {
    worker_.postDelayed(kSessionSweepMs, [this]() {
        if (state_.load() != State::Running || !sessions_) return;
        sessions_->rescan();  // catches exited processes whose sessions never expired
        scheduleSessionSweep();
    });
}

// ---------------------------------------------------------------- callbacks

void Engine::emitDevice(int32_t evt, const DeviceRecord& rec) {
    const FT_DeviceCallback cb = callbacks_.onDevice;
    if (cb == nullptr) return;
    void* user = callbacks_.user;
    dispatcher_.post([cb, user, evt, rec]() {
        const FT_DeviceInfo info = toDeviceInfo(rec);
        cb(evt, &info, user);
    });
}

void Engine::emitSession(int32_t evt, const SessionRecord& rec) {
    const FT_SessionCallback cb = callbacks_.onSession;
    if (cb == nullptr) return;
    void* user = callbacks_.user;
    dispatcher_.post([cb, user, evt, rec]() {
        const FT_SessionInfo info = toSessionInfo(rec);
        cb(evt, &info, user);
    });
}

// ---------------------------------------------------------------- devices API

FT_RESULT Engine::enumerateDevices(int32_t flow, FT_DeviceCallback cb, void* user) {
    if (cb == nullptr || (flow != FT_FLOW_RENDER && flow != FT_FLOW_CAPTURE)) return FT_E_INVALIDARG;
    std::vector<DeviceRecord> list;
    const FT_RESULT r = onWorker([this, flow, &list]() -> FT_RESULT {
        list = devices_->enumerate(flow, false, true);
        for (auto& rec : list) {
            rec.volumeTier = volumes_->autoTier(rec);
            deviceCache_[rec.uid] = rec;
        }
        return FT_OK;
    });
    if (r != FT_OK) return r;
    // Invoked synchronously on the caller's thread (no engine lock held).
    for (const auto& rec : list) {
        const FT_DeviceInfo info = toDeviceInfo(rec);
        cb(FT_DEVEVT_ADDED, &info, user);
    }
    return FT_OK;
}

FT_RESULT Engine::setDefaultDevice(const wchar_t* uid, int32_t flow) {
    if (uid == nullptr || uid[0] == L'\0' || (flow != FT_FLOW_RENDER && flow != FT_FLOW_CAPTURE)) return FT_E_INVALIDARG;
    const std::wstring id(uid);
    return onWorker([this, id, flow]() -> FT_RESULT {
        if (devices_->isSinkId(id)) return FT_E_INVALIDARG;
        DeviceRecord rec;
        if (!devices_->describe(id, rec, false) || (rec.state & DEVICE_STATE_ACTIVE) == 0) return FT_E_NOT_FOUND;
        if (rec.flow != flow) return FT_E_INVALIDARG;
        if (!policyConfig_->available()) return FT_E_UNSUPPORTED;
        return hrToFt(policyConfig_->setDefaultEndpointAllRoles(id));
    });
}

FT_RESULT Engine::getDeviceVolume(const wchar_t* uid, float* volume01, int32_t* muted) {
    if (uid == nullptr || volume01 == nullptr || muted == nullptr) return FT_E_INVALIDARG;
    const std::wstring id(uid);
    return onWorker([this, id, volume01, muted]() { return volumes_->getVolume(id, volume01, muted); });
}

FT_RESULT Engine::setDeviceVolume(const wchar_t* uid, float volume01) {
    if (uid == nullptr || !std::isfinite(volume01)) return FT_E_INVALIDARG;
    const std::wstring id(uid);
    return onWorker([this, id, volume01]() -> FT_RESULT {
        const FT_RESULT r = volumes_->setVolume(id, volume01);
        if (r != FT_OK) return r;
        if (volumes_->effectiveTier(id) == FT_VOLTIER_SOFTWARE) {
            taps_->reconcileAll();  // software gain lives in the taps
            if (taps_->tier() != FT_TIER_FULL_DSP) return FT_E_DRIVER_REQUIRED;
        } else {
            taps_->reconcileAll();  // loudness compensation input
        }
        return FT_OK;
    });
}

FT_RESULT Engine::setDeviceMute(const wchar_t* uid, int32_t muted) {
    if (uid == nullptr) return FT_E_INVALIDARG;
    const std::wstring id(uid);
    return onWorker([this, id, muted]() -> FT_RESULT {
        const FT_RESULT r = volumes_->setMute(id, muted != 0);
        if (r != FT_OK) return r;
        taps_->reconcileAll();
        if (volumes_->effectiveTier(id) == FT_VOLTIER_SOFTWARE && taps_->tier() != FT_TIER_FULL_DSP) {
            return FT_E_DRIVER_REQUIRED;
        }
        return FT_OK;
    });
}

FT_RESULT Engine::setDeviceVolumeTierOverride(const wchar_t* uid, int32_t tier) {
    if (uid == nullptr) return FT_E_INVALIDARG;
    const std::wstring id(uid);
    return onWorker([this, id, tier]() -> FT_RESULT {
        const FT_RESULT r = volumes_->setTierOverride(id, tier);
        if (r != FT_OK) return r;
        const std::wstring def = devices_->defaultId(eRender, eMultimedia);
        defaultRenderSoftware_.store(!def.empty() && volumes_->effectiveTier(def) == FT_VOLTIER_SOFTWARE);
        taps_->reconcileAll();
        return FT_OK;
    });
}

int32_t Engine::getEffectiveVolumeTier(const wchar_t* uid) {
    if (uid == nullptr) return FT_E_INVALIDARG;
    const std::wstring id(uid);
    return onWorker([this, id]() -> FT_RESULT { return volumes_->effectiveTier(id); });
}

FT_RESULT Engine::flushDdc() {
    CallScope scope(*this);
    if (!scope.ok()) return FT_E_NOT_INITIALIZED;
    // Blocking bus flush: done on the caller's thread so the worker stays responsive.
    if (ddc_) ddc_->flushSync();
    return FT_OK;
}

FT_RESULT Engine::getSupportedSampleRates(const wchar_t* uid, uint32_t* rates, int32_t* count) {
    if (uid == nullptr || count == nullptr || *count < 0 || (rates == nullptr && *count > 0)) return FT_E_INVALIDARG;
    const std::wstring id(uid);
    return onWorker([this, id, rates, count]() -> FT_RESULT {
        ComPtr<IMMDevice> device = devices_->device(id);
        if (!device) return FT_E_NOT_FOUND;
        const std::vector<uint32_t> supported = wasapi::DeviceInspector::supportedSampleRates(device.get());
        const int32_t n = std::min<int32_t>(*count, static_cast<int32_t>(supported.size()));
        for (int32_t i = 0; i < n; ++i) rates[i] = supported[static_cast<size_t>(i)];
        *count = n;
        return FT_OK;
    });
}

FT_RESULT Engine::setDeviceSampleRate(const wchar_t* uid, uint32_t sampleRate) {
    if (uid == nullptr || sampleRate == 0) return FT_E_INVALIDARG;
    const std::wstring id(uid);
    return onWorker([this, id, sampleRate]() -> FT_RESULT {
        ComPtr<IMMDevice> device = devices_->device(id);
        if (!device) return FT_E_NOT_FOUND;
        if (!policyConfig_->available()) return FT_E_UNSUPPORTED;
        return hrToFt(wasapi::DeviceInspector::setSampleRate(*policyConfig_, device.get(), id, sampleRate));
    });
}

FT_RESULT Engine::setDeviceAutoEQ(const wchar_t* uid, const FT_AutoEQProfile* profile) {
    if (uid == nullptr) return FT_E_INVALIDARG;
    const std::wstring id(uid);
    AutoEQRecord rec;
    if (profile != nullptr) {
        rec.valid = true;
        rec.profile = *profile;  // copy now: the caller's struct is only valid during the call
    }
    return onWorker([this, id, rec]() -> FT_RESULT { return taps_->setDeviceAutoEQ(id, rec.valid ? &rec.profile : nullptr); });
}

// ---------------------------------------------------------------- sessions API

FT_RESULT Engine::enumerateSessions(FT_SessionCallback cb, void* user) {
    if (cb == nullptr) return FT_E_INVALIDARG;
    std::vector<SessionRecord> list;
    const FT_RESULT r = onWorker([this, &list]() -> FT_RESULT {
        sessions_->rescan();
        list = sessions_->snapshot();
        return FT_OK;
    });
    if (r != FT_OK) return r;
    for (const auto& rec : list) {
        const FT_SessionInfo info = toSessionInfo(rec);
        cb(FT_SESSEVT_ADDED, &info, user);
    }
    return FT_OK;
}

FT_RESULT Engine::setAppState(const FT_AppState* state) {
    if (state == nullptr || state->appId == nullptr || state->appId[0] == L'\0') return FT_E_INVALIDARG;
    const AppStateRecord rec = AppStateRecord::from(*state);
    return onWorker([this, rec]() { return taps_->setAppState(rec); });
}

FT_RESULT Engine::setAppIgnored(const wchar_t* appId, int32_t ignored) {
    if (appId == nullptr || appId[0] == L'\0') return FT_E_INVALIDARG;
    const std::wstring id(appId);
    return onWorker([this, id, ignored]() { return taps_->setAppIgnored(id, ignored != 0); });
}

void Engine::ensurePeakPolling() {
    if (peakPolling_.exchange(true)) return;
    if (!worker_.post([this]() { pollPeaks(); })) peakPolling_.store(false);
}

void Engine::pollPeaks() {
    if (state_.load() != State::Running || !taps_) {
        peakPolling_.store(false);
        return;
    }
    const uint64_t now = steadyMs();
    std::vector<std::wstring> apps, devices;
    {
        std::lock_guard<std::mutex> lock(peakMutex_);
        for (auto it = appPeakRequests_.begin(); it != appPeakRequests_.end();) {
            if (now - it->second > kPeakIdleMs) {
                appPeaks_.erase(it->first);
                it = appPeakRequests_.erase(it);
            } else {
                apps.push_back(it->first);
                ++it;
            }
        }
        for (auto it = devicePeakRequests_.begin(); it != devicePeakRequests_.end();) {
            if (now - it->second > kPeakIdleMs) {
                devicePeaks_.erase(it->first);
                it = devicePeakRequests_.erase(it);
            } else {
                devices.push_back(it->first);
                ++it;
            }
        }
    }
    if (apps.empty() && devices.empty()) {
        peakPolling_.store(false);
        return;
    }
    std::map<std::wstring, std::pair<float, bool>> appValues;
    for (const auto& id : apps) {
        bool fromTap = false;
        const float v = taps_->appPeak(id, &fromTap);
        appValues[id] = std::make_pair(v, fromTap);
    }
    std::map<std::wstring, float> deviceValues;
    for (const auto& uid : devices) deviceValues[uid] = volumes_->peak(uid);
    {
        std::lock_guard<std::mutex> lock(peakMutex_);
        for (const auto& kv : appValues) {
            float& slot = appPeaks_[kv.first];
            // Tap peaks are already smoothed per buffer (alpha 0.35); raw meters are smoothed here.
            slot = kv.second.second ? kv.second.first : slot + kPeakAlpha * (kv.second.first - slot);
        }
        for (const auto& kv : deviceValues) {
            float& slot = devicePeaks_[kv.first];
            slot += kPeakAlpha * (kv.second - slot);
        }
    }
    if (worker_.postDelayed(kPeakPollMs, [this]() { pollPeaks(); }) == 0) peakPolling_.store(false);
}

FT_RESULT Engine::getAppPeak(const wchar_t* appId, float* peak01) {
    if (appId == nullptr || peak01 == nullptr) return FT_E_INVALIDARG;
    CallScope scope(*this);
    if (!scope.ok()) return FT_E_NOT_INITIALIZED;
    const std::wstring key = toLower(appId);
    {
        std::lock_guard<std::mutex> lock(peakMutex_);
        appPeakRequests_[key] = steadyMs();
        auto it = appPeaks_.find(key);
        *peak01 = it == appPeaks_.end() ? 0.0f : std::min(1.0f, std::max(0.0f, it->second));
    }
    ensurePeakPolling();
    return FT_OK;
}

FT_RESULT Engine::getDevicePeak(const wchar_t* uid, float* peak01) {
    if (uid == nullptr || peak01 == nullptr) return FT_E_INVALIDARG;
    CallScope scope(*this);
    if (!scope.ok()) return FT_E_NOT_INITIALIZED;
    const std::wstring key(uid);
    {
        std::lock_guard<std::mutex> lock(peakMutex_);
        devicePeakRequests_[key] = steadyMs();
        auto it = devicePeaks_.find(key);
        *peak01 = it == devicePeaks_.end() ? 0.0f : std::min(1.0f, std::max(0.0f, it->second));
    }
    ensurePeakPolling();
    return FT_OK;
}

FT_RESULT Engine::setGlobalDspSettings(const FT_GlobalDspSettings* settings) {
    if (settings == nullptr) return FT_E_INVALIDARG;
    const bool comp = settings->loudnessCompensationEnabled != 0;
    const bool eq = settings->loudnessEqualizationEnabled != 0;
    return onWorker([this, comp, eq]() { return taps_->setGlobalDsp(comp, eq); });
}

FT_RESULT Engine::setSystemSoundsVolume(float volume01) {
    if (!std::isfinite(volume01)) return FT_E_INVALIDARG;
    return onWorker([this, volume01]() -> FT_RESULT {
        const FT_RESULT r = hrToFt(systemSounds_->setVolume(volume01, &sessions_->eventContext()));
        sessions_->requestRescan();
        return r;
    });
}

FT_RESULT Engine::getSystemSoundsVolume(float* volume01) {
    if (volume01 == nullptr) return FT_E_INVALIDARG;
    return onWorker([this, volume01]() { return hrToFt(systemSounds_->getVolume(volume01)); });
}

// ---------------------------------------------------------------- media keys

FT_RESULT Engine::enableMediaKeyHook(int32_t enabled) {
    CallScope scope(*this);
    if (!scope.ok()) return FT_E_NOT_INITIALIZED;
    std::lock_guard<std::mutex> lock(keysMutex_);
    if (enabled == 0) {
        if (mediaKeys_) mediaKeys_->disable();
        return FT_OK;
    }
    if (!mediaKeys_) mediaKeys_ = std::make_unique<keys::MediaKeyHook>();
    const FT_MediaKeyCallback cb = callbacks_.onMediaKey;
    void* user = callbacks_.user;
    const bool ok = mediaKeys_->enable([this, cb, user](int32_t key, bool isRepeat) {
        if (cb == nullptr) return;
        dispatcher_.post([cb, user, key, isRepeat]() { cb(key, isRepeat ? 1 : 0, user); });
    });
    return ok ? FT_OK : FT_E_FAIL;
}

int32_t Engine::isMediaKeyHookActive() {
    std::lock_guard<std::mutex> lock(keysMutex_);
    return mediaKeys_ && mediaKeys_->active() ? 1 : 0;
}

FT_RESULT Engine::playVolumeFeedback(float volume01) {
    if (!std::isfinite(volume01)) return FT_E_INVALIDARG;
    CallScope scope(*this);
    if (!scope.ok()) return FT_E_NOT_INITIALIZED;
    std::lock_guard<std::mutex> lock(keysMutex_);
    if (!tone_) tone_ = std::make_unique<keys::FeedbackTone>();
    // Hardware / DDC endpoints already attenuate the click; software-tier outputs do not.
    const float clamped = std::min(1.0f, std::max(0.0f, volume01));
    const float gain = defaultRenderSoftware_.load() ? static_cast<float>(dsp::VolumeMapping::sliderToGain(clamped)) : 1.0f;
    tone_->play(gain);  // throttled 0.15 s: a throttled call is not an error
    return FT_OK;
}

// ---------------------------------------------------------------- driver

int32_t Engine::isVirtualSinkInstalled() {
    if (state_.load(std::memory_order_acquire) == State::Running) return sinkPresent_.load() ? 1 : 0;
    return tap::VirtualSinkDetector::probeInstalled() ? 1 : 0;
}

// ---------------------------------------------------------------- ABI 2: Jam Room

void Engine::syncJamLinks() {
    if (!taps_ || !jam_) return;
    taps_->setBackingApp(jam_->activeBackingAppId());
    if (recordings_) recordings_->reconcile(jam_.get());
    ensureGainFollow();
}

bool Engine::gainFollowNeeded() const {
    if (jam::GainLinks::sleepFade().load(std::memory_order_relaxed) < 1.0f) return true;
    return jam_ && !jam_->activeBackingAppId().empty();
}

void Engine::ensureGainFollow() {
    if (gainFollow_ || !taps_) return;
    gainFollow_ = true;
    worker_.postDelayed(50, [this]() {
        gainFollow_ = false;
        if (state_.load() != State::Running || !taps_) return;
        taps_->applyGainMultipliers();  // also restores unity after the last change
        if (gainFollowNeeded()) ensureGainFollow();
    });
}

FT_RESULT Engine::jamConfigure(const FT_JamConfig* config) {
    if (config == nullptr) return FT_E_INVALIDARG;
    return onWorker([this, config]() -> FT_RESULT {
        const FT_RESULT r = jam_->configure(*config);  // copies the strings
        syncJamLinks();
        return r;
    });
}

FT_RESULT Engine::jamStart() {
    return onWorker([this]() -> FT_RESULT {
        const FT_RESULT r = jam_->start();
        syncJamLinks();
        return r;
    });
}

FT_RESULT Engine::jamStop() {
    return onWorker([this]() -> FT_RESULT {
        jam_->stop();
        syncJamLinks();  // finalizes jam recordings, unlinks the backing tap
        return FT_OK;
    });
}

FT_RESULT Engine::jamGetStatus(FT_JamStatus* status) {
    if (status == nullptr) return FT_E_INVALIDARG;
    return onWorker([this, status]() -> FT_RESULT {
        jam_->status(status);
        return FT_OK;
    });
}

// ---------------------------------------------------------------- ABI 2: recorder

uint32_t Engine::renderRateFor(const std::wstring& appId) {
    // Cached records only: this runs per spectrum poll, so no endpoint probing here.
    auto rateOf = [this](const std::wstring& uid) -> uint32_t {
        auto it = deviceCache_.find(uid);
        if (it == deviceCache_.end()) return 0;
        const uint32_t r = it->second.sampleRate;
        return r >= 8000 && r <= 384000 ? r : 0;
    };
    for (const SessionRecord& s : sessions_->snapshot()) {
        if (!equalsNoCase(s.appId, appId)) continue;
        if (!s.deviceUid.empty() && !devices_->isSinkId(s.deviceUid)) {
            if (const uint32_t r = rateOf(s.deviceUid)) return r;
        }
        break;
    }
    if (const uint32_t r = rateOf(devices_->defaultPhysicalRender())) return r;
    return 48000;
}

FT_RESULT Engine::startRecording(const FT_RecordingRequest* request, int32_t* recordingId) {
    if (request == nullptr || recordingId == nullptr) return FT_E_INVALIDARG;
    *recordingId = 0;
    const int32_t source = request->source;
    const int32_t countIn = request->countInBars;
    const std::wstring appId = request->appId != nullptr ? request->appId : L"";
    const std::wstring path = request->filePath != nullptr ? request->filePath : L"";
    if (source < FT_REC_SOURCE_JAM_INPUT || source > FT_REC_SOURCE_APP) return FT_E_INVALIDARG;
    if (source == FT_REC_SOURCE_APP && appId.empty()) return FT_E_INVALIDARG;
    if (path.size() >= FT_RECORDING_PATH_CHARS) return FT_E_INVALIDARG;
    return onWorker([this, source, countIn, appId, path, recordingId]() -> FT_RESULT {
        if (source == FT_REC_SOURCE_APP) {
            return recordings_->startApp(appId, sessions_->rootPids(appId), renderRateFor(appId), path, recordingId);
        }
        return recordings_->startJam(*jam_, source, countIn, path, recordingId);
    });
}

FT_RESULT Engine::stopRecording(int32_t recordingId) {
    return onWorker([this, recordingId]() { return recordings_->stop(recordingId); });
}

FT_RESULT Engine::getRecordingStatus(int32_t recordingId, FT_RecordingStatus* status) {
    if (status == nullptr) return FT_E_INVALIDARG;
    return onWorker([this, recordingId, status]() { return recordings_->status(recordingId, status); });
}

// ---------------------------------------------------------------- ABI 2: spectrum / sleep fade

FT_RESULT Engine::getAppSpectrum(const wchar_t* appId, float* bins, int32_t binCount) {
    if (appId == nullptr || appId[0] == L'\0' || bins == nullptr || binCount < 1 || binCount > FT_SPECTRUM_MAX_BINS) {
        return FT_E_INVALIDARG;
    }
    const std::wstring id(appId);
    return onWorker([this, id, bins, binCount]() -> FT_RESULT {
        if (taps_->appSpectrum(id, bins, binCount)) return FT_OK;  // Tier A: post-EQ tap feed
        return spectrum_->compute(id, sessions_->rootPids(id), renderRateFor(id), bins, binCount);
    });
}

FT_RESULT Engine::setSleepFade(float gain01) {
    if (!std::isfinite(gain01)) return FT_E_INVALIDARG;
    const float g = std::min(1.0f, std::max(0.0f, gain01));
    return onWorker([this, g]() -> FT_RESULT {
        jam::GainLinks::sleepFade().store(g, std::memory_order_relaxed);  // taps pick it up per packet
        taps_->applyGainMultipliers();                                    // sessions (Tier B / untapped)
        ensureGainFollow();
        return FT_OK;
    });
}

}  // namespace ft
