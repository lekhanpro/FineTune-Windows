// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. Lock-free hand-over of a pointer to RT threads (portable).
//
// The control thread publishes / clears a pointer; RT threads use it inside use(). clear()
// returns only once no RT thread can still be touching the old object, so the caller may
// free it right after. Correctness relies on sequentially consistent ordering (Dekker):
//   RT:      users++ ; p = ptr        control: ptr = null ; wait users == 0
// at least one side observes the other's store, so either the RT thread sees null or the
// control thread sees users > 0 and waits for the (short, bounded) RT section to end.
// use() is wait-free; clear() spins only for the duration of one RT section.
#pragma once
#include <atomic>

namespace ft {
namespace jam {

template <typename T>
class RtPointerSlot {
public:
    RtPointerSlot() : ptr_(nullptr), users_(0) {}
    RtPointerSlot(const RtPointerSlot&) = delete;
    RtPointerSlot& operator=(const RtPointerSlot&) = delete;

    /// Control thread.
    void publish(T* p) { ptr_.store(p, std::memory_order_seq_cst); }
    /// Control thread: unpublishes and waits until no RT section can still see the object.
    void clear() {
        ptr_.store(nullptr, std::memory_order_seq_cst);
        while (users_.load(std::memory_order_seq_cst) != 0) {
        }
    }
    bool empty() const { return ptr_.load(std::memory_order_relaxed) == nullptr; }

    /// RT: runs fn(T&) when an object is published. Returns whether it ran.
    template <typename F>
    bool use(F&& fn) {
        users_.fetch_add(1, std::memory_order_seq_cst);
        T* p = ptr_.load(std::memory_order_seq_cst);
        if (p != nullptr) fn(*p);
        users_.fetch_sub(1, std::memory_order_seq_cst);
        return p != nullptr;
    }

private:
    std::atomic<T*> ptr_;
    std::atomic<int> users_;
};

}  // namespace jam
}  // namespace ft
