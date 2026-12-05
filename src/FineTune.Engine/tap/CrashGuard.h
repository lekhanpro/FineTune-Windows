// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
//
// CrashGuard & orphaned sink cleanup (spec §2 Tier A step 4 — CRITICAL).
// SetPersistedDefaultAudioEndpoint persists per app identity; if FineTune dies while apps
// are routed into the FineTune Audio Sink they would be silent on their next launch.
//   * Journal: every redirected process is recorded (pid, creation time, app id, image
//     path, the per-app endpoint it had before) in a JSON file written atomically
//     (temp file + FlushFileBuffers + MoveFileEx(REPLACE_EXISTING | WRITE_THROUGH)).
//   * restoreAll() (clean shutdown) and orphanCleanup() (startup, before any tap, and on
//     demand) restore each entry through the original pid, or any live process running the
//     same image; entries that cannot be reached that way are resolved with
//     ClearAllPersistedApplicationDefaultEndpoints as the last resort, re-applying the
//     non-sink overrides of all running processes afterwards.
//   * Processes found rendering into the sink without a journal entry are cleared too.
// Engine worker thread only.
#pragma once
#include <cstdint>
#include <string>
#include <vector>

#include "../src/Common.h"

namespace ft {
namespace wasapi {
class AudioPolicyConfig;
class ProcessTree;
}  // namespace wasapi
namespace tap {

struct JournalEntry {
    DWORD pid = 0;
    uint64_t creationTime = 0;
    std::wstring appId;
    std::wstring exePath;
    std::wstring previousEndpoint;  // MMDevice id ("" = none / follow default)
    bool exited = false;
};

class CrashGuard {
public:
    explicit CrashGuard(wasapi::AudioPolicyConfig& policy) : policy_(policy) {}

    void setJournalPath(const std::wstring& path) { path_ = path; }
    const std::wstring& journalPath() const { return path_; }
    void setSinkId(const std::wstring& sinkId) { sinkId_ = sinkId; }

    /// Reads the journal (missing file = empty). Returns false only on a corrupt file
    /// (which is then treated as empty after a backup copy is kept as "*.corrupt").
    bool load();
    const std::vector<JournalEntry>& entries() const { return entries_; }

    void recordRouted(DWORD pid, const std::wstring& appId, const std::wstring& exePath, const std::wstring& previous);
    void recordRestored(DWORD pid);
    void markExited(DWORD pid);
    bool isRouted(DWORD pid) const;
    std::wstring previousEndpoint(DWORD pid) const;

    /// Clean shutdown: restore every journal entry. FT_OK when everything was restored.
    FT_RESULT restoreAll(wasapi::ProcessTree& tree);
    /// Startup: restore journal entries + clear sink overrides of `pidsOnSink`.
    FT_RESULT orphanCleanup(wasapi::ProcessTree& tree, const std::vector<DWORD>& pidsOnSink);

    // ---- serialization (pure; unit-testable) ----
    static std::string serialize(const std::vector<JournalEntry>& entries);
    static bool parse(const std::string& json, std::vector<JournalEntry>& out);

private:
    bool save();
    bool restoreOne(wasapi::ProcessTree& tree, const JournalEntry& e);
    void clearAllPreserving();

    wasapi::AudioPolicyConfig& policy_;
    std::wstring path_;
    std::wstring sinkId_;
    std::vector<JournalEntry> entries_;
};

}  // namespace tap
}  // namespace ft
