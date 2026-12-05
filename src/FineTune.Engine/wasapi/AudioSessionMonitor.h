// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// AudioSessionMonitor (spec §2 Tier B, §4): IAudioSessionManager2 on every active render
// endpoint (+ IAudioSessionNotification), IAudioSessionEvents per session, grouping of
// sessions into apps by process tree (ProcessTree::groupRoot), exe name / AUMID identity,
// system blocklist, and the special System Sounds session.
//
// Reported unit = one app group on one endpoint: key "rootPid|deviceUid" (matches
// FineTune.Core AudioSessionInfo.SessionKey). Sessions rendering into the FineTune Audio
// Sink are reported with the tap's primary destination (routeResolver) so the UI keeps
// showing the device the user hears the app on.
//
// Threading: all methods on the engine worker; COM callbacks only request a debounced
// rescan (posted to the worker). The rescan itself never runs under the CallbackLink
// mutex: Unregister* calls made during a rescan wait for in-flight callbacks, which would
// otherwise deadlock on that mutex.
// Process exit: the audio service does not always expire the sessions of an exited
// process promptly, so every session pid gets a one-shot thread-pool wait on its process
// handle that marks the process tree dirty and requests a rescan.
#pragma once
#include <atomic>
#include <functional>
#include <map>
#include <memory>
#include <string>
#include <vector>

#include "../src/CallbackLink.h"
#include "../src/Common.h"
#include "../src/EngineTypes.h"
#include "ProcessTree.h"

namespace ft {
namespace wasapi {

class DeviceEnumerator;

class AudioSessionMonitor {
public:
    using EventSink = std::function<void(int32_t evt, const SessionRecord& rec)>;
    using DelayedPoster = std::function<void(uint32_t delayMs, std::function<void()> task)>;
    using RouteResolver = std::function<std::wstring(DWORD rootPid)>;

    static constexpr uint32_t kRescanDebounceMs = 40;
    static constexpr const wchar_t* kSystemSoundsAppId = L"@systemsounds";

    AudioSessionMonitor(DeviceEnumerator& devices, DelayedPoster poster, EventSink sink);
    ~AudioSessionMonitor();
    AudioSessionMonitor(const AudioSessionMonitor&) = delete;
    AudioSessionMonitor& operator=(const AudioSessionMonitor&) = delete;

    void setRouteResolver(RouteResolver resolver) { routeResolver_ = std::move(resolver); }
    void setSinkId(const std::wstring& sinkId) { sinkId_ = sinkId; }

    /// Attach to these render endpoints (detaching from others) and rescan.
    void syncEndpoints(const std::vector<std::wstring>& renderUids);
    /// Enumerate, diff against the last report, emit events.
    void rescan();
    /// Thread-safe (COM threads): schedule a debounced rescan on the worker.
    void requestRescan();
    void clear();

    std::vector<SessionRecord> snapshot() const;
    /// Root pids currently grouped under appId (case-insensitive).
    std::vector<DWORD> rootPids(const std::wstring& appId) const;
    /// Identity for a root pid seen in the last rescan.
    bool identityOf(DWORD rootPid, AppIdentity* out) const;
    /// Root pids that have a session on endpoint `uid`.
    std::vector<DWORD> rootPidsOnEndpoint(const std::wstring& uid) const;
    ProcessTree& processTree() { return tree_; }

    /// Tier B: ISimpleAudioVolume for every session of appId (excluding sink sessions).
    HRESULT setAppVolume(const std::wstring& appId, float scalar, bool muted);
    /// Tier A: sessions of `rootPid` on the sink forced to 1.0 / unmuted.
    HRESULT forceUnityOnSink(DWORD rootPid);
    /// Max IAudioMeterInformation peak over the app's sessions (0..1).
    float appPeak(const std::wstring& appId) const;
    const GUID& eventContext() const { return context_; }

private:
    struct EndpointEntry;
    struct SessionEntry;
    struct ExitWatch;
    class SessionNotification;
    class SessionEvents;

    static constexpr uint64_t kTreeMaxAgeMs = 2000;

    void attachEndpoint(const std::wstring& uid);
    void detachEndpoint(EndpointEntry& ep);
    void enumerateEndpoint(EndpointEntry& ep, std::map<std::wstring, bool>& seen);
    void syncExitWatches();
    void clearExitWatches();
    static void CALLBACK onProcessExited(PVOID context, BOOLEAN timedOut);

    DeviceEnumerator& devices_;
    DelayedPoster poster_;
    EventSink sink_;
    RouteResolver routeResolver_;
    std::wstring sinkId_;
    GUID context_;
    std::shared_ptr<CallbackLink<AudioSessionMonitor>> link_;
    std::shared_ptr<std::atomic<bool>> rescanPending_;

    std::map<std::wstring, std::unique_ptr<EndpointEntry>> endpoints_;  // by device uid
    std::map<std::wstring, std::unique_ptr<SessionEntry>> sessions_;    // by session instance id
    std::map<std::wstring, SessionRecord> groups_;                      // last reported, by key()
    std::map<DWORD, AppIdentity> identities_;                           // root pid -> identity
    std::map<DWORD, std::unique_ptr<ExitWatch>> exitWatches_;           // session pid -> wait
    std::atomic<bool> treeDirty_{true};
    uint64_t treeRefreshedAt_ = 0;
    ProcessTree tree_;
};

}  // namespace wasapi
}  // namespace ft
