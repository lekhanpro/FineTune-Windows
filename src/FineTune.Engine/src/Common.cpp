// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "Common.h"

#include <chrono>
#include <cwctype>
#include <vector>

namespace ft {

std::wstring toLower(std::wstring s) {
    for (auto& c : s) c = static_cast<wchar_t>(std::towlower(c));
    return s;
}

bool equalsNoCase(const std::wstring& a, const std::wstring& b) {
    if (a.size() != b.size()) return false;
    return CompareStringOrdinal(a.c_str(), static_cast<int>(a.size()), b.c_str(), static_cast<int>(b.size()), TRUE) ==
           CSTR_EQUAL;
}

bool containsNoCase(const std::wstring& haystack, const std::wstring& needle) {
    if (needle.empty()) return true;
    if (needle.size() > haystack.size()) return false;
    return toLower(haystack).find(toLower(needle)) != std::wstring::npos;
}

bool startsWithNoCase(const std::wstring& s, const std::wstring& prefix) {
    if (prefix.size() > s.size()) return false;
    return equalsNoCase(s.substr(0, prefix.size()), prefix);
}

std::wstring fileNameOf(const std::wstring& path) {
    const size_t pos = path.find_last_of(L"\\/");
    return pos == std::wstring::npos ? path : path.substr(pos + 1);
}

std::wstring takeCoTaskString(LPWSTR s) {
    if (s == nullptr) return std::wstring();
    std::wstring result(s);
    CoTaskMemFree(s);
    return result;
}

std::string toUtf8(const std::wstring& w) {
    if (w.empty()) return std::string();
    const int n = WideCharToMultiByte(CP_UTF8, 0, w.data(), static_cast<int>(w.size()), nullptr, 0, nullptr, nullptr);
    if (n <= 0) return std::string();
    std::string out(static_cast<size_t>(n), '\0');
    WideCharToMultiByte(CP_UTF8, 0, w.data(), static_cast<int>(w.size()), &out[0], n, nullptr, nullptr);
    return out;
}

std::wstring fromUtf8(const std::string& s) {
    if (s.empty()) return std::wstring();
    const int n = MultiByteToWideChar(CP_UTF8, 0, s.data(), static_cast<int>(s.size()), nullptr, 0);
    if (n <= 0) return std::wstring();
    std::wstring out(static_cast<size_t>(n), L'\0');
    MultiByteToWideChar(CP_UTF8, 0, s.data(), static_cast<int>(s.size()), &out[0], n);
    return out;
}

std::wstring guidToString(const GUID& g) {
    wchar_t buf[64] = {};
    swprintf(buf, 64, L"{%08lx-%04hx-%04hx-%02x%02x-%02x%02x%02x%02x%02x%02x}", static_cast<unsigned long>(g.Data1),
               static_cast<unsigned short>(g.Data2), static_cast<unsigned short>(g.Data3), g.Data4[0], g.Data4[1],
               g.Data4[2], g.Data4[3], g.Data4[4], g.Data4[5], g.Data4[6], g.Data4[7]);
    return buf;
}

std::wstring readStringProperty(IPropertyStore* store, const PROPERTYKEY& key) {
    if (store == nullptr) return std::wstring();
    PropVariant v;
    std::wstring result;
    if (SUCCEEDED(store->GetValue(key, &v)) && v.get().vt == VT_LPWSTR && v.get().pwszVal != nullptr) {
        result = v.get().pwszVal;
    }
    return result;
}

bool readUInt32Property(IPropertyStore* store, const PROPERTYKEY& key, uint32_t* value) {
    if (store == nullptr || value == nullptr) return false;
    PropVariant v;
    if (FAILED(store->GetValue(key, &v))) return false;
    switch (v.get().vt) {
        case VT_UI4: *value = v.get().ulVal; return true;
        case VT_I4: *value = static_cast<uint32_t>(v.get().lVal); return true;
        case VT_UINT: *value = v.get().uintVal; return true;
        case VT_INT: *value = static_cast<uint32_t>(v.get().intVal); return true;
        default: return false;
    }
}

uint32_t windowsBuildNumber() {
    static const uint32_t build = []() -> uint32_t {
        typedef LONG(WINAPI * RtlGetVersionFn)(OSVERSIONINFOW*);
        HMODULE ntdll = GetModuleHandleW(L"ntdll.dll");
        if (ntdll == nullptr) return 0;
        auto fn = reinterpret_cast<RtlGetVersionFn>(reinterpret_cast<void*>(GetProcAddress(ntdll, "RtlGetVersion")));
        if (fn == nullptr) return 0;
        OSVERSIONINFOW info = {};
        info.dwOSVersionInfoSize = sizeof(info);
        if (fn(&info) != 0) return 0;
        return static_cast<uint32_t>(info.dwBuildNumber);
    }();
    return build;
}

std::wstring processImagePath(DWORD pid) {
    if (pid == 0) return std::wstring();
    UniqueHandle h(OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid));
    if (!h) return std::wstring();
    std::vector<wchar_t> buf(1024);
    for (int attempt = 0; attempt < 3; ++attempt) {
        DWORD size = static_cast<DWORD>(buf.size());
        if (QueryFullProcessImageNameW(h.get(), 0, buf.data(), &size)) return std::wstring(buf.data(), size);
        if (GetLastError() != ERROR_INSUFFICIENT_BUFFER) break;
        buf.resize(buf.size() * 4);
    }
    return std::wstring();
}

uint64_t processCreationTime(DWORD pid) {
    if (pid == 0) return 0;
    UniqueHandle h(OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid));
    if (!h) return 0;
    FILETIME created = {}, exited = {}, kernel = {}, user = {};
    if (!GetProcessTimes(h.get(), &created, &exited, &kernel, &user)) return 0;
    return (static_cast<uint64_t>(created.dwHighDateTime) << 32) | created.dwLowDateTime;
}

bool isProcessAlive(DWORD pid) {
    if (pid == 0) return false;
    UniqueHandle h(OpenProcess(SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid));
    if (!h) return GetLastError() == ERROR_ACCESS_DENIED;  // exists but protected
    return WaitForSingleObject(h.get(), 0) == WAIT_TIMEOUT;
}

std::wstring processAumid(DWORD pid) {
    typedef LONG(WINAPI * GetAumidFn)(HANDLE, UINT32*, PWSTR);
    static const GetAumidFn fn = []() -> GetAumidFn {
        HMODULE k32 = GetModuleHandleW(L"kernel32.dll");
        if (k32 == nullptr) return nullptr;
        return reinterpret_cast<GetAumidFn>(
            reinterpret_cast<void*>(GetProcAddress(k32, "GetApplicationUserModelId")));
    }();
    if (fn == nullptr || pid == 0) return std::wstring();
    UniqueHandle h(OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid));
    if (!h) return std::wstring();
    UINT32 length = 0;
    LONG rc = fn(h.get(), &length, nullptr);
    if (rc != ERROR_INSUFFICIENT_BUFFER || length == 0 || length > 1024) return std::wstring();
    std::wstring aumid(length, L'\0');
    rc = fn(h.get(), &length, &aumid[0]);
    if (rc != ERROR_SUCCESS) return std::wstring();
    while (!aumid.empty() && aumid.back() == L'\0') aumid.pop_back();
    return aumid;
}

uint64_t steadyMs() {
    using namespace std::chrono;
    return static_cast<uint64_t>(duration_cast<milliseconds>(steady_clock::now().time_since_epoch()).count());
}

FT_RESULT hrToFt(HRESULT hr) {
    if (SUCCEEDED(hr)) return FT_OK;
    switch (hr) {
        case E_INVALIDARG:
        case E_POINTER: return FT_E_INVALIDARG;
        case E_NOTIMPL:
        case E_NOINTERFACE:
        case REGDB_E_CLASSNOTREG:
        case AUDCLNT_E_UNSUPPORTED_FORMAT: return FT_E_UNSUPPORTED;
        case AUDCLNT_E_DEVICE_IN_USE:
        case AUDCLNT_E_EXCLUSIVE_MODE_NOT_ALLOWED: return FT_E_DEVICE_IN_USE;
        case static_cast<HRESULT>(0x80070490L):  // HRESULT_FROM_WIN32(ERROR_NOT_FOUND)
        case static_cast<HRESULT>(0x80070002L):  // HRESULT_FROM_WIN32(ERROR_FILE_NOT_FOUND)
        case AUDCLNT_E_DEVICE_INVALIDATED: return FT_E_NOT_FOUND;
        default: return static_cast<FT_RESULT>(hr);
    }
}

}  // namespace ft
