# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
#
# FineTune.Engine.dll — native C++20 audio & system engine (x64 and ARM64, MSVC).
#   cmake -S . -B build -G Ninja -DCMAKE_BUILD_TYPE=Release      (inside an amd64 / amd64_arm64 dev prompt)
#   cmake -S . -B build -A x64 | -A ARM64                         (Visual Studio generator)
# Options:
#   -DFT_WARNINGS_AS_ERRORS=ON  (or CMAKE_COMPILE_WARNING_AS_ERROR=ON) -> /WX
#   -DFINETUNE_VERSION=x.y.z[.w] (alias FT_VERSION) -> DLL version resource; defaults to
#                                FineTuneVersion from Directory.Build.props.
cmake_minimum_required(VERSION 3.20)
project(FineTuneEngine LANGUAGES CXX RC)

option(FT_WARNINGS_AS_ERRORS "Treat compiler warnings as errors (/WX)" OFF)

# ---- version stamp for src/FineTuneEngine.rc ----
set(_ft_default_version "1.0.0")
set(_ft_props "${CMAKE_CURRENT_SOURCE_DIR}/../../Directory.Build.props")
if(EXISTS "${_ft_props}")
    file(READ "${_ft_props}" _ft_props_text)
    if(_ft_props_text MATCHES "<FineTuneVersion>([0-9]+(\\.[0-9]+)*)[^<]*</FineTuneVersion>")
        set(_ft_default_version "${CMAKE_MATCH_1}")
    endif()
endif()
set(FINETUNE_VERSION "" CACHE STRING "Version stamped into FineTune.Engine.dll (x.y.z or x.y.z.w)")
set(FT_VERSION "" CACHE STRING "Alias of FINETUNE_VERSION")
if(FINETUNE_VERSION)
    set(_ft_version "${FINETUNE_VERSION}")
elseif(FT_VERSION)
    set(_ft_version "${FT_VERSION}")
else()
    set(_ft_version "${_ft_default_version}")
endif()
# Strip any semver pre-release/build suffix (1.2.3-beta.1 -> 1.2.3) before splitting.
string(REGEX MATCH "^[0-9]+(\\.[0-9]+)*" _ft_numeric "${_ft_version}")
if(NOT _ft_numeric)
    message(FATAL_ERROR "FineTune version '${_ft_version}' is not of the form x.y.z[.w]")
endif()
string(REPLACE "." ";" FT_VERSION_PARTS "${_ft_numeric}")
list(LENGTH FT_VERSION_PARTS _ft_count)
while(_ft_count LESS 4)
    list(APPEND FT_VERSION_PARTS 0)
    list(LENGTH FT_VERSION_PARTS _ft_count)
endwhile()
list(GET FT_VERSION_PARTS 0 FT_VER_MAJOR)
list(GET FT_VERSION_PARTS 1 FT_VER_MINOR)
list(GET FT_VERSION_PARTS 2 FT_VER_PATCH)
list(GET FT_VERSION_PARTS 3 FT_VER_BUILD)
set(FT_VER_STRING "${FT_VER_MAJOR}.${FT_VER_MINOR}.${FT_VER_PATCH}.${FT_VER_BUILD}")
message(STATUS "FineTune.Engine version ${FT_VER_STRING}")

# ---- sources ----
file(GLOB FT_ENGINE_SOURCES CONFIGURE_DEPENDS
    "${CMAKE_CURRENT_SOURCE_DIR}/src/*.cpp"
    "${CMAKE_CURRENT_SOURCE_DIR}/wasapi/*.cpp"
    "${CMAKE_CURRENT_SOURCE_DIR}/tap/*.cpp"
    "${CMAKE_CURRENT_SOURCE_DIR}/dsp/*.cpp"
    "${CMAKE_CURRENT_SOURCE_DIR}/loudness/*.cpp"
    "${CMAKE_CURRENT_SOURCE_DIR}/ddc/*.cpp"
    "${CMAKE_CURRENT_SOURCE_DIR}/keys/*.cpp"
    "${CMAKE_CURRENT_SOURCE_DIR}/jam/*.cpp")
file(GLOB FT_ENGINE_HEADERS CONFIGURE_DEPENDS
    "${CMAKE_CURRENT_SOURCE_DIR}/include/*.h"
    "${CMAKE_CURRENT_SOURCE_DIR}/src/*.h"
    "${CMAKE_CURRENT_SOURCE_DIR}/wasapi/*.h"
    "${CMAKE_CURRENT_SOURCE_DIR}/tap/*.h"
    "${CMAKE_CURRENT_SOURCE_DIR}/dsp/*.h"
    "${CMAKE_CURRENT_SOURCE_DIR}/loudness/*.h"
    "${CMAKE_CURRENT_SOURCE_DIR}/ddc/*.h"
    "${CMAKE_CURRENT_SOURCE_DIR}/keys/*.h"
    "${CMAKE_CURRENT_SOURCE_DIR}/jam/*.h")
set(FT_ENGINE_RC "${CMAKE_CURRENT_SOURCE_DIR}/src/FineTuneEngine.rc")

add_library(FineTune.Engine SHARED ${FT_ENGINE_SOURCES} ${FT_ENGINE_HEADERS} "${FT_ENGINE_RC}")

set_target_properties(FineTune.Engine PROPERTIES
    OUTPUT_NAME "FineTune.Engine"
    PREFIX ""
    CXX_STANDARD 20
    CXX_STANDARD_REQUIRED ON
    CXX_EXTENSIONS OFF
    MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")

target_include_directories(FineTune.Engine
    PUBLIC  "${CMAKE_CURRENT_SOURCE_DIR}/include"
    PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}")

target_compile_definitions(FineTune.Engine PRIVATE
    FINETUNE_ENGINE_EXPORTS UNICODE _UNICODE NOMINMAX
    _WIN32_WINNT=0x0A00 WINVER=0x0A00 _USE_MATH_DEFINES _CRT_SECURE_NO_WARNINGS)

# Version macros consumed by FineTuneEngine.rc (its #define defaults are what the release
# script stamps; these definitions keep CMake-driven builds in sync with FINETUNE_VERSION).
set_source_files_properties("${FT_ENGINE_RC}" PROPERTIES COMPILE_DEFINITIONS
    "FT_VER_MAJOR=${FT_VER_MAJOR};FT_VER_MINOR=${FT_VER_MINOR};FT_VER_PATCH=${FT_VER_PATCH};FT_VER_BUILD=${FT_VER_BUILD};FT_VER_STRING=\"${FT_VER_STRING}\"")

if(MSVC)
    # C++-only flags (rc.exe must not see them).
    target_compile_options(FineTune.Engine PRIVATE
        $<$<COMPILE_LANGUAGE:CXX>:/W4 /permissive- /EHsc /utf-8 /fp:precise /Zc:__cplusplus /guard:cf>)
    if(CMAKE_GENERATOR MATCHES "Visual Studio")
        target_compile_options(FineTune.Engine PRIVATE $<$<COMPILE_LANGUAGE:CXX>:/MP>)
    endif()
    if(FT_WARNINGS_AS_ERRORS)
        target_compile_options(FineTune.Engine PRIVATE $<$<COMPILE_LANGUAGE:CXX>:/WX>)
    endif()
    target_link_options(FineTune.Engine PRIVATE /DEBUG /OPT:REF /OPT:ICF /guard:cf /DYNAMICBASE /NXCOMPAT)
else()
    target_compile_options(FineTune.Engine PRIVATE $<$<COMPILE_LANGUAGE:CXX>:-Wall -Wextra>)
    if(FT_WARNINGS_AS_ERRORS)
        target_compile_options(FineTune.Engine PRIVATE $<$<COMPILE_LANGUAGE:CXX>:-Werror>)
    endif()
endif()

target_link_libraries(FineTune.Engine PRIVATE
    ole32 oleaut32 uuid mmdevapi avrt dxva2 user32 propsys runtimeobject wtsapi32 setupapi winmm version shell32)

install(TARGETS FineTune.Engine RUNTIME DESTINATION bin LIBRARY DESTINATION bin ARCHIVE DESTINATION lib)
