<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Thanks for contributing to FineTune for Windows! Please read CONTRIBUTING.md first. -->

## What does this change?

<!-- One or two sentences. Link the issue it fixes: "Fixes #123". -->

## Why?

<!-- The problem, and why this is the right fix. For behaviour changes, say how it matches (or
     intentionally differs from) upstream ronitsingh10/FineTune. -->

## How was it tested?

<!-- Commands you ran and what you checked by hand (Windows build, audio hardware, Tier A/B). -->

- [ ] `ctest` (native engine) / `bash tests/FineTune.Engine.Tests/run_local_tests.sh`
- [ ] `dotnet test tests/FineTune.App.Tests`
- [ ] Manual test on Windows __ (build ______), architecture: x64 / arm64
- [ ] Tier A (FineTune Audio Sink installed) / Tier B (driverless)

## Checklist

- [ ] New and changed source files carry the SPDX header and copyright line (`pwsh scripts/verify-licenses.ps1` passes).
- [ ] **Real-time safety**: nothing on a capture/render/`process()` path allocates, locks, logs, waits, throws or calls COM/WinRT/UI (see CONTRIBUTING.md, "Real-time safety rules").
- [ ] DSP constants match `docs/MASTER_PROMPT.md` exactly; any deviation is explained above.
- [ ] Changes to `FineTuneEngine.h` are additive only and documented in `docs/CONVENTIONS.md`.
- [ ] Builds for **x64 and arm64**; any SIMD path is guarded (`_M_X64`/`_M_IX86` SSE2, `_M_ARM64` NEON or scalar).
- [ ] `dotnet format FineTune.sln --verify-no-changes` is clean; C++ follows `.clang-format`.
- [ ] User-visible changes are listed under `## [Unreleased]` in `CHANGELOG.md`.
- [ ] Docs (README, `guide/`, `docs/`) are updated where behaviour changed.
- [ ] No third-party code copied; new dependencies are added to `THIRD_PARTY_NOTICES.md`.
- [ ] Screenshots are real captures (no mock-ups), if any are included.
