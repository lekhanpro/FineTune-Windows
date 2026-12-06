## TOOLCHAIN LOCATION (2026-12-06, overrides all older paths)
Toolchains moved to D: to save C: space: .NET 8 SDK `D:\FineTune-cache\tools\dotnet\dotnet.exe`, clang `D:\FineTune-cache\tools\llvm-mingw\bin`, NuGet cache `D:\FineTune-cache\nuget` (always set `NUGET_PACKAGES` to it). Old `C:\FineTune-Windows\.tools` / `.nuget` paths no longer exist. Set `FINETUNE_ARTIFACTS_ROOT=D:\FineTune-cache\build` to put every C# project's bin/obj there (see `Directory.Build.props`); `scripts/package-release.ps1` honours `FINETUNE_TOOLS_DIR` / `FINETUNE_CACHE_DIR` and defaults to `D:\FineTune-cache`. Keep >= 800 MB free on C: and >= 2 GB on D:.
# FineTune for Windows — Shared Conventions (read before writing any file)

Spec: `docs/MASTER_PROMPT.md` (authoritative). Native contract: `src/FineTune.Engine/include/FineTuneEngine.h` (do not change signatures; additive changes only, and document them here).

## DISK RULE (2026-12-06, overrides older numbers below)
C: has ~1.8 GB free. Keep >= 800 MB free at all times (`df -h /c`). Never create throwaway check projects or scratch builds outside `build/`; never use a NuGet cache other than `D:\FineTune-cache\nuget` (always set `NUGET_PACKAGES`). Only agents explicitly assigned to build FineTune.App may do so (x64 Debug only), and they delete bin/obj afterwards. Any app launch must be self-contained and must not show windows on the user desktop (off-screen, never activated).
Current redesign spec: `docs/superpowers/specs/2026-12-06-material-expressive-jam-room-design.md`.

## Environment reality (updated)
- Also read `docs/SPEC_V2_ADDENDUM.md` (supersedes where different).
- Toolchain paths: see TOOLCHAIN LOCATION at the top (D:\FineTune-cache). Total tool footprint <= 3 GB.
  - .NET 8 SDK: `D:\FineTune-cache\tools\dotnet\dotnet.exe` (installed via dotnet-install.ps1 `-Channel 8.0 -InstallDir`). Set `DOTNET_CLI_TELEMETRY_OPTOUT=1`, `DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1`.
  - llvm-mingw (portable clang, C++20, mingw-w64 Windows SDK headers): `D:\FineTune-cache\tools\llvm-mingw\` — used for `-fsyntax-only` checks of Windows engine code (not shipping builds).
- No MSVC/WDK locally. Old MinGW g++ 6.3 at C:\MinGW (`-std=c++1z`, no `if constexpr`). CI (GitHub Actions) does the shipping build.
- Portable DSP code (`dsp/`, `loudness/`, `tap/CrossfadeState.h`, `tap/OutputGate.h`, ring buffer) MUST compile with both MSVC C++20 and `g++ -std=c++1z` so it can be verified locally. Use `ft::kPi` from `dsp/MathConstants.h`.

## Native engine (C++20) — `src/FineTune.Engine`
- Namespace `ft` (sub-namespaces `ft::dsp`, `ft::loudness`, `ft::wasapi`, `ft::tap`, `ft::ddc`, `ft::keys`).
- Headers `.h`, sources `.cpp`, one class per file pair, file named after class.
- RT invariant: no alloc / lock / log / COM in `process()` paths. Settings published via `std::atomic<T*>` swap + 500 ms deferred delete (`dsp/DeferredDeleter.h`).
- Build: `src/FineTune.Engine/CMakeLists.txt` (MSVC, C++20, `/W4`, defines `FINETUNE_ENGINE_EXPORTS`), links `ole32 oleaut32 uuid mmdevapi avrt dxva2 user32 propsys runtimeobject wtsapi32 setupapi`.
- Tests: `tests/FineTune.Engine.Tests` — self-contained header-only test framework `ft_test.h` (no Catch2 download), CMake target `FineTune.Engine.Tests` + `run_local_tests.sh` that compiles portable tests with g++.

### DSP public API (owned by DSP agent; used by tap/ code)
```cpp
namespace ft::dsp {
  struct BiquadCoeffs { double b0,b1,b2,a1,a2; static BiquadCoeffs unity(); };
  namespace BiquadMath { BiquadCoeffs peaking(double f,double q,double gainDb,double fs);
                         BiquadCoeffs lowShelf(...); BiquadCoeffs highShelf(...);
                         BiquadCoeffs highPass(double f,double q,double fs);
                         double prewarp(double f,double fsSrc,double fsDst); }
  class EQProcessor { void prepare(double fs,int channels); void setSettings(const float gainsDb[10], bool enabled); void process(float* interleaved,int frames); };
  class AutoEQProcessor { prepare; setProfile(const FT_AutoEQProfile*); process; };
  class SoftLimiter { static void process(float* interleaved,int samples); };
}
namespace ft::loudness { class LoudnessEqualizer { prepare; setEnabled; process; };
                         class LoudnessCompensator { prepare; setEnabled; setVolume(double v); process; }; }
namespace ft::tap { class OutputGate; class CrossfadeState; class AppDspChain; } // AppDspChain runs stages 1..6 in exact order
```
`ft::tap::AppDspChain` (portable, in `tap/AppDspChain.h/.cpp`) is the single entry point the WASAPI tap code calls:
`prepare(double fs, int inCh, int outCh)`, `setTargetVolume(float linear)`, `setMuted(bool)`, `setEQ(...)`, `setAutoEQ(...)`, `setLoudness(bool comp, bool eq, double deviceVolume)`, `beginCrossfade(...)`, `process(const float* in, float* out, int frames)`, `peak()`.

## App (C# .NET 8, WinUI 3 / Windows App SDK 1.6) — `src/FineTune.App`
- Root namespace `FineTune`; folders map to namespaces: `FineTune.Interop`, `FineTune.Models`, `FineTune.Services`, `FineTune.ViewModels`, `FineTune.DesignSystem`, `FineTune.Views`, `FineTune.Components`.
- `<Nullable>enable</Nullable>`, `<LangVersion>latest</LangVersion>`, CommunityToolkit.Mvvm (`ObservableObject`, `[ObservableProperty]`, `[RelayCommand]`).
- Project file `src/FineTune.App/FineTune.App.csproj` (owned by App-Core agent): `net8.0-windows10.0.22621.0`, `WindowsPackageType=None`, `UseWinUI=true`, `AllowUnsafeBlocks=true`, `SupportedOSPlatformVersion=10.0.20348.0`, packages: Microsoft.WindowsAppSDK, CommunityToolkit.Mvvm, CommunityToolkit.WinUI.Controls.Segmented, H.NotifyIcon.WinUI is NOT used (own `NOTIFYICONDATAW` tray in `Interop/TrayIcon.cs`).
- Settings path: `%LOCALAPPDATA%\FineTune\settings.json`; AutoEQ cache `%LOCALAPPDATA%\FineTune\AutoEQ\`; CrashGuard journal `%LOCALAPPDATA%\FineTune\active_tapped_pids.json`. Helper: `FineTune.Services.AppPaths`.
- JSON: System.Text.Json, camelCase property names exactly as in spec §6 (v12 schema), `SettingsManager` with 300 ms debounce, atomic temp+`File.Replace`, `FlushSync()`.
- App ids: normalized lowercase exe name (`spotify.exe`) or AUMID; compare `StringComparer.OrdinalIgnoreCase`.
- Engine access ONLY through `FineTune.Services.IAudioEngine` (interface) implemented by `FineTune.Services.NativeAudioEngine` (wraps `Interop/EngineNative.cs`). ViewModels never P/Invoke directly. A `FineTune.Services.FakeAudioEngine` exists for tests/design-time.
- Tests: `tests/FineTune.App.Tests` xUnit project referencing a `FineTune.Core` source subset? → NO: tests reference `src/FineTune.App/FineTune.App.csproj`'s pure logic via a separate class library `src/FineTune.Core/FineTune.Core.csproj` (`net8.0`, no WinUI) that contains `Models/` + UI-free `Services/` (compiled from `src/FineTune.Core/**`). FineTune.App references FineTune.Core. So: **pure logic lives in `src/FineTune.Core`** (namespaces still `FineTune.Models`, `FineTune.Services`), WinUI/Win32-dependent code lives in `src/FineTune.App`.

## Core model / service names (App-Core agent defines; UI agents consume — read the actual files before use)
Models: `AudioApp`, `AudioDevice`, `BoostLevel`, `EQPreset` (+`EQPresetCategory`), `EQSettings`, `UserEQPreset`, `AutoEQProfile`, `AutoEQFilter`, `AutoEQCatalogEntry`, `VolumeMapping`, `VolumeState`, `VolumeTier`, `DeviceSelectionMode`, `ShortcutAction`, `KeyBinding`, `VolumeHotkeyStep`, `HudStyle`, `MenuBarIconStyle`, `PopupSize`, `AppearanceMode`, `AppSettings`, `SettingsData` (v12 root).
Services: `AppPaths`, `SettingsManager`, `IAudioEngine`, `NativeAudioEngine` (App), `FakeAudioEngine`, `AudioEngineCoordinator` (priority auto-switch state machine, EchoTracker, pendingAutoSwitch, input lock), `AutoEQFetcher`, `AutoEQParser`, `AutoEQProfileManager` (3-tier fuzzy search), `TargetAppResolver`, `ShortcutsRegistry`, `UrlHandler`, `UpdateManager`, `BluetoothDeviceMonitor` (App), `SingleInstanceService` (App, named pipe `FineTune.SingleInstance`), `LaunchAtLoginService` (App), `ToastService` (App).

## Design tokens (spec §6) — `src/FineTune.App/DesignSystem/DesignTokens.cs` + `ThemeResources.xaml` (owned by UI-Popup agent)

## File ownership (avoid collisions)
| Area | Owner |
|---|---|
| `src/FineTune.Engine/dsp`, `loudness`, `tap/{OutputGate,CrossfadeState,AppDspChain,SpscRingBuffer,DriftCompensator}`, `tests/FineTune.Engine.Tests` | DSP agent |
| `src/FineTune.Engine/{wasapi,ddc,keys,src}`, remaining `tap/*`, `CMakeLists.txt`, `FineTuneEngine.def` | Engine-Win agent |
| `src/FineTune.VirtualSink/**` | Driver agent |
| `src/FineTune.Core/**`, `src/FineTune.App/{Interop,Services}`, `FineTune.App.csproj`, `tests/FineTune.App.Tests/**`, `FineTune.sln` | App-Core agent |
| `src/FineTune.App/{DesignSystem,Components,ViewModels/TrayPopupViewModel*,ViewModels/DeviceInspectorViewModel*,Views/TrayPopupWindow*}` | UI-Popup agent |
| `src/FineTune.App/{App.xaml*,Program.cs,Views/Settings*,Views/*Hud*,ViewModels/SettingsViewModel*,ViewModels/HudViewModel*,TrayIconCoordinator*}` , `app.manifest`, `Assets/` | Shell agent |
| `.github/`, `README.md`, `LICENSE`, `CHANGELOG.md`, `CONTRIBUTING.md`, `SECURITY.md`, `CODE_OF_CONDUCT.md`, `THIRD_PARTY_NOTICES.md`, `Directory.Build.props`, `.editorconfig`, `.clang-format`, `.clang-tidy`, `.gitattributes`, `.gitignore`, `.lycheeignore`, `assets/`, `guide/`, `packaging/`, `scripts/`, `docs/architecture.md`, `docs/BUILDING.md` (`installer/` deleted: Velopack replaces Inno Setup) | Release agent |

## Build, packaging and release contract (Release agent; CI and scripts rely on these)
- **SPDX header** on every `.c/.cpp/.h/.hpp/.cs/.xaml/.ps1/.sh/.mjs` under `src/`, `tests/`, `scripts/` (first 15 lines): `SPDX-License-Identifier: GPL-3.0-or-later` **and** `Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.` Checked by `pwsh scripts/verify-licenses.ps1` (CI job `license-and-notices`). Every NuGet `PackageReference` must be named in `THIRD_PARTY_NOTICES.md` (add a section when you add a package).
- **Native build**: CI configures the **top-level `CMakeLists.txt`** with `cmake -S . -B build/engine/<arch>/<config> -G Ninja -DCMAKE_BUILD_TYPE=<config> -DCMAKE_COMPILE_WARNING_AS_ERROR=ON -DCMAKE_EXPORT_COMPILE_COMMANDS=ON -DFINETUNE_BUILD_TESTS=ON -DBUILD_TESTING=ON` (+ `-DFINETUNE_VERSION=x.y.z` in releases) inside an MSVC dev environment for `amd64` or `amd64_arm64` (cross). The engine must therefore: build for x64 and ARM64 with `/W4` clean under `/WX`; register `FineTune.Engine.Tests` with `add_test` when `FINETUNE_BUILD_TESTS` is ON; use `FINETUNE_VERSION` (if defined) for the DLL version resource. ctest runs only on x64 (`--output-junit`); every `FT_API` function in `FineTuneEngine.h` must be exported unmangled (checked with `dumpbin`). clang-tidy (`.clang-tidy`) runs on `src/FineTune.Engine/{dsp,loudness,tap}/*.cpp` from `compile_commands.json`.
- **Managed build**: CI runs `dotnet build FineTune.sln -c Release -p:Platform=x64|ARM64 -p:FineTuneEngineBinDir=<dir containing FineTune.Engine.dll, no trailing slash>` then `dotnet format FineTune.sln --verify-no-changes --no-restore` and `dotnet test tests/FineTune.App.Tests --collect "XPlat Code Coverage"`. So: `FineTune.sln` must define solution platforms **x64 and ARM64**; `FineTune.App.csproj` must accept `Platform=ARM64` / `RuntimeIdentifier=win-arm64`, set `<AssemblyName>FineTune</AssemblyName>`, and copy `$([MSBuild]::EnsureTrailingSlash('$(FineTuneEngineBinDir)'))FineTune.Engine.dll` to the output when the property is set (and not fail when it is not set); the test project references only `FineTune.Core` and includes `coverlet.collector`.
- **Release packaging** (`scripts/package-release.ps1`, used by `release.yml`): `dotnet publish src/FineTune.App/FineTune.App.csproj -c Release -r win-<arch> --self-contained true -p:Platform=<x64|ARM64> -p:WindowsPackageType=None -p:WindowsAppSDKSelfContained=true -p:PublishReadyToRun=true`, then Velopack `vpk pack --packId lekhanpro.FineTune --mainExe FineTune.exe --channel win (x64) | win-arm64 (arm64)`. The app must call `VelopackApp.Build().Run()` first in `Main` (with an `OnBeforeUninstallFastCallback` that runs the CrashGuard orphan cleanup) and must **not** override the Velopack channel (the packaged channel selects the right per-architecture feed); `UpdateManager` uses `new GithubSource("https://github.com/lekhanpro/FineTune-Windows", null, false)`. Velopack installs to `%LOCALAPPDATA%\lekhanpro.FineTune` (distinct from the settings root `%LOCALAPPDATA%\FineTune`). `vpk` is pinned to the `Velopack` PackageReference version.
- **Versioning**: single source `FineTuneVersion` in `Directory.Build.props` (default `Version`); releases stamp it plus `FILEVERSION`/`PRODUCTVERSION`/`"FileVersion"`/`"ProductVersion"` and `#define *_VER_{MAJOR,MINOR,BUILD,REV,STR}` in `.rc` files under `src/FineTune.Engine` and `src/FineTune.VirtualSink`.
- **Driver in releases**: `msbuild src/FineTune.VirtualSink/FineTuneVirtualSink.sln /p:Configuration=Release /p:Platform=x64|ARM64`; the package (`*.inf`, `*.sys`, `*.cat`, `*.cer`, `FineTuneSinkSetup.exe`) is collected from `**/<Platform>/Release/`.
- **Icons**: `assets/icon.{svg,png,ico}` are generated by `node scripts/generate-icons.mjs` (CI checks with `--check`); the Shell agent may copy them into `src/FineTune.App/Assets/`.
- C-ABI changes by the Release agent: **none**.

## App-Core additions (documented per the additive-change rule)
- Full consumer API for UI agents: `docs/CORE_API.md` (composition root, bindings table, generated signature index).
- `FineTuneEngine.h` is unchanged. Managed mirrors: `src/FineTune.App/Interop/EngineNative.cs` (LibraryImport of every FT_* export, `[UnmanagedCallersOnly]` callbacks, `EngineNative.ValidateLayouts()` size check).
- New Core types: `UpdateCoordinator` (spec "UpdateManager"; renamed to avoid `Velopack.UpdateManager`), `IUpdateService`, `UpdateInfo`/`UpdateCheckResult`/`UpdateState`, `RelativeTimeFormatter`, `ILaunchAtLoginService`, `INotificationService`, `IBluetoothDeviceMonitor`, `BluetoothDefaults`.
- New App types: `DispatcherQueueDispatcher`, `NativeAudioEngine`, `BluetoothDeviceMonitor`, `SingleInstanceService` (+ `ActivationArguments`; mutex `Local\FineTune.SingleInstance`, pipe `FineTune.SingleInstance.<domain_user>`), `LaunchAtLoginService` (`--background` argument), `ToastService`, `GlobalHotkeyService`, `WindowsForegroundAppProvider`, `AppIconService`, `VelopackUpdateService`; Interop `Win32`, `TrayIcon`, `CoreAudioInterop`.
- settings.json additive keys: `appSettings.automaticUpdateChecks`, `appSettings.lastUpdateCheck`.
- App assembly name `FineTune` (FineTune.exe), Platforms `x64;ARM64`, RIDs `win-x64;win-arm64`; engine DLL is copied from `build/engine/<x64|arm64>/<Configuration>/` when present.

## Native engine implementation notes (Engine-Win agent)
No signature in `FineTuneEngine.h` was changed. Behavioural clarifications of the contract:
- `FT_EnumerateDevices` / `FT_EnumerateSessions` invoke the callback synchronously **on the caller's thread** with event `FT_DEVEVT_ADDED` / `FT_SESSEVT_ADDED`; all other callbacks run on the single engine callback-dispatcher thread.
- Sessions are reported per app group per endpoint (`pid` = root pid of the process tree, key `pid|deviceUid`). Sessions that render into the FineTune Audio Sink (Tier A) report the tap's primary destination as `deviceUid`. The System Sounds session is reported with `appId = "@systemsounds"`, `pid = 0`, `isSystemSounds = 1` (eConsole default render endpoint only; FT_SetSystemSoundsVolume targets the same session). Packaged apps use their Start-menu name (shell:AppsFolder\<AUMID>) or a resolved session display name; sessions of exited processes are dropped promptly (process-exit waits). Capture endpoints are inspected through PKEY_AudioEngine_DeviceFormat only (no IAudioClient activation, so listing devices never trips the microphone privacy indicator; `exclusiveInUse` is always 0 for inputs).
- `FT_GetSupportedSampleRates`: `*count` in = capacity of `rates`, out = number written.
- `FT_SetAppState` / `FT_SetGlobalDspSettings` / `FT_SetDeviceAutoEQ` / software-tier `FT_SetDeviceVolume`/`FT_SetDeviceMute` return `FT_E_DRIVER_REQUIRED` in Tier B when the request needs the DSP engine; the state is still stored and everything possible (session volume x^2, mute, single-device routing) is applied.
- `FT_GetAppPeak` / `FT_GetDevicePeak` never block on the engine worker: they return a cached value refreshed every 33 ms while polled (first call returns 0).
- `FT_PlayVolumeFeedback` returns `FT_OK` when throttled (0.15 s).
- `FT_IsVirtualSinkInstalled` works before `FT_Initialize` (standalone probe).
- `FT_Shutdown` must not be called from inside an engine callback (returns `FT_E_FAIL`).
- Link libraries additionally include `winmm` (PlaySound) and `version` (FileDescription lookup).
- CMake: version comes from `-DFINETUNE_VERSION` (alias `FT_VERSION`), else `FineTuneVersion` in `Directory.Build.props`; it is passed to `src/FineTuneEngine.rc` as `FT_VER_{MAJOR,MINOR,PATCH,BUILD,STRING}` (the `.rc` `#define` defaults are what `package-release.ps1 -StampVersion` rewrites). Top level: `FINETUNE_BUILD_TESTS` (alias `FT_BUILD_TESTS`); `CMAKE_COMPILE_WARNING_AS_ERROR=ON` also turns on `FT_WARNINGS_AS_ERRORS` (`/WX`). C++-only flags are wrapped in `$<COMPILE_LANGUAGE:CXX>` so rc.exe never sees them.
- mingw-w64 lacks a full `IAudioMeterInformation` definition: `src/Platform.h` declares it under `#if defined(__MINGW32__)`. Process-loopback activation structs, `IPolicyConfig`, `IAudioPolicyConfigFactory`, dxva2 and combase entry points are declared/resolved locally so MSVC and llvm-mingw share one code path.

## Shell-app notes (Program / App / tray / media-key routing)
- C-ABI changes: **none**. Composition contract with the other shell / popup areas: `docs/SHELL_APP_API.md`.
- `FineTune.App.csproj` now defines `DISABLE_XAML_GENERATED_MAIN` (Program.cs owns `Main`: Velopack first, `--cleanup-orphans`, single instance, XAML bootstrap).
- `MediaKeyRouter` owns the `ShortcutsRegistry.ActionInvoked → AudioEngineCoordinator.ExecuteShortcut` wiring and routes `VolumeHudRequested` to `HudController` (+ tray device flash). Do not wire shortcuts elsewhere.
- `TrayIconCoordinator` keeps its GDI / menu P/Invokes private (nested `Gdi` class) instead of extending `Interop/Win32.cs`.
- `App` sets `DispatcherShutdownMode.OnExplicitShutdown`; only Quit ends the process (FlushSync + FT_Shutdown via `coord.Stop()`). On WM_QUERYENDSESSION the engine is stopped and restarted after 20 s if the session end was cancelled.

## Shell-hud notes (volume HUD)
- C-ABI changes: **none**. API for the composition root: `docs/SHELL_HUD_API.md`.
- Never-activated WinUI `Window`s must call `Bindings.Initialize()` after `InitializeComponent()` (generated `Window` x:Bind code only initializes on `Window.Activated`).

## Engine ABI version 2 (Jam Room / recorder / spectrum / sleep fade) — Engine agent, 2026-12-06
`FT_GetAbiVersion()` returns **2**; everything from ABI 1 is unchanged. Authoritative declarations (with byte offsets) are at the bottom of `src/FineTune.Engine/include/FineTuneEngine.h`; sizes/offsets are `static_assert`ed in `src/Exports.cpp`. Managed mirror (`Interop/EngineNative.cs`, `LayoutKind.Sequential`, 64-bit only) must match:

| Struct | Size | Fields in order (C type → C#) |
|---|---|---|
| `FT_JamConfig` | 160 | `captureDeviceUid`, `monitorDeviceUid`, `backingAppId` (`const wchar_t*` → `nint`/`char*`, NULL = default/none); `int inputChannelMode` (0 mono-L, 1 mono-R, 2 stereo, 3 mono-sum); `float inputGainDb` [-24,24]; `int gateEnabled`; `float gateThresholdDb` [-80,0]; `FT_EQSettings eq` (int enabled + float[10], offset 40); `int reverbEnabled`; `float reverbMix`, `reverbRoomSize`, `reverbDamping` (0..1); `int monitorEnabled`; `float monitorLevel`, `backingLevel` (0..1 linear); `int backingMuted`, `duckEnabled`; `float duckDepthDb` [0,18]; `int metronomeEnabled`; `float metronomeBpm` [30,300]; `int beatsPerBar` [1,12], `beatUnit` (4/8), `accentFirstBeat`; `float metronomeLevel`; `int tunerEnabled`; `float tunerA4Hz` [415,466]; `int reserved` |
| `FT_JamStatus` | 80 | `int state` (0 stopped,1 running,2 error); `uint sampleRate`; `float inputPeak, outputPeak, backingPeak, duckGainDb, captureLatencyMs, renderLatencyMs, totalLatencyMs`; `int lowLatency, metronomeBeat` (-1 off), `metronomeBar` (<0 during count-in), `countInBeatsRemaining`; `float tunerHz`; `int tunerMidiNote` (-1 none; name n%12, octave n/12-1); `float tunerCents, tunerConfidence`; `int backingActive, lastError, reserved` |
| `FT_RecordingRequest` | 24 | `int source` (0 jam input, 1 jam backing, 2 jam mix, 3 app); `int countInBars` [0,4]; `const wchar_t* appId`; `const wchar_t* filePath` (NULL = `%USERPROFILE%\Music\FineTune Jams\FineTune <label> yyyy-MM-dd HH-mm-ss.wav`) |
| `FT_RecordingStatus` | 568 | `int state` (0 count-in, 1 recording, 2 stopped, 3 failed); `int source`; `uint sampleRate`; `int channels`; `ulong framesWritten` (@16); `double elapsedSeconds` (@24); `float peak`; `uint droppedFrames`; `int lastError, reserved`; `wchar_t filePath[260]` (@48, C# `fixed char[260]`) |

Functions: `FT_JamConfigure(const FT_JamConfig*)`, `FT_JamStart()`, `FT_JamStop()`, `FT_JamGetStatus(FT_JamStatus*)`, `FT_StartRecording(const FT_RecordingRequest*, int32_t* id)`, `FT_StopRecording(int32_t)`, `FT_GetRecordingStatus(int32_t, FT_RecordingStatus*)`, `FT_GetAppSpectrum(const wchar_t* appId, float* bins, int32_t binCount)` (binCount 1..256, recommended `FT_SPECTRUM_BINS` = 48; values 0..1 = dBFS mapped from [-90,0]; call at ≤ 30 fps only while the panel is open — capture stops 2 s after the last call), `FT_SetSleepFade(float gain01)` (1 = off). All return `FT_RESULT`; none invoke callbacks.
Engine-internal layout: portable DSP in `src/FineTune.Engine/jam/` (namespace `ft::jam`: `NoiseGate`, `FreeverbReverb`, `Ducker`, `Metronome`, `YinPitchDetector`, `SpectrumAnalyzer`, `WavWriter`, `JamDspChain`, `RtPointerSlot`, `GainLinks`), Windows parts `JamSession`, `CaptureEndpoint`, `RecordingManager`, `SpectrumService`. Link libs add `shell32` (Music known folder).
Internal umbrella: `src/FineTune.Engine/src/EngineV2Api.h` includes the whole v2 surface (portable headers always, Windows ones under `_WIN32`), defines `ft::jam::SpectrumHub` (= `SpectrumService`) and `ft::jam::SleepFade` (`set(float)` clamps [0,1], non-finite → 1; `get()`; `active()`; backed by `GainLinks::sleepFade()`). Enum values: `FT_JamChannelMode` 0 mono-L/1 mono-R/2 stereo/3 mono-sum; `FT_JamState` 0 stopped/1 running/2 error; `FT_RecordingSource` 0 jam input/1 jam backing/2 jam mix/3 app; `FT_RecordingState` 0 count-in/1 recording/2 stopped/3 failed. Layouts verified identical on x64 and ARM64 (`clang++`/`aarch64-w64-mingw32-clang++` static_asserts). Changing any v2 struct requires bumping `FT_ENGINE_ABI_VERSION` and the managed mirror together.

## Core features v2 (scenes / jam room / recorder / sleep timer / spectrum) — Core-features agent, 2026-12-06
- Full API: `docs/CORE_API_V2.md`. settings.json schema **v13** (additive: `scenes`, `activeScene`, `jamRoom`, `recorder`, `sleepTimer`, `appSettings.seedColor`, `appSettings.translucentBackground`); `SettingsMigrator` chains v10→v11→v12→v13.
- `IAudioEngine` gained the ABI-2 methods as **default interface methods** (return `Unsupported`/false/0), so `NativeAudioEngine` keeps compiling; it should override them with the FT_* v2 exports. Managed enums use the native numbering (`JamInputChannel` = FT_JamChannelMode, `RecordingSource` = FT_RecordingSource, `RecordingState` = FT_RecordingState). `JamStatus.BeatIndex` = `metronomeBar * beatsPerBar + metronomeBeat` (-1 when off); `RecordingStatus.Error` = `Fail` when `lastError != 0`.
- Recording count-in is engine-side (`RecordingRequest.CountInBars`); `RecordingService` always passes an explicit file path.
- New Core services are UI-thread affine and use `IClock` + `IDispatcher` (repeating ticks via internal `ClockTicker`): `SceneManager`, `JamRoomService`, `RecordingService`, `SleepTimerService`, `SpectrumService`. `UrlHandler(controller, ISceneController?)` adds `finetune://scene?name=`.
