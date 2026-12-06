// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "TapManager.h"

#include <algorithm>
#include <cmath>

#include "../dsp/VolumeMapping.h"
#include "../jam/GainLinks.h"
#include "../src/Log.h"
#include "../wasapi/AudioPolicyConfig.h"
#include "../wasapi/AudioSessionMonitor.h"
#include "../wasapi/DeviceEnumerator.h"
#include "../wasapi/DeviceVolumeMonitor.h"
#include "CrashGuard.h"

namespace ft {
namespace tap {

TapManager::TapManager(WorkerThread& worker, wasapi::DeviceEnumerator& devices, wasapi::AudioSessionMonitor& sessions,
                       wasapi::AudioPolicyConfig& policy, CrashGuard& crashGuard, wasapi::DeviceVolumeMonitor& volumes)
    : worker_(worker), devices_(devices), sessions_(sessions), policy_(policy), crashGuard_(crashGuard), volumes_(volumes) {}

TapManager::~TapManager() { shutdown(); }

TapManager::AppEntry& TapManager::entry(const std::wstring& appId) { return apps_[keyOf(appId)]; }

void TapManager::setDeviceSnapshot(const std::vector<DeviceRecord>& renderDevices, const std::wstring& defaultRender) {
    renderDevices_.clear();
    for (const auto& d : renderDevices) {
        if (!d.isVirtualSink && d.flow == FT_FLOW_RENDER) renderDevices_.push_back(d);
    }
    defaultRender_ = devices_.isSinkId(defaultRender) ? std::wstring() : defaultRender;
}

const DeviceRecord* TapManager::renderDevice(const std::wstring& uid) const {
    for (const auto& d : renderDevices_) {
        if (equalsNoCase(d.uid, uid)) return &d;
    }
    return nullptr;
}

void TapManager::setTier(int32_t tier) {
    if (tier == tier_) return;
    FT_LOGI(L"engine tier %d -> %d", tier_, tier);
    if (tier_ == FT_TIER_FULL_DSP) {
        for (auto& kv : apps_) teardownApp(kv.second, true);
    } else {
        for (auto& kv : apps_) releaseTierB(kv.second);
    }
    tier_ = tier;
    reconcileAll();
}

// ---------------------------------------------------------------- state

FT_RESULT TapManager::setAppState(const AppStateRecord& state) {
    if (state.appId.empty()) return FT_E_INVALIDARG;
    AppEntry& app = entry(state.appId);
    app.state = state;
    app.hasState = true;
    reconcile(app);
    if (tier_ != FT_TIER_FULL_DSP &&
        (state.boost > 1.0f || state.routingMode == FT_ROUTE_MULTI || state.eqActive())) {
        return FT_E_DRIVER_REQUIRED;
    }
    return FT_OK;
}

FT_RESULT TapManager::setAppIgnored(const std::wstring& appId, bool ignored) {
    if (appId.empty()) return FT_E_INVALIDARG;
    AppEntry& app = entry(appId);
    if (app.ignored == ignored) return FT_OK;
    app.ignored = ignored;
    if (ignored) {
        teardownApp(app, true);
        releaseTierB(app);
    } else {
        reconcile(app);
    }
    return FT_OK;
}

FT_RESULT TapManager::setGlobalDsp(bool loudnessCompensation, bool loudnessEqualization) {
    loudnessCompensation_ = loudnessCompensation;
    loudnessEqualization_ = loudnessEqualization;
    reconcileAll();
    if (tier_ != FT_TIER_FULL_DSP && (loudnessCompensation || loudnessEqualization)) return FT_E_DRIVER_REQUIRED;
    return FT_OK;
}

FT_RESULT TapManager::setDeviceAutoEQ(const std::wstring& uid, const FT_AutoEQProfile* profile) {
    if (uid.empty()) return FT_E_INVALIDARG;
    AutoEQRecord rec;
    if (profile != nullptr) {
        if (profile->filterCount < 0 || profile->filterCount > FT_AUTOEQ_MAX_FILTERS) return FT_E_INVALIDARG;
        rec.valid = true;
        rec.profile = *profile;
    }
    autoEq_[uid] = rec;
    reconcileAll();
    if (tier_ != FT_TIER_FULL_DSP && rec.valid && rec.profile.enabled != 0) return FT_E_DRIVER_REQUIRED;
    return FT_OK;
}

// ---------------------------------------------------------------- reconcile

void TapManager::reconcileAll() {
    for (auto& kv : apps_) reconcile(kv.second);
}

void TapManager::reconcile(AppEntry& app) {
    if (!app.hasState || app.ignored) return;
    if (tier_ == FT_TIER_FULL_DSP) {
        reconcileTierA(app);
    } else {
        reconcileTierB(app);
    }
}

std::vector<std::wstring> TapManager::resolveDestinations(const AppStateRecord& s) const {
    std::vector<std::wstring> out;
    if (s.routingMode == FT_ROUTE_MULTI) {
        for (const auto& uid : s.multiDeviceUids) {
            if (renderDevice(uid) != nullptr && out.size() < FT_MAX_MULTI_DEVICES) out.push_back(uid);
        }
    } else if (!s.followsDefault && renderDevice(s.deviceUid) != nullptr) {
        out.push_back(s.deviceUid);
    }
    if (out.empty()) {
        if (!defaultRender_.empty() && renderDevice(defaultRender_) != nullptr) {
            out.push_back(defaultRender_);
        } else if (!renderDevices_.empty()) {
            out.push_back(renderDevices_.front().uid);
        }
    }
    return out;
}

std::vector<Destination> TapManager::materialize(const std::vector<std::wstring>& uids) const {
    std::vector<Destination> out;
    for (const auto& uid : uids) {
        Destination d;
        d.uid = uid;
        d.device = devices_.device(uid);
        if (d.device) out.push_back(std::move(d));
    }
    return out;
}

TapSettings TapManager::settingsFor(const AppEntry& app, const std::vector<std::wstring>& destinations) {
    TapSettings s;
    s.slider = app.state.sliderVolume;
    s.boost = app.state.boost;
    s.muted = app.state.muted;
    s.routingMode = app.state.routingMode;
    s.eq = app.state.eq;
    s.loudnessCompensation = loudnessCompensation_;
    s.loudnessEqualization = loudnessEqualization_;
    const bool single = app.state.routingMode == FT_ROUTE_SINGLE && destinations.size() == 1;
    if (!destinations.empty()) {
        const std::wstring& primary = destinations.front();
        s.deviceVolume = volumes_.loudnessVolume(primary);
        s.deviceSoftwareGain = single ? volumes_.softwareGain(primary) : 1.0f;
        auto ae = autoEq_.find(primary);
        if (single && ae != autoEq_.end() && ae->second.valid && ae->second.profile.enabled != 0) {
            s.hasAutoEQ = true;
            s.autoEQ = ae->second.profile;
        }
    }
    return s;
}

bool TapManager::routeToSink(DWORD pid, AppEntry& app) {
    const std::wstring& sink = devices_.sinkId();
    if (sink.empty() || !policy_.available()) return false;
    if (!crashGuard_.isRouted(pid)) {
        std::wstring previous;
        policy_.getPersistedDefault(pid, eRender, eMultimedia, &previous);
        if (equalsNoCase(previous, sink)) previous.clear();
        wasapi::AppIdentity identity;
        sessions_.identityOf(pid, &identity);
        // Journal first: a crash between these two calls must still be recoverable.
        crashGuard_.recordRouted(pid, app.state.appId, identity.exePath.empty() ? processImagePath(pid) : identity.exePath,
                                 previous);
    }
    const HRESULT hr = policy_.setPersistedDefault(pid, eRender, sink);
    if (FAILED(hr)) {
        FT_LOGW(L"routing pid %lu to the sink failed: 0x%08lx", static_cast<unsigned long>(pid), static_cast<unsigned long>(hr));
        crashGuard_.recordRestored(pid);
        return false;
    }
    return true;
}

void TapManager::restoreRouting(DWORD pid) {
    if (!crashGuard_.isRouted(pid)) return;
    if (!isProcessAlive(pid)) {
        crashGuard_.markExited(pid);  // restored through a sibling process or at shutdown
        return;
    }
    const HRESULT hr = policy_.setPersistedDefault(pid, eRender, crashGuard_.previousEndpoint(pid));
    if (SUCCEEDED(hr)) {
        crashGuard_.recordRestored(pid);
    } else {
        FT_LOGW(L"restoring routing of pid %lu failed: 0x%08lx", static_cast<unsigned long>(pid), static_cast<unsigned long>(hr));
    }
}

void TapManager::stopTap(AppEntry& app, DWORD pid, bool restore) {
    auto it = app.taps.find(pid);
    if (it == app.taps.end()) return;
    it->second->stop();
    app.taps.erase(it);
    if (restore) restoreRouting(pid);
    sessions_.requestRescan();
}

void TapManager::teardownApp(AppEntry& app, bool restore) {
    std::vector<DWORD> pids;
    for (const auto& kv : app.taps) pids.push_back(kv.first);
    for (DWORD pid : pids) stopTap(app, pid, restore);
}

void TapManager::releaseTierB(AppEntry& app) {
    const std::vector<DWORD> roots = sessions_.rootPids(app.state.appId);
    for (DWORD pid : app.tierBRouted) {
        if (isProcessAlive(pid)) policy_.setPersistedDefault(pid, eRender, std::wstring());
    }
    app.tierBRouted.clear();
    app.tierBRoutedUid.clear();
    if (app.tierBVolumeTouched && !roots.empty()) sessions_.setAppVolume(app.state.appId, 1.0f, false);
    app.tierBVolumeTouched = false;
}

void TapManager::reconcileTierA(AppEntry& app) {
    const std::vector<DWORD> roots = sessions_.rootPids(app.state.appId);

    // Taps whose process group disappeared.
    std::vector<DWORD> stale;
    for (const auto& kv : app.taps) {
        if (std::find(roots.begin(), roots.end(), kv.first) == roots.end()) stale.push_back(kv.first);
    }
    for (DWORD pid : stale) stopTap(app, pid, true);

    const std::vector<std::wstring> destinations = resolveDestinations(app.state);
    if (destinations.empty()) return;  // no physical output at all: leave sessions as they are
    const TapSettings settings = settingsFor(app, destinations);

    for (DWORD pid : roots) {
        auto existing = app.taps.find(pid);
        if (existing != app.taps.end()) {
            existing->second->switchTo(materialize(destinations), settings);
            sessions_.forceUnityOnSink(pid);
            continue;
        }
        auto backoff = retryAfter_.find(pid);
        if (backoff != retryAfter_.end() && steadyMs() < backoff->second) continue;

        const DeviceRecord* primary = renderDevice(destinations.front());
        uint32_t rate = primary != nullptr && primary->sampleRate >= 8000 ? primary->sampleRate : 48000;
        if (rate > 192000) rate = 48000;
        uint16_t channels = 2;
        if (app.state.routingMode == FT_ROUTE_SINGLE && primary != nullptr && primary->channels >= 1) {
            channels = static_cast<uint16_t>(std::min<int>(primary->channels, 8));
        }

        if (!routeToSink(pid, app)) {
            retryAfter_[pid] = steadyMs() + kTapRetryBackoffMs;
            continue;
        }
        auto tapPtr = std::make_shared<AppTap>(worker_, app.state.appId, pid);
        const HRESULT hr = tapPtr->start(materialize(destinations), settings, rate, channels);
        if (FAILED(hr)) {
            FT_LOGW(L"tap for %ls (pid %lu) failed (0x%08lx); falling back to session control", app.state.appId.c_str(),
                    static_cast<unsigned long>(pid), static_cast<unsigned long>(hr));
            restoreRouting(pid);
            retryAfter_[pid] = steadyMs() + kTapRetryBackoffMs;
            continue;
        }
        retryAfter_.erase(pid);
        tapPtr->setBackingLinked(!backingAppId_.empty() && equalsNoCase(app.state.appId, backingAppId_));
        app.taps[pid] = tapPtr;
        sessions_.forceUnityOnSink(pid);
        sessions_.requestRescan();
    }

    // Processes we could not tap keep working through their own session.
    bool anyUntapped = false;
    for (DWORD pid : roots) anyUntapped = anyUntapped || app.taps.count(pid) == 0;
    if (anyUntapped) pushSessionVolume(app, true);
}

// ---------------------------------------------------------------- ABI 2: multipliers / spectrum

float TapManager::multiplierFor(const AppEntry& app) const {
    float m = jam::GainLinks::sleepFade().load(std::memory_order_relaxed);
    if (!backingAppId_.empty() && equalsNoCase(app.state.appId, backingAppId_)) {
        m *= jam::GainLinks::jamBackingGain().load(std::memory_order_relaxed);
    }
    return std::min(1.0f, std::max(0.0f, m));
}

void TapManager::pushSessionVolume(AppEntry& app, bool zeroWhenMuted) {
    const float m = multiplierFor(app);
    const float scalar =
        (zeroWhenMuted && app.state.muted) ? 0.0f : static_cast<float>(dsp::VolumeMapping::sliderToGain(app.state.sliderVolume)) * m;
    sessions_.setAppVolume(app.state.appId, scalar, app.state.muted);
    app.tierBVolumeTouched = true;
    app.appliedMultiplier = m;
}

void TapManager::applyGainMultipliers() {
    for (auto& kv : apps_) {
        AppEntry& app = kv.second;
        if (!app.hasState || app.ignored) continue;
        if (std::fabs(multiplierFor(app) - app.appliedMultiplier) < 0.002f) continue;
        bool sessionControlled = tier_ != FT_TIER_FULL_DSP;
        if (!sessionControlled) {
            // Tier A: only processes the tap could not take over use their session volume.
            for (DWORD pid : sessions_.rootPids(app.state.appId)) sessionControlled = sessionControlled || app.taps.count(pid) == 0;
        }
        if (sessionControlled && !sessions_.rootPids(app.state.appId).empty()) {
            pushSessionVolume(app, tier_ == FT_TIER_FULL_DSP);
        } else {
            app.appliedMultiplier = multiplierFor(app);
        }
    }
}

void TapManager::setBackingApp(const std::wstring& appId) {
    if (equalsNoCase(appId, backingAppId_) && appId.size() == backingAppId_.size()) return;
    backingAppId_ = appId;
    for (auto& kv : apps_) {
        const bool linked = !backingAppId_.empty() && equalsNoCase(kv.second.state.appId, backingAppId_);
        for (auto& t : kv.second.taps) t.second->setBackingLinked(linked);
    }
    applyGainMultipliers();
}

bool TapManager::appSpectrum(const std::wstring& appId, float* bins, int count) {
    if (tier_ != FT_TIER_FULL_DSP) return false;
    auto it = apps_.find(keyOf(appId));
    if (it == apps_.end() || it->second.taps.empty()) return false;
    it->second.taps.begin()->second->computeSpectrum(bins, count);
    return true;
}

void TapManager::sweepSpectrum(uint64_t idleMs) {
    const uint64_t now = steadyMs();
    for (auto& kv : apps_) {
        for (auto& t : kv.second.taps) t.second->spectrumIdleCheck(now, idleMs);
    }
}

void TapManager::reconcileTierB(AppEntry& app) {
    const std::vector<DWORD> roots = sessions_.rootPids(app.state.appId);
    if (roots.empty()) return;

    // Volume: ISimpleAudioVolume = slider^2 (boost needs the DSP engine) x sleep fade x
    // Jam Room backing gain.
    pushSessionVolume(app, false);

    if (!policy_.available()) return;
    // Routing: single mode with an explicit, present device -> per-app default endpoint.
    const bool explicitDevice = app.state.routingMode == FT_ROUTE_SINGLE && !app.state.followsDefault &&
                                renderDevice(app.state.deviceUid) != nullptr;
    if (explicitDevice) {
        for (DWORD pid : roots) {
            if (app.tierBRouted.count(pid) != 0 && equalsNoCase(app.tierBRoutedUid, app.state.deviceUid)) continue;
            if (SUCCEEDED(policy_.setPersistedDefault(pid, eRender, app.state.deviceUid))) app.tierBRouted.insert(pid);
        }
        if (!equalsNoCase(app.tierBRoutedUid, app.state.deviceUid)) {
            // Re-route processes routed to a previous device.
            for (DWORD pid : app.tierBRouted) {
                if (isProcessAlive(pid)) policy_.setPersistedDefault(pid, eRender, app.state.deviceUid);
            }
            app.tierBRoutedUid = app.state.deviceUid;
        }
        sessions_.requestRescan();
    } else if (!app.tierBRouted.empty()) {
        // Back to following the Windows default: clear only overrides we created.
        for (DWORD pid : app.tierBRouted) {
            if (isProcessAlive(pid)) policy_.setPersistedDefault(pid, eRender, std::wstring());
        }
        app.tierBRouted.clear();
        app.tierBRoutedUid.clear();
        sessions_.requestRescan();
    }
    for (auto it = app.tierBRouted.begin(); it != app.tierBRouted.end();) {
        if (!isProcessAlive(*it)) {
            it = app.tierBRouted.erase(it);
        } else {
            ++it;
        }
    }
}

// ---------------------------------------------------------------- health

void TapManager::onDeviceFormatChanged(const std::wstring& uid) {
    for (auto& kv : apps_) {
        AppEntry& app = kv.second;
        for (auto& t : app.taps) {
            const auto dests = t.second->destinations();
            if (std::find(dests.begin(), dests.end(), uid) == dests.end()) continue;
            // Rebuild just this destination: drop it, then switch back (opens a fresh stream
            // in the new device format, crossfaded).
            t.second->dropDestination(uid);
        }
        reconcile(app);
    }
}

void TapManager::healthCheck() {
    if (tier_ != FT_TIER_FULL_DSP) return;
    for (auto& kv : apps_) {
        AppEntry& app = kv.second;
        std::vector<DWORD> dead;
        bool changed = false;
        for (auto& t : app.taps) {
            if (t.second->captureFailed()) {
                dead.push_back(t.first);
                continue;
            }
            for (const auto& uid : t.second->failedDestinations()) {
                FT_LOGI(L"tap %ls: destination %ls invalidated; rebuilding", app.state.appId.c_str(), uid.c_str());
                t.second->dropDestination(uid);
                changed = true;
            }
        }
        for (DWORD pid : dead) {
            FT_LOGW(L"tap %ls pid %lu capture failed; restarting", app.state.appId.c_str(), static_cast<unsigned long>(pid));
            auto it = app.taps.find(pid);
            if (it != app.taps.end()) {
                it->second->stop();
                app.taps.erase(it);  // routing stays on the sink; reconcile restarts the tap
            }
            changed = true;
        }
        if (changed) reconcile(app);
    }
}

void TapManager::shutdown() {
    for (auto& kv : apps_) {
        teardownApp(kv.second, true);
        releaseTierB(kv.second);
    }
}

float TapManager::appPeak(const std::wstring& appId, bool* fromTap) {
    auto it = apps_.find(keyOf(appId));
    float peak = 0.0f;
    bool tapped = false;
    if (it != apps_.end()) {
        for (const auto& t : it->second.taps) {
            peak = std::max(peak, t.second->peak());
            tapped = true;
        }
    }
    if (!tapped) peak = sessions_.appPeak(appId);
    if (fromTap != nullptr) *fromTap = tapped;
    return std::min(1.0f, std::max(0.0f, peak));
}

std::wstring TapManager::primaryDestinationFor(DWORD rootPid) const {
    for (const auto& kv : apps_) {
        auto t = kv.second.taps.find(rootPid);
        if (t != kv.second.taps.end()) return t->second->primary();
    }
    return std::wstring();
}

}  // namespace tap
}  // namespace ft
