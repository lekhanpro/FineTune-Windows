// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// Engine logging. Lines go to OutputDebugStringW and to an optional sink (the Engine
// forwards them to FT_LogCallback through its callback dispatcher). NEVER call from an
// RT audio thread (formats + allocates).
#pragma once
#include <functional>
#include <string>

namespace ft {
namespace log {

enum Level : int { Debug = 0, Info = 1, Warn = 2, Error = 3 };

using Sink = std::function<void(int level, const std::wstring& message)>;

void setSink(Sink sink);
void setMinimumLevel(int level);
void write(int level, const wchar_t* format, ...);

}  // namespace log
}  // namespace ft

#define FT_LOGD(...) ::ft::log::write(::ft::log::Debug, __VA_ARGS__)
#define FT_LOGI(...) ::ft::log::write(::ft::log::Info, __VA_ARGS__)
#define FT_LOGW(...) ::ft::log::write(::ft::log::Warn, __VA_ARGS__)
#define FT_LOGE(...) ::ft::log::write(::ft::log::Error, __VA_ARGS__)
