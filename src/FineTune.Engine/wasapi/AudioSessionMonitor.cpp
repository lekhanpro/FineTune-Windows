// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "AudioSessionMonitor.h"

#include <algorithm>
#include <cmath>
#include <set>

#include "../src/Guids.h"
#include "../src/Log.h"
#include "DeviceEnumerator.h"

namespace ft {
namespace wasapi {

// ---------------------------------------------------------------- COM callbacks

class AudioSessionMonitor::SessionNotification final : public IAudioSessionNotification {
public:
    explicit SessionNotification(std::shared_ptr<CallbackLink<AudioSessionMonitor>> link) : link_(std::move(link)) {}

    ULONG STDMETHODCALLTYPE AddRef() override { return InterlockedIncrement(&refs_); }
    ULONG STDMETHODCALLTYPE Release() override {
        const ULONG r = InterlockedDecrement(&refs_);
        if (r == 0) delete this;
        return r;
    }
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** out) override {
        if (out == nullptr) return E_POINTER;
        if (IsEqualIID(riid, guids::IID_Unknown) || IsEqualIID(riid, guids::IID_AudioSessionNotification)) {
            *out = static_cast<IAudioSessionNotification*>(this);
            AddRef();
            return S_OK;
        }
        *out = nullptr;
        return E_NOINTERFACE;
    }
    HRESULT STDMETHODCALLTYPE OnSessionCreated(IAudioSessionControl* /*session*/) override {
        link_->with([](AudioSessionMonitor& m) { m.requestRescan(); });
        return S_OK;
    }

private:
    ~SessionNotification() = default;
    volatile LONG refs_ = 1;
    std::shared_ptr<CallbackLink<AudioSessionMonitor>> link_;
};

class AudioSessionMonitor::SessionEvents final : public IAudioSessionEvents {
public:
    SessionEvents(std::shared_ptr<CallbackLink<AudioSessionMonitor>> link, const GUID& context)
        : link_(std::move(link)), context_(context) {}

    ULONG STDMETHODCALLTYPE AddRef() override { return InterlockedIncrement(&refs_); }
    ULONG STDMETHODCALLTYPE Release() override {
        const ULONG r = InterlockedDecrement(&refs_);
        if (r == 0) delete this;
        return r;
    }
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** out) override {
        if (out == nullptr) return E_POINTER;
        if (IsEqualIID(riid, guids::IID_Unknown) || IsEqualIID(riid, guids::IID_AudioSessionEvents)) {
            *out = static_cast<IAudioSessionEvents*>(this);
            AddRef();
            return S_OK;
        }
        *out = nullptr;
        return E_NOINTERFACE;
    }
    HRESULT STDMETHODCALLTYPE OnDisplayNameChanged(LPCWSTR, LPCGUID) override {
        request();
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE OnIconPathChanged(LPCWSTR, LPCGUID) override { return S_OK; }
    HRESULT STDMETHODCALLTYPE OnSimpleVolumeChanged(float, BOOL, LPCGUID eventContext) override {
        if (eventContext != nullptr && IsEqualGUID(*eventContext, context_)) return S_OK;  // our own write
        request();
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE OnChannelVolumeChanged(DWORD, float*, DWORD, LPCGUID) override { return S_OK; }
    HRESULT STDMETHODCALLTYPE OnGroupingParamChanged(LPCGUID, LPCGUID) override { return S_OK; }
    HRESULT STDMETHODCALLTYPE OnStateChanged(AudioSessionState) override {
        request();
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE OnSessionDisconnected(AudioSessionDisconnectReason) override {
        request();
        return S_OK;
    }

private:
    ~SessionEvents() = default;
    void request() {
        link_->with([](AudioSessionMonitor& m) { m.requestRescan(); });
    }
    volatile LONG refs_ = 1;
    std::shared_ptr<CallbackLink<AudioSessionMonitor>> link_;
    GUID context_;
};

// ---------------------------------------------------------------- entries

struct AudioSessionMonitor::EndpointEntry {
    std::wstring uid;
    ComPtr<IAudioSessionManager2> manager;
    ComPtr<IAudioSessionNotification> notification;
};

struct AudioSessionMonitor::ExitWatch {
    DWORD pid = 0;
    UniqueHandle process;
    HANDLE wait = nullptr;
    std::shared_ptr<CallbackLink<AudioSessionMonitor>> link;
};

struct AudioSessionMonitor::SessionEntry {
    std::wstring instanceId;
    std::wstring deviceUid;
    DWORD pid = 0;
    bool systemSounds = false;
    AudioSessionState state = AudioSessionStateInactive;
    std::wstring rawDisplayName;      // as reported (may be an "@" indirect string)
    std::wstring sessionDisplayName;  // resolved ("" when unresolvable)
    ComPtr<IAudioSessionControl2> control;
    ComPtr<ISimpleAudioVolume> volume;
    ComPtr<IAudioMeterInformation> meter;
    ComPtr<IAudioSessionEvents> events;
};

// ---------------------------------------------------------------- monitor

AudioSessionMonitor::AudioSessionMonitor(DeviceEnumerator& devices, DelayedPoster poster, EventSink sink)
    : devices_(devices),
      poster_(std::move(poster)),
      sink_(std::move(sink)),
      link_(CallbackLink<AudioSessionMonitor>::create(this)),
      rescanPending_(std::make_shared<std::atomic<bool>>(false)) {
    if (FAILED(CoCreateGuid(&context_))) context_ = guids::IID_SimpleAudioVolume;  // any unique-ish constant
}

AudioSessionMonitor::~AudioSessionMonitor() {
    link_->detach();
    clear();
}

void CALLBACK AudioSessionMonitor::onProcessExited(PVOID context, BOOLEAN /*timedOut*/) {
    // Thread-pool thread. `context` stays valid until UnregisterWaitEx(INVALID_HANDLE_VALUE)
    // has returned, which waits for this callback to finish.
    auto* watch = static_cast<ExitWatch*>(context);
    if (watch == nullptr || !watch->link) return;
    watch->link->with([](AudioSessionMonitor& m) {
        m.treeDirty_.store(true);
        m.requestRescan();
    });
}

void AudioSessionMonitor::syncExitWatches() {
    std::set<DWORD> wanted;
    for (const auto& kv : sessions_) {
        if (!kv.second->systemSounds && kv.second->pid != 0) wanted.insert(kv.second->pid);
    }
    for (auto it = exitWatches_.begin(); it != exitWatches_.end();) {
        if (wanted.count(it->first) == 0) {
            if (it->second->wait != nullptr) UnregisterWaitEx(it->second->wait, INVALID_HANDLE_VALUE);
            it = exitWatches_.erase(it);
        } else {
            ++it;
        }
    }
    for (DWORD pid : wanted) {
        if (exitWatches_.count(pid) != 0) continue;
        auto watch = std::make_unique<ExitWatch>();
        watch->pid = pid;
        watch->link = link_;
        watch->process.reset(OpenProcess(SYNCHRONIZE, FALSE, pid));
        if (watch->process &&
            !RegisterWaitForSingleObject(&watch->wait, watch->process.get(), &AudioSessionMonitor::onProcessExited,
                                         watch.get(), INFINITE, WT_EXECUTEONLYONCE)) {
            watch->wait = nullptr;
        }
        // Inaccessible processes keep an empty watch (no retry storm); the periodic tree
        // refresh (kTreeMaxAgeMs) still drops them once they exit.
        exitWatches_[pid] = std::move(watch);
    }
}

void AudioSessionMonitor::clearExitWatches() {
    for (auto& kv : exitWatches_) {
        if (kv.second->wait != nullptr) UnregisterWaitEx(kv.second->wait, INVALID_HANDLE_VALUE);
        kv.second->wait = nullptr;
    }
    exitWatches_.clear();
}

void AudioSessionMonitor::clear() {
    clearExitWatches();
    for (auto& kv : sessions_) {
        if (kv.second->control && kv.second->events) kv.second->control->UnregisterAudioSessionNotification(kv.second->events.get());
    }
    sessions_.clear();
    for (auto& kv : endpoints_) detachEndpoint(*kv.second);
    endpoints_.clear();
    groups_.clear();
    identities_.clear();
}

void AudioSessionMonitor::requestRescan() {
    if (rescanPending_->exchange(true)) return;
    auto pending = rescanPending_;
    auto link = link_;
    poster_(kRescanDebounceMs, [pending, link]() {
        pending->store(false);
        // Resolve the owner under the link but rescan outside it (see header). The monitor
        // is destroyed on the worker, the thread this task runs on, so it cannot vanish here.
        AudioSessionMonitor* self = nullptr;
        link->with([&self](AudioSessionMonitor& m) { self = &m; });
        if (self != nullptr) self->rescan();
    });
}

void AudioSessionMonitor::attachEndpoint(const std::wstring& uid) {
    ComPtr<IMMDevice> device = devices_.device(uid);
    if (!device) return;
    auto ep = std::make_unique<EndpointEntry>();
    ep->uid = uid;
    if (FAILED(device->Activate(guids::IID_AudioSessionManager2, CLSCTX_ALL, nullptr, ep->manager.putVoid())) ||
        !ep->manager) {
        FT_LOGW(L"IAudioSessionManager2 unavailable on %ls", uid.c_str());
        return;
    }
    ep->notification.attach(new SessionNotification(link_));
    if (FAILED(ep->manager->RegisterSessionNotification(ep->notification.get()))) ep->notification.reset();
    endpoints_[uid] = std::move(ep);
}

void AudioSessionMonitor::detachEndpoint(EndpointEntry& ep) {
    if (ep.manager && ep.notification) ep.manager->UnregisterSessionNotification(ep.notification.get());
    ep.notification.reset();
    ep.manager.reset();
}

void AudioSessionMonitor::syncEndpoints(const std::vector<std::wstring>& renderUids) {
    std::set<std::wstring> wanted(renderUids.begin(), renderUids.end());
    for (auto it = endpoints_.begin(); it != endpoints_.end();) {
        if (wanted.count(it->first) == 0) {
            detachEndpoint(*it->second);
            it = endpoints_.erase(it);
        } else {
            ++it;
        }
    }
    for (const auto& uid : wanted) {
        if (endpoints_.count(uid) == 0) attachEndpoint(uid);
    }
    rescan();
}

void AudioSessionMonitor::enumerateEndpoint(EndpointEntry& ep, std::map<std::wstring, bool>& seen) {
    if (!ep.manager) return;
    // Calling GetSessionEnumerator also arms IAudioSessionNotification delivery.
    ComPtr<IAudioSessionEnumerator> sessions;
    if (FAILED(ep.manager->GetSessionEnumerator(sessions.put())) || !sessions) return;
    int count = 0;
    if (FAILED(sessions->GetCount(&count))) return;
    for (int i = 0; i < count; ++i) {
        ComPtr<IAudioSessionControl> control;
        if (FAILED(sessions->GetSession(i, control.put())) || !control) continue;
        ComPtr<IAudioSessionControl2> control2;
        if (FAILED(control.as(guids::IID_AudioSessionControl2, control2)) || !control2) continue;
        AudioSessionState state = AudioSessionStateInactive;
        if (FAILED(control2->GetState(&state)) || state == AudioSessionStateExpired) continue;
        LPWSTR rawInstance = nullptr;
        if (FAILED(control2->GetSessionInstanceIdentifier(&rawInstance))) continue;
        const std::wstring instanceId = takeCoTaskString(rawInstance);
        if (instanceId.empty()) continue;
        seen[instanceId] = true;

        auto existing = sessions_.find(instanceId);
        if (existing != sessions_.end()) {
            existing->second->state = state;
            LPWSTR display = nullptr;
            if (SUCCEEDED(control2->GetDisplayName(&display))) {
                std::wstring raw = takeCoTaskString(display);
                if (raw != existing->second->rawDisplayName) {
                    existing->second->sessionDisplayName = ProcessTree::resolveIndirectString(raw);
                    existing->second->rawDisplayName = std::move(raw);
                }
            }
            continue;
        }
        auto entry = std::make_unique<SessionEntry>();
        entry->instanceId = instanceId;
        entry->deviceUid = ep.uid;
        entry->state = state;
        DWORD pid = 0;
        control2->GetProcessId(&pid);  // AUDCLNT_S_NO_SINGLE_PROCESS still yields the creator pid
        entry->pid = pid;
        entry->systemSounds = control2->IsSystemSoundsSession() == S_OK;
        LPWSTR display = nullptr;
        if (SUCCEEDED(control2->GetDisplayName(&display))) {
            entry->rawDisplayName = takeCoTaskString(display);
            entry->sessionDisplayName = ProcessTree::resolveIndirectString(entry->rawDisplayName);
        }
        entry->control = control2;
        control2.as(guids::IID_SimpleAudioVolume, entry->volume);
        control2.as(guids::IID_AudioMeterInformation, entry->meter);
        entry->events.attach(new SessionEvents(link_, context_));
        if (FAILED(control2->RegisterAudioSessionNotification(entry->events.get()))) entry->events.reset();
        sessions_[instanceId] = std::move(entry);
    }
}

void AudioSessionMonitor::rescan() {
    std::map<std::wstring, bool> seen;
    for (auto& kv : endpoints_) enumerateEndpoint(*kv.second, seen);
    for (auto it = sessions_.begin(); it != sessions_.end();) {
        if (seen.count(it->first) == 0) {
            if (it->second->control && it->second->events) {
                it->second->control->UnregisterAudioSessionNotification(it->second->events.get());
            }
            it = sessions_.erase(it);
        } else {
            ++it;
        }
    }

    bool needTreeRefresh = treeDirty_.exchange(false) || identities_.empty() ||
                           steadyMs() - treeRefreshedAt_ >= kTreeMaxAgeMs;
    for (const auto& kv : sessions_) {
        if (!kv.second->systemSounds && kv.second->pid != 0 && !tree_.contains(kv.second->pid)) needTreeRefresh = true;
    }
    if (needTreeRefresh) {
        tree_.refresh();
        treeRefreshedAt_ = steadyMs();
    }
    syncExitWatches();

    // Windows plays system sounds on the eConsole default render endpoint.
    const std::wstring defaultRender = devices_.defaultId(eRender, eConsole);
    const DWORD self = GetCurrentProcessId();
    const DWORD selfRoot = tree_.groupRoot(self);

    std::map<std::wstring, SessionRecord> fresh;
    std::map<DWORD, AppIdentity> identities;
    for (const auto& kv : sessions_) {
        const SessionEntry& s = *kv.second;
        float vol = 1.0f;
        BOOL mute = FALSE;
        if (s.volume) {
            s.volume->GetMasterVolume(&vol);
            s.volume->GetMute(&mute);
        }
        const bool active = s.state == AudioSessionStateActive;

        if (s.systemSounds) {
            if (!equalsNoCase(s.deviceUid, defaultRender)) continue;
            SessionRecord rec;
            rec.pid = 0;
            rec.appId = kSystemSoundsAppId;
            rec.displayName = L"System Sounds";
            rec.deviceUid = s.deviceUid;
            rec.volume = vol;
            rec.muted = mute != FALSE;
            rec.isActive = active;
            rec.isSystemSounds = true;
            fresh[rec.key()] = rec;
            continue;
        }
        if (s.pid == 0 || !tree_.contains(s.pid)) continue;  // exited process: session is stale
        const DWORD root = tree_.groupRoot(s.pid);
        if (root == self || root == selfRoot || s.pid == self) continue;
        const ProcessEntry* rootEntry = tree_.find(root);
        const ProcessEntry* procEntry = tree_.find(s.pid);
        if ((rootEntry != nullptr && ProcessTree::isBlocklisted(rootEntry->exeName)) ||
            (procEntry != nullptr && ProcessTree::isBlocklisted(procEntry->exeName))) {
            continue;
        }
        AppIdentity identity;
        auto known = identities.find(root);
        if (known != identities.end()) {
            identity = known->second;
        } else {
            identity = tree_.identity(root);
            // An app-provided session name (IAudioSessionControl::SetDisplayName) wins for
            // packaged apps, whose exe metadata is often a generic host name.
            if (identity.packaged && !s.sessionDisplayName.empty()) identity.displayName = s.sessionDisplayName;
            identities[root] = identity;
        }
        if (identity.appId.empty()) continue;

        std::wstring device = s.deviceUid;
        if (devices_.isSinkId(device)) device = routeResolver_ ? routeResolver_(root) : std::wstring();

        SessionRecord rec;
        rec.pid = root;
        rec.appId = identity.appId;
        rec.displayName = identity.displayName;
        rec.exePath = identity.exePath;
        rec.deviceUid = device;
        rec.volume = vol;
        rec.muted = mute != FALSE;
        rec.isActive = active;
        auto it = fresh.find(rec.key());
        if (it == fresh.end()) {
            fresh[rec.key()] = rec;
        } else {
            // Prefer the active session's volume when sessions of one group disagree.
            if (active && !it->second.isActive) {
                it->second.volume = vol;
                it->second.muted = mute != FALSE;
            }
            it->second.isActive = it->second.isActive || active;
        }
    }
    identities_.swap(identities);

    // Diff and emit.
    std::vector<std::pair<int32_t, SessionRecord>> events;
    for (const auto& kv : groups_) {
        if (fresh.count(kv.first) == 0) events.emplace_back(FT_SESSEVT_REMOVED, kv.second);
    }
    for (const auto& kv : fresh) {
        auto old = groups_.find(kv.first);
        if (old == groups_.end()) {
            events.emplace_back(FT_SESSEVT_ADDED, kv.second);
            continue;
        }
        const SessionRecord& o = old->second;
        const SessionRecord& n = kv.second;
        if (std::fabs(o.volume - n.volume) > 1e-4f || o.muted != n.muted) {
            events.emplace_back(FT_SESSEVT_VOLUME_CHANGED, n);
        }
        if (o.isActive != n.isActive || o.displayName != n.displayName) {
            events.emplace_back(FT_SESSEVT_STATE_CHANGED, n);
        }
    }
    groups_.swap(fresh);
    if (sink_) {
        for (const auto& e : events) sink_(e.first, e.second);
    }
}

std::vector<SessionRecord> AudioSessionMonitor::snapshot() const {
    std::vector<SessionRecord> out;
    out.reserve(groups_.size());
    for (const auto& kv : groups_) out.push_back(kv.second);
    return out;
}

std::vector<DWORD> AudioSessionMonitor::rootPids(const std::wstring& appId) const {
    std::vector<DWORD> out;
    for (const auto& kv : identities_) {
        if (equalsNoCase(kv.second.appId, appId)) out.push_back(kv.first);
    }
    return out;
}

bool AudioSessionMonitor::identityOf(DWORD rootPid, AppIdentity* out) const {
    auto it = identities_.find(rootPid);
    if (it == identities_.end()) return false;
    if (out != nullptr) *out = it->second;
    return true;
}

std::vector<DWORD> AudioSessionMonitor::rootPidsOnEndpoint(const std::wstring& uid) const {
    std::set<DWORD> roots;
    for (const auto& kv : sessions_) {
        const SessionEntry& s = *kv.second;
        if (s.systemSounds || s.pid == 0 || !equalsNoCase(s.deviceUid, uid)) continue;
        roots.insert(tree_.groupRoot(s.pid));
    }
    return std::vector<DWORD>(roots.begin(), roots.end());
}

HRESULT AudioSessionMonitor::setAppVolume(const std::wstring& appId, float scalar, bool muted) {
    if (!std::isfinite(scalar)) return E_INVALIDARG;
    scalar = std::min(1.0f, std::max(0.0f, scalar));
    const std::vector<DWORD> roots = rootPids(appId);
    if (roots.empty()) return HRESULT_FROM_WIN32(ERROR_NOT_FOUND);
    HRESULT result = S_OK;
    for (auto& kv : sessions_) {
        SessionEntry& s = *kv.second;
        if (s.systemSounds || !s.volume || s.pid == 0 || devices_.isSinkId(s.deviceUid)) continue;
        const DWORD root = tree_.groupRoot(s.pid);
        if (std::find(roots.begin(), roots.end(), root) == roots.end()) continue;
        HRESULT hr = s.volume->SetMasterVolume(scalar, &context_);
        if (SUCCEEDED(hr)) hr = s.volume->SetMute(muted ? TRUE : FALSE, &context_);
        if (FAILED(hr)) result = hr;
    }
    // Keep the cached report in sync so our own write is not echoed as an external change.
    for (auto& kv : groups_) {
        if (equalsNoCase(kv.second.appId, appId) && !kv.second.isSystemSounds) {
            kv.second.volume = scalar;
            kv.second.muted = muted;
        }
    }
    return result;
}

HRESULT AudioSessionMonitor::forceUnityOnSink(DWORD rootPid) {
    HRESULT result = S_OK;
    for (auto& kv : sessions_) {
        SessionEntry& s = *kv.second;
        if (s.systemSounds || !s.volume || s.pid == 0 || !devices_.isSinkId(s.deviceUid)) continue;
        if (tree_.groupRoot(s.pid) != rootPid) continue;
        float vol = 1.0f;
        BOOL mute = FALSE;
        s.volume->GetMasterVolume(&vol);
        s.volume->GetMute(&mute);
        if (vol < 0.9999f) {
            const HRESULT hr = s.volume->SetMasterVolume(1.0f, &context_);
            if (FAILED(hr)) result = hr;
        }
        if (mute != FALSE) {
            const HRESULT hr = s.volume->SetMute(FALSE, &context_);
            if (FAILED(hr)) result = hr;
        }
    }
    return result;
}

float AudioSessionMonitor::appPeak(const std::wstring& appId) const {
    const std::vector<DWORD> roots = rootPids(appId);
    float peak = 0.0f;
    for (const auto& kv : sessions_) {
        const SessionEntry& s = *kv.second;
        if (s.systemSounds || !s.meter || s.pid == 0) continue;
        if (std::find(roots.begin(), roots.end(), tree_.groupRoot(s.pid)) == roots.end()) continue;
        float p = 0.0f;
        if (SUCCEEDED(s.meter->GetPeakValue(&p)) && std::isfinite(p)) peak = std::max(peak, p);
    }
    return std::min(1.0f, peak);
}

}  // namespace wasapi
}  // namespace ft
