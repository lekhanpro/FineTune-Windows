<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
# Design: Material 3 Expressive redesign, Jam Room and new features

Date: 2026-12-06 · Status: approved by user ("implement the new design and test it"); items marked *(call)* are the orchestrator's decisions, open to override.

## Intent
The user wants FineTune for Windows to keep **full UI/feature parity with macOS FineTune** (ronitsingh10/FineTune), re-skinned in a **Material 3 Expressive, Google-Pixel-like** visual language, plus a **Jamming Room** and more features. It must be built **and tested**, including visually.

## Goals
1. Parity audit against the upstream SwiftUI views; close every gap in layout/behaviour (parity of *function and structure*, not of macOS look).
2. Material 3 Expressive design system replacing the Fluent/acrylic look everywhere (popup, settings, HUDs, tray menu, new screens).
3. Jam Room (local) *(call)*.
4. New features *(call)*: Scenes, live spectrum analyser, per-app recorder, sleep timer.
5. Verified: unit tests (native + managed), app builds, and an off-screen screenshot mode whose PNGs are inspected and fixed.

## Non-goals / anti-goals
- No networked/online jamming (would need servers/accounts) — documented as future phase.
- No pixel-art look (interpretation: "Pixel" = Google Pixel / Material You).
- Must not regress audio RT invariants, Tier B driverless mode, CrashGuard, keyboard navigation, or accessibility (contrast ≥ 4.5:1 for text, focus visuals, Narrator names).
- No windows popping onto the user's desktop during tests; no app that requires a separately installed Windows App Runtime (always self-contained).

## Constraints
- C: ~1.8 GB free. Only the build/test agents build FineTune.App (x64 Debug only), and delete bin/obj afterwards. Keep ≥ 800 MB free.
- Toolchains: `D:\FineTune-cache\tools\dotnet` (.NET 8), `D:\FineTune-cache\tools\llvm-mingw` (clang 23, C++20 syntax/link checks), `C:\MinGW` g++ 6.3 for portable DSP tests. NuGet cache `D:\FineTune-cache\nuget` (see docs/CONVENTIONS.md).
- Licences: everything GPL-3.0-compatible; record new assets/ports in THIRD_PARTY_NOTICES.md.

## Approaches considered
- **A. Restyle via XAML resources only** (override WinUI control templates/brushes). Cheap, but WinUI's stock controls can't do M3 Expressive shapes/motion (thick tracks with stop indicators, shape morphing, springs) → looks half-Fluent. Rejected.
- **B. Own M3 control library in FineTune.App/Material (chosen)**: custom templated controls + Composition spring animations + tonal palette engine; existing views re-composed on them. More work, faithful result.
- **C. Switch UI framework** (Avalonia/Flutter/web). Throws away working WinUI app, tray/HUD integration. Rejected.

## Design decisions
### Material 3 Expressive design system (`src/FineTune.App/Material/`, namespace `FineTune.Material`)
- **Color**: port of material-color-utilities (Apache-2.0) essentials to C# in `src/FineTune.Core/Material/` (pure, unit-tested): HCT, TonalPalette, SchemeTonalSpot + SchemeExpressive, light/dark. Seed = Windows accent (`UISettings`), or user-chosen seed in Settings → Appearance (new "Color" picker with 6 swatches + "Windows accent"). Exposes all M3 roles (primary/onPrimary/primaryContainer/…/surfaceContainerLowest…Highest/outline/outlineVariant/inverse*/error*).
- **Shape scale**: extra-small 4, small 8, medium 12, large 16, large-increased 20, extra-large 28, extra-large-increased 32, extra-extra-large 48, full (pill). Popup window 28; rows/cards 20; buttons full.
- **Typography**: Roboto Flex (OFL, bundled `assets/fonts`), M3 type scale incl. Expressive "emphasized" variants (display/headline/title/body/label × L/M/S). Percentages use tabular figures.
- **Icons**: Material Symbols Rounded (Apache-2.0, bundled font; FILL axis 0/1 for selected state).
- **Motion**: spring tokens (Expressive): fast-spatial (damping 0.9, stiffness 1400), default-spatial (0.9, 700), slow-spatial (0.9, 300), fast-effects/default-effects (1.0, 3800/1600). Implemented with Composition `SpringScalarNaturalMotionAnimation`/`SpringVector3NaturalMotionAnimation`. Respect "Animation effects off" (UISettings.AnimationsEnabled).
- **Controls** (`FineTune.Material`): `M3Slider` (16 dp thick rounded track, inactive track gap around handle, 4 dp stop indicator dots, handle width shrinks on press, value label bubble, wheel/keyboard), `M3VerticalSlider` (EQ bands), `M3Switch` (icon thumb), `M3Button` (filled/tonal/outlined/text/elevated; press = shape morph full→medium corner), `M3IconButton` (standard/filled/tonal/outlined, toggle with shape morph round↔square), `M3SegmentedButtonGroup` (connected button group, Expressive), `M3Card` (filled/elevated/outlined), `M3Chip` (assist/filter), `M3FAB`/extended FAB, `M3LoadingIndicator` (morphing shapes), `M3WavyProgress` (wavy linear progress, used for recording/sleep timer), `M3NavigationRail` (settings window), `M3Tooltip`, `M3Dialog`, `M3Menu`. Elevation via tonal surface containers (+ subtle shadow on levels 1–3).
- **Surfaces**: popup = `surfaceContainer` solid (optional Mica-tint toggle "Translucent background" off by default), rows `surfaceContainerHigh` on hover/focus, selected device row `secondaryContainer`, mute = `error`.
- **VU meter**: keep spec ballistics/thresholds; render as 8 rounded pills, colours from tonal palette mapped to green/yellow/orange/red semantic custom colors harmonized to seed.
- **HUDs**: Tahoe → M3 "expressive volume" pill (300×72, radius 36, big icon button + M3Slider); Classic → 200×200 radius 48 with 16 rounded tiles.
- **Gallery**: `--gallery` debug page showing every control in light/dark.

### Parity
Agent fetches upstream SwiftUI sources (raw.githubusercontent.com/ronitsingh10/FineTune) and writes `docs/UI_PARITY.md`: per upstream view → our counterpart, missing elements/behaviours. UI agents close every gap.

### Jam Room *(call: local)*
Popup gets a third header tab "Jam" (icon `piano`/`music_note`) plus a pop-out `JamRoomWindow` (720×520).
- **Input**: pick capture device + channel (mono L/R/stereo), input gain (−24…+24 dB), noise gate (threshold), 10-band EQ (reuse EQProcessor), optional "room" reverb (simple Freeverb-style, mix 0–100%) *(call)*, monitor on/off, monitor output device, monitor level, latency readout (capture+render buffer ms).
- **Backing track**: choose any playing app; its level + mute in-room; "Duck backing while I play" (sidechain from input level, −0…−18 dB, 50 ms/400 ms).
- **Metronome**: 30–300 BPM, tap tempo, 2/4 3/4 4/4 6/8, accent first beat, click sound (synth), level, visual beat pulse (M3 expressive shape morph per beat), count-in for recording.
- **Tuner**: YIN pitch detection on input (non-RT thread from ring buffer), note name/octave/cents, ±50 cent gauge, A4 = 415–466 Hz (default 440).
- **Recording**: record input, backing, or mix to WAV (32-bit float, device rate) under `%USERPROFILE%\Music\FineTune Jams\` with timestamp names; elapsed time, wavy progress, "Open folder".
- Engine: monitoring path capture → JamDspChain (gain, gate, EQ, reverb, metronome mix) → low-latency render (IAudioClient3 min period). Backing app via ProcessLoopbackTap (works in Tier B too); recording writer thread drains SPSC ring → WAV (no file I/O on RT thread).
- Works in Tier B (no driver needed); if latency > 30 ms show tip "Use a wired device / exclusive-capable interface".

### Other new features *(call)*
- **Scenes**: save current mix (app volumes/mutes/boosts/EQ/routing, device defaults & volumes, loudness toggle) as named scene with icon; recall from popup header chip menu or `finetune://scene?name=`; optional auto-apply when a given output device becomes default. Settings schema v13 (additive) `scenes`, `activeScene`.
- **Live spectrum analyser**: 48-bar log-spaced spectrum behind the EQ band sliders (per-app, from tap post-EQ in Tier A; from process loopback in Tier B), 30 fps while panel open only.
- **Per-app recorder**: record button in AppRow overflow menu → WAV of that app's audio via process loopback (Tier A and B), recording indicator chip in header, stop from chip.
- **Sleep timer**: header overflow → 15/30/45/60/90 min or custom; last 60 s fade all managed apps and device (software path) to mute; wavy progress chip shows remaining.

### C-ABI additions (additive, ABI version 2)
`FT_GetAbiVersion` returns 2. New: `FT_JamConfigure(const FT_JamConfig*)`, `FT_JamStart()`, `FT_JamStop()`, `FT_JamGetStatus(FT_JamStatus*)` (input peak, output peak, latency ms, metronome beat index, tuner Hz/note/cents/confidence), `FT_StartRecording(const FT_RecordingRequest*, int32_t* recordingId)`, `FT_StopRecording(int32_t id)`, `FT_GetRecordingStatus(int32_t id, FT_RecordingStatus*)`, `FT_GetAppSpectrum(const wchar_t* appId, float* bins, int32_t binCount)`, `FT_SetSleepFade(float gain01)` (global post-DSP multiplier used by sleep timer). Struct layouts documented in the header; mirrored exactly in `Interop/EngineNative.cs`.

## Testing
- Native: new portable tests for Freeverb, gate, ducker, metronome sample accuracy, YIN tuner accuracy (±2 cents on synthetic tones 82–1318 Hz), WAV writer header correctness, spectrum bins; run with g++ 6.3 and clang.
- Managed: xUnit for HCT/tonal palette (known reference values from material-color-utilities), scene capture/apply, settings v12→v13 migration, sleep-timer fade curve, jam settings persistence.
- Visual: `FineTune.App.exe --screenshots <dir>` renders (off-screen at x=-32000, never activated) popup normal/edit/EQ-open/Jam tab, settings each tab, both HUDs, gallery — light and dark — via RenderTargetBitmap to PNG, then exits. Test agents run it with FakeAudioEngine data (`--fake-engine`), inspect PNGs, fix issues, iterate. PNGs land in `build/screenshots` (gitignored).

## Left to the builders
Exact component internals, file splits, spring parameter tuning, exact palette harmonization method, reverb algorithm details.
