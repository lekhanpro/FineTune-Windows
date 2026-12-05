// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "Log.h"

#include <atomic>
#include <cstdarg>
#include <cwchar>
#include <memory>
#include <mutex>

#include "Platform.h"

namespace ft {
namespace log {

namespace {
std::mutex& sinkMutex() {
    static std::mutex m;
    return m;
}
std::shared_ptr<Sink>& sinkSlot() {
    static std::shared_ptr<Sink> s;
    return s;
}
std::atomic<int> g_minimumLevel{Debug};
}  // namespace

void setSink(Sink sink) {
    std::lock_guard<std::mutex> lock(sinkMutex());
    sinkSlot() = sink ? std::make_shared<Sink>(std::move(sink)) : nullptr;
}

void setMinimumLevel(int level) { g_minimumLevel.store(level, std::memory_order_relaxed); }

void write(int level, const wchar_t* format, ...) {
    if (format == nullptr || level < g_minimumLevel.load(std::memory_order_relaxed)) return;
    wchar_t buffer[1024];
    va_list args;
    va_start(args, format);
    const int n = vswprintf(buffer, sizeof(buffer) / sizeof(buffer[0]), format, args);
    va_end(args);
    if (n < 0) buffer[(sizeof(buffer) / sizeof(buffer[0])) - 1] = L'\0';

    std::wstring line = L"[FineTune.Engine] ";
    line += buffer;
    line += L"\n";
    OutputDebugStringW(line.c_str());

    std::shared_ptr<Sink> sink;
    {
        std::lock_guard<std::mutex> lock(sinkMutex());
        sink = sinkSlot();
    }
    if (sink && *sink) (*sink)(level, std::wstring(buffer));
}

}  // namespace log
}  // namespace ft
