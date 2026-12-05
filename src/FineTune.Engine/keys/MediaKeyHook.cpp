// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "MediaKeyHook.h"

#include <wtsapi32.h>

#include <condition_variable>

#include "../src/Log.h"
#include "../src/ThreadName.h"

namespace ft {
namespace keys {

namespace {
// The single active hook instance (the LL hook procedure has no user pointer).
std::atomic<MediaKeyHook*> g_active{nullptr};
constexpr UINT kMsgKey = WM_APP + 0x31;       // wParam = FT_MediaKey, lParam = isRepeat
constexpr UINT kMsgReinstall = WM_APP + 0x32;
const wchar_t kWindowClass[] = L"FineTune.Engine.MediaKeyHookWindow";

HMODULE thisModule() {
    HMODULE module = nullptr;
    GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                       reinterpret_cast<LPCWSTR>(&thisModule), &module);
    return module;
}
}  // namespace

MediaKeyHook::~MediaKeyHook() { disable(); }

int32_t MediaKeyHook::mapVirtualKey(DWORD vk) {
    switch (vk) {
        case VK_VOLUME_UP: return FT_KEY_VOLUME_UP;
        case VK_VOLUME_DOWN: return FT_KEY_VOLUME_DOWN;
        case VK_VOLUME_MUTE: return FT_KEY_VOLUME_MUTE;
        default: return -1;
    }
}

LRESULT CALLBACK MediaKeyHook::hookProc(int code, WPARAM wParam, LPARAM lParam) {
    MediaKeyHook* self = g_active.load(std::memory_order_acquire);
    if (code == HC_ACTION && self != nullptr && lParam != 0) {
        const auto* kb = reinterpret_cast<const KBDLLHOOKSTRUCT*>(lParam);
        const int32_t key = mapVirtualKey(kb->vkCode);
        if (key >= 0) {
            const bool down = wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN;
            if (down) {
                const bool repeat = self->keyDown_[key];
                self->keyDown_[key] = true;
                PostMessageW(self->hwnd_.load(std::memory_order_acquire), kMsgKey, static_cast<WPARAM>(key), repeat ? 1 : 0);
            } else {
                self->keyDown_[key] = false;
            }
            return 1;  // swallow: the native volume OSD must not fire
        }
    }
    return CallNextHookEx(nullptr, code, wParam, lParam);
}

LRESULT CALLBACK MediaKeyHook::windowProc(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam) {
    MediaKeyHook* self = reinterpret_cast<MediaKeyHook*>(GetWindowLongPtrW(hwnd, GWLP_USERDATA));
    switch (msg) {
        case WM_NCCREATE: {
            const auto* cs = reinterpret_cast<const CREATESTRUCTW*>(lParam);
            SetWindowLongPtrW(hwnd, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(cs->lpCreateParams));
            break;
        }
        case kMsgKey:
            if (self != nullptr) {
                KeySink sink;
                {
                    std::lock_guard<std::mutex> lock(self->mutex_);
                    sink = self->sink_;
                }
                if (sink) sink(static_cast<int32_t>(wParam), lParam != 0);
            }
            return 0;
        case kMsgReinstall:
            if (self != nullptr) {
                self->removeHook();
                self->installHook();
                FT_LOGI(L"media key hook reinstalled");
            }
            return 0;
        case WM_POWERBROADCAST:
            if (wParam == PBT_APMRESUMEAUTOMATIC && self != nullptr) PostMessageW(hwnd, kMsgReinstall, 0, 0);
            return TRUE;
        case WM_WTSSESSION_CHANGE:
            if ((wParam == WTS_SESSION_UNLOCK || wParam == WTS_CONSOLE_CONNECT || wParam == WTS_REMOTE_CONNECT) &&
                self != nullptr) {
                PostMessageW(hwnd, kMsgReinstall, 0, 0);
            }
            return 0;
        case WM_CLOSE:
            DestroyWindow(hwnd);
            return 0;
        case WM_DESTROY:
            WTSUnRegisterSessionNotification(hwnd);
            PostQuitMessage(0);
            return 0;
        default: break;
    }
    return DefWindowProcW(hwnd, msg, wParam, lParam);
}

bool MediaKeyHook::installHook() {
    if (hook_ != nullptr) return true;
    for (auto& d : keyDown_) d = false;
    hook_ = SetWindowsHookExW(WH_KEYBOARD_LL, &MediaKeyHook::hookProc, thisModule(), 0);
    hookInstalled_.store(hook_ != nullptr, std::memory_order_release);
    if (hook_ == nullptr) {
        FT_LOGE(L"SetWindowsHookEx(WH_KEYBOARD_LL) failed: %lu", static_cast<unsigned long>(GetLastError()));
    }
    return hook_ != nullptr;
}

void MediaKeyHook::removeHook() {
    if (hook_ != nullptr) UnhookWindowsHookEx(hook_);
    hook_ = nullptr;
    hookInstalled_.store(false, std::memory_order_release);
}

bool MediaKeyHook::enable(KeySink sink) {
    {
        std::lock_guard<std::mutex> lock(mutex_);
        sink_ = std::move(sink);
        if (thread_.joinable()) return hookInstalled_.load(std::memory_order_acquire);
    }
    MediaKeyHook* expected = nullptr;
    if (!g_active.compare_exchange_strong(expected, this) && expected != this) {
        FT_LOGE(L"another media key hook instance is active");
        return false;
    }

    std::mutex readyMutex;
    std::condition_variable readyCv;
    bool ready = false;
    thread_ = std::thread([this, &readyMutex, &readyCv, &ready]() {
        setCurrentThreadName(L"FineTune.Engine.MediaKeys");
        // LL hook callbacks are delivered through this thread's message loop; keep it ahead of
        // ordinary work so the hook never approaches LowLevelHooksTimeout.
        SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_HIGHEST);
        threadId_ = GetCurrentThreadId();
        HINSTANCE instance = thisModule();
        WNDCLASSEXW wc = {};
        wc.cbSize = sizeof(wc);
        wc.lpfnWndProc = &MediaKeyHook::windowProc;
        wc.hInstance = instance;
        wc.lpszClassName = kWindowClass;
        RegisterClassExW(&wc);  // ERROR_CLASS_ALREADY_EXISTS on re-enable is fine
        // A hidden top-level (not message-only) window: message-only windows do not receive
        // WM_POWERBROADCAST.
        HWND window = CreateWindowExW(WS_EX_TOOLWINDOW, kWindowClass, L"FineTune media keys", WS_POPUP, 0, 0, 0, 0,
                                      nullptr, nullptr, instance, this);
        hwnd_.store(window, std::memory_order_release);
        if (window != nullptr) {
            WTSRegisterSessionNotification(window, NOTIFY_FOR_THIS_SESSION);
            installHook();
        } else {
            FT_LOGE(L"media key hook window creation failed: %lu", static_cast<unsigned long>(GetLastError()));
        }
        {
            std::lock_guard<std::mutex> lock(readyMutex);
            ready = true;
        }
        readyCv.notify_all();
        if (window == nullptr) return;

        MSG msg;
        while (GetMessageW(&msg, nullptr, 0, 0) > 0) {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
        removeHook();
        hwnd_.store(nullptr, std::memory_order_release);
    });
    {
        std::unique_lock<std::mutex> lock(readyMutex);
        readyCv.wait(lock, [&ready]() { return ready; });
    }
    if (hwnd_.load(std::memory_order_acquire) == nullptr) {
        thread_.join();
        g_active.store(nullptr, std::memory_order_release);
        return false;
    }
    return hookInstalled_.load(std::memory_order_acquire);
}

void MediaKeyHook::disable() {
    if (!thread_.joinable()) return;
    HWND hwnd = hwnd_.load(std::memory_order_acquire);
    if (hwnd != nullptr) {
        PostMessageW(hwnd, WM_CLOSE, 0, 0);
    } else if (threadId_ != 0) {
        PostThreadMessageW(threadId_, WM_QUIT, 0, 0);
    }
    thread_.join();
    threadId_ = 0;
    MediaKeyHook* expected = this;
    g_active.compare_exchange_strong(expected, nullptr);
    std::lock_guard<std::mutex> lock(mutex_);
    sink_ = nullptr;
}

}  // namespace keys
}  // namespace ft
