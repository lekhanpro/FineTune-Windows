// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "DdcController.h"

#include <algorithm>
#include <cmath>

#include "../src/Log.h"
#include "../src/ThreadName.h"

namespace ft {
namespace ddc {

namespace {

// physicalmonitorenumerationapi.h layout (packed).
#pragma pack(push, 1)
struct FtPhysicalMonitor {
    HANDLE hPhysicalMonitor;
    WCHAR szPhysicalMonitorDescription[128];
};
#pragma pack(pop)

struct Dxva2 {
    typedef BOOL(WINAPI* GetNumberFn)(HMONITOR, LPDWORD);
    typedef BOOL(WINAPI* GetPhysicalFn)(HMONITOR, DWORD, FtPhysicalMonitor*);
    typedef BOOL(WINAPI* DestroyFn)(DWORD, FtPhysicalMonitor*);
    typedef BOOL(WINAPI* GetVcpFn)(HANDLE, BYTE, int*, LPDWORD, LPDWORD);
    typedef BOOL(WINAPI* SetVcpFn)(HANDLE, BYTE, DWORD);

    GetNumberFn getNumber = nullptr;
    GetPhysicalFn getPhysical = nullptr;
    DestroyFn destroy = nullptr;
    GetVcpFn getVcp = nullptr;
    SetVcpFn setVcp = nullptr;

    bool ok() const { return getNumber && getPhysical && destroy && getVcp && setVcp; }

    static const Dxva2& get() {
        static const Dxva2 instance = []() {
            Dxva2 d;
            HMODULE m = LoadLibraryExW(L"dxva2.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
            if (m == nullptr) return d;
            d.getNumber = reinterpret_cast<GetNumberFn>(
                reinterpret_cast<void*>(GetProcAddress(m, "GetNumberOfPhysicalMonitorsFromHMONITOR")));
            d.getPhysical = reinterpret_cast<GetPhysicalFn>(
                reinterpret_cast<void*>(GetProcAddress(m, "GetPhysicalMonitorsFromHMONITOR")));
            d.destroy =
                reinterpret_cast<DestroyFn>(reinterpret_cast<void*>(GetProcAddress(m, "DestroyPhysicalMonitors")));
            d.getVcp = reinterpret_cast<GetVcpFn>(
                reinterpret_cast<void*>(GetProcAddress(m, "GetVCPFeatureAndVCPFeatureReply")));
            d.setVcp = reinterpret_cast<SetVcpFn>(reinterpret_cast<void*>(GetProcAddress(m, "SetVCPFeature")));
            return d;
        }();
        return instance;
    }
};

struct DisplayName {
    std::wstring friendlyName;
    bool external = true;
};

/// GDI source device name -> EDID monitor names (QueryDisplayConfig).
std::map<std::wstring, std::vector<DisplayName>> queryDisplayNames() {
    std::map<std::wstring, std::vector<DisplayName>> result;
    UINT32 pathCount = 0, modeCount = 0;
    if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, &pathCount, &modeCount) != ERROR_SUCCESS) return result;
    std::vector<DISPLAYCONFIG_PATH_INFO> paths(pathCount);
    std::vector<DISPLAYCONFIG_MODE_INFO> modes(modeCount);
    if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, &pathCount, paths.data(), &modeCount, modes.data(), nullptr) !=
        ERROR_SUCCESS) {
        return result;
    }
    paths.resize(pathCount);
    for (const auto& path : paths) {
        DISPLAYCONFIG_SOURCE_DEVICE_NAME source = {};
        source.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
        source.header.size = sizeof(source);
        source.header.adapterId = path.sourceInfo.adapterId;
        source.header.id = path.sourceInfo.id;
        if (DisplayConfigGetDeviceInfo(&source.header) != ERROR_SUCCESS) continue;

        DISPLAYCONFIG_TARGET_DEVICE_NAME target = {};
        target.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
        target.header.size = sizeof(target);
        target.header.adapterId = path.targetInfo.adapterId;
        target.header.id = path.targetInfo.id;
        if (DisplayConfigGetDeviceInfo(&target.header) != ERROR_SUCCESS) continue;

        DisplayName name;
        name.friendlyName = target.monitorFriendlyDeviceName;
        const auto tech = target.outputTechnology;
        name.external = !(tech == DISPLAYCONFIG_OUTPUT_TECHNOLOGY_INTERNAL ||
                          tech == DISPLAYCONFIG_OUTPUT_TECHNOLOGY_DISPLAYPORT_EMBEDDED ||
                          tech == DISPLAYCONFIG_OUTPUT_TECHNOLOGY_UDI_EMBEDDED);
        result[source.viewGdiDeviceName].push_back(name);
    }
    return result;
}

BOOL CALLBACK collectMonitor(HMONITOR monitor, HDC, LPRECT, LPARAM param) {
    reinterpret_cast<std::vector<HMONITOR>*>(param)->push_back(monitor);
    return TRUE;
}

}  // namespace

DdcController::~DdcController() { stop(); }

void DdcController::start(RefreshCallback onRefreshed) {
    std::lock_guard<std::mutex> lock(mutex_);
    if (running_) return;
    if (!Dxva2::get().ok()) {
        FT_LOGW(L"dxva2 monitor configuration API unavailable; DDC volume tier disabled");
        return;
    }
    onRefreshed_ = std::move(onRefreshed);
    stopping_ = false;
    refreshRequested_ = true;
    running_ = true;
    thread_ = std::thread([this]() { run(); });
}

void DdcController::stop() {
    {
        std::lock_guard<std::mutex> lock(mutex_);
        if (!running_) return;
        stopping_ = true;
    }
    cv_.notify_all();
    if (thread_.joinable()) thread_.join();
    std::lock_guard<std::mutex> lock(mutex_);
    running_ = false;
    flushCompleted_ = flushRequests_;
    flushCv_.notify_all();
}

bool DdcController::available() const {
    std::lock_guard<std::mutex> lock(mutex_);
    return running_;
}

void DdcController::refreshAsync() {
    {
        std::lock_guard<std::mutex> lock(mutex_);
        if (!running_) return;
        refreshRequested_ = true;
    }
    cv_.notify_all();
}

std::vector<MonitorInfo> DdcController::monitors() const {
    std::lock_guard<std::mutex> lock(mutex_);
    std::vector<MonitorInfo> out;
    for (const auto& p : physicals_) out.push_back(p.info);
    return out;
}

bool DdcController::matchEndpoint(const std::wstring& endpointName, bool singleFallback, std::wstring* monitorKey) const {
    std::lock_guard<std::mutex> lock(mutex_);
    const Physical* best = nullptr;
    size_t bestLen = 0;
    const Physical* onlyCapable = nullptr;
    int capableCount = 0;
    for (const auto& p : physicals_) {
        if (!p.info.supportsVolume) continue;
        if (p.info.external) {
            ++capableCount;
            onlyCapable = &p;
        }
        if (!p.info.friendlyName.empty() && containsNoCase(endpointName, p.info.friendlyName) &&
            p.info.friendlyName.size() > bestLen) {
            best = &p;
            bestLen = p.info.friendlyName.size();
        }
    }
    if (best == nullptr && singleFallback && capableCount == 1) best = onlyCapable;
    if (best == nullptr) return false;
    if (monitorKey != nullptr) *monitorKey = best->info.key;
    return true;
}

DdcController::Physical* DdcController::findLocked(const std::wstring& key) {
    for (auto& p : physicals_) {
        if (p.info.key == key) return &p;
    }
    return nullptr;
}

const DdcController::Physical* DdcController::findLocked(const std::wstring& key) const {
    for (const auto& p : physicals_) {
        if (p.info.key == key) return &p;
    }
    return nullptr;
}

bool DdcController::getVolume(const std::wstring& key, float* volume01, bool* muted) const {
    std::lock_guard<std::mutex> lock(mutex_);
    const Physical* p = findLocked(key);
    if (p == nullptr || !p->info.supportsVolume) return false;
    const uint32_t maximum = p->info.maximum == 0 ? 100 : p->info.maximum;
    uint32_t raw = p->info.muted ? p->info.savedBeforeMute : p->info.current;
    auto pend = pending_.find(key);
    if (!p->info.muted && pend != pending_.end()) raw = pend->second.raw;
    if (volume01 != nullptr) *volume01 = std::min(1.0f, static_cast<float>(raw) / static_cast<float>(maximum));
    if (muted != nullptr) *muted = p->info.muted;
    return true;
}

void DdcController::queueWriteLocked(const std::wstring& key, uint32_t raw, bool immediate) {
    auto it = pending_.find(key);
    const uint64_t now = steadyMs();
    if (it == pending_.end()) {
        PendingWrite w;
        w.raw = raw;
        w.firstRequestMs = immediate ? now - kWriteDebounceMs : now;
        pending_[key] = w;
    } else {
        it->second.raw = raw;
        if (immediate) it->second.firstRequestMs = now - kWriteDebounceMs;
    }
}

bool DdcController::setVolume(const std::wstring& key, float volume01) {
    if (!std::isfinite(volume01)) return false;
    volume01 = std::min(1.0f, std::max(0.0f, volume01));
    {
        std::lock_guard<std::mutex> lock(mutex_);
        if (!running_) return false;
        Physical* p = findLocked(key);
        if (p == nullptr || !p->info.supportsVolume) return false;
        const uint32_t maximum = p->info.maximum == 0 ? 100 : p->info.maximum;
        const uint32_t raw = static_cast<uint32_t>(std::lround(volume01 * static_cast<float>(maximum)));
        if (p->info.muted) {
            p->info.savedBeforeMute = raw;
            return true;
        }
        queueWriteLocked(key, raw, false);
    }
    cv_.notify_all();
    return true;
}

bool DdcController::setMute(const std::wstring& key, bool muted) {
    {
        std::lock_guard<std::mutex> lock(mutex_);
        if (!running_) return false;
        const Physical* p = findLocked(key);
        if (p == nullptr || !p->info.supportsVolume) return false;
        if (p->info.muted == muted) return true;
    }
    if (muted) {
        // Settle any in-flight volume change first so the saved value is the real one.
        flushSync();
        {
            std::lock_guard<std::mutex> lock(mutex_);
            Physical* p = findLocked(key);
            if (p == nullptr) return false;
            p->info.savedBeforeMute = p->info.current;
            p->info.muted = true;
            queueWriteLocked(key, 0, true);
            if (p->info.supportsMute) pendingMute_[key] = 1;  // MCCS 0x8D: 1 = mute
        }
    } else {
        std::lock_guard<std::mutex> lock(mutex_);
        Physical* p = findLocked(key);
        if (p == nullptr) return false;
        p->info.muted = false;
        queueWriteLocked(key, p->info.savedBeforeMute, true);
        if (p->info.supportsMute) pendingMute_[key] = 2;  // 2 = unmute
    }
    cv_.notify_all();
    return true;
}

void DdcController::flushSync() {
    std::unique_lock<std::mutex> lock(mutex_);
    if (!running_) return;
    const uint64_t ticket = ++flushRequests_;
    cv_.notify_all();
    flushCv_.wait_for(lock, std::chrono::milliseconds(3000), [this, ticket]() { return flushCompleted_ >= ticket || !running_; });
}

bool DdcController::writeVcp(Physical& p, uint8_t code, uint32_t value) {
    const Dxva2& d = Dxva2::get();
    if (p.handle == nullptr) return false;
    for (int attempt = 0; attempt < 2; ++attempt) {
        if (d.setVcp(p.handle, code, value)) return true;
        Sleep(20);
    }
    FT_LOGW(L"DDC SetVCPFeature(0x%02x=%u) failed on %ls (err %lu)", code, value, p.info.friendlyName.c_str(),
            static_cast<unsigned long>(GetLastError()));
    return false;
}

void DdcController::releaseHandles() {
    const Dxva2& d = Dxva2::get();
    for (auto& p : physicals_) {
        if (p.handle != nullptr) {
            FtPhysicalMonitor pm = {};
            pm.hPhysicalMonitor = p.handle;
            d.destroy(1, &pm);
            p.handle = nullptr;
        }
    }
}

void DdcController::probe() {
    const Dxva2& d = Dxva2::get();
    std::vector<HMONITOR> hmons;
    EnumDisplayMonitors(nullptr, nullptr, collectMonitor, reinterpret_cast<LPARAM>(&hmons));
    const auto names = queryDisplayNames();

    std::vector<Physical> found;
    for (HMONITOR hm : hmons) {
        MONITORINFOEXW mi;
        mi.cbSize = sizeof(mi);
        if (!GetMonitorInfoW(hm, &mi)) continue;
        DWORD count = 0;
        if (!d.getNumber(hm, &count) || count == 0) continue;
        std::vector<FtPhysicalMonitor> pms(count);
        if (!d.getPhysical(hm, count, pms.data())) continue;
        const auto nameIt = names.find(mi.szDevice);
        for (DWORD i = 0; i < count; ++i) {
            Physical p;
            p.handle = pms[i].hPhysicalMonitor;
            p.info.gdiDevice = mi.szDevice;
            p.info.key = std::wstring(mi.szDevice) + L"#" + std::to_wstring(i);
            if (nameIt != names.end() && i < nameIt->second.size()) {
                p.info.friendlyName = nameIt->second[i].friendlyName;
                p.info.external = nameIt->second[i].external;
            } else if (nameIt != names.end() && !nameIt->second.empty()) {
                p.info.friendlyName = nameIt->second.front().friendlyName;
                p.info.external = nameIt->second.front().external;
            }
            if (p.info.friendlyName.empty()) p.info.friendlyName = pms[i].szPhysicalMonitorDescription;
            int type = 0;
            DWORD current = 0, maximum = 0;
            if (d.getVcp(p.handle, kVcpAudioVolume, &type, &current, &maximum) && maximum > 0) {
                p.info.supportsVolume = true;
                p.info.current = std::min(current, maximum);
                p.info.maximum = maximum;
            }
            if (p.info.supportsVolume) {
                DWORD mc = 0, mm = 0;
                p.info.supportsMute = d.getVcp(p.handle, kVcpAudioMute, &type, &mc, &mm) != FALSE;
                if (p.info.supportsMute && mc == 1) {
                    // Monitor already hardware-muted: treat as muted with the current level saved.
                    p.info.muted = true;
                    p.info.savedBeforeMute = p.info.current;
                }
            }
            found.push_back(std::move(p));
        }
    }

    std::lock_guard<std::mutex> lock(mutex_);
    // Preserve software mute state across re-probes of the same monitor.
    for (auto& f : found) {
        const Physical* old = findLocked(f.info.key);
        if (old != nullptr && old->info.friendlyName == f.info.friendlyName && old->info.muted) {
            f.info.muted = true;
            f.info.savedBeforeMute = old->info.savedBeforeMute;
        }
    }
    releaseHandles();
    physicals_ = std::move(found);
    for (auto it = pending_.begin(); it != pending_.end();) {
        if (findLocked(it->first) == nullptr) {
            it = pending_.erase(it);
        } else {
            ++it;
        }
    }
    int capable = 0;
    for (const auto& p : physicals_) capable += p.info.supportsVolume ? 1 : 0;
    FT_LOGI(L"DDC probe: %u monitor(s), %d with VCP 0x62", static_cast<unsigned>(physicals_.size()), capable);
}

void DdcController::writePending(bool force) {
    // Called with mutex_ NOT held. Collect due writes under the lock, write outside it.
    struct Job {
        std::wstring key;
        uint8_t code;
        uint32_t value;
    };
    std::vector<Job> jobs;
    {
        std::lock_guard<std::mutex> lock(mutex_);
        const uint64_t now = steadyMs();
        for (auto it = pending_.begin(); it != pending_.end();) {
            const uint64_t last = lastWriteMs_.count(it->first) ? lastWriteMs_[it->first] : 0;
            const uint64_t due = std::max(it->second.firstRequestMs + kWriteDebounceMs, last + kMinWriteIntervalMs);
            if (force || now >= due) {
                jobs.push_back(Job{it->first, kVcpAudioVolume, it->second.raw});
                it = pending_.erase(it);
            } else {
                ++it;
            }
        }
        for (const auto& m : pendingMute_) jobs.push_back(Job{m.first, kVcpAudioMute, m.second});
        pendingMute_.clear();
    }
    for (const auto& job : jobs) {
        Physical* target = nullptr;
        {
            std::lock_guard<std::mutex> lock(mutex_);
            target = findLocked(job.key);
        }
        // physicals_ is only replaced on this thread (probe), so `target` stays valid here.
        if (target == nullptr) continue;
        DWORD floorWait = 0;
        {
            std::lock_guard<std::mutex> lock(mutex_);
            const uint64_t last = lastWriteMs_.count(job.key) ? lastWriteMs_[job.key] : 0;
            const uint64_t now = steadyMs();
            if (last != 0 && now < last + kMinWriteIntervalMs) {
                floorWait = static_cast<DWORD>(last + kMinWriteIntervalMs - now);
            }
        }
        if (floorWait > 0) Sleep(floorWait);  // 80 ms DDC bus floor (also for forced flushes)
        const bool ok = writeVcp(*target, job.code, job.value);
        std::lock_guard<std::mutex> lock(mutex_);
        lastWriteMs_[job.key] = steadyMs();
        if (ok && job.code == kVcpAudioVolume) target->info.current = job.value;
    }
}

void DdcController::run() {
    setCurrentThreadName(L"FineTune.Engine.DDC");
    for (;;) {
        bool doRefresh = false;
        bool doFlush = false;
        uint64_t flushTicket = 0;
        {
            std::unique_lock<std::mutex> lock(mutex_);
            // Sleep until the earliest pending write is due, or until new work arrives.
            uint64_t waitMs = 60000;
            const uint64_t now = steadyMs();
            for (const auto& kv : pending_) {
                const uint64_t last = lastWriteMs_.count(kv.first) ? lastWriteMs_[kv.first] : 0;
                const uint64_t due = std::max(kv.second.firstRequestMs + kWriteDebounceMs, last + kMinWriteIntervalMs);
                waitMs = std::min<uint64_t>(waitMs, due > now ? due - now : 0);
            }
            if (!pendingMute_.empty()) waitMs = 0;
            if (!stopping_ && !refreshRequested_ && flushRequests_ == flushCompleted_ && waitMs > 0) {
                cv_.wait_for(lock, std::chrono::milliseconds(waitMs));
            }
            if (stopping_) break;
            doRefresh = refreshRequested_;
            refreshRequested_ = false;
            doFlush = flushRequests_ != flushCompleted_;
            flushTicket = flushRequests_;
        }
        if (doRefresh) {
            writePending(true);
            probe();
            RefreshCallback cb;
            {
                std::lock_guard<std::mutex> lock(mutex_);
                cb = onRefreshed_;
            }
            if (cb) cb();
        }
        writePending(doFlush);
        if (doFlush) {
            std::lock_guard<std::mutex> lock(mutex_);
            flushCompleted_ = std::max(flushCompleted_, flushTicket);
            flushCv_.notify_all();
        }
    }
    // Shutdown: push out what the user asked for, then free the handles.
    writePending(true);
    std::lock_guard<std::mutex> lock(mutex_);
    releaseHandles();
    physicals_.clear();
}

}  // namespace ddc
}  // namespace ft
