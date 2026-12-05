// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "ProcessTree.h"

#include <shobjidl.h>

#include <cwchar>

namespace ft {
namespace wasapi {

namespace {

// IShellItem {43826d1e-e718-42ee-bc55-a1e261c37bfe}; defined locally (see src/Guids.h rationale).
constexpr GUID kIID_ShellItem = {0x43826d1e, 0xe718, 0x42ee, {0xbc, 0x55, 0xa1, 0xe2, 0x61, 0xc3, 0x7b, 0xfe}};

/// shell32 / shlwapi entry points resolved at run time (keeps the engine's link list fixed).
struct ShellApi {
    typedef HRESULT(WINAPI* CreateItemFn)(PCWSTR, IBindCtx*, REFIID, void**);
    typedef HRESULT(WINAPI* LoadIndirectFn)(PCWSTR, PWSTR, UINT, void**);
    CreateItemFn createItem = nullptr;
    LoadIndirectFn loadIndirect = nullptr;

    static const ShellApi& get() {
        static const ShellApi instance = []() {
            ShellApi api;
            if (HMODULE shell = LoadLibraryExW(L"shell32.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32)) {
                api.createItem = reinterpret_cast<CreateItemFn>(
                    reinterpret_cast<void*>(GetProcAddress(shell, "SHCreateItemFromParsingName")));
            }
            if (HMODULE shlwapi = LoadLibraryExW(L"shlwapi.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32)) {
                api.loadIndirect = reinterpret_cast<LoadIndirectFn>(
                    reinterpret_cast<void*>(GetProcAddress(shlwapi, "SHLoadIndirectString")));
            }
            return api;
        }();
        return instance;
    }
};

bool inList(const std::wstring& exe, const wchar_t* const* list) {
    for (const wchar_t* const* p = list; *p != nullptr; ++p) {
        if (exe == *p) return true;
    }
    return false;
}

const wchar_t* const kBarriers[] = {
    L"explorer.exe", L"svchost.exe", L"services.exe", L"wininit.exe", L"winlogon.exe", L"csrss.exe", L"smss.exe",
    L"system", L"cmd.exe", L"powershell.exe", L"pwsh.exe", L"conhost.exe", L"openconsole.exe",
    L"windowsterminal.exe", L"wt.exe", L"sihost.exe", L"runtimebroker.exe", L"dllhost.exe",
    L"applicationframehost.exe", L"taskhostw.exe", L"userinit.exe", L"rundll32.exe", L"devenv.exe",
    L"steam.exe", L"epicgameslauncher.exe", nullptr};

const wchar_t* const kHelperHosts[] = {L"msedgewebview2.exe", L"crashpad_handler.exe", L"cefsharp.browsersubprocess.exe",
                                       L"qtwebengineprocess.exe", nullptr};

const wchar_t* const kBlocklist[] = {
    L"audiodg.exe", L"system", L"csrss.exe", L"lsass.exe", L"winlogon.exe", L"wininit.exe", L"services.exe",
    L"smss.exe", L"dwm.exe", L"fontdrvhost.exe", L"sihost.exe", L"searchhost.exe", L"searchapp.exe",
    L"searchui.exe", L"startmenuexperiencehost.exe", L"shellexperiencehost.exe", L"textinputhost.exe",
    L"lockapp.exe", L"logonui.exe", L"ctfmon.exe", L"finetune.exe", L"finetune.app.exe", nullptr};

}  // namespace

bool ProcessTree::isBarrier(const std::wstring& exeLower) { return inList(exeLower, kBarriers); }
bool ProcessTree::isHelperHost(const std::wstring& exeLower) { return inList(exeLower, kHelperHosts); }
bool ProcessTree::isBlocklisted(const std::wstring& exeLower) { return inList(exeLower, kBlocklist); }

void ProcessTree::refresh() {
    std::unordered_map<DWORD, ProcessEntry> fresh;
    UniqueHandle snap(CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0));
    if (!snap) return;
    PROCESSENTRY32W pe;
    pe.dwSize = sizeof(pe);
    if (Process32FirstW(snap.get(), &pe)) {
        do {
            ProcessEntry e;
            e.pid = pe.th32ProcessID;
            e.parentPid = pe.th32ParentProcessID;
            e.exeName = toLower(pe.szExeFile);
            auto old = entries_.find(e.pid);
            if (old != entries_.end() && old->second.exeName == e.exeName && old->second.parentPid == e.parentPid) {
                e.creationTime = old->second.creationTime;
                e.creationTimeQueried = old->second.creationTimeQueried;
            }
            fresh.emplace(e.pid, std::move(e));
        } while (Process32NextW(snap.get(), &pe));
    }
    entries_.swap(fresh);
    for (auto it = identityCache_.begin(); it != identityCache_.end();) {
        if (entries_.count(it->first) == 0) {
            it = identityCache_.erase(it);
        } else {
            ++it;
        }
    }
}

const ProcessEntry* ProcessTree::find(DWORD pid) const {
    auto it = entries_.find(pid);
    return it == entries_.end() ? nullptr : &it->second;
}

uint64_t ProcessTree::creationOf(const ProcessEntry& e) const {
    if (!e.creationTimeQueried) {
        e.creationTime = processCreationTime(e.pid);
        e.creationTimeQueried = true;
    }
    return e.creationTime;
}

DWORD ProcessTree::groupRoot(DWORD pid) const {
    const ProcessEntry* cur = find(pid);
    if (cur == nullptr) return pid;
    for (int depth = 0; depth < 32; ++depth) {
        const ProcessEntry* parent = find(cur->parentPid);
        if (parent == nullptr || parent->pid == cur->pid || parent->pid == 0) break;
        if (isBarrier(parent->exeName)) break;
        const uint64_t childCreated = creationOf(*cur);
        const uint64_t parentCreated = creationOf(*parent);
        if (childCreated != 0 && parentCreated != 0 && parentCreated > childCreated) break;  // reused pid
        const bool sameExe = parent->exeName == cur->exeName;
        const bool climbFromHelper = isHelperHost(cur->exeName);
        if (!sameExe && !climbFromHelper) break;
        cur = parent;
    }
    // A helper host without a non-helper ancestor ends at its topmost helper process,
    // which then forms its own group.
    return cur->pid;
}

std::vector<DWORD> ProcessTree::members(DWORD root) const {
    std::vector<DWORD> result;
    for (const auto& kv : entries_) {
        if (groupRoot(kv.first) == root) result.push_back(kv.first);
    }
    return result;
}

std::vector<DWORD> ProcessTree::pidsForImage(const std::wstring& exePath) const {
    std::vector<DWORD> result;
    if (exePath.empty()) return result;
    const std::wstring wantedName = toLower(fileNameOf(exePath));
    for (const auto& kv : entries_) {
        if (kv.second.exeName != wantedName) continue;
        if (equalsNoCase(processImagePath(kv.first), exePath)) result.push_back(kv.first);
    }
    return result;
}

std::wstring ProcessTree::fileDescription(const std::wstring& exePath) {
    if (exePath.empty()) return std::wstring();
    DWORD handle = 0;
    const DWORD size = GetFileVersionInfoSizeW(exePath.c_str(), &handle);
    if (size == 0) return std::wstring();
    std::vector<unsigned char> data(size);
    if (!GetFileVersionInfoW(exePath.c_str(), 0, size, data.data())) return std::wstring();
    struct LangCodePage {
        WORD language;
        WORD codePage;
    };
    LangCodePage* translations = nullptr;
    UINT translationBytes = 0;
    std::vector<std::wstring> queries;
    if (VerQueryValueW(data.data(), L"\\VarFileInfo\\Translation", reinterpret_cast<LPVOID*>(&translations),
                       &translationBytes) &&
        translations != nullptr) {
        for (UINT i = 0; i < translationBytes / sizeof(LangCodePage); ++i) {
            wchar_t q[64];
            swprintf(q, 64, L"\\StringFileInfo\\%04x%04x\\FileDescription", translations[i].language,
                     translations[i].codePage);
            queries.push_back(q);
        }
    }
    queries.push_back(L"\\StringFileInfo\\040904b0\\FileDescription");
    queries.push_back(L"\\StringFileInfo\\040904e4\\FileDescription");
    for (const auto& q : queries) {
        wchar_t* value = nullptr;
        UINT len = 0;
        if (VerQueryValueW(data.data(), q.c_str(), reinterpret_cast<LPVOID*>(&value), &len) && value != nullptr &&
            len > 1) {
            std::wstring desc(value);
            while (!desc.empty() && (desc.back() == L' ' || desc.back() == L'\0')) desc.pop_back();
            if (!desc.empty()) return desc;
        }
    }
    return std::wstring();
}

std::wstring ProcessTree::packagedDisplayName(const std::wstring& aumid) {
    if (aumid.empty()) return std::wstring();
    const ShellApi& api = ShellApi::get();
    if (api.createItem == nullptr) return std::wstring();
    const std::wstring path = L"shell:AppsFolder\\" + aumid;
    ComPtr<IShellItem> item;
    if (FAILED(api.createItem(path.c_str(), nullptr, kIID_ShellItem, item.putVoid())) || !item) return std::wstring();
    LPWSTR name = nullptr;
    if (FAILED(item->GetDisplayName(SIGDN_NORMALDISPLAY, &name)) || name == nullptr) return std::wstring();
    std::wstring result = takeCoTaskString(name);
    // An unresolvable AUMID parses to its own text; that is not a display name.
    if (equalsNoCase(result, aumid) || equalsNoCase(result, path)) return std::wstring();
    return result;
}

std::wstring ProcessTree::resolveIndirectString(const std::wstring& value) {
    if (value.empty() || value[0] != L'@') return value;
    const ShellApi& api = ShellApi::get();
    if (api.loadIndirect == nullptr) return std::wstring();
    wchar_t buffer[512] = {};
    if (FAILED(api.loadIndirect(value.c_str(), buffer, static_cast<UINT>(sizeof(buffer) / sizeof(buffer[0])), nullptr))) {
        return std::wstring();
    }
    std::wstring resolved(buffer);
    return (resolved.empty() || resolved[0] == L'@') ? std::wstring() : resolved;
}

AppIdentity ProcessTree::identity(DWORD pid) {
    const ProcessEntry* e = find(pid);
    const uint64_t created = e != nullptr ? creationOf(*e) : processCreationTime(pid);
    auto cached = identityCache_.find(pid);
    if (cached != identityCache_.end() && cached->second.creationTime == created) return cached->second.identity;

    AppIdentity id;
    id.exePath = processImagePath(pid);
    const std::wstring aumid = processAumid(pid);
    std::wstring exeName = e != nullptr ? e->exeName : toLower(fileNameOf(id.exePath));
    if (!aumid.empty()) {
        id.appId = aumid;
        id.packaged = true;
    } else {
        id.appId = exeName;
    }
    if (id.packaged) id.displayName = packagedDisplayName(aumid);
    if (id.displayName.empty()) id.displayName = fileDescription(id.exePath);
    if (id.displayName.empty()) {
        std::wstring stem = fileNameOf(id.exePath.empty() ? exeName : id.exePath);
        const size_t dot = stem.find_last_of(L'.');
        if (dot != std::wstring::npos && dot > 0) stem = stem.substr(0, dot);
        id.displayName = stem;
    }
    identityCache_[pid] = CachedIdentity{created, id};
    return id;
}

}  // namespace wasapi
}  // namespace ft
