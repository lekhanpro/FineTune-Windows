<p align="center">
  <img src="assets/icon.png" width="128" height="128" alt="FineTune icon">
</p>

<h1 align="center">FineTune for Windows</h1>

<p align="center">
  <strong>Per-app volume, EQ, boost, AutoEQ and output routing for Windows 10 and 11, right from the system tray.</strong>
</p>

<p align="center">
  <a href="https://github.com/lekhanpro/FineTune-Windows/actions/workflows/ci.yml"><img src="https://github.com/lekhanpro/FineTune-Windows/actions/workflows/ci.yml/badge.svg?branch=main" alt="CI"></a>
  <a href="https://github.com/lekhanpro/FineTune-Windows/actions/workflows/codeql.yml"><img src="https://github.com/lekhanpro/FineTune-Windows/actions/workflows/codeql.yml/badge.svg?branch=main" alt="CodeQL"></a>
  <a href="https://github.com/lekhanpro/FineTune-Windows/releases"><img src="https://img.shields.io/github/v/release/lekhanpro/FineTune-Windows?include_prereleases&amp;sort=semver" alt="Latest release"></a>
  <a href="https://github.com/lekhanpro/FineTune-Windows/releases"><img src="https://img.shields.io/github/downloads/lekhanpro/FineTune-Windows/total" alt="Downloads"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-GPL--3.0--or--later-blue" alt="License: GPL-3.0-or-later"></a>
  <img src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D4" alt="Platform: Windows 10 and 11">
  <img src="https://img.shields.io/badge/arch-x64%20%7C%20arm64-555" alt="Architectures: x64 and arm64">
</p>

FineTune for Windows is a free, open-source port of
**[FineTune](https://github.com/ronitsingh10/FineTune) by Ronit Singh**, the macOS menu-bar audio
mixer. It aims for functional, mathematical and UX parity with the original: the same
square-law volume curve, the same 10-band EQ and 20 presets, the same AutoEQ headphone
correction, the same ISO 226:2023 loudness compensation and BS.1770 loudness equalization, the
same device-priority logic and the same keyboard-driven popup, rebuilt on native Windows audio
APIs (C++20 / WASAPI) with a WinUI 3 interface in a **Material 3 Expressive** visual language
(Google Pixel / Material You style).

On top of the macOS feature set, the Windows port adds a local **Jam Room** (play an instrument
through your PC with monitoring, effects, metronome, tuner and recording), **Scenes** (saved
mixes), a **live spectrum analyser** behind the EQ, a **per-app recorder** and a **sleep timer**.

> [!NOTE]
> **Credit where it is due.** FineTune was designed and written by Ronit Singh for macOS. This
> repository re-implements it for Windows; the product, DSP and UX design belong to the original
> project. Please report Windows problems here, not upstream. If FineTune is useful to you,
> consider [supporting the original author on Ko-fi](https://ko-fi.com/ronitsingh10).

## Contents

- [Screenshots](#screenshots)
- [Install](#install)
- [Quick start](#quick-start)
- [How it works](#how-it-works)
- [Feature catalog](#feature-catalog)
- [Windows-only extras](#windows-only-extras)
- [Keyboard shortcuts](#keyboard-shortcuts)
- [Documentation](#documentation)
- [Build from source](#build-from-source)
- [Contributing](#contributing)
- [Credits and attribution](#credits-and-attribution)
- [Licence](#licence)

## Screenshots

Screenshots are **coming soon**. They will be real captures of the app, taken as described in
[assets/screenshots/README.md](assets/screenshots/README.md); this README will not show mock-ups.

## Install

FineTune runs on **Windows 10 21H2 (build 19044) or later**, on **x64** and **arm64** PCs. It is
self-contained: no .NET or Windows App SDK runtime needs to be installed.

### Installer or portable zip

Download from [Releases](https://github.com/lekhanpro/FineTune-Windows/releases/latest):

| File | Use it when |
|---|---|
| `FineTuneSetup-win-x64.exe` / `FineTuneSetup-win-arm64.exe` | You want a normal per-user install with **automatic updates** (Velopack). No administrator rights needed. |
| `FineTune-<version>-win-<arch>-portable.zip` | You want to unzip and run `FineTune.exe` anywhere. Updates are manual. |
| `FineTuneVirtualSink-<version>-win-<arch>.zip` | Optional driver for the full DSP engine (see below). Usually installed from inside the app. |
| `SHA256SUMS.txt` | Checksums; releases also carry GitHub build-provenance attestations. |

Not sure which architecture you have? **Settings > System > About > System type**.

The binaries are not code-signed yet, so Windows SmartScreen may warn on first run
(**More info > Run anyway**). The driver zip is only attached once the driver builds in CI;
the first release ships without it.

### Package managers (coming soon)

winget (`lekhanpro.FineTune`) and a Scoop bucket are prepared under `packaging/` but are not
published yet. Until they are, install from Releases.

### Optional: the full DSP engine

Everything that changes the sound itself (boost, per-app EQ, AutoEQ, loudness, multi-device
output) needs Windows build **20348 or later** (Windows 11) and the small **FineTune Audio
Sink** driver. Install it from **Settings > Audio > Enable Full DSP Engine**; it asks for
administrator rights once. Without it, FineTune runs in *driverless mode*, which already covers
per-app volume, mute, meters, single-device routing, device management, media keys, hotkeys and
URL scripting. See [How it works](#how-it-works).

## Quick start

1. **Start FineTune.** It lives in the system tray (on Windows 11, turn it on under
   *Settings > Personalization > Taskbar > Other system tray icons* to keep it visible).
2. **Click the tray icon** to open the popup. The **Output** tab lists your devices, the apps
   below list everything that is playing audio.
3. **Drag an app's slider** to set its volume, click its icon to bring the app to the front, or
   press the **chevrons** to boost it 2×, 3× or 4×.
4. **Route an app**: click the device picker on its row and choose a device, or switch to
   **Multi** to play it on several devices at once.
5. **Shape the sound**: click **EQ** on an app row for the 10-band EQ and presets, or the
   **wand** on your headphones for [AutoEQ correction](guide/autoeq.md).
6. **Set device priorities**: click the **pencil** for Edit Mode, then drag devices into the
   order you want. FineTune switches to the best connected device automatically.
7. **Use the keyboard**: arrow keys move and adjust, digits type a percentage, `M` mutes,
   `Esc` closes. Open **Settings** (gear) to take over the volume keys and record global hotkeys.

## How it works

On macOS, FineTune captures each app's audio and silences the original in one step. Windows has
no such API, so FineTune for Windows runs in one of two tiers:

```mermaid
flowchart LR
    subgraph B["Tier B: driverless (out of the box)"]
        AppB["App"] -->|plays| SpkB["Your device"]
        EngB["FineTune engine"] -. "per-app volume, mute,<br/>meters, routing" .-> AppB
    end
    subgraph A["Tier A: full DSP (FineTune Audio Sink installed)"]
        AppA["App"] -->|plays into| Sink["FineTune Audio Sink<br/>(silent)"]
        AppA -->|process loopback capture| DSP["Real-time DSP<br/>gate, volume and boost, EQ,<br/>AutoEQ, loudness, limiter"]
        DSP --> D1["Device 1"]
        DSP --> D2["Device 2 ... N"]
    end
```

- **Tier B (driverless)** controls apps through Windows' own audio sessions: per-app volume (with
  FineTune's perceptual curve) and mute, live meters, and routing each app to one device.
- **Tier A (full DSP)** points each managed app at the silent *FineTune Audio Sink*, captures the
  app's audio, runs FineTune's real-time DSP chain on it and plays the result on one or several
  real devices. The audio path is native C++ that never allocates, locks or logs.
- **CrashGuard** journals every app routed to the sink and restores it on exit, on the next
  start, or on uninstall, so an app is never left silent.

The full design, with thread model, CrashGuard flow and the native C ABI, is in
[docs/architecture.md](docs/architecture.md).

## Feature catalog

| Feature | macOS (original) | Windows Tier A (full DSP) | Windows Tier B (driverless) |
|---|:---:|:---:|:---:|
| Per-app volume 0-100 % (square-law curve, 50 % ≈ -12 dB) | ✅ | ✅ | ✅ |
| Per-app mute and live VU meters | ✅ | ✅ | ✅ |
| Pinned apps, ignored apps, configure apps before they play | ✅ | ✅ | ✅ |
| Digital boost 2× / 3× / 4× with transparent soft limiter | ✅ | ✅ | ❌ needs sample access |
| Per-app 10-band EQ, 20 presets in 5 categories, user presets | ✅ | ✅ | ❌ needs sample access |
| Per-device AutoEQ correction (live catalog, fuzzy search, favourites, import) | ✅ | ✅ | ❌ needs sample access |
| ISO 226:2023 loudness compensation + BS.1770 loudness equalization | ✅ | ✅ | ❌ needs sample access |
| Route an app to one device | ✅ | ✅ | ✅ |
| Play an app on several devices at once (drift-compensated) | ✅ | ✅ | ❌ needs sample access |
| Set default output and input device | ✅ | ✅ | ✅ |
| Device priority, auto-switch, fallback and restore, disconnect alerts | ✅ | ✅ | ✅ |
| Input device lock | ✅ | ✅ | ✅ |
| Hardware device volume (no double taper) | ✅ | ✅ | ✅ |
| DDC/CI monitor speaker volume (VCP 0x62) | ✅ | ✅ | ✅ |
| Software device volume | ✅ | ✅ | ⚠️ only for apps FineTune processes |
| Device inspector: format, sample rate, device ID, exclusive-mode warning | ✅ | ✅ | ✅ |
| Bluetooth paired devices with Connect | ✅ | ✅ | ✅ |
| Volume keys with Tahoe or Classic HUD, hidden over full-screen apps | ✅ | ✅ | ✅ |
| Global hotkeys with smart target-app resolution | ✅ | ✅ | ✅ |
| `finetune://` URL scheme | ✅ | ✅ | ✅ |
| Alert (system sounds) volume | ✅ | ✅ | ✅ |
| Separate system-sounds output device | ✅ | ⚠️ follows the Windows default device | ⚠️ follows the Windows default device |
| Tray popup, full keyboard navigation, 3 sizes, themes, 5 tray icon styles | ✅ | ✅ | ✅ |
| Launch at login, automatic updates | ✅ | ✅ | ✅ |
| Material 3 Expressive design, dynamic colour from the Windows accent or a chosen seed | — | ✅ | ✅ |
| Jam Room: live input monitoring, gain, noise gate, EQ, room reverb, backing-track ducking | — | ✅ | ✅ |
| Jam Room: metronome with tap tempo and count-in, chromatic tuner, WAV recording | — | ✅ | ✅ |
| Scenes: save and recall whole mixes, `finetune://scene?name=`, auto-apply per device | — | ✅ | ✅ |
| Live 48-bar spectrum analyser behind the EQ sliders | — | ✅ | ✅ (process loopback) |
| Per-app recorder to WAV (32-bit float) | — | ✅ | ✅ (process loopback) |
| Sleep timer with a 60 s fade to silence | — | ✅ | ✅ |

In driverless mode, features that need audio samples show an inline badge with a one-click
**Enable Full DSP Engine** action.

**Under the hood**, with the constants taken directly from the original:

- Volume `gain = slider²`; boost multiplies after the curve; hardware and DDC/CI volume are never
  double-tapered.
- EQ: 10 RBJ peaking biquads (31.25 Hz - 16 kHz, Q 1.4, ±12 dB), bands at or above Nyquist bypassed,
  filter state kept across slider drags so changes never click.
- AutoEQ: up to 10 PK/LS/HS filters with preamp, bilinear pre-warping when the device does not
  run at the profile's 48 kHz.
- Loudness equalization: K-weighted 400 ms RMS detector, soft-knee gain computer (target -12,
  +6/-4 dB), slow gain smoothing. Loudness compensation: ISO 226:2023 contours fitted to four
  biquads, driven by device × app volume.
- Soft limiter: transparent below 0.95, asymptotic above, output always within ±1.0.

## Windows-only extras

- **Material 3 Expressive design.** Every surface (popup, settings, HUDs, tray menu and the new
  screens) uses FineTune's own Material 3 control library: thick rounded sliders with stop
  indicators, shape-morphing buttons, spring motion (respects *Animation effects off*), Roboto Flex
  type and Material Symbols icons. Colours come from a C# port of material-color-utilities (HCT,
  tonal palettes, Tonal Spot / Expressive schemes) seeded from the Windows accent or one of six
  swatches under **Settings → Appearance → Color**.
- **Jam Room.** A third popup tab (and a 720 × 520 pop-out window) for playing an instrument or
  singing through your PC: capture device and channel, input gain (±24 dB), noise gate, 10-band EQ,
  room reverb, monitoring on any output with a latency readout, a backing app with level, mute and
  automatic ducking while you play, a metronome (30-300 BPM, tap tempo, 2/4 3/4 4/4 6/8, accent,
  count-in), a YIN chromatic tuner (A4 = 415-466 Hz) and WAV recording of input, backing or the mix
  to `Music\FineTune Jams`. Works without the driver. Local only: online jamming is a possible
  future phase.
- **Scenes.** Save the current mix (app volumes, mutes, boosts, EQ, routing, device defaults and
  volumes, loudness) as a named scene with an icon; recall it from the header chip, from
  `finetune://scene?name=<name>`, or automatically when a chosen output device becomes the default.
- **Spectrum analyser.** A 48-bar log-spaced live spectrum drawn behind the EQ band sliders while
  the panel is open (post-EQ in Tier A, process loopback in Tier B).
- **Per-app recorder.** Record any app's audio to a WAV file from the app row's menu; a header
  chip shows the running recording and stops it.
- **Sleep timer.** 15/30/45/60/90 minutes or custom, from the header overflow menu; the last
  60 seconds fade everything FineTune manages to silence, shown by a wavy progress chip.

## Keyboard shortcuts

### In the popup

| Key | Action |
|---|---|
| `↑` / `↓` | Move the selection across devices and apps (the first press selects the default device) |
| `←` / `→` | Lower / raise the selected row's volume by one step (`Shift` = 2× step) |
| `0`-`9` | Type a percentage; `Backspace` deletes a digit, `Enter` commits, `Esc` cancels |
| `M` | Mute / unmute the selected row |
| `Enter` / `Space` | Device: make it the default and close the popup. App: open / close its EQ |
| `Tab` | Switch between the Output and Input tabs (on a device row) |
| `Esc` | Layered: cancel typing, close the inspector, leave Edit Mode, close the EQ, close the popup |
| `Ctrl+Q` | Quit FineTune |

### Anywhere

| Shortcut | Action |
|---|---|
| Volume Up / Down / Mute keys | With **Media Keys Control** on: change the default device's volume with a FineTune HUD |
| *Toggle FineTune Popup* | Open or close the popup, also over full-screen apps |
| *App Volume Up / Down* | Change the volume of the app you are using (hold to repeat) |
| *App Mute Toggle* | Mute / unmute the app you are using |

Global hotkeys are recorded in **Settings > Shortcuts**. The step size (Coarse 12.5 %, Normal
6.25 %, Fine 3.13 %, Extra-Fine 1.56 %) applies to media keys, hotkeys and the popup arrows.
"The app you are using" is the foreground app if it is playing audio, otherwise the last app you
controlled, otherwise the first app that is playing.

### Scripting

```powershell
Start-Process "finetune://set-volumes?app=spotify.exe&volume=40&app=discord.exe&volume=80"
Start-Process "finetune://toggle-mute?app=msedge.exe"
```

All commands and parameters are in the [URL scheme guide](guide/url-schemes.md).

## Documentation

| Document | What is in it |
|---|---|
| [guide/autoeq.md](guide/autoeq.md) | Choosing, importing and understanding AutoEQ profiles |
| [guide/url-schemes.md](guide/url-schemes.md) | The `finetune://` commands with examples for PowerShell, AutoHotkey and Stream Deck |
| [guide/troubleshooting.md](guide/troubleshooting.md) | Silent apps, missing devices, media keys, DDC/CI, Bluetooth, multi-device |
| [docs/architecture.md](docs/architecture.md) | Two-tier engine, DSP chain, thread model, CrashGuard, C ABI, packaging |
| [docs/BUILDING.md](docs/BUILDING.md) | Building, testing, packaging and driver test-signing |
| [CHANGELOG.md](CHANGELOG.md) | Release history |
| [SECURITY.md](SECURITY.md) | Reporting vulnerabilities, verifying downloads |

Files FineTune creates: settings in `%LOCALAPPDATA%\FineTune\settings.json`, AutoEQ cache in
`%LOCALAPPDATA%\FineTune\AutoEQ\`, the CrashGuard journal
`%LOCALAPPDATA%\FineTune\active_tapped_pids.json` and logs in `%LOCALAPPDATA%\FineTune\Logs\`.

## Build from source

Requirements: Visual Studio 2022 17.10+ (C++ desktop workload, ARM64 tools for arm64), Windows 11
SDK, .NET 8 SDK, CMake 3.28+. In a Developer PowerShell for VS 2022:

```powershell
git clone https://github.com/lekhanpro/FineTune-Windows.git
cd FineTune-Windows

# Native engine + C++ tests
cmake -S . -B build/engine/x64/Release -G Ninja -DCMAKE_BUILD_TYPE=Release -DFINETUNE_BUILD_TESTS=ON
cmake --build build/engine/x64/Release
ctest --test-dir build/engine/x64/Release --output-on-failure

# App + xUnit tests
dotnet build FineTune.sln -c Release -p:Platform=x64 "-p:FineTuneEngineBinDir=$PWD\build\engine\x64\Release"
dotnet test tests/FineTune.App.Tests -c Release

# Installer, update feed, portable zip and checksums in dist/
pwsh scripts/package-release.ps1 -Arch x64
```

arm64 builds, the driver, signing and releasing are covered in
[docs/BUILDING.md](docs/BUILDING.md).

```text
src/FineTune.Engine/        C++20 native engine; include/FineTuneEngine.h is the C ABI
src/FineTune.Core/          UI-free C# models and services (net8.0), unit-tested
src/FineTune.App/           WinUI 3 tray app (FineTune.exe)
src/FineTune.VirtualSink/   optional WaveRT driver + FineTuneSinkSetup.exe
tests/                      C++ engine tests (ctest) and xUnit tests
scripts/                    licence check, release packaging, icon generator
packaging/                  winget and Scoop templates
guide/, docs/               user guides and developer documentation
```

## Contributing

Contributions are welcome: bug reports, hardware testing (especially arm64, Bluetooth and DDC/CI
monitors), fixes, docs and real screenshots. Please read [CONTRIBUTING.md](CONTRIBUTING.md),
including the real-time safety rules, and the [Code of Conduct](CODE_OF_CONDUCT.md).

## Credits and attribution

- **[FineTune](https://github.com/ronitsingh10/FineTune)** by **Ronit Singh**: the original macOS
  app, its design, DSP and UX. GPL-3.0. [Support the author](https://ko-fi.com/ronitsingh10).
- **[AutoEq](https://github.com/jaakkopasanen/AutoEq)** by Jaakko Pasanen and the measurement
  communities behind it: headphone correction data, downloaded at runtime (MIT).
- Built with the [Windows App SDK](https://github.com/microsoft/WindowsAppSDK),
  [CommunityToolkit](https://github.com/CommunityToolkit) and
  [Velopack](https://github.com/velopack/velopack); tested with xUnit and coverlet.
- Design references (techniques studied, no code copied):
  [EarTrumpet](https://github.com/File-New-Project/EarTrumpet),
  [SoundSwitch](https://github.com/Belphemur/SoundSwitch), the Windows
  [ApplicationLoopback](https://github.com/microsoft/Windows-classic-samples/tree/main/Samples/ApplicationLoopback)
  and [sysvad](https://github.com/microsoft/Windows-driver-samples/tree/main/audio/sysvad) samples,
  [PowerToys](https://github.com/microsoft/PowerToys) and [Files](https://github.com/files-community/Files).

Full details and licences: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

Windows, WASAPI and WinUI are trademarks of Microsoft Corporation. This project is not affiliated
with or endorsed by Microsoft, or by the authors of the projects above.

## Licence

FineTune for Windows is free software: you can redistribute it and/or modify it under the terms
of the **GNU General Public License** as published by the Free Software Foundation, either
**version 3** of the License, or (at your option) any later version. It is distributed in the
hope that it will be useful, but WITHOUT ANY WARRANTY. See [LICENSE](LICENSE).

Copyright (C) 2026 FineTune for Windows contributors. Derived from
[ronitsingh10/FineTune](https://github.com/ronitsingh10/FineTune), © 2026 Ronit Singh, GPL-3.0.
