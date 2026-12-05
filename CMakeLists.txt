# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#
# Top-level native build: FineTune.Engine.dll + portable engine unit tests (x64 / ARM64).
#   cmake -S . -B build/engine/x64/Release -G Ninja -DCMAKE_BUILD_TYPE=Release -DFINETUNE_BUILD_TESTS=ON
#   cmake --build build/engine/x64/Release
#   ctest --test-dir build/engine/x64/Release --output-on-failure
# See docs/BUILDING.md for the full option list (FINETUNE_VERSION, CMAKE_COMPILE_WARNING_AS_ERROR).
cmake_minimum_required(VERSION 3.20)
project(FineTune LANGUAGES CXX)

if(NOT CMAKE_CONFIGURATION_TYPES AND NOT CMAKE_BUILD_TYPE)
    set(CMAKE_BUILD_TYPE Release CACHE STRING "Build type" FORCE)
endif()

# FINETUNE_BUILD_TESTS is the documented switch; FT_BUILD_TESTS is kept as an alias.
option(FINETUNE_BUILD_TESTS "Build FineTune.Engine.Tests and register it with ctest" ON)
if(DEFINED FT_BUILD_TESTS AND NOT FT_BUILD_TESTS)
    set(FINETUNE_BUILD_TESTS OFF)
endif()

# /WX for the engine when the generic CMake switch is used (CMake >= 3.24 also applies it itself).
if(CMAKE_COMPILE_WARNING_AS_ERROR)
    set(FT_WARNINGS_AS_ERRORS ON CACHE BOOL "Treat compiler warnings as errors (/WX)" FORCE)
endif()

enable_testing()

add_subdirectory(src/FineTune.Engine)

if(FINETUNE_BUILD_TESTS)
    add_subdirectory(tests/FineTune.Engine.Tests)
endif()
