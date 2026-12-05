// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// Names the calling thread for debuggers / ETW (SetThreadDescription, Windows 10 1607+,
// resolved dynamically so older loaders and mingw import libraries are not required).
#pragma once
#include "Platform.h"

namespace ft {

inline void setCurrentThreadName(const wchar_t* name) {
    if (name == nullptr) return;
    typedef HRESULT(WINAPI * SetThreadDescriptionFn)(HANDLE, PCWSTR);
    static const SetThreadDescriptionFn fn = []() -> SetThreadDescriptionFn {
        HMODULE k32 = GetModuleHandleW(L"kernel32.dll");
        if (k32 == nullptr) return nullptr;
        return reinterpret_cast<SetThreadDescriptionFn>(
            reinterpret_cast<void*>(GetProcAddress(k32, "SetThreadDescription")));
    }();
    if (fn != nullptr) fn(GetCurrentThread(), name);
}

}  // namespace ft
