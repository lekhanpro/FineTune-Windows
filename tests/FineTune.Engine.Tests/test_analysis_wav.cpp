// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// FineTune for Windows — GPL-3.0. WAV writer: exact 58-byte RIFF / fmt (IEEE float) /
// fact / data header bytes after finalize, crash-safe interim header, size limits.
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>
#include <vector>

#include "../../src/FineTune.Engine/jam/WavWriter.h"
#include "ft_test.h"

using ft::jam::WavWriter;

namespace {
std::string analysisTempPath(const char* name) {
    const char* dir = std::getenv("TEMP");
    if (dir == nullptr) dir = std::getenv("TMPDIR");
    std::string p = dir != nullptr ? std::string(dir) + "/" : std::string();
    return p + name;
}
std::vector<uint8_t> readAll(const std::string& path) {
    std::vector<uint8_t> bytes;
    std::FILE* f = std::fopen(path.c_str(), "rb");
    if (f == nullptr) return bytes;
    uint8_t chunk[4096];
    size_t got;
    while ((got = std::fread(chunk, 1, sizeof(chunk), f)) > 0) bytes.insert(bytes.end(), chunk, chunk + got);
    std::fclose(f);
    return bytes;
}
}  // namespace

TEST(Analysis_WavFinalizedHeaderExactBytesMono48k) {
    const std::string path = analysisTempPath("finetune_analysis_mono.wav");
    WavWriter w;
    REQUIRE(w.open(path.c_str(), 1, 48000));
    const float samples[3] = {0.0f, 1.0f, -0.5f};
    CHECK(w.write(samples, 3));
    CHECK(w.close());
    const std::vector<uint8_t> b = readAll(path);
    std::remove(path.c_str());
    REQUIRE(b.size() == 58u + 12u);
    // 48000 = 0x0000BB80, avg bytes/s 192000 = 0x0002EE00.
    const uint8_t golden[58] = {
        'R', 'I', 'F', 'F', 62, 0, 0, 0,                 // riff size = 50 + 12
        'W', 'A', 'V', 'E',                              //
        'f', 'm', 't', ' ', 18, 0, 0, 0,                 // fmt chunk, 18 bytes
        3, 0,                                            // WAVE_FORMAT_IEEE_FLOAT
        1, 0,                                            // channels
        0x80, 0xBB, 0, 0,                                // 48000 Hz
        0x00, 0xEE, 0x02, 0,                             // 192000 B/s
        4, 0,                                            // block align
        32, 0,                                           // bits per sample
        0, 0,                                            // cbSize
        'f', 'a', 'c', 't', 4, 0, 0, 0, 3, 0, 0, 0,      // fact: 3 sample frames
        'd', 'a', 't', 'a', 12, 0, 0, 0};                // data: 12 bytes
    CHECK(std::memcmp(&b[0], golden, 58) == 0);
    // Payload is the raw little-endian IEEE floats.
    const uint8_t payload[12] = {0, 0, 0, 0, 0, 0, 0x80, 0x3F, 0, 0, 0, 0xBF};
    CHECK(std::memcmp(&b[58], payload, 12) == 0);
}

TEST(Analysis_WavFinalizedHeaderExactBytesStereo44k) {
    const std::string path = analysisTempPath("finetune_analysis_stereo.wav");
    WavWriter w;
    REQUIRE(w.open(path.c_str(), 2, 44100));
    std::vector<float> x(2 * 300, 0.25f);
    CHECK(w.write(&x[0], 300));
    CHECK(w.close());
    const std::vector<uint8_t> b = readAll(path);
    std::remove(path.c_str());
    REQUIRE(b.size() == 58u + 2400u);
    // 44100 = 0xAC44, 352800 = 0x00056220, data 2400 = 0x960, riff 2450 = 0x992.
    const uint8_t golden[58] = {'R', 'I', 'F', 'F', 0x92, 0x09, 0, 0, 'W', 'A', 'V', 'E', 'f', 'm', 't', ' ',
                                18, 0, 0, 0, 3, 0, 2, 0, 0x44, 0xAC, 0, 0, 0x20, 0x62, 0x05, 0, 8, 0, 32, 0,
                                0, 0, 'f', 'a', 'c', 't', 4, 0, 0, 0, 0x2C, 0x01, 0, 0, 'd', 'a', 't', 'a',
                                0x60, 0x09, 0, 0};
    CHECK(std::memcmp(&b[0], golden, 58) == 0);
}

TEST(Analysis_WavEmptyAndInterimHeaders) {
    const std::string path = analysisTempPath("finetune_analysis_interim.wav");
    {
        WavWriter w;
        REQUIRE(w.open(path.c_str(), 2, 96000));
        CHECK(w.isOpen());
        CHECK_EQ(w.channels(), 2);
        CHECK_EQ(w.sampleRate(), 96000u);
        std::vector<float> x(2 * 100, -1.0f);
        CHECK(w.write(&x[0], 100));
        CHECK(w.updateHeader());  // crash-safe interim header, then keep appending
        {
            const std::vector<uint8_t> mid = readAll(path);
            REQUIRE(mid.size() == 58u + 800u);
            uint8_t h[58];
            WavWriter::buildHeader(h, 2, 96000, 100);
            CHECK(std::memcmp(&mid[0], h, 58) == 0);
        }
        CHECK(w.write(&x[0], 50));
        CHECK(w.write(&x[0], 0));  // zero frames is a no-op success
        CHECK_EQ(static_cast<int>(w.framesWritten()), 150);
        CHECK(w.close());
        CHECK(!w.write(&x[0], 1));  // closed
        CHECK(!w.updateHeader());
    }
    {
        const std::vector<uint8_t> b = readAll(path);
        REQUIRE(b.size() == 58u + 1200u);
        uint8_t h[58];
        WavWriter::buildHeader(h, 2, 96000, 150);
        CHECK(std::memcmp(&b[0], h, 58) == 0);  // appended data landed after the header
        float last;
        std::memcpy(&last, &b[b.size() - 4], 4);
        CHECK_NEAR(last, -1.0, 0.0);
    }
    // An empty recording is still a valid 58-byte file.
    {
        WavWriter w;
        REQUIRE(w.open(path.c_str(), 1, 8000));
        CHECK(w.close());
        const std::vector<uint8_t> b = readAll(path);
        REQUIRE(b.size() == 58u);
        uint8_t h[58];
        WavWriter::buildHeader(h, 1, 8000, 0);
        CHECK(std::memcmp(&b[0], h, 58) == 0);
        CHECK_EQ(static_cast<uint32_t>(b[4]), 50u);
        CHECK_EQ(static_cast<uint32_t>(b[54]), 0u);
    }
    // Destructor finalizes an unclosed file.
    {
        WavWriter* w = new WavWriter();
        REQUIRE(w->open(path.c_str(), 1, 8000));
        const float s[4] = {0.1f, 0.2f, 0.3f, 0.4f};
        CHECK(w->write(s, 4));
        delete w;
        const std::vector<uint8_t> b = readAll(path);
        REQUIRE(b.size() == 58u + 16u);
        CHECK_EQ(static_cast<uint32_t>(b[46]), 4u);
        CHECK_EQ(static_cast<uint32_t>(b[54]), 16u);
    }
    std::remove(path.c_str());
}

TEST(Analysis_WavHeaderSizeLimitClamps) {
    // Beyond the 4 GiB RIFF limit the header clamps to a whole number of frames and the
    // RIFF size never overflows 32 bits.
    uint8_t h[58];
    WavWriter::buildHeader(h, 6, 48000, 1ull << 40);
    const uint32_t riff = static_cast<uint32_t>(h[4]) | (static_cast<uint32_t>(h[5]) << 8) |
                          (static_cast<uint32_t>(h[6]) << 16) | (static_cast<uint32_t>(h[7]) << 24);
    const uint32_t data = static_cast<uint32_t>(h[54]) | (static_cast<uint32_t>(h[55]) << 8) |
                          (static_cast<uint32_t>(h[56]) << 16) | (static_cast<uint32_t>(h[57]) << 24);
    const uint32_t frames = static_cast<uint32_t>(h[46]) | (static_cast<uint32_t>(h[47]) << 8) |
                            (static_cast<uint32_t>(h[48]) << 16) | (static_cast<uint32_t>(h[49]) << 24);
    CHECK_EQ(riff, data + 50u);
    CHECK(static_cast<uint64_t>(data) <= WavWriter::kMaxDataBytes);
    CHECK_EQ(data % 24u, 0u);
    CHECK_EQ(frames, data / 24u);
    // Bad arguments.
    WavWriter w;
    CHECK(!w.open(analysisTempPath("finetune_analysis_bad.wav").c_str(), 33, 48000));
    CHECK(!w.isOpen());
    CHECK(w.close());  // closing a never-opened writer is harmless
    CHECK(!w.failed());
}
