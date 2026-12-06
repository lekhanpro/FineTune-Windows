# Third-party notices

FineTune for Windows is licensed under the GNU General Public License, version 3 or (at your
option) any later version. See [LICENSE](LICENSE).

This file lists:

1. **The upstream project** this port is derived from.
2. **Redistributed components**: software that ships inside FineTune release packages
   (installer, portable zip, update packages).
3. **Build and test tooling** used to build or test FineTune but not shipped to users.
4. **Runtime data sources**: data FineTune downloads at runtime on the user's request.
5. **Design references**: open-source projects whose *published designs and documented
   techniques* informed this port. **No source code from these projects is copied into this
   repository.** They are listed for provenance and credit.

Each section states the component, its copyright holder, its licence (SPDX identifier) and how
FineTune uses it. Where a licence requires its text to accompany redistribution, the full text is
reproduced at the end of this file.

`scripts/verify-licenses.ps1` checks in CI that every section below exists and that every NuGet
package referenced by a project is listed here.

---

## 1. Upstream project

### FineTune (upstream, ronitsingh10/FineTune)

- Project: <https://github.com/ronitsingh10/FineTune>
- Copyright: © 2026 Ronit Singh
- License: GPL-3.0 (GNU General Public License v3.0)
- Use: FineTune for Windows is a port of FineTune for macOS. The product design, user
  experience, DSP design and its constants (volume curve, EQ presets, AutoEQ handling,
  ISO 226:2023 loudness compensation, BS.1770 loudness equalization, soft limiter, device
  priority state machine, settings schema) originate in the upstream project and were
  re-implemented for Windows in C++20 and C#. The port is distributed under the same licence
  family (GPL-3.0-or-later), as required by GPL-3.0 section 5.
- Please support the original author: <https://ko-fi.com/ronitsingh10>

---

## 2. Redistributed components

### Windows App SDK

- Project: <https://github.com/microsoft/WindowsAppSDK>
- NuGet package IDs: `Microsoft.WindowsAppSDK`
- Copyright: Copyright (c) Microsoft Corporation
- License: MIT
- Use: WinUI 3 user interface, app notifications and windowing. Release builds are
  self-contained, so the Windows App SDK runtime binaries are redistributed inside the package.

### CommunityToolkit (.NET Community Toolkit and Windows Community Toolkit)

- Projects: <https://github.com/CommunityToolkit/dotnet>, <https://github.com/CommunityToolkit/Windows>
- NuGet package IDs: `CommunityToolkit.Mvvm`, `CommunityToolkit.WinUI.Controls.Segmented`,
  `CommunityToolkit.WinUI.Controls.SettingsControls`, `CommunityToolkit.WinUI.Extensions`,
  `CommunityToolkit.WinUI.Helpers`, `CommunityToolkit.Common`
- Copyright: Copyright (c) .NET Foundation and Contributors
- License: MIT
- Use: MVVM source generators (`ObservableObject`, `[ObservableProperty]`, `[RelayCommand]`) and
  WinUI controls (segmented control).

### Velopack

- Project: <https://github.com/velopack/velopack>
- NuGet package IDs: `Velopack`; command-line packager `vpk` (build tooling, not shipped)
- Copyright: Copyright (c) Velopack Ltd. and contributors; portions derived from
  Squirrel.Windows, Copyright (c) GitHub, Inc.
- License: MIT
- Use: installer (`FineTuneSetup-win-<arch>.exe`), delta/full update packages and the in-app
  updater (`UpdateManager` with a GitHub Releases source).

### .NET runtime

- Project: <https://github.com/dotnet/runtime>
- Copyright: Copyright (c) .NET Foundation and Contributors
- License: MIT
- Use: release builds are self-contained, so the .NET 8 runtime and base class libraries are
  redistributed inside the package. The runtime's own third-party notices are included in the
  published output as `THIRD-PARTY-NOTICES.TXT` where the SDK provides one.

### Microsoft Visual C++ runtime

- Copyright: Copyright (c) Microsoft Corporation
- License: Microsoft Visual Studio redistribution terms (system library)
- Use: `FineTune.Engine.dll` and `FineTuneSinkSetup.exe` are built with MSVC. The C/C++ runtime is
  a *System Library* in the sense of GPL-3.0 section 1 and is distributed only as permitted by the
  Visual Studio redistribution terms.

### material-color-utilities (C# port)

- Project: <https://github.com/material-foundation/material-color-utilities>
- Copyright: Copyright 2021-2024 Google LLC
- License: Apache-2.0
- Use: `src/FineTune.Core/Material/` is a modified C# port of the HCT / CAM16 colour science, tonal
  palettes, dynamic colour roles, contrast helpers, blending and the TonalSpot / Expressive / Vibrant /
  Neutral schemes. Each ported file keeps a notice naming the original and stating that it was modified.
  Apache-2.0 is compatible with GPL-3.0; the licence text is at
  <https://www.apache.org/licenses/LICENSE-2.0> and in `assets/fonts/MaterialSymbols-LICENSE.txt`.

### Roboto Flex (font)

- Project: <https://github.com/googlefonts/roboto-flex> (file from <https://github.com/google/fonts>, `ofl/robotoflex`)
- Copyright: Copyright 2017 The Roboto Flex Project Authors
- License: OFL-1.1 (SIL Open Font License 1.1)
- Use: UI typeface, bundled unmodified as `assets/fonts/RobotoFlex.ttf` (variable font) and copied to
  `Assets/Fonts/` in the app output. Licence text: `assets/fonts/RobotoFlex-OFL.txt`.

### Material Symbols Rounded and Material Icons Round (fonts)

- Project: <https://github.com/google/material-design-icons>
- Copyright: Copyright Google LLC
- License: Apache-2.0
- Use: icon fonts, bundled unmodified: `assets/fonts/MaterialSymbolsRounded.ttf` (variable font,
  outlined icons) and `assets/fonts/MaterialIconsRound-Regular.otf` (filled icons for selected state).
  Licence text: `assets/fonts/MaterialSymbols-LICENSE.txt`.

---

## 3. Build and test tooling (not redistributed)

### xUnit

- Project: <https://github.com/xunit/xunit>
- NuGet package IDs: `xunit`, `xunit.runner.visualstudio`, `xunit.assert`, `xunit.core`,
  `xunit.abstractions`, `xunit.analyzers`
- Copyright: Copyright (c) .NET Foundation and Contributors
- License: Apache-2.0
- Use: managed unit tests (`tests/FineTune.App.Tests`). Not part of any release package. The
  Apache License 2.0 text is available at <https://www.apache.org/licenses/LICENSE-2.0>.

### coverlet

- Project: <https://github.com/coverlet-coverage/coverlet>
- NuGet package IDs: `coverlet.collector`, `coverlet.msbuild`
- Copyright: Copyright (c) 2018 Toni Solarin-Sodara
- License: MIT
- Use: code-coverage collection for `dotnet test` in CI. Not part of any release package.

### Microsoft .NET Test SDK

- Project: <https://github.com/microsoft/vstest>
- NuGet package IDs: `Microsoft.NET.Test.Sdk`
- Copyright: Copyright (c) Microsoft Corporation
- License: MIT
- Use: test host for `dotnet test`. Not part of any release package.

### Windows SDK build tools

- NuGet package IDs: `Microsoft.Windows.SDK.BuildTools`, `Microsoft.Windows.CsWinRT`
- Copyright: Copyright (c) Microsoft Corporation
- License: MIT (CsWinRT); Microsoft Software License Terms (SDK build tools, build-time only)
- Use: build-time tooling pulled in by the Windows App SDK. The SDK build tools are not
  redistributed; CsWinRT projection assemblies ship as part of the self-contained app under MIT.

---

## 4. Runtime data sources

### AutoEq (jaakkopasanen/AutoEq)

- Project: <https://github.com/jaakkopasanen/AutoEq>
- Copyright: Copyright (c) 2018-2026 Jaakko Pasanen and AutoEq contributors
- License: MIT
- Use: when the user opens AutoEQ search, FineTune downloads the headphone catalog
  (`results/INDEX.md`) and the selected `ParametricEQ.txt` profiles from GitHub and caches them in
  `%LOCALAPPDATA%\FineTune\AutoEQ\`. No AutoEq data is bundled in release packages. Measurements
  are credited in the UI by source (oratory1990, crinacle, Rtings, Innerfidelity, ...).

---

## 5. Design references (no code copied)

These projects were studied for publicly documented Windows techniques. FineTune for Windows
contains independent implementations; nothing in this repository is copied from them.

### EarTrumpet

- Project: <https://github.com/File-New-Project/EarTrumpet>
- Copyright: Copyright (c) 2015 File-New-Project (EarTrumpet contributors)
- License: MIT
- Referenced for: the per-app default endpoint technique (`IAudioPolicyConfigFactory`, activated
  through `Windows.Media.Internal.AudioPolicyConfig`) and the observation that its vtable layout
  differs across Windows 10 / Windows 11 builds; audio session grouping for multi-process apps;
  tray flyout interaction patterns.

### ApplicationLoopback sample (microsoft/Windows-classic-samples)

- Project: <https://github.com/microsoft/Windows-classic-samples/tree/main/Samples/ApplicationLoopback>
- Copyright: Copyright (c) Microsoft Corporation
- License: MIT
- Referenced for: process-loopback capture with `ActivateAudioInterfaceAsync`,
  `VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK` and `PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE`.

### Files

- Project: <https://github.com/files-community/Files>
- Copyright: Copyright (c) Files Community
- License: MIT
- Referenced for: WinUI 3 unpackaged-app structure, backdrop/theming patterns and repository
  governance conventions (issue templates, contribution workflow).

### PowerToys

- Project: <https://github.com/microsoft/PowerToys>
- Copyright: Copyright (c) Microsoft Corporation
- License: MIT
- Referenced for: WinUI 3 settings-window layout, low-level keyboard hook hygiene (dedicated
  message-pumped thread, no work inside the hook procedure) and release/CI organisation.

### sysvad (microsoft/Windows-driver-samples)

- Project: <https://github.com/microsoft/Windows-driver-samples/tree/main/audio/sysvad>
- Copyright: Copyright (c) Microsoft Corporation
- License: MS-PL (Microsoft Public License)
- Referenced for: the documented PortCls / WaveRT miniport architecture used by the optional
  *FineTune Audio Sink* render-only endpoint (`src/FineTune.VirtualSink`). The driver is an
  independent, minimal implementation written against the public WDK documentation; MS-PL code is
  not copied, because MS-PL source cannot be relicensed under the GPL.

### SoundSwitch

- Project: <https://github.com/Belphemur/SoundSwitch>
- Copyright: Copyright (c) Antoine Aflalo and SoundSwitch contributors
- License: GPL-3.0
- Referenced for: default-device switching through `IPolicyConfig` across Windows versions and
  `IAudioPolicyConfigFactory` vtable verification.

---

## Appendix: MIT License text

The following text applies to every component above marked "License: MIT", with the copyright
line given in that component's section:

```text
MIT License

Copyright (c) <year> <copyright holders>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Appendix: Microsoft Public License (MS-PL) summary

sysvad is listed as a design reference only; no MS-PL code is distributed with FineTune for
Windows. The licence text is available at
<https://github.com/microsoft/Windows-driver-samples/blob/main/LICENSE>.

## Appendix: GNU General Public License v3.0

The upstream project, SoundSwitch and FineTune for Windows itself are licensed under the GNU GPL
v3.0; the complete text is in [LICENSE](LICENSE).
