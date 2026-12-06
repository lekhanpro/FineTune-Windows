# FineTune for Windows: architecture

This document describes how FineTune for Windows is put together: the components, the two-tier
audio engine (Tier A full DSP vs Tier B driverless), the real-time thread model and invariants,
CrashGuard, the C ABI between the app and the engine, how state flows from the UI to the audio
threads, and how it is built and shipped for x64 and arm64.

The authoritative functional specification is [MASTER_PROMPT.md](MASTER_PROMPT.md) with the
newer requirements in [SPEC_V2_ADDENDUM.md](SPEC_V2_ADDENDUM.md); naming and ownership
conventions are in [CONVENTIONS.md](CONVENTIONS.md); the native contract is
[`src/FineTune.Engine/include/FineTuneEngine.h`](../src/FineTune.Engine/include/FineTuneEngine.h).

Contents: [Components](#1-components) · [Two-tier engine](#2-two-tier-engine) ·
[DSP chain](#3-real-time-dsp-chain-per-app-tier-a) · [Thread model](#4-thread-model) ·
[Real-time invariants](#5-real-time-invariants) · [CrashGuard](#6-crashguard--orphaned-routing-cleanup) ·
[Data flow](#7-data-flow-app--engine) · [Device priority](#8-device-priority-state-machine-summary) ·
[Process lifetime](#9-process-lifetime) · [C ABI](#10-the-c-abi) ·
[Architectures, build and packaging](#11-architectures-build-and-packaging)

---

## 1. Components

| Component | Language / tech | Responsibility |
|---|---|---|
| `FineTune.Engine.dll` | C++20, WASAPI, COM, Win32 | Device + session monitoring, endpoint/DDC/software volume, default-device and per-app routing (`IPolicyConfig`, `IAudioPolicyConfigFactory`), process-loopback taps, real-time DSP, multi-device rendering, CrashGuard, media-key hook. Exposes a flat `extern "C"` ABI. |
| `FineTune.Core.dll` | C# .NET 8 (no UI) | Models (`AudioApp`, `AudioDevice`, `EQPreset`, `AutoEQProfile`, `VolumeMapping`, `SettingsData` v12 …) and UI-free services (`SettingsManager`, `AudioEngineCoordinator`, `AutoEQParser`/`Fetcher`/`ProfileManager`, `TargetAppResolver`, `ShortcutsRegistry`, `UrlHandler`, `UpdateCoordinator`, `FakeAudioEngine`). Unit-tested. |
| `FineTune.exe` (`FineTune.App`) | C# .NET 8, WinUI 3, Windows App SDK 1.6 | Tray icon (`NOTIFYICONDATAW`), Acrylic popup, Settings window, HUD windows, toasts, single-instance mutex + pipe, launch at login, Bluetooth (WinRT), Velopack updates (`VelopackUpdateService`), `NativeAudioEngine` P/Invoke wrapper. |
| FineTune Audio Sink | WDK, WaveRT | Optional, silent virtual render endpoint used as the per-app "parking" device in Tier A. Hidden from all FineTune device lists. |
| `FineTuneSinkSetup.exe` | Win32 | Installs / uninstalls / reports the sink driver (`install`, `uninstall`, `status`). Run elevated for install/uninstall. |

## 2. Two-tier engine

macOS FineTune uses `CATapDescription` + *muted-when-tapped*, which captures a process's audio and
silences the original in one atomic operation. Windows process loopback
(`ActivateAudioInterfaceAsync(VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK)`) captures without muting,
and muting the app's session also mutes the capture. FineTune therefore runs in one of two tiers,
reported by `FT_GetEngineTier()`:

```mermaid
flowchart LR
    subgraph TierB["Tier B — Driverless (FT_TIER_DRIVERLESS)"]
        AppB["App process"] -->|renders| EPB["Physical endpoint"]
        EngB["FineTune.Engine"] -.->|"ISimpleAudioVolume (x² volume, mute)"| AppB
        EngB -.->|"IAudioMeterInformation (VU)"| AppB
        EngB -.->|"SetPersistedDefaultAudioEndpoint (single-device routing)"| AppB
    end

    subgraph TierA["Tier A — Full DSP (FT_TIER_FULL_DSP)"]
        AppA["App process<br/>session vol = 1.0, unmuted"] -->|renders full scale| Sink["FineTune Audio Sink<br/>(silent)"]
        AppA -->|process loopback<br/>INCLUDE_TARGET_PROCESS_TREE| Tap["ProcessLoopbackTap<br/>(capture thread)"]
        Tap --> Chain["AppDspChain<br/>stages 1–6"]
        Chain -->|single| R1["Render client<br/>(device or follows default)"]
        Chain -->|multi| MDR["MultiDeviceRenderer<br/>SPSC ring + drift comp per device"]
        MDR --> D1["Device 1"]
        MDR --> D2["Device 2 … N (≤ 8)"]
        R1 --> D0["Physical endpoint"]
    end
```

- **Tier A** is active when the sink is installed (`FT_IsVirtualSinkInstalled()`) and the OS
  supports process loopback (build 20348+). For each managed, non-ignored app the engine calls
  `SetPersistedDefaultAudioEndpoint(pid, eRender, eMultimedia/eConsole, sinkId)`, opens a
  loopback capture of the app's process tree (32-bit float, event-driven) and renders the
  processed audio with `IAudioClient3::InitializeSharedAudioStream` (fallback: 10 ms
  event-driven `IAudioClient::Initialize`).
- **Tier B** needs no driver. Volume uses `ISimpleAudioVolume` with the `x²` mapping, VU uses
  `IAudioMeterInformation::GetPeakValue`, single-device routing uses the same per-app persisted
  default endpoint. Calls that need PCM (boost > 1, EQ, AutoEQ, loudness, multi-device) return
  `FT_E_DRIVER_REQUIRED`; the UI shows an *Enable Full DSP Engine* callout instead.
- **Ignored apps** (`FT_SetAppIgnored`) have their tap torn down and their persisted endpoint
  restored to `nullptr` in both tiers.
- `IAudioPolicyConfigFactory` is obtained with
  `RoGetActivationFactory("Windows.Media.Internal.AudioPolicyConfig")`; its vtable differs
  between Windows 10 (pre-21H2) and later builds, so the wrapper probes the IID per build and
  fails with an `HRESULT` instead of crashing.

## 3. Real-time DSP chain (per app, Tier A)

`ft::tap::AppDspChain::process(in, out, frames)` runs on the tap's capture thread, in this exact
order:

```mermaid
flowchart LR
    IN["Captured frames<br/>(float32)"] --> PK["Input peak → VU<br/>(α 0.35)"]
    PK --> S1["1 · Output gate (armed/ramping/open)<br/>volume ramp: slider² × boost (× device sw gain, single mode)<br/>× crossfade × gate · channel mapping"]
    S1 --> S2["2 · 10-band EQ<br/>RBJ peaking, Q 1.4, Nyquist guard"]
    S2 --> S3["3 · AutoEQ (per device)<br/>preamp, ≤10 PK/LS/HS, pre-warp"]
    S3 --> S4["4 · Loudness equalizer<br/>BS.1770 K-weighting, 400 ms RMS"]
    S4 --> S5["5 · Loudness compensation<br/>ISO 226:2023, 4-biquad fit"]
    S5 --> NAN{"NaN / Inf?"}
    NAN -- yes --> Z["Zero delay lines + buffer"]
    NAN -- no --> S6["6 · Soft limiter<br/>skip if peak ≤ 0.95"]
    Z --> S6
    S6 --> OUT["Render / ring buffers"]
```

Constants (frequencies, Q values, thresholds, time constants, presets) are defined in
[MASTER_PROMPT.md §3](MASTER_PROMPT.md#3-exact-real-time-dsp-pipeline--mathematical-specifications)
and implemented verbatim in `src/FineTune.Engine/dsp` and `src/FineTune.Engine/loudness`.

## 4. Thread model

| Thread | Owner | Work | May allocate / lock / COM? |
|---|---|---|---|
| UI thread (WinUI dispatcher) | App | XAML, view models, tray messages, HUD | yes |
| .NET thread pool | App | Settings debounce (300 ms) + atomic write, AutoEQ HTTP, update checks, URL/IPC handling | yes |
| Single-instance pipe server | App | Reads `finetune://` URLs / activation args from secondary instances over the per-user pipe `FineTune.SingleInstance.<domain_user>` (`PipeOptions.CurrentUserOnly`) | yes |
| Engine COM worker (MTA) | Engine | All `FT_*` API calls are marshalled here: device/session enumeration, policy config, tap creation/teardown, coefficient computation, settings publication | yes |
| Notification threads (`IMMNotificationClient`, `IAudioSessionNotification`, `IAudioEndpointVolumeCallback`) | Windows → Engine | Translate the event, post it to the engine worker, return immediately | post only |
| Callback dispatcher | Engine | Invokes `FT_DeviceCallback` / `FT_SessionCallback` / `FT_LogCallback` — the app marshals to the UI dispatcher | yes (never RT) |
| Tap capture threads (one per app, MMCSS "Pro Audio") | Engine | `GetBuffer` → `AppDspChain` → render / ring write | **NO** |
| Render threads (one per destination device, MMCSS "Pro Audio") | Engine | Ring read → drift compensation → `GetBuffer`/`ReleaseBuffer` | **NO** |
| DDC writer | Engine | Serial VCP 0x62/0x8D writes, 100 ms debounce, 80 ms floor between writes | yes |
| Media-key hook thread | Engine | Message pump for `WH_KEYBOARD_LL`; hook proc swallows `VK_VOLUME_*` and posts asynchronously | hook proc: no |
| Deferred deleter | Engine | Frees retired settings/coefficients after 500 ms | yes |

How the threads hand work to each other (solid arrows may block or allocate; dashed arrows are
lock-free hand-offs that real-time threads are allowed to use):

```mermaid
flowchart LR
    subgraph App["FineTune.exe (managed)"]
        UI["UI thread<br/>WinUI dispatcher"]
        TP[".NET thread pool<br/>settings, AutoEQ HTTP, updates"]
        PIPE["Single-instance pipe<br/>finetune:// URLs"]
    end

    subgraph Engine["FineTune.Engine.dll (native)"]
        API["FT_* C ABI entry points"]
        W["Engine worker (MTA)<br/>COM, policy config, taps,<br/>coefficient computation"]
        NOTIF["Windows notification threads<br/>IMMNotificationClient, session and<br/>endpoint-volume callbacks"]
        CB["Callback dispatcher"]
        DEL["Deferred deleter<br/>500 ms grace"]
        DDC["DDC writer<br/>100 ms debounce, 80 ms floor"]
        HOOK["Media-key hook thread<br/>WH_KEYBOARD_LL"]
        subgraph RT["Real-time (MMCSS Pro Audio): no alloc, lock, log, COM"]
            CAP["Tap capture thread<br/>one per app"]
            REN["Render thread<br/>one per device"]
        end
    end

    UI --> API
    TP --> API
    PIPE --> UI
    API --> W
    NOTIF -->|post| W
    W -.->|"atomic pointer swap<br/>(settings, coefficients)"| CAP
    W -->|retired objects| DEL
    CAP -.->|"SPSC ring buffer"| REN
    CAP -.->|"atomic peak (VU)"| API
    W --> CB
    CB -->|"FT_DeviceCallback / FT_SessionCallback"| UI
    HOOK -.->|"post, return 1"| CB
    W --> DDC
```

## 5. Real-time invariants

1. **Nothing in a `process()` / capture / render callback allocates, locks a mutex, logs, waits,
   throws, or calls COM, WinRT or UI APIs.** All buffers are sized at `prepare()` time.
2. **Settings are published, not shared.** The worker thread builds a new immutable settings or
   coefficient object, publishes it with `std::atomic<T*>::exchange` (release), and hands the old
   pointer to the deferred deleter, which frees it after **500 ms** (longer than any device
   buffer). The RT thread reads with `load(acquire)` once per buffer.
3. **Delay lines are not cleared on gain changes** (click-free slider drags); only on
   `prepare()`, sample-rate change or NaN recovery.
4. **Never apply the `x²` curve to hardware or DDC scalars** — Windows endpoint volume is already
   audio-tapered, and DDC 0–100 matches the monitor OSD. Only `.software` device volume uses `x²`.
5. **Sample-rate changes** (e.g. Bluetooth A2DP ↔ HFP, reported as `FT_DEVEVT_FORMAT_CHANGED`)
   re-initialise the affected render streams and recompute coefficients off the RT thread.
6. **Device switches crossfade** (`CrossfadeState`, equal-power) and the output gate fades in
   after silence or unmute, so routing changes never click.
7. **Output is always bounded**: the soft limiter guarantees `|x| ≤ 1.0` for all finite input,
   and NaN/Inf output zeroes the biquad state and the buffer.

## 6. CrashGuard — orphaned routing cleanup

Per-app routing set with `SetPersistedDefaultAudioEndpoint` survives the process. If FineTune
died while apps pointed at the silent sink, those apps would stay silent. CrashGuard prevents
that:

```mermaid
flowchart TD
    Start(["FT_Initialize(callbacks, journalPath)"]) --> Read["Read active_tapped_pids.json"]
    Read --> Scan["Scan journal entries + persisted per-app<br/>endpoints that point at FineTune Audio Sink"]
    Scan --> Any{"Orphans found?"}
    Any -- yes --> Restore["SetPersistedDefaultAudioEndpoint(pid, eRender, …, nullptr)<br/>for every orphan (eConsole + eMultimedia)"]
    Restore --> Clear["Rewrite journal empty (temp file + replace)"]
    Any -- no --> Ready
    Clear --> Ready["Create taps / session controls"]

    Ready --> Redirect["App routed to sink"]
    Redirect --> Journal["Append {pid, appId, exe} to journal<br/>BEFORE the redirect takes effect"]
    Journal --> Running(["Running"])

    Running --> Ign["App ignored / tap torn down"] --> RestoreOne["Restore endpoint → nullptr<br/>remove journal entry"] --> Running
    Running --> Clean["Clean exit: App.Exiting, WM_QUERYENDSESSION /<br/>WM_ENDSESSION, CTRL_CLOSE_EVENT"]
    Clean --> Shutdown["FT_Shutdown(): synchronously restore every<br/>journalled app, flush, empty journal"]
    Running --> Crash["Crash / kill / power loss"]
    Crash --> NextStart["Next launch → FT_Initialize cleanup (top)"]
    Crash --> Uninst["Uninstall → Velopack before-uninstall hook runs<br/>FT_RunOrphanCleanup → FineTuneSinkSetup uninstall"]
```

- The journal is written **before** an app is redirected, so there is never a redirected app that
  is not journalled.
- `FineTune.exe --cleanup-orphans` initialises the engine without UI, runs
  `FT_RunOrphanCleanup()`, shuts down and exits (exit code 0 on success). The Velopack
  before-uninstall hook (`VelopackApp.Build().OnBeforeUninstallFastCallback`) performs the same
  cleanup, and the Scoop manifest runs it in `pre_uninstall`; it is also safe to run by hand.
- On clean exit the app calls `SettingsManager.FlushSync()` and then `FT_Shutdown()`.

## 7. Data flow: app → engine

```mermaid
sequenceDiagram
    autonumber
    participant UI as Popup / HUD / URL / Hotkey
    participant VM as ViewModel
    participant SM as SettingsManager
    participant Co as AudioEngineCoordinator
    participant NE as NativeAudioEngine (P/Invoke)
    participant W as Engine worker (MTA)
    participant RT as Tap / render thread

    UI->>VM: slider 0.50 on spotify.exe
    VM->>SM: appVolumes["spotify.exe"] = 0.50 (debounced 300 ms write)
    VM->>Co: AppStateChanged(spotify.exe)
    Co->>NE: SetAppState(FT_AppState{slider 0.50, boost, routing, EQ})
    NE->>W: FT_SetAppState (copied, returns immediately)
    alt Tier A
        W->>W: target gain = 0.50² × boost; recompute EQ coeffs if changed
        W-->>RT: atomic pointer swap (old → deferred delete 500 ms)
        RT->>RT: per-sample ramp toward target
    else Tier B
        W->>W: ISimpleAudioVolume::SetMasterVolume(0.25)
    end
    W-->>NE: FT_SessionCallback(VOLUME_CHANGED) (worker thread)
    NE-->>VM: marshal to UI dispatcher
```

- `settings.json` is the single source of truth. On startup and whenever a session appears the
  coordinator pushes the complete `FT_AppState` for that app (also for pinned apps that are not
  running yet).
- Device-level state uses `FT_SetDeviceVolume` / `FT_SetDeviceMute` (tier-aware),
  `FT_SetDeviceVolumeTierOverride`, `FT_SetDeviceAutoEQ` and `FT_SetDefaultDevice`.
- Engine → app events (`FT_DeviceCallback`, `FT_SessionCallback`, `FT_MediaKeyCallback`,
  `FT_LogCallback`) always arrive on engine worker threads; `NativeAudioEngine` raises .NET
  events that view models marshal to the UI dispatcher.
- VU meters poll `FT_GetAppPeak` / `FT_GetDevicePeak` at 30 fps only while the popup is visible.

## 7a. Data flow: Jam Room and recording (ABI v2)

The Jam Room, the per-app recorder, the spectrum analyser and the sleep timer are additive ABI
version 2 features (`FT_GetAbiVersion() == 2`). They work in both tiers: the backing track and
per-app recordings use `tap::ProcessLoopbackTap`, which needs no driver.

```mermaid
flowchart LR
    subgraph App["FineTune.App / FineTune.Core (UI thread)"]
        VM["JamRoomViewModel<br/>(Input, Backing, Metronome,<br/>Tuner, RecordBar)"] --> JS["JamRoomService<br/>settings.jamRoom"]
        RV["RecorderViewModel"] --> RS["RecordingService<br/>settings.recorder"]
        JS --> RS
    end
    JS -- "FT_JamConfigure / Start / Stop<br/>FT_JamGetStatus (polled every 33 ms)" --> W
    RS -- "FT_StartRecording / StopRecording<br/>FT_GetRecordingStatus" --> W
    subgraph Engine["FineTune.Engine"]
        W["Engine worker (MTA)<br/>JamSession, RecordingManager"]
        Cap["Capture RT thread<br/>CaptureEndpoint → JamDspChain:<br/>channel, gain, gate, EQ, reverb,<br/>monitor level + metronome, limiter"]
        Mon["Monitor render<br/>(RenderEndpoint, min period)"]
        Back["Backing RT thread<br/>ProcessLoopbackTap<br/>level × mute × duck"]
        Ana["Analysis thread (20 ms)<br/>YIN tuner"]
        Wr["Writer thread (20 ms)<br/>WavWriter, 32-bit float"]
        Cap -- "SPSC ring" --> Mon
        Cap -- "tuner ring" --> Ana
        Cap -- "duck sidechain (atomic)" --> Back
        Cap -- "input sink ring" --> Wr
        Back -- "backing / mix sink ring" --> Wr
    end
    Wr --> File["%USERPROFILE%\Music\FineTune Jams\*.wav"]
```

- **Control**: `JamRoomService` turns `settings.jamRoom` into an `FT_JamConfig`; every change is
  re-sent with `FT_JamConfigure`, which updates DSP parameters live (atomics and the EQ's atomic
  coefficient swap) and restarts only the streams whose device or channel changed.
- **Status**: `JamRoomService` polls `FT_JamGetStatus` every 33 ms (input and output peaks,
  latency, metronome beat index, tuner Hz / note / cents / confidence) while the room runs. Latency above 30 ms shows
  the "use a wired device" tip.
- **Backing ducking**: the capture thread computes the backing gain (level × mute × ducker
  envelope, 50 ms attack / 400 ms release) and publishes it to `GainLinks::jamBackingGain()`; the
  backing app's tap applies it in Tier A and the session-volume follower applies it in Tier B.
- **Recording**: each recording owns SPSC rings filled by exactly one RT thread (jam capture,
  jam backing, or an app's own process-loopback tap). A single writer thread drains them every
  20 ms into `WavWriter` and rewrites the header every 2 s so an interrupted file stays playable.
  No file I/O happens on an RT thread. `RecordingService` exposes the running recordings to the
  header recording chip and the Jam record bar.
- **Spectrum**: `FT_GetAppSpectrum` returns 48 log-spaced bins, taken post-EQ from the app's tap
  in Tier A or from a process-loopback analyser in Tier B; `SpectrumService` polls it at 30 fps
  only while the EQ panel is open.
- **Sleep timer**: `SleepTimerService` drives `FT_SetSleepFade(gain)` during the final fade; the
  engine stores it in `GainLinks::sleepFade()` (read by taps per packet) and re-applies session
  volumes for Tier B and untapped apps.

## 8. Device priority state machine (summary)

Owned by `AudioEngineCoordinator` (C#), driven by `FT_DEVEVT_*` events:

- **Higher-priority device connects** → `FT_SetDefaultDevice` (console + multimedia +
  communications) and record an `EchoTracker` token so the resulting `DEFAULT_CHANGED` echo is
  not mistaken for a user change.
- **Lower-priority device connects** → keep the default and arm `pendingAutoSwitch` (2.0 s wired,
  5.0 s Bluetooth). If Windows switches to the new device within that window, switch back to
  `lastConfirmedDefaultUID`; a change more than 1.0 s after the device settled is treated as a
  deliberate user choice.
- **Device disconnects** → select the highest-priority alive device, move follow-default apps
  with a crossfade, optional toast.
- **Input lock** uses the same mechanism for the capture default.

## 9. Process lifetime

```mermaid
stateDiagram-v2
    [*] --> Velopack: FineTune.exe [args]
    Velopack --> [*]: install / update / uninstall hook (Velopack exits the process)
    Velopack --> Cleanup: --cleanup-orphans
    Cleanup --> [*]: skipped while FineTune runs, else FT_Initialize → FT_RunOrphanCleanup → FT_Shutdown (exit 0 / 1 / 2)
    Velopack --> SingleInstance: VelopackApp.Build().Run() returns (normal start)
    SingleInstance --> Forward: mutex Local\FineTune.SingleInstance already owned
    Forward --> [*]: forward args or URL over the per-user pipe, exit
    SingleInstance --> Init: first instance
    Init --> Running: load settings → FT_Initialize (orphan cleanup) → enumerate → push app states → tray
    Running --> Running: devices / sessions / keys / URLs
    Running --> Exit: Quit, Ctrl+Q, log-off, shutdown
    Exit --> [*]: FlushSync → FT_Shutdown (restore routing)
```

## 10. The C ABI

`FineTune.Engine.dll` exposes a flat `extern "C"` API (`__cdecl`, `FT_` prefix) declared in
[`FineTuneEngine.h`](../src/FineTune.Engine/include/FineTuneEngine.h). It is the only boundary
between managed and native code: view models never P/Invoke directly, they go through
`IAudioEngine`, implemented by `NativeAudioEngine` over `Interop/EngineNative.cs`.

```mermaid
flowchart TB
    subgraph Managed["FineTune.exe / FineTune.Core (C#)"]
        VM["ViewModels, AudioEngineCoordinator,<br/>UrlHandler, ShortcutsRegistry"]
        IAE["IAudioEngine"]
        NAE["NativeAudioEngine"]
        PINV["Interop/EngineNative.cs<br/>[LibraryImport FineTune.Engine]"]
        FAKE["FakeAudioEngine<br/>(tests, design time)"]
        VM --> IAE
        IAE --> NAE --> PINV
        IAE -.-> FAKE
    end

    subgraph ABI["FineTuneEngine.h (stable C ABI, FT_ENGINE_ABI_VERSION)"]
        LIFE["Lifecycle<br/>FT_GetAbiVersion, FT_Initialize,<br/>FT_Shutdown, FT_GetEngineTier,<br/>FT_RunOrphanCleanup"]
        DEV["Devices<br/>FT_EnumerateDevices, FT_SetDefaultDevice,<br/>FT_Get/SetDeviceVolume, FT_SetDeviceMute,<br/>tier override, sample rate, FT_SetDeviceAutoEQ"]
        APP["Apps<br/>FT_EnumerateSessions, FT_SetAppState,<br/>FT_SetAppIgnored, FT_GetAppPeak,<br/>FT_SetGlobalDspSettings, system sounds"]
        KEYS["Keys and driver<br/>FT_EnableMediaKeyHook, FT_PlayVolumeFeedback,<br/>FT_IsVirtualSinkInstalled"]
        CBS["Callbacks (engine to app)<br/>FT_DeviceCallback, FT_SessionCallback,<br/>FT_MediaKeyCallback, FT_LogCallback"]
    end

    subgraph Native["FineTune.Engine.dll (C++20)"]
        WAS["wasapi/"]
        TAP["tap/"]
        DSP["dsp/ + loudness/"]
        DDCN["ddc/"]
        KEYN["keys/"]
    end

    PINV --> LIFE & DEV & APP & KEYS
    CBS --> PINV
    LIFE --> WAS & TAP
    DEV --> WAS & DDCN & DSP
    APP --> TAP & WAS & DSP
    KEYS --> KEYN
```

Rules for the ABI:

- **Plain data only**: fixed-size structs (`FT_AppState`, `FT_DeviceInfo`, `FT_EQSettings`,
  `FT_AutoEQProfile`, ...), `int32_t`/`float` scalars and UTF-16 `const wchar_t*` strings.
  No C++ types, exceptions or ownership transfer cross the boundary; the engine copies every
  input before returning, and strings passed to callbacks are valid only during the call.
- **Results**: functions return `FT_RESULT` (`FT_OK`, `FT_E_*`); `FT_E_DRIVER_REQUIRED` tells the
  app a feature needs Tier A, so it can show the *Enable Full DSP Engine* callout.
- **Threads**: calls may come from any app thread and are marshalled to the engine worker;
  callbacks arrive on engine threads and must be marshalled to the UI dispatcher by the app.
- **Versioning**: changes are additive only (new functions, enum values, trailing struct
  fields). `FT_GetAbiVersion()` is checked at start-up against `FT_ENGINE_ABI_VERSION`; every
  change is recorded in [CONVENTIONS.md](CONVENTIONS.md). CI verifies that every `FT_API`
  function in the header is exported unmangled from the DLL for both architectures.

## 11. Architectures, build and packaging

| Concern | Choice |
|---|---|
| Architectures | x64 and arm64 for every component. Native SIMD is guarded: `_M_X64`/`_M_IX86` use SSE2, `_M_ARM64` uses NEON or scalar code; no AVX-only path without runtime dispatch. |
| Native build | Top-level `CMakeLists.txt`, MSVC C++20, `/W4` (CI adds warnings-as-errors), output in `build/engine/<arch>/<config>`. The portable DSP subset also builds with g++ for quick local checks. |
| Managed build | `FineTune.sln`, .NET 8, WinUI 3 / Windows App SDK, unpackaged (`WindowsPackageType=None`), self-contained publish per runtime (`win-x64`, `win-arm64`). |
| Driver | `src/FineTune.VirtualSink/FineTuneVirtualSink.sln` (WDK), optional, shipped as a separate zip. |
| Installer and updates | Velopack: `vpk pack` produces `FineTuneSetup-win-<arch>.exe`, full/delta `.nupkg` packages and `releases.<channel>.json` (channel `win` for x64, `win-arm64` for arm64). The app calls `VelopackApp.Build().Run()` first in `Main` and updates from GitHub Releases. |
| Other distribution | Portable zip per architecture, winget (`lekhanpro.FineTune`), Scoop (`lekhanpro/finetune`). |
| Integrity | `SHA256SUMS.txt`, GitHub build-provenance attestations, optional Authenticode signing. |

```mermaid
flowchart LR
    TAG["git tag vX.Y.Z"] --> VER["Resolve version"]
    VER --> DRV["Driver build<br/>x64 + arm64 (optional)"]
    VER --> PKG["package-release.ps1 per arch:<br/>stamp version, CMake engine (/W4 /WX),<br/>ctest, dotnet test, publish,<br/>sign, portable zip, vpk pack"]
    DRV -.-> PKG
    PKG --> PUB["SHA256SUMS, attestation,<br/>GitHub Release"]
    PUB --> WG["winget PR"]
    PUB --> SC["Scoop bucket"]
```

The same script, [`scripts/package-release.ps1`](../scripts/package-release.ps1), builds a release
locally; see [BUILDING.md](BUILDING.md#releasing).
