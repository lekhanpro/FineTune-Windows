// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// Dedicated thread that invokes the app's FT_* callbacks. Producers (engine worker,
// media-key hook thread, logging) enqueue closures that own copies of all event data, so
// callbacks never run on RT audio threads, COM notification threads or the hook thread,
// and a slow app callback can never stall the engine. The queue is bounded; on overflow
// the oldest entries are dropped (and counted).
#pragma once
#include <condition_variable>
#include <cstddef>
#include <cstdint>
#include <deque>
#include <functional>
#include <mutex>
#include <thread>

namespace ft {

class CallbackDispatcher {
public:
    using Callback = std::function<void()>;
    static constexpr size_t kMaxQueued = 8192;

    CallbackDispatcher() = default;
    ~CallbackDispatcher();
    CallbackDispatcher(const CallbackDispatcher&) = delete;
    CallbackDispatcher& operator=(const CallbackDispatcher&) = delete;

    void start();
    /// Delivers what is already queued (when `drain`), then joins.
    void stop(bool drain);
    bool post(Callback cb);
    bool isDispatcherThread() const;
    uint64_t droppedCount() const;

private:
    void run();

    mutable std::mutex mutex_;
    std::condition_variable cv_;
    std::deque<Callback> queue_;
    std::thread thread_;
    std::thread::id threadId_;
    bool running_ = false;
    bool stopping_ = false;
    bool drain_ = true;
    uint64_t dropped_ = 0;
};

}  // namespace ft
