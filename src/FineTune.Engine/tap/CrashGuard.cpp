// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "CrashGuard.h"

#include <algorithm>
#include <ctime>

#include "../src/Json.h"
#include "../src/Log.h"
#include "../wasapi/AudioPolicyConfig.h"
#include "../wasapi/ProcessTree.h"

namespace ft {
namespace tap {

namespace {

constexpr int kJournalVersion = 1;

bool ensureDirectoryFor(const std::wstring& file) {
    const size_t slash = file.find_last_of(L"\\/");
    if (slash == std::wstring::npos) return true;
    const std::wstring dir = file.substr(0, slash);
    if (dir.empty()) return true;
    const DWORD attrs = GetFileAttributesW(dir.c_str());
    if (attrs != INVALID_FILE_ATTRIBUTES) return (attrs & FILE_ATTRIBUTE_DIRECTORY) != 0;
    if (!ensureDirectoryFor(dir)) return false;
    return CreateDirectoryW(dir.c_str(), nullptr) != FALSE || GetLastError() == ERROR_ALREADY_EXISTS;
}

bool readFile(const std::wstring& path, std::string& out) {
    out.clear();
    UniqueHandle f(CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING,
                               FILE_ATTRIBUTE_NORMAL, nullptr));
    if (!f) return false;
    LARGE_INTEGER size = {};
    if (!GetFileSizeEx(f.get(), &size) || size.QuadPart > 16 * 1024 * 1024) return false;
    out.resize(static_cast<size_t>(size.QuadPart));
    DWORD read = 0;
    if (!out.empty() && (!ReadFile(f.get(), &out[0], static_cast<DWORD>(out.size()), &read, nullptr) || read != out.size())) {
        return false;
    }
    return true;
}

bool writeFileAtomic(const std::wstring& path, const std::string& data) {
    if (!ensureDirectoryFor(path)) return false;
    const std::wstring tmp = path + L".tmp";
    {
        UniqueHandle f(CreateFileW(tmp.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS,
                                   FILE_ATTRIBUTE_NORMAL | FILE_FLAG_WRITE_THROUGH, nullptr));
        if (!f) return false;
        DWORD written = 0;
        if (!WriteFile(f.get(), data.data(), static_cast<DWORD>(data.size()), &written, nullptr) || written != data.size()) {
            return false;
        }
        FlushFileBuffers(f.get());
    }
    return MoveFileExW(tmp.c_str(), path.c_str(), MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH) != FALSE;
}

}  // namespace

std::string CrashGuard::serialize(const std::vector<JournalEntry>& entries) {
    JsonValue root = JsonValue::makeObject();
    root.set(L"version", JsonValue::makeNumber(kJournalVersion));
    root.set(L"updatedUnix", JsonValue::makeNumber(static_cast<double>(std::time(nullptr))));
    JsonValue list = JsonValue::makeArray();
    for (const auto& e : entries) {
        JsonValue o = JsonValue::makeObject();
        o.set(L"pid", JsonValue::makeNumber(static_cast<double>(e.pid)));
        // FILETIME ticks exceed 2^53: store as a decimal string.
        o.set(L"processCreated", JsonValue::makeString(std::to_wstring(e.creationTime)));
        o.set(L"appId", JsonValue::makeString(e.appId));
        o.set(L"exePath", JsonValue::makeString(e.exePath));
        o.set(L"previousEndpoint", JsonValue::makeString(e.previousEndpoint));
        o.set(L"exited", JsonValue::makeBool(e.exited));
        list.push(o);
    }
    root.set(L"entries", list);
    return root.serialize(true);
}

bool CrashGuard::parse(const std::string& json, std::vector<JournalEntry>& out) {
    out.clear();
    JsonValue root;
    if (!JsonValue::parse(json, root) || !root.isObject()) return false;
    const JsonValue& list = root.get(L"entries");
    if (!list.isArray()) return list.isNull();
    for (size_t i = 0; i < list.size(); ++i) {
        const JsonValue& o = list.at(i);
        if (!o.isObject()) continue;
        JournalEntry e;
        const double pid = o.get(L"pid").asNumber(0.0);
        e.pid = pid > 0.0 && pid < 4294967296.0 ? static_cast<DWORD>(pid) : 0;
        const std::wstring created = o.get(L"processCreated").asString();
        e.creationTime = created.empty() ? 0 : static_cast<uint64_t>(_wcstoui64(created.c_str(), nullptr, 10));
        e.appId = o.get(L"appId").asString();
        e.exePath = o.get(L"exePath").asString();
        e.previousEndpoint = o.get(L"previousEndpoint").asString();
        e.exited = o.get(L"exited").asBool(false);
        if (e.pid != 0 || !e.exePath.empty()) out.push_back(std::move(e));
    }
    return true;
}

bool CrashGuard::load() {
    entries_.clear();
    if (path_.empty()) return true;
    std::string text;
    if (!readFile(path_, text)) return true;  // no journal
    if (text.empty()) return true;
    if (!parse(text, entries_)) {
        FT_LOGW(L"CrashGuard journal is corrupt; keeping a copy and starting empty");
        CopyFileW(path_.c_str(), (path_ + L".corrupt").c_str(), FALSE);
        entries_.clear();
        return false;
    }
    return true;
}

bool CrashGuard::save() {
    if (path_.empty()) return false;
    const bool ok = writeFileAtomic(path_, serialize(entries_));
    if (!ok) FT_LOGE(L"CrashGuard journal write failed (%lu)", static_cast<unsigned long>(GetLastError()));
    return ok;
}

void CrashGuard::recordRouted(DWORD pid, const std::wstring& appId, const std::wstring& exePath, const std::wstring& previous) {
    for (auto& e : entries_) {
        if (e.pid == pid) {
            e.appId = appId;
            e.exePath = exePath;
            e.exited = false;
            save();
            return;
        }
    }
    JournalEntry e;
    e.pid = pid;
    e.creationTime = processCreationTime(pid);
    e.appId = appId;
    e.exePath = exePath;
    e.previousEndpoint = previous;
    entries_.push_back(e);
    save();  // persisted BEFORE the caller redirects the app
}

void CrashGuard::recordRestored(DWORD pid) {
    const size_t before = entries_.size();
    entries_.erase(std::remove_if(entries_.begin(), entries_.end(), [pid](const JournalEntry& e) { return e.pid == pid; }),
                   entries_.end());
    if (entries_.size() != before) save();
}

void CrashGuard::markExited(DWORD pid) {
    for (auto& e : entries_) {
        if (e.pid == pid && !e.exited) {
            e.exited = true;
            save();
            return;
        }
    }
}

bool CrashGuard::isRouted(DWORD pid) const {
    for (const auto& e : entries_) {
        if (e.pid == pid && !e.exited) return true;
    }
    return false;
}

std::wstring CrashGuard::previousEndpoint(DWORD pid) const {
    for (const auto& e : entries_) {
        if (e.pid == pid) return e.previousEndpoint;
    }
    return std::wstring();
}

bool CrashGuard::restoreOne(wasapi::ProcessTree& tree, const JournalEntry& e) {
    std::vector<DWORD> candidates;
    if (e.pid != 0 && isProcessAlive(e.pid)) {
        const uint64_t created = processCreationTime(e.pid);
        if (e.creationTime == 0 || created == 0 || created == e.creationTime) candidates.push_back(e.pid);
    }
    for (DWORD pid : tree.pidsForImage(e.exePath)) {
        if (std::find(candidates.begin(), candidates.end(), pid) == candidates.end()) candidates.push_back(pid);
    }
    std::wstring target = e.previousEndpoint;
    if (!sinkId_.empty() && equalsNoCase(target, sinkId_)) target.clear();
    for (DWORD pid : candidates) {
        if (FAILED(policy_.setPersistedDefault(pid, eRender, target))) continue;
        std::wstring now;
        if (SUCCEEDED(policy_.getPersistedDefault(pid, eRender, eMultimedia, &now)) && !sinkId_.empty() &&
            equalsNoCase(now, sinkId_)) {
            continue;
        }
        return true;
    }
    return false;
}

void CrashGuard::clearAllPreserving() {
    struct Preserved {
        DWORD pid;
        std::wstring render;
        std::wstring capture;
    };
    std::vector<Preserved> keep;
    const DWORD self = GetCurrentProcessId();
    // Snapshot the per-app overrides of every running process (cheap RPCs to AudioSrv).
    HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (snap != INVALID_HANDLE_VALUE) {
        UniqueHandle guard(snap);
        PROCESSENTRY32W pe;
        pe.dwSize = sizeof(pe);
        if (Process32FirstW(snap, &pe)) {
            do {
                if (pe.th32ProcessID <= 8 || pe.th32ProcessID == self) continue;
                Preserved p;
                p.pid = pe.th32ProcessID;
                policy_.getPersistedDefault(p.pid, eRender, eMultimedia, &p.render);
                policy_.getPersistedDefault(p.pid, eCapture, eMultimedia, &p.capture);
                if (!sinkId_.empty() && equalsNoCase(p.render, sinkId_)) p.render.clear();
                if (!p.render.empty() || !p.capture.empty()) keep.push_back(p);
            } while (Process32NextW(snap, &pe));
        }
    }
    const HRESULT hr = policy_.clearAll();
    FT_LOGW(L"CrashGuard: ClearAllPersistedApplicationDefaultEndpoints (last resort) -> 0x%08lx; re-applying %u override(s)",
            static_cast<unsigned long>(hr), static_cast<unsigned>(keep.size()));
    for (const auto& p : keep) {
        if (!p.render.empty()) policy_.setPersistedDefault(p.pid, eRender, p.render);
        if (!p.capture.empty()) policy_.setPersistedDefault(p.pid, eCapture, p.capture);
    }
}

FT_RESULT CrashGuard::restoreAll(wasapi::ProcessTree& tree) {
    if (entries_.empty()) return FT_OK;
    if (!policy_.available()) {
        FT_LOGE(L"CrashGuard: policy config unavailable; %u entries cannot be restored now", static_cast<unsigned>(entries_.size()));
        return FT_E_UNSUPPORTED;
    }
    tree.refresh();
    std::vector<JournalEntry> unresolved;
    for (const auto& e : entries_) {
        if (!restoreOne(tree, e)) unresolved.push_back(e);
    }
    if (!unresolved.empty()) {
        FT_LOGW(L"CrashGuard: %u entr(y/ies) unreachable through a live process", static_cast<unsigned>(unresolved.size()));
        clearAllPreserving();
    }
    entries_.clear();
    save();
    return FT_OK;
}

FT_RESULT CrashGuard::orphanCleanup(wasapi::ProcessTree& tree, const std::vector<DWORD>& pidsOnSink) {
    load();
    FT_RESULT result = FT_OK;
    if (!entries_.empty()) {
        FT_LOGI(L"CrashGuard: restoring %u journal entr(y/ies) from a previous run", static_cast<unsigned>(entries_.size()));
        result = restoreAll(tree);
    }
    if (policy_.available() && !sinkId_.empty()) {
        for (DWORD pid : pidsOnSink) {
            std::wstring current;
            if (SUCCEEDED(policy_.getPersistedDefault(pid, eRender, eMultimedia, &current)) && equalsNoCase(current, sinkId_)) {
                policy_.setPersistedDefault(pid, eRender, std::wstring());
                FT_LOGI(L"CrashGuard: cleared orphaned sink routing of pid %lu", static_cast<unsigned long>(pid));
            }
        }
    }
    if (result == FT_OK) {
        entries_.clear();
        save();
    } else {
        // restoreAll() could not run (policy interface unavailable): keep the journal so a
        // later start, FT_RunOrphanCleanup or the uninstall hook can still restore the entries.
        FT_LOGW(L"CrashGuard: keeping %u journal entr(y/ies) for a later cleanup pass",
                static_cast<unsigned>(entries_.size()));
    }
    return result;
}

}  // namespace tap
}  // namespace ft
