// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0.
#include "WavWriter.h"

#include <cstring>

#if defined(_WIN32) && defined(__MINGW32__) && !defined(__MINGW64_VERSION_MAJOR) && defined(__STRICT_ANSI__)
// Legacy mingw.org (local g++ 6.3 test toolchain) hides _wfopen in strict ISO mode.
extern "C" FILE* __cdecl _wfopen(const wchar_t*, const wchar_t*);
#endif

namespace ft {
namespace jam {

namespace {
void put16(uint8_t* p, uint32_t v) {
    p[0] = static_cast<uint8_t>(v & 0xFF);
    p[1] = static_cast<uint8_t>((v >> 8) & 0xFF);
}
void put32(uint8_t* p, uint32_t v) {
    p[0] = static_cast<uint8_t>(v & 0xFF);
    p[1] = static_cast<uint8_t>((v >> 8) & 0xFF);
    p[2] = static_cast<uint8_t>((v >> 16) & 0xFF);
    p[3] = static_cast<uint8_t>((v >> 24) & 0xFF);
}
void putTag(uint8_t* p, const char* tag) { std::memcpy(p, tag, 4); }
}  // namespace

WavWriter::WavWriter() : file_(nullptr), channels_(0), sampleRate_(0), frames_(0), failed_(false) {}

WavWriter::~WavWriter() { close(); }

void WavWriter::buildHeader(uint8_t* out, int channels, uint32_t sampleRate, uint64_t frames) {
    const uint32_t blockAlign = static_cast<uint32_t>(channels) * 4u;
    uint64_t dataBytes = frames * blockAlign;
    if (dataBytes > kMaxDataBytes) dataBytes = kMaxDataBytes - (kMaxDataBytes % (blockAlign ? blockAlign : 1));
    const uint32_t frameCount = blockAlign ? static_cast<uint32_t>(dataBytes / blockAlign) : 0;
    putTag(out + 0, "RIFF");
    put32(out + 4, static_cast<uint32_t>(50u + dataBytes));
    putTag(out + 8, "WAVE");
    putTag(out + 12, "fmt ");
    put32(out + 16, 18u);
    put16(out + 20, 3u);  // WAVE_FORMAT_IEEE_FLOAT
    put16(out + 22, static_cast<uint32_t>(channels));
    put32(out + 24, sampleRate);
    put32(out + 28, sampleRate * blockAlign);
    put16(out + 32, blockAlign);
    put16(out + 34, 32u);
    put16(out + 36, 0u);  // cbSize
    putTag(out + 38, "fact");
    put32(out + 42, 4u);
    put32(out + 46, frameCount);
    putTag(out + 50, "data");
    put32(out + 54, static_cast<uint32_t>(dataBytes));
}

bool WavWriter::begin(std::FILE* f, int channels, uint32_t sampleRate) {
    if (f == nullptr) return false;
    file_ = f;
    channels_ = channels;
    sampleRate_ = sampleRate;
    frames_ = 0;
    failed_ = false;
    uint8_t header[kHeaderBytes];
    buildHeader(header, channels_, sampleRate_, 0);
    if (std::fwrite(header, 1, kHeaderBytes, file_) != kHeaderBytes) {
        failed_ = true;
        std::fclose(file_);
        file_ = nullptr;
        return false;
    }
    return true;
}

bool WavWriter::open(const char* path, int channels, uint32_t sampleRate) {
    close();
    if (path == nullptr || channels < 1 || channels > 32 || sampleRate == 0) return false;
    return begin(std::fopen(path, "wb"), channels, sampleRate);
}

#ifdef _WIN32
bool WavWriter::open(const wchar_t* path, int channels, uint32_t sampleRate) {
    close();
    if (path == nullptr || channels < 1 || channels > 32 || sampleRate == 0) return false;
    return begin(_wfopen(path, L"wb"), channels, sampleRate);
}
#endif

bool WavWriter::write(const float* x, size_t frames) {
    if (file_ == nullptr || failed_) return false;
    if (frames == 0) return true;
    if (x == nullptr) return false;
    const uint64_t blockAlign = static_cast<uint64_t>(channels_) * 4u;
    const uint64_t maxFrames = kMaxDataBytes / blockAlign;
    bool limited = false;
    if (frames_ + frames > maxFrames) {
        frames = static_cast<size_t>(maxFrames - frames_);
        limited = true;
    }
    const size_t samples = frames * static_cast<size_t>(channels_);
    if (samples > 0 && std::fwrite(x, sizeof(float), samples, file_) != samples) {
        failed_ = true;
        return false;
    }
    frames_ += frames;
    return !limited;
}

bool WavWriter::updateHeader() {
    if (file_ == nullptr) return false;
    uint8_t header[kHeaderBytes];
    buildHeader(header, channels_, sampleRate_, frames_);
    // Data is only ever appended, so the write position afterwards is the end of file
    // (SEEK_END avoids ftell, which is 32-bit on some CRTs).
    bool ok = std::fseek(file_, 0, SEEK_SET) == 0 && std::fwrite(header, 1, kHeaderBytes, file_) == kHeaderBytes;
    ok = std::fseek(file_, 0, SEEK_END) == 0 && ok;
    ok = std::fflush(file_) == 0 && ok;
    if (!ok) failed_ = true;
    return ok;
}

bool WavWriter::close() {
    if (file_ == nullptr) return !failed_;
    // Header patch: seek from the start (ftell is unreliable beyond 2 GiB on some CRTs).
    uint8_t header[kHeaderBytes];
    buildHeader(header, channels_, sampleRate_, frames_);
    bool ok = std::fseek(file_, 0, SEEK_SET) == 0 && std::fwrite(header, 1, kHeaderBytes, file_) == kHeaderBytes;
    ok = std::fclose(file_) == 0 && ok;
    file_ = nullptr;
    if (!ok) failed_ = true;
    return ok && !failed_;
}

}  // namespace jam
}  // namespace ft
