// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. 32-bit IEEE-float WAV file writer (portable).
//
// Layout (58-byte header, all little-endian):
//    0 "RIFF" | 4 riffSize = 50 + dataBytes | 8 "WAVE"
//   12 "fmt " | 16 18 | 20 wFormatTag 3 (WAVE_FORMAT_IEEE_FLOAT) | 22 nChannels
//   24 nSamplesPerSec | 28 nAvgBytesPerSec | 32 nBlockAlign = 4*ch | 34 wBitsPerSample 32
//   36 cbSize 0
//   38 "fact" | 42 4 | 46 dwSampleLength = frames
//   50 "data" | 54 dataBytes | 58 samples...
// Non-PCM formats need the 18-byte WAVEFORMATEX and a fact chunk (RIFF/WAVE spec rev. 3).
// The header is rewritten with the running sizes by updateHeader() (call periodically, so
// a crash leaves a playable file) and on close(). Files stop growing at the 4 GiB RIFF
// limit (write() returns false).
// Writer thread only (blocking file I/O) — never call from an RT thread.
#pragma once
#include <cstddef>
#include <cstdint>
#include <cstdio>

namespace ft {
namespace jam {

class WavWriter {
public:
    static constexpr size_t kHeaderBytes = 58;
    static constexpr uint64_t kMaxDataBytes = 0xFFFFFFFFull - 50ull;

    WavWriter();
    ~WavWriter();
    WavWriter(const WavWriter&) = delete;
    WavWriter& operator=(const WavWriter&) = delete;

    /// Creates/truncates `path` and writes a provisional header.
    bool open(const char* path, int channels, uint32_t sampleRate);
#ifdef _WIN32
    bool open(const wchar_t* path, int channels, uint32_t sampleRate);
#endif
    /// Appends interleaved float frames. False on I/O error or when the size limit is hit
    /// (frames up to the limit are still written).
    bool write(const float* interleaved, size_t frames);
    /// Rewrites the header for the frames written so far (file position preserved).
    bool updateHeader();
    /// Final header + close. Safe to call twice.
    bool close();

    bool isOpen() const { return file_ != nullptr; }
    uint64_t framesWritten() const { return frames_; }
    int channels() const { return channels_; }
    uint32_t sampleRate() const { return sampleRate_; }
    bool failed() const { return failed_; }

    /// Pure: fills `out` (kHeaderBytes) for the given format and frame count.
    static void buildHeader(uint8_t* out, int channels, uint32_t sampleRate, uint64_t frames);

private:
    bool begin(std::FILE* f, int channels, uint32_t sampleRate);

    std::FILE* file_;
    int channels_;
    uint32_t sampleRate_;
    uint64_t frames_;
    bool failed_;
};

}  // namespace jam
}  // namespace ft
