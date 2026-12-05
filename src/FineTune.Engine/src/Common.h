// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// Small RAII and string helpers shared by every engine subsystem.
#pragma once
#include <cstdint>
#include <string>
#include <utility>

#include "../include/FineTuneEngine.h"
#include "Platform.h"

namespace ft {

/// Minimal intrusive COM smart pointer (works identically with MSVC and mingw headers).
template <typename T>
class ComPtr {
public:
    ComPtr() noexcept = default;
    ComPtr(std::nullptr_t) noexcept {}
    explicit ComPtr(T* p, bool addRef = true) noexcept : p_(p) {
        if (p_ != nullptr && addRef) p_->AddRef();
    }
    ComPtr(const ComPtr& o) noexcept : p_(o.p_) {
        if (p_ != nullptr) p_->AddRef();
    }
    ComPtr(ComPtr&& o) noexcept : p_(o.p_) { o.p_ = nullptr; }
    ~ComPtr() { reset(); }

    ComPtr& operator=(const ComPtr& o) noexcept {
        if (this != &o) {
            T* old = p_;
            p_ = o.p_;
            if (p_ != nullptr) p_->AddRef();
            if (old != nullptr) old->Release();
        }
        return *this;
    }
    ComPtr& operator=(ComPtr&& o) noexcept {
        if (this != &o) {
            reset();
            p_ = o.p_;
            o.p_ = nullptr;
        }
        return *this;
    }
    ComPtr& operator=(std::nullptr_t) noexcept {
        reset();
        return *this;
    }

    void reset() noexcept {
        if (p_ != nullptr) {
            T* old = p_;
            p_ = nullptr;
            old->Release();
        }
    }
    /// Takes ownership of an already AddRef'ed pointer.
    void attach(T* p) noexcept {
        reset();
        p_ = p;
    }
    T* detach() noexcept {
        T* p = p_;
        p_ = nullptr;
        return p;
    }
    T** put() noexcept {
        reset();
        return &p_;
    }
    void** putVoid() noexcept { return reinterpret_cast<void**>(put()); }

    T* get() const noexcept { return p_; }
    T* operator->() const noexcept { return p_; }
    explicit operator bool() const noexcept { return p_ != nullptr; }

    /// QueryInterface into `out` using an explicit IID.
    template <typename U>
    HRESULT as(const GUID& iid, ComPtr<U>& out) const noexcept {
        if (p_ == nullptr) return E_POINTER;
        return p_->QueryInterface(iid, out.putVoid());
    }

private:
    T* p_ = nullptr;
};

/// Owns a kernel HANDLE (NULL and INVALID_HANDLE_VALUE both mean "empty").
class UniqueHandle {
public:
    UniqueHandle() noexcept = default;
    explicit UniqueHandle(HANDLE h) noexcept : h_(h) {}
    UniqueHandle(const UniqueHandle&) = delete;
    UniqueHandle& operator=(const UniqueHandle&) = delete;
    UniqueHandle(UniqueHandle&& o) noexcept : h_(o.h_) { o.h_ = nullptr; }
    UniqueHandle& operator=(UniqueHandle&& o) noexcept {
        if (this != &o) {
            reset();
            h_ = o.h_;
            o.h_ = nullptr;
        }
        return *this;
    }
    ~UniqueHandle() { reset(); }

    void reset(HANDLE h = nullptr) noexcept {
        if (valid()) CloseHandle(h_);
        h_ = h;
    }
    HANDLE get() const noexcept { return h_; }
    bool valid() const noexcept { return h_ != nullptr && h_ != INVALID_HANDLE_VALUE; }
    explicit operator bool() const noexcept { return valid(); }

private:
    HANDLE h_ = nullptr;
};

/// PROPVARIANT that is always cleared.
class PropVariant {
public:
    PropVariant() noexcept { PropVariantInit(&v_); }
    ~PropVariant() { PropVariantClear(&v_); }
    PropVariant(const PropVariant&) = delete;
    PropVariant& operator=(const PropVariant&) = delete;
    PROPVARIANT* operator&() noexcept { return &v_; }
    const PROPVARIANT& get() const noexcept { return v_; }
    void clear() noexcept { PropVariantClear(&v_); }

private:
    PROPVARIANT v_;
};

/// Calls CoInitializeEx(MTA) for the lifetime of the object.
class ComApartment {
public:
    ComApartment() noexcept : hr_(CoInitializeEx(nullptr, COINIT_MULTITHREADED)) {}
    ~ComApartment() {
        if (SUCCEEDED(hr_)) CoUninitialize();
    }
    ComApartment(const ComApartment&) = delete;
    ComApartment& operator=(const ComApartment&) = delete;
    bool ok() const noexcept { return SUCCEEDED(hr_) || hr_ == RPC_E_CHANGED_MODE; }

private:
    HRESULT hr_;
};

// ---- strings ----
std::wstring toLower(std::wstring s);
bool equalsNoCase(const std::wstring& a, const std::wstring& b);
bool containsNoCase(const std::wstring& haystack, const std::wstring& needle);
bool startsWithNoCase(const std::wstring& s, const std::wstring& prefix);
/// File-name component of a path ("C:\\a\\b.exe" -> "b.exe").
std::wstring fileNameOf(const std::wstring& path);
/// Copies a CoTaskMem string and frees it.
std::wstring takeCoTaskString(LPWSTR s);
std::string toUtf8(const std::wstring& w);
std::wstring fromUtf8(const std::string& s);
std::wstring guidToString(const GUID& g);

// ---- property store ----
std::wstring readStringProperty(IPropertyStore* store, const PROPERTYKEY& key);
bool readUInt32Property(IPropertyStore* store, const PROPERTYKEY& key, uint32_t* value);

// ---- system ----
/// Real OS build number (RtlGetVersion; not subject to manifest lies).
uint32_t windowsBuildNumber();
/// Full image path of a process ("" when inaccessible).
std::wstring processImagePath(DWORD pid);
/// Process creation time in FILETIME ticks (0 when inaccessible).
uint64_t processCreationTime(DWORD pid);
bool isProcessAlive(DWORD pid);
/// AppUserModelID of a packaged process ("" for unpackaged / inaccessible).
std::wstring processAumid(DWORD pid);
uint64_t steadyMs();

// ---- results ----
/// Maps an HRESULT to an FT_RESULT (well-known codes) or passes it through (negative).
FT_RESULT hrToFt(HRESULT hr);

}  // namespace ft
