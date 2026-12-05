// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// DDC/CI monitor speaker volume (spec §4 Tier 2 ".ddc", §5 rate limiting):
//   * physical monitors via EnumDisplayMonitors + dxva2 GetPhysicalMonitorsFromHMONITOR,
//   * monitor names via QueryDisplayConfig (DISPLAYCONFIG_TARGET_DEVICE_NAME, EDID based)
//     mapped to GDI sources so HDMI/DisplayPort audio endpoints can be matched by name,
//   * VCP 0x62 (Audio Speaker Volume) probed / written, VCP 0x8D (Audio Mute) when present,
//   * ALL bus I/O on one serial worker thread: writes are coalesced per monitor with a
//     100 ms debounce window and an 80 ms minimum floor between consecutive writes,
//   * flushSync() pushes pending writes immediately and waits for completion,
//   * software mute: save volume, flush, write 0x62 = 0 (+ 0x8D = mute); restore on unmute.
// Identity mapping: 0..1 <-> 0..max(VCP) (0..100 on virtually every monitor = OSD value).
// dxva2.dll is resolved at run time.
#pragma once
#include <condition_variable>
#include <cstdint>
#include <functional>
#include <map>
#include <mutex>
#include <string>
#include <thread>
#include <vector>

#include "../src/Common.h"

namespace ft {
namespace ddc {

constexpr uint8_t kVcpAudioVolume = 0x62;
constexpr uint8_t kVcpAudioMute = 0x8D;
constexpr uint32_t kWriteDebounceMs = 100;
constexpr uint32_t kMinWriteIntervalMs = 80;

struct MonitorInfo {
    std::wstring key;           // stable id: "<gdi device>#<physical index>"
    std::wstring friendlyName;  // EDID monitor name, e.g. "DELL U2720Q"
    std::wstring gdiDevice;     // "\\.\DISPLAY1"
    bool supportsVolume = false;
    bool supportsMute = false;
    bool external = true;       // not an internal panel
    uint32_t current = 0;       // last known raw VCP 0x62 value
    uint32_t maximum = 100;
    bool muted = false;
    uint32_t savedBeforeMute = 0;
};

class DdcController {
public:
    using RefreshCallback = std::function<void()>;

    DdcController() = default;
    ~DdcController();
    DdcController(const DdcController&) = delete;
    DdcController& operator=(const DdcController&) = delete;

    /// Starts the serial I/O thread and an initial asynchronous probe. `onRefreshed` runs on
    /// the DDC thread after every topology probe (callers post to their own thread).
    void start(RefreshCallback onRefreshed);
    void stop();
    bool available() const;

    /// Re-enumerates monitors and capabilities on the DDC thread.
    void refreshAsync();

    std::vector<MonitorInfo> monitors() const;
    /// Matches an HDMI/DisplayPort audio endpoint to a volume-capable monitor. Exact rule:
    /// the endpoint friendly name contains the monitor's EDID name (longest wins); when
    /// `singleFallback` and exactly one external volume-capable monitor exists, it is used.
    bool matchEndpoint(const std::wstring& endpointName, bool singleFallback, std::wstring* monitorKey) const;

    bool getVolume(const std::wstring& key, float* volume01, bool* muted) const;
    /// Debounced write (100 ms window, 80 ms floor). While muted only the saved value changes.
    bool setVolume(const std::wstring& key, float volume01);
    bool setMute(const std::wstring& key, bool muted);
    /// Writes every pending value now and waits (bounded) for the bus.
    void flushSync();

private:
    struct Physical {
        HANDLE handle = nullptr;
        MonitorInfo info;
    };
    struct PendingWrite {
        uint32_t raw = 0;
        uint64_t firstRequestMs = 0;
    };

    void run();
    void probe();
    void releaseHandles();
    void writePending(bool force);
    bool writeVcp(Physical& p, uint8_t code, uint32_t value);
    Physical* findLocked(const std::wstring& key);
    const Physical* findLocked(const std::wstring& key) const;
    void queueWriteLocked(const std::wstring& key, uint32_t raw, bool immediate);

    mutable std::mutex mutex_;
    std::condition_variable cv_;
    std::thread thread_;
    bool running_ = false;
    bool stopping_ = false;
    bool refreshRequested_ = false;
    uint64_t flushRequests_ = 0;
    uint64_t flushCompleted_ = 0;
    std::condition_variable flushCv_;
    RefreshCallback onRefreshed_;

    std::vector<Physical> physicals_;
    std::map<std::wstring, PendingWrite> pending_;   // by monitor key (volume 0x62)
    std::map<std::wstring, uint32_t> pendingMute_;   // by monitor key (0x8D value)
    std::map<std::wstring, uint64_t> lastWriteMs_;
};

}  // namespace ddc
}  // namespace ft
