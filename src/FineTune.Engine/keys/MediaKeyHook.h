// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// Media key interception (spec §5 MediaKeyMonitor):
//   * WH_KEYBOARD_LL installed on a dedicated thread with its own message loop,
//   * VK_VOLUME_UP / VK_VOLUME_DOWN / VK_VOLUME_MUTE are swallowed (return 1) so the
//     native Windows volume flyout does not double-fire; key-ups are swallowed too,
//   * the hook procedure only PostMessage()s to the thread's hidden window; the window
//     procedure hands the key to the sink (which posts to the callback dispatcher), so
//     the hook never blocks and never risks LowLevelHooksTimeout removal,
//   * the hook is uninstalled/reinstalled on WM_POWERBROADCAST PBT_APMRESUMEAUTOMATIC
//     and on WTS session unlock / console reconnect (WTSRegisterSessionNotification).
// One instance per process (the LL hook procedure is a free function).
#pragma once
#include <atomic>
#include <functional>
#include <mutex>
#include <thread>

#include "../src/Common.h"

namespace ft {
namespace keys {

class MediaKeyHook {
public:
    /// key: FT_MediaKey. Invoked on the hook thread; must be quick (post only).
    using KeySink = std::function<void(int32_t key, bool isRepeat)>;

    MediaKeyHook() = default;
    ~MediaKeyHook();
    MediaKeyHook(const MediaKeyHook&) = delete;
    MediaKeyHook& operator=(const MediaKeyHook&) = delete;

    /// Starts the hook thread (idempotent). Returns false if the hook could not be set.
    bool enable(KeySink sink);
    void disable();
    bool active() const { return hookInstalled_.load(std::memory_order_acquire); }

    /// Pure mapping VK_* -> FT_MediaKey (-1 when not a volume key).
    static int32_t mapVirtualKey(DWORD vk);

private:
    static LRESULT CALLBACK hookProc(int code, WPARAM wParam, LPARAM lParam);
    static LRESULT CALLBACK windowProc(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam);
    void threadMain();
    bool installHook();
    void removeHook();

    std::mutex mutex_;
    std::thread thread_;
    DWORD threadId_ = 0;
    std::atomic<HWND> hwnd_{nullptr};
    HHOOK hook_ = nullptr;
    KeySink sink_;
    std::atomic<bool> hookInstalled_{false};
    bool keyDown_[3] = {false, false, false};
};

}  // namespace keys
}  // namespace ft
