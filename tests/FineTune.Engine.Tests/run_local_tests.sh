#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
# FineTune for Windows — GPL-3.0.
# Compile and run the portable engine tests with the local MinGW g++ (C++17 mode, the
# strictest toolchain we must stay compatible with). Output goes to build-local/ (gitignored)
# and the executable/objects are deleted afterwards to save disk space.
#   usage: tests/FineTune.Engine.Tests/run_local_tests.sh [test-name-filter] [--junit <file>]
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$(cd "$HERE/../.." && pwd)"
ENGINE="$ROOT/src/FineTune.Engine"
OUT="$ROOT/build-local/engine-tests"

CXX="${CXX:-}"
if [ -z "$CXX" ]; then
    if [ -x /c/MinGW/bin/g++ ] || [ -x /c/MinGW/bin/g++.exe ]; then CXX=/c/MinGW/bin/g++; else CXX=g++; fi
fi
CXXFLAGS="-std=c++1z -O2 -Wall -Wextra -I$ENGINE/include -I$HERE"
# 32-bit MinGW defaults to x87 math; use SSE2 for IEEE-consistent float/double behavior.
case "$("$CXX" -dumpmachine 2>/dev/null)" in
    i?86*|mingw32) CXXFLAGS="$CXXFLAGS -msse2 -mfpmath=sse" ;;
esac

SOURCES=(
    "$ENGINE"/dsp/*.cpp
    "$ENGINE"/loudness/*.cpp
    "$ENGINE"/tap/OutputGate.cpp
    "$ENGINE"/tap/CrossfadeState.cpp
    "$ENGINE"/tap/SpscRingBuffer.cpp
    "$ENGINE"/tap/DriftCompensator.cpp
    "$ENGINE"/tap/AppDspChain.cpp
    "$ENGINE"/jam/NoiseGate.cpp
    "$ENGINE"/jam/FreeverbReverb.cpp
    "$ENGINE"/jam/Ducker.cpp
    "$ENGINE"/jam/Metronome.cpp
    "$ENGINE"/jam/YinPitchDetector.cpp
    "$ENGINE"/jam/SpectrumAnalyzer.cpp
    "$ENGINE"/jam/WavWriter.cpp
    "$ENGINE"/jam/JamDspChain.cpp
    "$HERE"/*.cpp
)

mkdir -p "$OUT"
cleanup() { rm -rf "$OUT"; }
trap cleanup EXIT

OBJS=()
for src in "${SOURCES[@]}"; do
    name="$(basename "$(dirname "$src")")_$(basename "${src%.cpp}").o"
    echo "  CXX $(basename "$src")"
    # shellcheck disable=SC2086
    "$CXX" $CXXFLAGS -c "$src" -o "$OUT/$name"
    OBJS+=("$OUT/$name")
done

EXE="$OUT/FineTune.Engine.Tests.exe"
echo "  LINK $(basename "$EXE")"
"$CXX" -o "$EXE" "${OBJS[@]}"
rm -f "${OBJS[@]}"

echo
"$EXE" "$@"
