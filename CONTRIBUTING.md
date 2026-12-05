# Contributing to FineTune for Windows

Thank you for helping! FineTune for Windows is a GPL-3.0 port of
[ronitsingh10/FineTune](https://github.com/ronitsingh10/FineTune). The goal is functional,
mathematical and UX parity with the macOS original, built on native Windows audio APIs.

By participating you agree to the [Code of Conduct](CODE_OF_CONDUCT.md). Security problems go
through [SECURITY.md](SECURITY.md), never a public issue.

## Contents

- [Ways to contribute](#ways-to-contribute)
- [Before you start](#before-you-start)
- [Development setup](#development-setup)
- [Project layout and ownership](#project-layout-and-ownership)
- [Real-time safety rules](#real-time-safety-rules)
- [Coding conventions](#coding-conventions)
- [Tests](#tests)
- [Licensing, headers and third-party code](#licensing-headers-and-third-party-code)
- [Commits and pull requests](#commits-and-pull-requests)
- [Pull request checklist](#pull-request-checklist)
- [Releases](#releases)

## Ways to contribute

- **Report bugs** with the issue forms. Device problems (Bluetooth, USB DACs, HDMI/DisplayPort,
  DDC/CI) have their own form because the hardware details matter.
- **Test on real hardware**, especially arm64 devices, Bluetooth headsets, multi-device output
  and DDC/CI monitors, and report what works.
- **Fix bugs and close parity gaps.** Issues labelled `good first issue` and `help wanted` are
  a good place to start.
- **Improve the docs** in [`guide/`](guide/) and [`docs/`](docs/).
- **Capture real screenshots** following [`assets/screenshots/README.md`](assets/screenshots/README.md).

## Before you start

- For anything larger than a small fix, open or comment on an issue first so we can agree on
  the approach.
- **Parity first.** The authoritative behaviour and every constant (volume curve, EQ
  frequencies and presets, limiter threshold, loudness parameters, grace periods, UI tokens) is
  in [`docs/MASTER_PROMPT.md`](docs/MASTER_PROMPT.md), with additions in
  [`docs/SPEC_V2_ADDENDUM.md`](docs/SPEC_V2_ADDENDUM.md). Do not "tune" constants without
  discussion; they exist to match the original.
- Read [`docs/CONVENTIONS.md`](docs/CONVENTIONS.md) (naming, namespaces, file ownership) and
  [`docs/architecture.md`](docs/architecture.md) (tiers, threads, CrashGuard).

## Development setup

Full instructions are in [`docs/BUILDING.md`](docs/BUILDING.md). In short:

- Windows 10 21H2+ (Windows 11 recommended; Tier A needs build 20348+), x64 or arm64.
- Visual Studio 2022 17.10+ with *Desktop development with C++* (MSVC v143, plus the ARM64
  build tools for arm64), Windows 11 SDK 10.0.22621+, .NET 8 SDK, CMake 3.28+.
- Optional: WDK matching your SDK for the FineTune Audio Sink driver.

```powershell
# Native engine + tests (Developer PowerShell for VS 2022)
cmake -S . -B build/engine/x64/Debug -G Ninja -DCMAKE_BUILD_TYPE=Debug -DFINETUNE_BUILD_TESTS=ON
cmake --build build/engine/x64/Debug
ctest --test-dir build/engine/x64/Debug --output-on-failure

# App + managed tests
dotnet build FineTune.sln -c Debug -p:Platform=x64 "-p:FineTuneEngineBinDir=$PWD\build\engine\x64\Debug"
dotnet test tests/FineTune.App.Tests
```

No Visual Studio? The portable DSP code also builds with g++ (C++17):
`bash tests/FineTune.Engine.Tests/run_local_tests.sh`.

## Project layout and ownership

| Path | What lives there |
|---|---|
| `src/FineTune.Engine/` | C++20 native engine (`FineTune.Engine.dll`). `include/FineTuneEngine.h` is the stable C ABI. |
| `src/FineTune.Engine/{dsp,loudness}` | Portable real-time DSP (must also compile with g++ `-std=c++1z`). |
| `src/FineTune.Engine/{wasapi,tap,ddc,keys}` | Windows audio, process-loopback taps, DDC/CI, media keys. |
| `src/FineTune.Core/` | UI-free C# models and services (`net8.0`), unit-tested. |
| `src/FineTune.App/` | WinUI 3 tray app (`FineTune.exe`). |
| `src/FineTune.VirtualSink/` | Optional WaveRT render-only driver + `FineTuneSinkSetup.exe`. |
| `tests/` | `FineTune.Engine.Tests` (C++, `ft_test.h`) and `FineTune.App.Tests` (xUnit). |
| `scripts/`, `packaging/`, `.github/` | Licence checks, release packaging, winget/Scoop templates, CI. |

## Real-time safety rules

Audio runs on native capture and render threads with MMCSS priority. A single page fault, lock
or allocation there can cause an audible glitch. These rules are **non-negotiable** and are
checked in review:

1. **No heap allocation** on a real-time path: no `new`/`delete`, `malloc`, `std::vector`
   growth, `std::string`, `std::function` construction or exceptions inside `process()`,
   capture callbacks, render callbacks or anything they call. Size every buffer in `prepare()`.
2. **No locks or waits**: no `std::mutex`, critical sections, `WaitForSingleObject` (except the
   thread's own event wait at the top of its loop), condition variables or spin-waits on other
   threads.
3. **No logging, I/O, COM, WinRT or UI calls** on real-time threads. Report state through
   atomics that a non-real-time thread polls.
4. **Publish settings, never share them.** Build an immutable settings/coefficient object on the
   worker thread, publish it with `std::atomic<T*>::exchange` (release), read it once per buffer
   with `load(acquire)`, and retire the old object through `DeferredDeleter` with the **500 ms**
   grace period.
5. **Do not clear filter state on parameter changes.** Only reset delay lines on `prepare()`,
   sample-rate changes or NaN/Inf recovery, so slider drags never click.
6. **Bounded output.** Keep the NaN/Inf guard and the soft limiter last in the chain; output must
   stay within ±1.0 for any finite input.
7. **No double taper.** Never apply the `x²` `VolumeMapping` to hardware or DDC/CI endpoint
   volume; only to app sliders and the software volume tier.
8. **Never leave apps silent.** Any code that routes an app to the FineTune Audio Sink must
   journal it first (CrashGuard) and restore it on teardown.
9. **x64 and arm64.** Guard SIMD with `_M_X64`/`_M_IX86` (SSE2) and `_M_ARM64` (NEON) and keep a
   scalar fallback; no AVX-only code without runtime dispatch.
10. **Managed code never touches audio buffers.** The app talks to the engine only through
    `IAudioEngine` / the C ABI; engine callbacks are marshalled to the UI dispatcher.

If you are unsure whether something is real-time safe, ask in the PR. Reviewers will.

## Coding conventions

- **C++**: C++20, namespace `ft` (`ft::dsp`, `ft::loudness`, `ft::wasapi`, `ft::tap`, ...), one
  class per `.h`/`.cpp` pair named after the class, `.clang-format` formatting, `/W4` clean
  (CI builds with warnings as errors). Use `ft::kPi` from `dsp/MathConstants.h`.
- **C#**: .NET 8, nullable enabled, file-scoped namespaces, CommunityToolkit.Mvvm for view
  models. Pure logic goes into `FineTune.Core` so it can be unit-tested; WinUI/Win32 code goes
  into `FineTune.App`. Run `dotnet format FineTune.sln` before pushing.
- **C ABI**: changes to `FineTuneEngine.h` are **additive only** (new functions, new enum
  values, new trailing struct fields guarded by a size/version field) and must be documented in
  `docs/CONVENTIONS.md`. Bump `FT_ENGINE_ABI_VERSION` only for breaking changes, which need
  maintainer agreement.
- **Line endings** are normalised by `.gitattributes`; editors pick up `.editorconfig`.

## Tests

- Every DSP change needs tests in `tests/FineTune.Engine.Tests` (the self-contained `ft_test.h`
  framework; no external downloads). Cover the math (against the spec constants), stability
  (NaN/Inf, Nyquist, extreme gains) and real-time behaviour where practical.
- Every `FineTune.Core` change needs xUnit tests in `tests/FineTune.App.Tests` (settings
  migrations, URL handling, AutoEQ parsing/search, shortcuts, target-app resolution, ...).
- UI and device-level changes: describe the manual test in the PR, including Windows build,
  architecture and engine tier (driverless or full DSP).

## Licensing, headers and third-party code

- FineTune for Windows is **GPL-3.0-or-later**. By contributing you agree that your
  contribution is licensed under the same terms.
- **Every source file** starts with the SPDX header and copyright line:

  ```cpp
  // SPDX-License-Identifier: GPL-3.0-or-later
  // Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
  ```

  Use `<!-- ... -->` in XAML/XML and `# ...` in PowerShell, YAML and shell scripts.
  `pwsh scripts/verify-licenses.ps1` checks this (CI runs it on every PR).
- **Do not copy code** from other projects, including the design references listed in
  [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md) (EarTrumpet, SoundSwitch, Windows samples,
  sysvad, PowerToys, Files). Study the technique, then write your own implementation. MS-PL code
  (sysvad) cannot be relicensed under the GPL at all.
- **New dependencies** need a section in `THIRD_PARTY_NOTICES.md`; the licence check fails when
  a NuGet package is not listed there.
- **Screenshots** must be real captures of the running app, never mock-ups presented as real.

## Commits and pull requests

- Branch from `main`; keep PRs focused on one change.
- Write commit messages in the imperative (`engine: guard EQ bands above Nyquist`); prefix with
  the area (`engine`, `dsp`, `app`, `ui`, `driver`, `ci`, `docs`, `packaging`).
- Add user-visible changes to `CHANGELOG.md` under `## [Unreleased]`.
- CI must be green: engine (x64 + arm64, Release + Debug), app (x64 + arm64), licence checks,
  CodeQL, and the docs checks when Markdown or workflows change.

## Pull request checklist

Copy of the checklist in the PR template. Your PR is ready for review when:

- [ ] It builds for **x64 and arm64** and all CI jobs pass.
- [ ] Native tests (`ctest`) and managed tests (`dotnet test`) pass, and new behaviour has tests.
- [ ] Real-time paths follow every [real-time safety rule](#real-time-safety-rules).
- [ ] DSP constants and behaviour match `docs/MASTER_PROMPT.md`; deviations are explained.
- [ ] `FineTuneEngine.h` changes are additive and documented in `docs/CONVENTIONS.md`.
- [ ] New source files have the SPDX header and copyright line; `scripts/verify-licenses.ps1` passes.
- [ ] `dotnet format FineTune.sln --verify-no-changes` is clean and C++ follows `.clang-format`.
- [ ] No copied third-party code; new dependencies are listed in `THIRD_PARTY_NOTICES.md`.
- [ ] `CHANGELOG.md` and the docs are updated for user-visible changes.

## Releases

Maintainers release by pushing a tag `vX.Y.Z` (or `vX.Y.Z-beta.N`). The release workflow stamps
the version, builds and tests both architectures, signs when a certificate is configured, packs
the Velopack installers and update feeds, uploads checksums and provenance attestations, and
updates winget and Scoop. To reproduce a release locally:

```powershell
pwsh scripts/package-release.ps1 -Version 1.0.0 -Arch x64
```

See [`docs/BUILDING.md`](docs/BUILDING.md#releasing) for details.
