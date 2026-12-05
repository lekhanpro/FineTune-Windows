// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// Process-tree helper for app grouping (spec §2 Tier B): multi-process apps (Chrome,
// Edge, Electron, Discord, Teams/WebView2 hosts) are grouped to one root process.
// Rules, walking parent links from a Toolhelp snapshot:
//   * climb while the parent has the SAME executable name, or the child is a known
//     helper host (msedgewebview2.exe, crashpad/renderer helpers) — WebView2 audio is
//     attributed to the app hosting it,
//   * never climb into shells / service hosts / launchers (explorer.exe, svchost.exe,
//     cmd.exe, ...),
//   * a parent pid is only trusted when the parent was created before the child
//     (protects against pid reuse).
// Identity of a group: AppUserModelID when packaged, else lowercase exe file name.
#pragma once
#include <cstdint>
#include <string>
#include <unordered_map>
#include <vector>

#include "../src/Common.h"

namespace ft {
namespace wasapi {

struct ProcessEntry {
    DWORD pid = 0;
    DWORD parentPid = 0;
    std::wstring exeName;  // lowercase file name
    mutable uint64_t creationTime = 0;
    mutable bool creationTimeQueried = false;
};

struct AppIdentity {
    std::wstring appId;        // AUMID or lowercase exe name
    std::wstring displayName;  // FileDescription / exe stem / session display name
    std::wstring exePath;
    bool packaged = false;
};

class ProcessTree {
public:
    void refresh();
    bool contains(DWORD pid) const { return entries_.count(pid) != 0; }
    const ProcessEntry* find(DWORD pid) const;
    DWORD groupRoot(DWORD pid) const;
    /// Every pid whose groupRoot() is `root` (including root itself).
    std::vector<DWORD> members(DWORD root) const;
    /// Live pids whose image path equals `exePath` (case-insensitive).
    std::vector<DWORD> pidsForImage(const std::wstring& exePath) const;

    /// Identity of a process (cached per pid + creation time).
    AppIdentity identity(DWORD pid);

    static bool isBarrier(const std::wstring& exeLower);
    static bool isHelperHost(const std::wstring& exeLower);
    /// System / shell processes whose sessions are never listed as apps.
    static bool isBlocklisted(const std::wstring& exeLower);
    static std::wstring fileDescription(const std::wstring& exePath);
    /// Start-menu name of a packaged app ("shell:AppsFolder\<AUMID>"); "" when unresolvable.
    static std::wstring packagedDisplayName(const std::wstring& aumid);
    /// Resolves "@..." indirect resource strings (SHLoadIndirectString); other strings are
    /// returned unchanged; "" when an indirect string cannot be resolved.
    static std::wstring resolveIndirectString(const std::wstring& value);

private:
    uint64_t creationOf(const ProcessEntry& e) const;

    std::unordered_map<DWORD, ProcessEntry> entries_;
    struct CachedIdentity {
        uint64_t creationTime;
        AppIdentity identity;
    };
    std::unordered_map<DWORD, CachedIdentity> identityCache_;
};

}  // namespace wasapi
}  // namespace ft
