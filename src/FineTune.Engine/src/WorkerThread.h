// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// Engine control thread: a COM MTA thread that owns every control-plane COM object
// (device enumerator, session managers, policy config, taps' control side). All C-ABI
// calls are marshalled onto it (invoke), COM notification callbacks post work to it
// (post), and timers run on it (postDelayed). Tasks run strictly in order.
#pragma once
#include <condition_variable>
#include <cstdint>
#include <deque>
#include <functional>
#include <future>
#include <mutex>
#include <stdexcept>
#include <thread>
#include <type_traits>
#include <vector>

namespace ft {

class WorkerThread {
public:
    using Task = std::function<void()>;

    WorkerThread() = default;
    ~WorkerThread();
    WorkerThread(const WorkerThread&) = delete;
    WorkerThread& operator=(const WorkerThread&) = delete;

    /// Starts the thread and waits until COM is initialized. False if COM init failed.
    bool start(const wchar_t* threadName);
    /// Runs every already-queued immediate task, drops pending timers, joins.
    void stop();
    bool running() const;
    bool isCurrentThread() const;

    /// Fire-and-forget. Returns false when the worker is not running.
    bool post(Task task);
    /// Runs `task` after `delayMs` (unless the worker stops first). Returns a timer id.
    uint64_t postDelayed(uint32_t delayMs, Task task);
    /// Cancels a pending timer (no-op if already fired).
    void cancel(uint64_t timerId);

    /// Runs `fn` on the worker and waits for its result. Exceptions propagate to the
    /// caller. Runs inline when already on the worker thread.
    template <typename F>
    auto invoke(F&& fn) -> decltype(fn()) {
        using R = decltype(fn());
        if (isCurrentThread()) return fn();
        auto task = std::make_shared<std::packaged_task<R()>>(std::forward<F>(fn));
        std::future<R> result = task->get_future();
        if (!post([task]() { (*task)(); })) {
            throw std::runtime_error("engine worker is not running");
        }
        return result.get();
    }

private:
    struct Timer {
        uint64_t id;
        uint64_t dueMs;
        Task task;
    };

    void run(const wchar_t* threadName);

    mutable std::mutex mutex_;
    std::condition_variable cv_;
    std::deque<Task> queue_;
    std::vector<Timer> timers_;
    std::thread thread_;
    std::thread::id threadId_;
    uint64_t nextTimerId_ = 1;
    bool running_ = false;
    bool stopping_ = false;
    bool comOk_ = false;
};

}  // namespace ft
