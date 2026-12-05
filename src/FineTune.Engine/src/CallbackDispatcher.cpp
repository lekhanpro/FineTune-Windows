// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "CallbackDispatcher.h"

#include "Platform.h"
#include "ThreadName.h"

namespace ft {

CallbackDispatcher::~CallbackDispatcher() { stop(false); }

void CallbackDispatcher::start() {
    std::lock_guard<std::mutex> lock(mutex_);
    if (running_) return;
    stopping_ = false;
    drain_ = true;
    running_ = true;
    thread_ = std::thread([this]() { run(); });
    threadId_ = thread_.get_id();
}

void CallbackDispatcher::stop(bool drain) {
    {
        std::lock_guard<std::mutex> lock(mutex_);
        if (!running_) return;
        stopping_ = true;
        drain_ = drain;
    }
    cv_.notify_all();
    if (std::this_thread::get_id() == thread_.get_id()) {
        thread_.detach();
    } else if (thread_.joinable()) {
        thread_.join();
    }
    std::lock_guard<std::mutex> lock(mutex_);
    queue_.clear();
    running_ = false;
}

bool CallbackDispatcher::post(Callback cb) {
    {
        std::lock_guard<std::mutex> lock(mutex_);
        if (!running_ || stopping_) return false;
        if (queue_.size() >= kMaxQueued) {
            queue_.pop_front();
            ++dropped_;
        }
        queue_.push_back(std::move(cb));
    }
    cv_.notify_one();
    return true;
}

bool CallbackDispatcher::isDispatcherThread() const {
    std::lock_guard<std::mutex> lock(mutex_);
    return running_ && std::this_thread::get_id() == threadId_;
}

uint64_t CallbackDispatcher::droppedCount() const {
    std::lock_guard<std::mutex> lock(mutex_);
    return dropped_;
}

void CallbackDispatcher::run() {
    setCurrentThreadName(L"FineTune.Engine.Callbacks");
    std::unique_lock<std::mutex> lock(mutex_);
    for (;;) {
        cv_.wait(lock, [this]() { return stopping_ || !queue_.empty(); });
        if (stopping_ && (!drain_ || queue_.empty())) break;
        Callback cb = std::move(queue_.front());
        queue_.pop_front();
        lock.unlock();
        try {
            if (cb) cb();
        } catch (...) {
            // A throwing app callback must never take the engine down.
        }
        lock.lock();
    }
}

}  // namespace ft
