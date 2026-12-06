// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#include "RecordingManager.h"

#include <shlobj.h>

#include <algorithm>
#include <cmath>
#include <cstring>
#include <cwchar>
#include <cwctype>

#include "../src/Log.h"
#include "../src/ThreadName.h"

namespace ft {
namespace jam {

namespace {
// FOLDERID_Music {4BD8D571-6D19-48D3-BE97-422220080E43}, defined locally (no uuid.lib dependency).
const GUID kFolderIdMusic = {0x4BD8D571, 0x6D19, 0x48D3, {0xBE, 0x97, 0x42, 0x22, 0x20, 0x08, 0x0E, 0x43}};
constexpr int kChannels = 2;
constexpr size_t kChunkFrames = 8192;

bool fileExists(const std::wstring& p) { return GetFileAttributesW(p.c_str()) != INVALID_FILE_ATTRIBUTES; }

std::wstring sanitize(const std::wstring& s) {
    std::wstring out;
    for (wchar_t c : s) {
        if (c < 32 || std::wcschr(L"<>:\"/\\|?*", c) != nullptr) continue;
        out.push_back(c);
    }
    while (!out.empty() && (out.back() == L' ' || out.back() == L'.')) out.pop_back();
    return out.empty() ? std::wstring(L"Recording") : out;
}

std::wstring labelFor(int32_t source, const std::wstring& appId) {
    switch (source) {
        case FT_REC_SOURCE_JAM_INPUT: return L"Jam";
        case FT_REC_SOURCE_JAM_BACKING: return L"Backing";
        case FT_REC_SOURCE_JAM_MIX: return L"Jam Mix";
        default: break;
    }
    std::wstring name = fileNameOf(appId);
    if (name.size() > 4 && equalsNoCase(name.substr(name.size() - 4), L".exe")) name.resize(name.size() - 4);
    if (!name.empty()) name[0] = static_cast<wchar_t>(towupper(name[0]));
    return sanitize(name);
}

float blockPeak(const float* x, size_t samples) {
    float p = 0.0f;
    for (size_t i = 0; i < samples; ++i) {
        const float a = std::fabs(x[i]);
        if (a > p) p = a;
    }
    return p;
}
}  // namespace

RecordingManager::RecordingManager() = default;

RecordingManager::~RecordingManager() { shutdown(); }

std::wstring RecordingManager::defaultPath(const std::wstring& label) {
    PWSTR music = nullptr;
    if (FAILED(SHGetKnownFolderPath(kFolderIdMusic, KF_FLAG_CREATE, nullptr, &music)) || music == nullptr) {
        if (music != nullptr) CoTaskMemFree(music);
        return std::wstring();
    }
    std::wstring dir = takeCoTaskString(music);
    dir += L"\\FineTune Jams";
    if (!CreateDirectoryW(dir.c_str(), nullptr) && GetLastError() != ERROR_ALREADY_EXISTS) return std::wstring();
    SYSTEMTIME t;
    GetLocalTime(&t);
    wchar_t stamp[64];
    swprintf(stamp, 64, L"%04u-%02u-%02u %02u-%02u-%02u", t.wYear, t.wMonth, t.wDay, t.wHour, t.wMinute, t.wSecond);
    const std::wstring base = dir + L"\\FineTune " + sanitize(label) + L" " + stamp;
    std::wstring path = base + L".wav";
    for (int n = 2; fileExists(path) && n < 1000; ++n) path = base + L" (" + std::to_wstring(n) + L").wav";
    return path;
}

// ---------------------------------------------------------------- start / stop

FT_RESULT RecordingManager::startJam(JamSession& jam, int32_t source, int32_t countInBars, const std::wstring& path,
                                     int32_t* id) {
    if (source < FT_REC_SOURCE_JAM_INPUT || source > FT_REC_SOURCE_JAM_MIX) return FT_E_INVALIDARG;
    if (!jam.running() || jam.sampleRate() == 0) return FT_E_NOT_INITIALIZED;
    auto rec = std::make_unique<Recording>();
    rec->source = source;
    rec->sampleRate = jam.sampleRate();
    rec->path = path.empty() ? defaultPath(labelFor(source, std::wstring())) : path;
    if (rec->path.empty()) return FT_E_FAIL;
    rec->usesInput = source == FT_REC_SOURCE_JAM_INPUT || source == FT_REC_SOURCE_JAM_MIX;
    rec->usesBacking = source == FT_REC_SOURCE_JAM_BACKING || source == FT_REC_SOURCE_JAM_MIX;
    rec->jam = &jam;
    rec->jamGeneration = jam.generation();
    const int bars = std::min(std::max(countInBars, 0), kMaxCountInBars);
    const size_t ringSamples = static_cast<size_t>(std::ceil(rec->sampleRate * kRingSeconds)) * kChannels;
    if (rec->usesInput && !rec->input.ring.prepare(ringSamples)) return static_cast<FT_RESULT>(E_OUTOFMEMORY);
    if (rec->usesBacking && !rec->backing.ring.prepare(ringSamples)) return static_cast<FT_RESULT>(E_OUTOFMEMORY);
    rec->input.waitForCountIn = rec->backing.waitForCountIn = bars > 0;
    if (!rec->wav.open(rec->path.c_str(), kChannels, rec->sampleRate)) {
        const DWORD err = GetLastError();
        return hrToFt(err != 0 ? HRESULT_FROM_WIN32(err) : E_FAIL);
    }
    if (bars > 0) {
        rec->state.store(FT_REC_STATE_COUNT_IN);
        jam.requestCountIn(bars);
    }
    bool ok = true;
    if (rec->usesInput) ok = jam.attachInputSink(&rec->input) && ok;
    if (rec->usesBacking) ok = jam.attachBackingSink(&rec->backing) && ok;
    if (!ok) {
        jam.detachSink(&rec->input);
        jam.detachSink(&rec->backing);
        rec->wav.close();
        DeleteFileW(rec->path.c_str());
        return FT_E_UNSUPPORTED;  // too many simultaneous jam recordings
    }
    return begin(std::move(rec), id);
}

FT_RESULT RecordingManager::startApp(const std::wstring& appId, const std::vector<DWORD>& rootPids, uint32_t sampleRate,
                                     const std::wstring& path, int32_t* id) {
    if (!tap::ProcessLoopbackTap::isSupported()) return FT_E_UNSUPPORTED;
    if (rootPids.empty()) return FT_E_NOT_FOUND;
    auto rec = std::make_unique<Recording>();
    rec->source = FT_REC_SOURCE_APP;
    rec->sampleRate = sampleRate >= 8000 && sampleRate <= 384000 ? sampleRate : 48000;
    rec->usesInput = true;
    if (!rec->input.ring.prepare(static_cast<size_t>(std::ceil(rec->sampleRate * kRingSeconds)) * kChannels)) {
        return static_cast<FT_RESULT>(E_OUTOFMEMORY);
    }
    rec->input.armed.store(true);
    rec->app = std::make_unique<tap::ProcessLoopbackTap>();
    HRESULT hr = E_FAIL;
    for (DWORD pid : rootPids) {
        hr = rec->app->open(pid, rec->sampleRate, kChannels);
        if (SUCCEEDED(hr)) break;
    }
    if (FAILED(hr)) {
        FT_LOGW(L"recorder: loopback of %ls failed: 0x%08lx", appId.c_str(), static_cast<unsigned long>(hr));
        return hrToFt(hr);
    }
    rec->path = path.empty() ? defaultPath(labelFor(FT_REC_SOURCE_APP, appId)) : path;
    if (rec->path.empty()) return FT_E_FAIL;
    if (!rec->wav.open(rec->path.c_str(), kChannels, rec->sampleRate)) {
        const DWORD err = GetLastError();
        rec->app->stop();
        return hrToFt(err != 0 ? HRESULT_FROM_WIN32(err) : E_FAIL);
    }
    Recording* raw = rec.get();
    hr = rec->app->start(&RecordingManager::onAppPacket, raw);
    if (FAILED(hr)) {
        rec->app->stop();
        rec->wav.close();
        DeleteFileW(rec->path.c_str());
        return hrToFt(hr);
    }
    return begin(std::move(rec), id);
}

FT_RESULT RecordingManager::begin(std::unique_ptr<Recording> rec, int32_t* id) {
    rec->lastHeaderMs = steadyMs();
    rec->a.assign(kChunkFrames * kChannels, 0.0f);
    rec->b.assign(kChunkFrames * kChannels, 0.0f);
    rec->active = true;
    {
        std::lock_guard<std::mutex> lock(mutex_);
        rec->id = nextId_++;
        if (nextId_ <= 0) nextId_ = 1;
        *id = rec->id;
        FT_LOGI(L"recording %d started: %ls (%u Hz)", rec->id, rec->path.c_str(), rec->sampleRate);
        recordings_.push_back(std::move(rec));
        prune();
    }
    ensureWriter();
    return FT_OK;
}

void RecordingManager::onAppPacket(void* context, const float* interleaved, uint32_t frames) {
    Recording* r = static_cast<Recording*>(context);
    const size_t written = r->input.ring.writeFrames(interleaved, frames, kChannels);
    if (written < frames) r->input.dropped.fetch_add(static_cast<uint32_t>(frames - written), std::memory_order_relaxed);
}

FT_RESULT RecordingManager::stop(int32_t id) {
    std::lock_guard<std::mutex> lock(mutex_);
    Recording* r = find(id);
    if (r == nullptr) return FT_E_NOT_FOUND;
    if (r->active) finalize(*r, r->writerFailed.load() ? FT_REC_STATE_FAILED : FT_REC_STATE_STOPPED, r->error.load());
    return FT_OK;
}

FT_RESULT RecordingManager::status(int32_t id, FT_RecordingStatus* out) {
    std::lock_guard<std::mutex> lock(mutex_);
    Recording* r = find(id);
    if (r == nullptr) return FT_E_NOT_FOUND;
    std::memset(out, 0, sizeof(*out));
    out->state = r->state.load();
    out->source = r->source;
    out->sampleRate = r->sampleRate;
    out->channels = kChannels;
    out->framesWritten = r->frames.load();
    out->elapsedSeconds = r->sampleRate != 0 ? static_cast<double>(out->framesWritten) / r->sampleRate : 0.0;
    out->peak = r->peak.load();
    out->droppedFrames = r->input.dropped.load() + r->backing.dropped.load();
    out->lastError = r->error.load();
    const size_t n = std::min<size_t>(r->path.size(), FT_RECORDING_PATH_CHARS - 1);
    std::memcpy(out->filePath, r->path.c_str(), n * sizeof(wchar_t));
    out->filePath[n] = L'\0';
    return FT_OK;
}

void RecordingManager::reconcile(JamSession* jam) {
    std::lock_guard<std::mutex> lock(mutex_);
    for (auto& p : recordings_) {
        Recording& r = *p;
        if (!r.active) continue;
        if (r.writerFailed.load()) {
            finalize(r, FT_REC_STATE_FAILED, r.error.load());
        } else if (r.jam != nullptr && (jam == nullptr || r.jam != jam || !jam->running() || jam->generation() != r.jamGeneration)) {
            finalize(r, FT_REC_STATE_STOPPED, 0);  // the jam stopped: the take ends here
        } else if (r.app && r.app->failed()) {
            finalize(r, FT_REC_STATE_FAILED, static_cast<int32_t>(AUDCLNT_E_DEVICE_INVALIDATED));
        }
    }
}

void RecordingManager::shutdown() {
    {
        std::lock_guard<std::mutex> lock(mutex_);
        for (auto& p : recordings_) {
            if (p->active) finalize(*p, FT_REC_STATE_STOPPED, 0);
        }
    }
    if (writer_.joinable()) {
        SetEvent(writerStop_.get());
        writer_.join();
    }
    writerStop_.reset();
}

// ---------------------------------------------------------------- writer

void RecordingManager::ensureWriter() {
    if (writer_.joinable()) return;
    writerStop_.reset(CreateEventW(nullptr, TRUE, FALSE, nullptr));
    if (!writerStop_) return;
    writer_ = std::thread([this]() { writerThread(); });
}

void RecordingManager::writerThread() {
    setCurrentThreadName(L"FineTune.Engine.RecordWriter");
    while (WaitForSingleObject(writerStop_.get(), kWriterTickMs) == WAIT_TIMEOUT) {
        std::lock_guard<std::mutex> lock(mutex_);
        const uint64_t now = steadyMs();
        for (auto& p : recordings_) {
            Recording& r = *p;
            if (!r.active || r.writerFailed.load()) continue;
            drain(r, false);
            if (!r.writerFailed.load() && now - r.lastHeaderMs >= kHeaderRefreshMs) {
                r.lastHeaderMs = now;
                if (!r.wav.updateHeader()) {
                    r.writerFailed.store(true);
                    r.error.store(static_cast<int32_t>(HRESULT_FROM_WIN32(ERROR_WRITE_FAULT)));
                    r.state.store(FT_REC_STATE_FAILED);
                }
            }
        }
    }
}

void RecordingManager::writeFrames(Recording& r, const float* x, size_t frames) {
    if (frames == 0 || r.writerFailed.load()) return;
    const float p = blockPeak(x, frames * kChannels);
    const float prev = r.peak.load(std::memory_order_relaxed);
    r.peak.store(std::max(std::min(p, 1.0f), prev * 0.85f), std::memory_order_relaxed);
    if (!r.wav.write(x, frames)) {
        r.writerFailed.store(true);
        r.error.store(static_cast<int32_t>(r.wav.failed() ? HRESULT_FROM_WIN32(ERROR_WRITE_FAULT)
                                                          : HRESULT_FROM_WIN32(ERROR_FILE_TOO_LARGE)));
        r.state.store(FT_REC_STATE_FAILED);
    }
    r.frames.store(r.wav.framesWritten(), std::memory_order_relaxed);
}

void RecordingManager::drain(Recording& r, bool final) {
    if (r.state.load() == FT_REC_STATE_COUNT_IN) {
        const bool armed = (!r.usesInput || r.input.armed.load()) && (!r.usesBacking || r.backing.armed.load());
        const bool anyArmed = (r.usesInput && r.input.armed.load()) || (r.usesBacking && r.backing.armed.load());
        if (armed || (final && anyArmed)) r.state.store(FT_REC_STATE_RECORDING);
    }
    if (!(r.usesInput && r.usesBacking)) {
        RecordSink& s = r.usesInput ? r.input : r.backing;
        for (;;) {
            const size_t got = s.ring.readFrames(r.a.data(), kChunkFrames, kChannels);
            if (got == 0) break;
            writeFrames(r, r.a.data(), got);
        }
        return;
    }
    // Mix: input + backing, aligned by arrival; bounded skew between the two clocks.
    const size_t maxSkew = static_cast<size_t>(r.sampleRate * kMixMaxSkewSeconds);
    for (;;) {
        const size_t inAvail = r.input.ring.availableRead() / kChannels;
        const size_t bkAvail = r.backing.ring.availableRead() / kChannels;
        size_t n = std::min(std::min(inAvail, bkAvail), kChunkFrames);
        if (n > 0) {
            r.input.ring.readFrames(r.a.data(), n, kChannels);
            r.backing.ring.readFrames(r.b.data(), n, kChannels);
            for (size_t i = 0; i < n * kChannels; ++i) r.a[i] += r.b[i];
            writeFrames(r, r.a.data(), n);
            continue;
        }
        // One side starved (e.g. the backing app paused: process loopback delivers nothing).
        if (inAvail > maxSkew || (final && inAvail > 0)) {
            n = std::min(final ? inAvail : inAvail - maxSkew, kChunkFrames);
            r.input.ring.readFrames(r.a.data(), n, kChannels);
            writeFrames(r, r.a.data(), n);  // backing treated as silence
            continue;
        }
        if (bkAvail > maxSkew || (final && bkAvail > 0)) {
            n = std::min(final ? bkAvail : bkAvail - maxSkew, kChunkFrames);
            r.backing.ring.readFrames(r.b.data(), n, kChannels);
            if (r.input.armed.load()) writeFrames(r, r.b.data(), n);  // input silent/stalled
            continue;
        }
        break;
    }
}

void RecordingManager::finalize(Recording& r, int32_t endState, int32_t error) {
    if (!r.active) return;
    if (r.jam != nullptr) {
        r.jam->detachSink(&r.input);
        r.jam->detachSink(&r.backing);
    }
    if (r.app) r.app->stop();  // joins the loopback thread
    if (!r.writerFailed.load()) drain(r, true);
    const bool closed = r.wav.close();
    r.active = false;
    if (!closed && endState != FT_REC_STATE_FAILED) {
        endState = FT_REC_STATE_FAILED;
        error = static_cast<int32_t>(HRESULT_FROM_WIN32(ERROR_WRITE_FAULT));
    }
    if (error != 0) r.error.store(error);
    r.state.store(endState);
    r.jam = nullptr;
    r.app.reset();
    r.a.clear();
    r.a.shrink_to_fit();
    r.b.clear();
    r.b.shrink_to_fit();
    FT_LOGI(L"recording %d finished (%llu frames, state %d): %ls", r.id, static_cast<unsigned long long>(r.frames.load()),
            endState, r.path.c_str());
}

void RecordingManager::prune() {
    int finished = 0;
    for (auto it = recordings_.rbegin(); it != recordings_.rend(); ++it) {
        if (!(*it)->active) ++finished;
    }
    for (auto it = recordings_.begin(); it != recordings_.end() && finished > kKeepFinished;) {
        if (!(*it)->active) {
            it = recordings_.erase(it);
            --finished;
        } else {
            ++it;
        }
    }
}

RecordingManager::Recording* RecordingManager::find(int32_t id) {
    for (auto& p : recordings_) {
        if (p->id == id) return p.get();
    }
    return nullptr;
}

}  // namespace jam
}  // namespace ft
