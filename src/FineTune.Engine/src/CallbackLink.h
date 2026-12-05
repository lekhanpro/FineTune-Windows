// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// Weak link from a COM callback object (which the audio service may keep alive and call
// after we unregister) back to its C++ owner. The owner detaches in its destructor; a
// callback that fires afterwards becomes a no-op. Work done under the link must be
// short (callbacks only post to the engine worker).
#pragma once
#include <memory>
#include <mutex>

namespace ft {

template <typename Owner>
class CallbackLink {
public:
    explicit CallbackLink(Owner* owner) : owner_(owner) {}

    static std::shared_ptr<CallbackLink> create(Owner* owner) { return std::make_shared<CallbackLink>(owner); }

    void detach() {
        std::lock_guard<std::mutex> lock(mutex_);
        owner_ = nullptr;
    }

    template <typename F>
    void with(F&& fn) {
        std::lock_guard<std::mutex> lock(mutex_);
        if (owner_ != nullptr) fn(*owner_);
    }

private:
    std::mutex mutex_;
    Owner* owner_;
};

}  // namespace ft
