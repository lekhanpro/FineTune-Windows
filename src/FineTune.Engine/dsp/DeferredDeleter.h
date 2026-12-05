// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Port of ronitsingh10/FineTune.
//
// RT-safe settings publication:
//   * The control (UI/worker) thread builds an immutable settings object on the heap and
//     publishes it with an atomic pointer exchange (AtomicSettings<T>::publish).
//   * The real-time thread reads the pointer once per buffer (acquire) and never frees it.
//   * The replaced object is handed to DeferredDeleter, which frees it only after a grace
//     period of 500 ms has elapsed (far longer than any audio buffer), on a NON-RT thread
//     (inside retire()/collect(), which are only ever called from control threads).
// No std::mutex / std::thread is used (MinGW win32 thread model lacks them); the pending
// list is protected by a tiny spin lock that is never touched by RT threads.
#pragma once
#include <atomic>
#include <chrono>
#include <cstddef>
#include <cstdint>
#include <vector>

namespace ft {
namespace dsp {

class DeferredDeleter {
public:
    static constexpr int64_t kGracePeriodMs = 500;

    typedef void (*DeleteFn)(void*);

    DeferredDeleter() { pending_.reserve(64); }
    ~DeferredDeleter() { collectAll(); }

    DeferredDeleter(const DeferredDeleter&) = delete;
    DeferredDeleter& operator=(const DeferredDeleter&) = delete;

    /// Process-wide instance used by AtomicSettings.
    static DeferredDeleter& shared() {
        static DeferredDeleter instance;
        return instance;
    }

    static int64_t nowMs() {
        using namespace std::chrono;
        return duration_cast<milliseconds>(steady_clock::now().time_since_epoch()).count();
    }

    /// Schedule `p` for deletion after the grace period. NON-RT only.
    template <typename T>
    void retire(T* p) { retireAt(p, nowMs()); }

    /// Same as retire() with an explicit timestamp (deterministic tests).
    template <typename T>
    void retireAt(T* p, int64_t timestampMs) {
        if (p == nullptr) return;
        Entry e;
        e.ptr = static_cast<void*>(p);
        e.fn = &deleteAs<T>;
        e.retiredAtMs = timestampMs;
        lock();
        pending_.push_back(e);
        unlock();
        collectAt(timestampMs);
    }

    /// Free every entry whose grace period has elapsed. NON-RT only.
    void collect() { collectAt(nowMs()); }

    void collectAt(int64_t nowMsValue) {
        // Move expired entries out under the lock, delete outside of it.
        Entry expired[32];
        for (;;) {
            int n = 0;
            lock();
            for (size_t i = 0; i < pending_.size() && n < 32;) {
                if (nowMsValue - pending_[i].retiredAtMs >= kGracePeriodMs) {
                    expired[n++] = pending_[i];
                    pending_[i] = pending_.back();
                    pending_.pop_back();
                } else {
                    ++i;
                }
            }
            unlock();
            for (int i = 0; i < n; ++i) expired[i].fn(expired[i].ptr);
            if (n < 32) break;
        }
    }

    /// Free everything immediately. Only valid when no RT thread can hold a pointer
    /// (all streams stopped, e.g. at shutdown).
    void collectAll() {
        std::vector<Entry> all;
        lock();
        all.swap(pending_);
        unlock();
        for (size_t i = 0; i < all.size(); ++i) all[i].fn(all[i].ptr);
    }

    size_t pendingCount() const {
        lock();
        const size_t n = pending_.size();
        unlock();
        return n;
    }

private:
    struct Entry {
        void* ptr;
        DeleteFn fn;
        int64_t retiredAtMs;
    };

    template <typename T>
    static void deleteAs(void* p) { delete static_cast<T*>(p); }

    void lock() const {
        while (lock_.test_and_set(std::memory_order_acquire)) {
        }
    }
    void unlock() const { lock_.clear(std::memory_order_release); }

    mutable std::atomic_flag lock_ = ATOMIC_FLAG_INIT;
    std::vector<Entry> pending_;
};

/// Atomically published, immutable settings snapshot of type T.
/// publish()/clear() are control-thread only; acquire() is RT-safe (wait-free load).
template <typename T>
class AtomicSettings {
public:
    AtomicSettings() : ptr_(nullptr), deleter_(&DeferredDeleter::shared()) {}
    explicit AtomicSettings(DeferredDeleter& deleter) : ptr_(nullptr), deleter_(&deleter) {}
    ~AtomicSettings() { delete ptr_.exchange(nullptr, std::memory_order_acq_rel); }

    AtomicSettings(const AtomicSettings&) = delete;
    AtomicSettings& operator=(const AtomicSettings&) = delete;

    /// Takes ownership of `fresh` (may be nullptr). Old snapshot is deleted after 500 ms.
    void publish(T* fresh) {
        T* old = ptr_.exchange(fresh, std::memory_order_acq_rel);
        if (old != nullptr) deleter_->retire(old);
    }

    void publishCopy(const T& value) { publish(new T(value)); }

    /// RT-safe read. The returned pointer stays valid for at least 500 ms.
    const T* acquire() const { return ptr_.load(std::memory_order_acquire); }

private:
    std::atomic<T*> ptr_;
    DeferredDeleter* deleter_;
};

}  // namespace dsp
}  // namespace ft
