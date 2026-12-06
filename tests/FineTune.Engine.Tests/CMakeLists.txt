# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
# FineTune for Windows — GPL-3.0.
# Portable DSP unit tests (dsp/, loudness/, portable tap/ classes). Builds standalone
#   cmake -S tests/FineTune.Engine.Tests -B build/tests && cmake --build build/tests
# or as a subdirectory of the root project. Uses the header-only ft_test.h framework
# (no external downloads).
cmake_minimum_required(VERSION 3.20)
project(FineTuneEngineTests LANGUAGES CXX)

set(FT_ENGINE_DIR "${CMAKE_CURRENT_SOURCE_DIR}/../../src/FineTune.Engine")

file(GLOB FT_DSP_SOURCES CONFIGURE_DEPENDS
    "${FT_ENGINE_DIR}/dsp/*.cpp"
    "${FT_ENGINE_DIR}/loudness/*.cpp")

set(FT_PORTABLE_TAP_SOURCES
    "${FT_ENGINE_DIR}/tap/OutputGate.cpp"
    "${FT_ENGINE_DIR}/tap/CrossfadeState.cpp"
    "${FT_ENGINE_DIR}/tap/SpscRingBuffer.cpp"
    "${FT_ENGINE_DIR}/tap/DriftCompensator.cpp"
    "${FT_ENGINE_DIR}/tap/AppDspChain.cpp")

# Portable Jam Room DSP (jam/ also holds Windows-only classes, so list explicitly).
set(FT_PORTABLE_JAM_SOURCES
    "${FT_ENGINE_DIR}/jam/NoiseGate.cpp"
    "${FT_ENGINE_DIR}/jam/FreeverbReverb.cpp"
    "${FT_ENGINE_DIR}/jam/Ducker.cpp"
    "${FT_ENGINE_DIR}/jam/Metronome.cpp"
    "${FT_ENGINE_DIR}/jam/YinPitchDetector.cpp"
    "${FT_ENGINE_DIR}/jam/SpectrumAnalyzer.cpp"
    "${FT_ENGINE_DIR}/jam/WavWriter.cpp"
    "${FT_ENGINE_DIR}/jam/JamDspChain.cpp")

file(GLOB FT_TEST_SOURCES CONFIGURE_DEPENDS "${CMAKE_CURRENT_SOURCE_DIR}/*.cpp")

add_executable(FineTune.Engine.Tests ${FT_TEST_SOURCES} ${FT_DSP_SOURCES} ${FT_PORTABLE_TAP_SOURCES} ${FT_PORTABLE_JAM_SOURCES})
target_include_directories(FineTune.Engine.Tests PRIVATE
    "${FT_ENGINE_DIR}/include"
    "${CMAKE_CURRENT_SOURCE_DIR}")
target_compile_features(FineTune.Engine.Tests PRIVATE cxx_std_20)
set_target_properties(FineTune.Engine.Tests PROPERTIES CXX_EXTENSIONS OFF)

if(MSVC)
    target_compile_options(FineTune.Engine.Tests PRIVATE /W4 /permissive- /EHsc /utf-8 /fp:precise)
    target_compile_definitions(FineTune.Engine.Tests PRIVATE _USE_MATH_DEFINES NOMINMAX _CRT_SECURE_NO_WARNINGS)
else()
    target_compile_options(FineTune.Engine.Tests PRIVATE -Wall -Wextra)
endif()

enable_testing()
# ctest --output-junit gives CI a report at the ctest level; the executable additionally
# writes its own per-TEST JUnit file (ft_test.h --junit) into the build directory.
add_test(NAME FineTune.Engine.Tests
    COMMAND FineTune.Engine.Tests --junit "${CMAKE_CURRENT_BINARY_DIR}/FineTune.Engine.Tests.junit.xml")
set_tests_properties(FineTune.Engine.Tests PROPERTIES TIMEOUT 600)
