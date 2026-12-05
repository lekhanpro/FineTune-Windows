// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "WorkerThread.h"

#include <algorithm>
#include <stdexcept>

#include "Common.h"
#include "Log.h"
#include "ThreadName.h"

namespace ft {

WorkerThread::~WorkerThread() { stop(); }

bool WorkerThread::start(const wchar_t* threadName) {
    std::unique_lock<std::mutex> lock(mutex_);
    if (running_) return true;
    stopping_ = false;
    comOk_ = false;
    bool ready = false;
    thread_ = std::thread([this, threadName, &ready]() {
        ComApartment com;
        setCurrentThreadName(threadName);
        {
            std::lock_guard<std::mutex> l(mutex_);
            comOk_ = com.ok();
            threadId_ = std::this_thread::get_id();
            ready = true;
        }
        cv_.notify_all();
        if (com.ok()) run(threadName);
    });
    cv_.wait(lock, [&ready]() { return ready; });
    if (!comOk_) {
        lock.unlock();
        thread_.join();
        return false;
    }
    running_ = true;
    return true;
}

void WorkerThread::stop() {
    {
        std::lock_guard<std::mutex> lock(mutex_);
        if (!thread_.joinable()) return;
        stopping_ = true;
        timers_.clear();
    }
    cv_.notify_all();
    if (std::this_thread::get_id() == thread_.get_id()) {
        // Stopping from inside a task: the loop exits after this task; detach to avoid self-join.
        thread_.detach();
    } else {
        thread_.join();
    }
    std::lock_guard<std::mutex> lock(mutex_);
    running_ = false;
    queue_.clear();
}

bool WorkerThread::running() const {
    std::lock_guard<std::mutex> lock(mutex_);
    return running_ && !stopping_;
}

bool WorkerThread::isCurrentThread() const {
    std::lock_guard<std::mutex> lock(mutex_);
    return running_ && std::this_thread::get_id() == threadId_;
}

bool WorkerThread::post(Task task) {
    {
        std::lock_guard<std::mutex> lock(mutex_);
        if (!running_ || stopping_) return false;
        queue_.push_back(std::move(task));
    }
    cv_.notify_one();
    return true;
}

uint64_t WorkerThread::postDelayed(uint32_t delayMs, Task task) {
    uint64_t id = 0;
    {
        std::lock_guard<std::mutex> lock(mutex_);
        if (!running_ || stopping_) return 0;
        id = nextTimerId_++;
        timers_.push_back(Timer{id, steadyMs() + delayMs, std::move(task)});
    }
    cv_.notify_one();
    return id;
}

void WorkerThread::cancel(uint64_t timerId) {
    if (timerId == 0) return;
    std::lock_guard<std::mutex> lock(mutex_);
    timers_.erase(std::remove_if(timers_.begin(), timers_.end(), [timerId](const Timer& t) { return t.id == timerId; }),
                  timers_.end());
}

void WorkerThread::run(const wchar_t* threadName) {
    (void)threadName;
    std::unique_lock<std::mutex> lock(mutex_);
    for (;;) {
        // Promote due timers into the immediate queue (in due order).
        const uint64_t now = steadyMs();
        std::sort(timers_.begin(), timers_.end(), [](const Timer& a, const Timer& b) { return a.dueMs < b.dueMs; });
        while (!timers_.empty() && timers_.front().dueMs <= now) {
            queue_.push_back(std::move(timers_.front().task));
            timers_.erase(timers_.begin());
        }

        if (!queue_.empty()) {
            Task task = std::move(queue_.front());
            queue_.pop_front();
            lock.unlock();
            try {
                task();
            } catch (const std::exception& e) {
                FT_LOGE(L"worker task threw: %hs", e.what());
            } catch (...) {
                FT_LOGE(L"worker task threw an unknown exception");
            }
            lock.lock();
            continue;
        }
        if (stopping_) break;
        if (timers_.empty()) {
            cv_.wait(lock);
        } else {
            const uint64_t wait = timers_.front().dueMs > now ? timers_.front().dueMs - now : 0;
            cv_.wait_for(lock, std::chrono::milliseconds(wait));
        }
    }
}

}  // namespace ft
