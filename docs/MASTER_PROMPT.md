# Master Implementation Prompt: Porting FineTune (`ronitsingh10/FineTune`) to Windows 10/11

> Copy everything below the horizontal rule (`---`) as your Master Prompt for an autonomous coding agent or Windows engineering team. Every architectural decision, mathematical constant, UI token, state machine invariant, and Windows API boundary is derived directly from `ronitsingh10/FineTune` and mapped to production Windows internals.

---

## Role & Mission

You are a Principal Windows Systems & Audio Engineer and Senior Fluent/WinUI 3 Architect. Build **FineTune for Windows** — a faithful, lightweight, free and open-source (GPL-3.0) port of **[ronitsingh10/FineTune](https://github.com/ronitsingh10/FineTune)** from macOS (Swift / SwiftUI / CoreAudio / Accelerate) to **Windows 10 (21H2+, Build 20348+) and Windows 11**.

Your mission is **100% functional, mathematical, and UX parity** with the macOS original: per-app volume sliders (0–100% with square-law perceptual curve), 2×/3×/4× digital boost with soft limiting, per-app single & simultaneous multi-device output routing, 10-band graphic EQ with 20 built-in presets and user presets, per-device AutoEQ headphone correction (live GitHub catalog + `ParametricEQ.txt` import), ISO 226:2023 loudness compensation + ITU-R BS.1770 loudness equalization, smart 3-tier device volume control (WASAPI Hardware, DDC/CI monitor speakers, Software), device priority auto-switching with fallback/restore, input device lock, Bluetooth paired device management, global hotkeys, system media key interception with Tahoe/Classic volume HUDs, `finetune://` URL schemes, and a crisp Acrylic glass system-tray popup with full keyboard navigation.

---

## 1. Recommended Tech Stack & Repository Structure

Use a **clean two-layer hybrid architecture** so the real-time audio threads are 100% immune to Garbage Collection pauses while the UI achieves native Windows 11 Acrylic/Mica craft:

1. **Native C++20 Audio & System Engine (`FineTune.Engine.dll`)**:
   - Exposes a flat C-ABI (`extern "C"`) + callback/event bridge consumed by the app shell.
   - Owns all WASAPI COM calls, Process Loopback taps, virtual sink driver management, `IAudioPolicyConfigFactory` routing, `IPolicyConfig` default switching, lock-free real-time DSP pipelines (SIMD-accelerated via SSE2/AVX2 or DirectXMath/intrinsics), `dxva2.dll` DDC/CI monitor I/O, and `WH_KEYBOARD_LL` media-key hook.
2. **Optional Virtual Audio Sink Driver (`FineTuneVirtualSink`, WDK SysVAD-derived)**:
   - A minimal, headless WDM/WaveRT virtual stereo/multichannel render-only endpoint (`"FineTune Audio Sink"`), hidden from FineTune's user-facing device list, required for **full-parity** muting/isolation of apps receiving DSP (EQ, AutoEQ, Boost >100%, Loudness) and multi-device fan-out.
   - Paired with a **Graceful Driverless Mode** so FineTune works immediately out-of-the-box without driver installation (see §2).
3. **UI & App Shell (`FineTune.App`, C# .NET 8/9 + WinUI 3 / Windows App SDK)**:
   - Unpackaged or MSIX-capable desktop tray app (`WinUI 3` with `DesktopAcrylicBackdrop`, `Segoe Fluent Icons`, `DWMWA_WINDOW_CORNER_PREFERENCE`).
   - Owns `SettingsManager` (JSON persistence), `AutoEQFetcher` / `AutoEQProfileManager`, `BluetoothDeviceMonitor` (WinRT `Windows.Devices.Enumeration`), `URLHandler` + single-instance IPC, `ShortcutsRegistry` + `TargetAppResolver`, Tray Icon coordinator (`NOTIFYICONDATAW`), Popup window, Settings window, and HUD windows.

### Target Solution Layout

```text
FineTune-Windows/
├── src/
│   ├── FineTune.Engine/                  # C++20 native DLL (CMake / MSBuild)
│   │   ├── include/FineTuneEngine.h      # Stable C-ABI contract
│   │   ├── wasapi/                       # IMMDeviceEnumerator, IMMNotificationClient, AudioSessionMonitor, PolicyConfig
│   │   ├── tap/                          # ProcessLoopbackTap, MultiDeviceRenderer, CrossfadeState, OutputGate, CrashGuard
│   │   ├── dsp/                          # BiquadMath, BiquadProcessor, EQProcessor, AutoEQProcessor, SoftLimiter
│   │   ├── loudness/                     # ISO226Contours, LoudnessCompensator, KWeightingFilter, LoudnessDetector, GainComputer, GainSmoother, LoudnessEqualizer
│   │   ├── ddc/                          # dxva2.dll PhysicalMonitor VCP 0x62 / 0x8D controller
│   │   └── keys/                         # WH_KEYBOARD_LL media key interceptor + feedback tone
│   ├── FineTune.VirtualSink/             # Minimal WDK WaveRT null render endpoint (.inf / .sys) + installer helper
│   └── FineTune.App/                     # .NET 8 + WinUI 3 Desktop App
│       ├── Interop/                      # P/Invoke bindings + Win32 tray / window / hotkey / fullscreen helpers
│       ├── Models/                       # AudioApp, AudioDevice, BoostLevel, EQPreset, EQSettings, UserEQPreset, AutoEQProfile, VolumeMapping, VolumeState
│       ├── Services/                     # SettingsManager, AutoEQFetcher, AutoEQParser, AutoEQProfileManager, BluetoothDeviceMonitor, TargetAppResolver, ShortcutsRegistry, UrlHandler, UpdateManager
│       ├── ViewModels/                   # TrayPopupViewModel, DeviceInspectorViewModel, SettingsViewModel, HudViewModel
│       ├── DesignSystem/                 # DesignTokens, ThemeResources, AcrylicWindowHelper
│       ├── Views/                        # TrayPopupWindow, SettingsWindow (5 tabs), TahoeHudWindow, ClassicHudWindow
│       └── Components/                   # Custom sliders, VUMeter, EQPanel, AutoEQSearchPanel, DevicePicker, EditablePercentage, DeviceDetailPanel
└── tests/
    ├── FineTune.Engine.Tests/            # GoogleTest / Catch2: BiquadMath, SoftLimiter, ISO226, LoudnessEqualizer, Crossfade, OutputGate
    └── FineTune.App.Tests/               # xUnit: VolumeMapping, EQPreset, AutoEQParser, SettingsManager migrations, URLHandler, Shortcuts, KeyboardNav
```

---

## 2. Core Windows Audio Capture, Isolation & Routing Architecture

### Why macOS `CATapDescription` Cannot Be Copied Literally
On macOS 15+, `CATapDescription` + `CATapMuteBehavior.mutedWhenTapped` atomically captures a target PID's audio and mutes the original stream before it hits speakers.
On Windows 10 (Build 20348+) / Windows 11, WASAPI Process Loopback (`ActivateAudioInterfaceAsync` with `VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK` and `PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE`) captures a process tree's audio **without muting the original render stream**, and muting `ISimpleAudioVolume` on that app's session also silences the process loopback capture.

Solve this cleanly with a **Two-Tier Audio Engine**:

### Tier A: Full DSP & Multi-Device Mode (When `FineTune Virtual Sink` Is Installed)
1. **Virtual Null Sink Endpoint**:
   - A tiny WDK WaveRT null render device (`"FineTune Audio Sink"`), filtered out of all user-facing `OutputDevices` lists and default-device auto-selection.
   - Its sole purpose is to act as an active, silent audio sink where managed apps render full-scale PCM at 100% session volume (`ISimpleAudioVolume = 1.0, muted = false`).
2. **Per-App Isolation via Policy Config**:
   - Obtain `IPolicyConfig` (Vista/10/11) and `IAudioPolicyConfigFactory` (`RoGetActivationFactory("Windows.Media.Internal.AudioPolicyConfig")`).
   - Note: `IAudioPolicyConfigFactory` vtable layout differs subtly between Windows 10 builds and Windows 11; implement a version-probed COM wrapper (referencing EarTrumpet / SoundSwitch vtable verification) with safe `HRESULT` fallback.
   - For every active, non-ignored app (`AudioApp`), call `SetPersistedDefaultAudioEndpoint(pid, eRender, eMultimedia, virtualSinkEndpointId)` (and `eConsole`) so the app renders silently into `FineTune Virtual Sink`.
   - When an app is **ignored** (`ignoredApps`), tear down its tap and restore `SetPersistedDefaultAudioEndpoint(pid, eRender, ..., nullptr)` to return it to native Windows audio.
3. **Per-Process Tap & Multi-Device Rendering**:
   - Capture the app's process tree via `ActivateAudioInterfaceAsync(VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK, IID_IAudioClient, &AUDIOCLIENT_ACTIVATION_PARAMS{ PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE, pid })` using `AUDCLNT_STREAMFLAGS_LOOPBACK | AUDCLNT_STREAMFLAGS_EVENTCALLBACK` in 32-bit Float stereo/multichannel format.
   - Feed captured frames through the **RT-Safe DSP Pipeline** (§3).
   - Render processed frames via `IAudioClient3::InitializeSharedAudioStream` (low-latency event-driven shared mode, falling back to `IAudioClient::Initialize` 10ms event-driven) to:
     - **Single Mode**: Either the current Windows default physical output (`followsDefault`) or a user-chosen explicit physical `deviceUID`.
     - **Multi Mode**: Simultaneously open render clients for N chosen physical devices (`selectedDeviceUIDs`). Use a lock-free SPSC ring buffer per destination + linear/Hermite fractional sample-rate/clock-drift compensator driven by each destination endpoint's `IAudioClock` / render event cadence so multiple USB/BT/built-in DACs never drift out of sync or glitch.
4. **CrashGuard & Orphaned Sink Cleanup (CRITICAL)**:
   - Because `SetPersistedDefaultAudioEndpoint` persists in the Windows registry/audio policy store, if FineTune exits abnormally while apps are routed to `FineTune Virtual Sink`, those apps would be silent on relaunch!
   - Maintain a persistent journal (`active_tapped_pids.json` or registry subkey) of apps currently redirected to `FineTune Virtual Sink`.
   - **On clean shutdown** (`App.Exiting`, `WM_QUERYENDSESSION`, `CTRL_CLOSE_EVENT`): synchronously restore every redirected app's persisted endpoint to `nullptr` (or its prior non-virtual device).
   - **On startup (`OrphanedTapCleanup`)** AND via an optional lightweight watchdog/uninstaller hook: scan persisted per-app audio policies / journal for any entries pointing to `FineTune Virtual Sink` and clear them immediately before initializing taps.

### Tier B: Graceful Driverless Fallback Mode (Out-of-the-Box Without Driver)
If `FineTune Virtual Sink` is not installed:
- FineTune **still launches and works cleanly**:
  - Enumerates active audio sessions via `IMMDeviceEnumerator` + `IAudioSessionManager2` + `IAudioSessionEnumerator` (grouping multi-process apps like Chrome/Edge/Electron/Discord by parent process / `GetProcessId` + executable/AppUserModelID).
  - Controls per-app volume (`0–100%` using `VolumeMapping` `x^2` curve) and mute via `ISimpleAudioVolume`.
  - Reads live VU levels via `IAudioMeterInformation::GetPeakValue`.
  - Routes Single-mode apps via `IAudioPolicyConfigFactory::SetPersistedDefaultAudioEndpoint`.
  - Full control over Output/Input default devices, Priority Auto-Switch, Input Lock, Hardware + DDC/CI device volumes, Media Keys & HUDs, Hotkeys, and URL schemes.
- Features requiring PCM interception (**Boost 2×/3×/4×, Per-App 10-band EQ, AutoEQ, Loudness Compensation/Equalization, Multi-Device simultaneous output**) show a crisp inline callout / badge in Settings → Audio and expanded EQ/Multi panels with a one-click **"Enable Full DSP Engine (Install Virtual Audio Sink)"** action.

---

## 3. Exact Real-Time DSP Pipeline & Mathematical Specifications

All audio processing runs on native C++20 RT threads with **zero heap allocations, zero mutexes/locks, zero COM/WinRT calls, zero logging**. Settings/coefficient updates are computed on the UI/worker thread and published via `std::atomic<T*>` pointer swaps with a **500 ms deferred deletion grace period** (exceeding worst-case buffer duration).

Execute stages in this **exact order** per app tap:

### Stage 1: Output Gate, Crossfade, Volume Ramp & Channel Mapping
1. **3-Phase Click-Free Output Gate** (`advanceOutputGate`):
   - Phase `0` (`armed`): muted (`gain = 0`) until peak > silence threshold (`~1e-5`); transitions to Phase `1`.
   - Phase `1` (`ramping`): half-cosine fade-in `0.5 * (1 - cos(π * progress))` over ~15–20 ms until `progress >= 1.0`, then Phase `2`.
   - Phase `2` (`open`): `gain = 1.0`; if input remains silent (also fed synthetic silence while muted so unmute after long mute fades in smoothly!) for `silenceHoldSamples` (~500 ms), re-arms to Phase `0`.
2. **Per-App Volume Mapping & Ramp**:
   - Per-app slider `[0.0, 1.0]` converts to linear PCM gain via square-law perceptual curve (`VolumeMapping.sliderToGain`):
     $$\text{appGain} = \min(s, 1.0)^2 \quad \text{(e.g. } s = 0.50 \implies 0.25 \approx -12\text{ dB)}$$
   - Inverse (`gainToSlider`): $s = \sqrt{\min(g, 1.0)}$.
   - Effective target volume = `appGain * boostMultiplier` (`1.0`, `2.0`, `3.0`, or `4.0`).
   - If the app is in Single-device mode on a `.software`-tier output device, multiply by `deviceSoftwareGain` (`slider^2`). (Do **not** apply device software gain in Multi mode.)
   - Smooth sample-by-sample: `currentVol += (targetVol - currentVol) * rampCoefficient`.
   - Multiply by `crossfadeMultiplier` (smooth equal-power / cosine fade during device switches) and `outputGateMultiplier`.
3. **Channel Adaptation**:
   - `inCh == outCh`: sample copy with gain.
   - `inCh == 2 && outCh > 2`: zero destination channels, place L/R on `preferredStereoLeft` / `preferredStereoRight` (default `0, 1`).
   - `inCh == 1 && outCh > 1`: mono broadcast to `safeLeft` and `safeRight`.
   - General `inCh != outCh`: copy `min(inCh, outCh)` channels, zero remainder.

### Stage 2: Per-App 10-Band Graphic EQ (`EQProcessor`)
- **10 ISO Center Frequencies (Hz)**: `[31.25, 62.5, 125, 250, 500, 1000, 2000, 4000, 8000, 16000]`.
  - UI Labels: `["32", "64", "125", "250", "500", "1k", "2k", "4k", "8k", "16k"]`.
- **Gain Range**: `[-12.0, +12.0]` dB.
- **Filter Topology**: 10 cascaded RBJ Audio EQ Cookbook **Peaking EQ** biquads with `Q = 1.4`.
- **Nyquist Guard**: Any band with `frequency >= sampleRate / 2.0` MUST be bypassed with unity coefficients `[1, 0, 0, 0, 0]` to prevent unstable poles.
- **Smooth Updates**: Do **not** zero delay buffers when gains change (only zero delay buffers on init, sample rate change, or NaN recovery) to avoid audible clicks during slider drags.
- **20 Built-In Presets (5 Categories)**:
  - **Utility**: `Flat` `[0,0,0,0,0,0,0,0,0,0]`, `Bass Boost` `[6,6,5,-1,0,0,0,0,0,0]`, `Bass Cut` `[-6,-5,-4,-2,0,0,0,0,0,0]`, `Treble Boost` `[0,0,0,0,0,0,2,4,5,6]`
  - **Speech**: `Vocal Clarity` `[-4,-2,-1,-3,0,2,4,4,1,0]`, `Podcast` `[-6,-4,-2,-1,0,2,4,3,1,0]`, `Spoken Word` `[-8,-6,-3,-2,0,2,4,4,2,0]`
  - **Listening**: `Loudness` `[5,4,2,0,-2,-2,0,2,4,5]`, `Late Night` `[-6,-4,-2,0,0,1,2,2,1,0]`, `Small Speakers` `[3,4,5,2,0,1,2,2,1,0]`
  - **Music**: `Rock` `[4,3,2,0,-1,0,2,3,2,1]`, `Pop` `[3,3,2,0,-1,1,2,3,3,4]`, `Electronic` `[7,6,4,0,-2,-2,1,3,4,3]`, `Jazz` `[3,2,1,0,0,0,1,2,2,1]`, `Classical` `[0,0,0,0,0,0,1,2,2,2]`, `Hip-Hop` `[6,5,4,0,-1,0,2,3,4,3]`, `R&B` `[4,4,3,1,-1,0,2,3,3,2]`, `Deep` `[5,6,4,1,-2,-2,0,1,2,1]`, `Acoustic` `[0,1,2,2,1,0,1,2,2,1]`
  - **Media**: `Movie` `[4,4,3,-1,-1,1,3,3,2,1]`

### Stage 3: Per-Device AutoEQ Parametric EQ (`AutoEQProcessor`)
- **Preamp Stage**: Applied before the biquad cascade when `autoEQPreampEnabled == true`: $\text{gain} = 10^{\text{preampDB}/20}$, clamped to `[-30, +30]` dB (or `1.0` when preamp is bypassed, relying on Stage 6 `SoftLimiter`).
- **Filter Types**: Up to `10` filters per profile supporting `PK`/`PEQ` (Peaking), `LS`/`LSC` (RBJ Low Shelf), and `HS`/`HSC` (RBJ High Shelf); validated (`frequency > 0`, `Q > 0`, `|gainDB| <= 30`).
- **Bilinear Pre-Warping**: When `abs(profile.optimizedSampleRate - deviceSampleRate) > 1.0` (profiles default to `48000 Hz`), pre-warp each filter frequency:
  $$f_{\text{analog}} = \frac{f_{s,\text{src}}}{\pi}\tan\!\left(\frac{\pi f}{f_{s,\text{src}}}\right), \qquad f_{\text{warped}} = \frac{f_{s,\text{dst}}}{\pi}\arctan\!\left(\frac{\pi f_{\text{analog}}}{f_{s,\text{dst}}}\right)$$
  Bypass with unity if $f_{\text{warped}} \le 0$ or $f_{\text{warped}} \ge f_{s,\text{dst}}/2$.

### Stage 4: Loudness Equalization (`LoudnessEqualizer`)
Wideband dynamic leveler keeping perceived loudness near a target level:
- **Sidechain**: Downmix channels to mono, filter with **ITU-R BS.1770 K-Weighting** (Stage 1: High-Shelf `+4.0 dB` at `1500 Hz`, $Q = 1/\sqrt{2}$; Stage 2: 2nd-order Butterworth High-Pass at `38.0 Hz`, $Q = 1/\sqrt{2}$; Transposed Direct Form II).
- **Sliding-Window RMS Detector**: Ring buffer of squared K-weighted samples over `analysisWindowMs = 400 ms`, updating every `analysisHopMs = 100 ms`. Asymmetric dB smoothing: `detectorAttackMs = 25 ms`, `detectorReleaseMs = 600 ms`, $\alpha = 1 - e^{-\text{hopMs}/\text{timeMs}}$.
- **Soft-Knee Gain Computer**:
  - `targetLoudnessDb = -12`, `maxBoostDb = 6`, `maxCutDb = 4`
  - `compressionThresholdOffsetDb = 6`, `compressionRatio = 1.6`, `compressionKneeDb = 8`
  - Noise-floor guard: if `smoothedLevelDb < -40 dB` (`noiseFloorThresholdDb`), cap positive boost to `lowLevelMaxBoostDb = 0.5 dB`.
- **Gain Smoother**: Asymmetric smoothing per hop (`gainAttackMs = 250 ms` when reducing gain, `gainReleaseMs = 3000 ms` when recovering gain), applied as `dbToLinear(smoothedGain)` to all output channels.

### Stage 5: ISO 226:2023 Loudness Compensation (`LoudnessCompensator`)
Frequency-dependent spectral balance correction at low listening levels:
- **Volume → Phon**:
  $$\text{phon}(v) = 20.0 + (80.0 - 20.0)\sqrt{\text{clamp}(v, 0, 1)}, \qquad v = \text{deviceVolume} \times \text{appSliderGain}$$
  (Reference level = `80.0` phon; skip recompute if active and `|phon - currentPhon| < 1.0`; bypass when all fitted gains `< 0.1 dB`).
- **Normative ISO 226:2023 Formula (1) & Table 1** across the 29 1/3-octave bands `[20 .. 12500 Hz]` with `αf`, `LU`, `Tf` (including ISO 389-7:2019 20 Hz `Tf = 78.1 dB`), `αr = 0.300`, normalized around `1000 Hz` (`index 17`):
  $$\Delta G(f) = \left(L_p(f) - L_p(1\text{kHz})\right) - \left(L_{\text{ref}}(f) - L_{\text{ref}}(1\text{kHz})\right)$$
- **4-Section Biquad Cascade Least-Squares Fit**:
  Fit log-interpolated target curve across `96` log-spaced points (`20 Hz – 20 kHz`) via 3 Gauss-Jordan iterations onto:
  1. `80 Hz` Low-Shelf, `Q = 0.707`
  2. `180 Hz` Peaking, `Q = 0.7`
  3. `3200 Hz` Peaking, `Q = 0.7`
  4. `10000 Hz` High-Shelf, `Q = 0.85`
- **Unified Settings Toggle**: In Settings → Audio, *"Loudness Compensation"* enables/disables both `loudnessCompensationEnabled` and `loudnessEqualizationEnabled` together (matching `AppSettings.setUnifiedLoudnessEnabled`).

### Stage 6: RT-Safe Soft Limiter (`SoftLimiter`)
- Fast peak scan across interleaved samples (`max(|x|)`). If peak $\le 0.95$, skip buffer completely (zero overhead on normal signals).
- Otherwise apply asymptotic compression per sample (`threshold = 0.95`, `ceiling = 1.0`, `headroom = 0.05`):
  $$\text{out}(x) = \text{sign}(x)\left(0.95 + 0.05 \cdot \frac{|x| - 0.95}{(|x| - 0.95) + 0.05}\right)$$
  Guaranteed bounded inside $[-1.0, +1.0]$ for all finite inputs.

### NaN Safety & VU Peak Tracking
- Before DSP, measure input peak per buffer; smooth primary VU peak exponentially (`alpha ≈ 0.35`, matching 30fps VU meter polling).
- After biquad stages, if any output sample is `NaN`/`Inf`, immediately zero biquad delay lines and output buffer.

---

## 4. Windows Device Monitoring, Volume Backends & Priority State Machine

### Device Enumeration & Hotplug (`AudioDeviceMonitor`)
- Use `IMMDeviceEnumerator` + `IMMNotificationClient` (`OnDeviceAdded`, `OnDeviceRemoved`, `OnDeviceStateChanged`, `OnDefaultDeviceChanged`, `OnPropertyValueChanged`) for `eRender` (Output) and `eCapture` (Input), filtering to `DEVICE_STATE_ACTIVE` and excluding `FineTune Audio Sink`.
- Persist devices by stable **WASAPI Endpoint ID (`LPWSTR` string)** as `device.uid`.
- Read transport type from `PKEY_Device_EnumeratorName` / `DEVPKEY_Device_BusTypeGuid` / endpoint form factor (`PKEY_AudioEndpoint_FormFactor`: `Headphones`, `Headset`, `Speakers`, `LineLevel`, `SPDIF`, `HDMI`, `DisplayPort`, `Bluetooth` via `BTH`/`BTHENUM`, `USB` via `USB`, `Virtual`).
- **AutoEQ Eligibility (`supportsAutoEQ`)**: `false` for HDMI, DisplayPort, S/PDIF, Virtual, known display speakers; `true` for Headphones, Headsets, Bluetooth audio, USB DACs/dongles, and 3.5mm headphone jacks (`EndpointFormFactor::Headphones` / `Headset`).
- **Device Inspector Data**: Query `IAudioClient::GetMixFormat` / `PKEY_AudioEngine_DeviceFormat` (sample rate, bit depth, format), enumerated supported sample rates (`44.1, 48, 88.2, 96, 176.4, 192 kHz` via `IsFormatSupported` + format update via `IPolicyConfig::SetDeviceFormat` where allowed), `device.uid` with inline copy, and **Exclusive / Hog Mode detection** (`AUDCLNT_E_DEVICE_IN_USE` / exclusive session probe).

### Smart 3-Tier Output Volume Backend (`DeviceVolumeMonitor`)
1. **Tier 1: `.hardware` (Default if endpoint supports volume)**:
   - Use WASAPI `IAudioEndpointVolume::GetMasterVolumeLevelScalar` / `SetMasterVolumeLevelScalar` and `GetMute` / `SetMute` + `IAudioEndpointVolumeCallback` for external synchronization (e.g., Windows Tray mixer or headset hardware buttons).
   - **Identity Slider Mapping**: Do **NOT** apply `VolumeMapping` `x^2` curve here! Windows `IAudioEndpointVolume` scalar is already audio-tapered by Windows (per Microsoft *"Audio-Tapered Volume Controls"*).
   - **Quantization Loop Guard**: Maintain `isUpdatingSliderFromDevice` / drag lock so discrete-step USB DAC round-trips don't cause slider jitter or write-back spirals.
2. **Tier 2: `.ddc` (External Monitor Speakers via DDC/CI)**:
   - Enumerate monitors via `EnumDisplayMonitors` + `GetNumberOfPhysicalMonitorsFromHMONITOR` / `GetPhysicalMonitorsFromHMONITOR` (`dxva2.dll`).
   - Match HDMI/DisplayPort audio endpoints to monitors via EDID / device display name / GPU-audio topology (`DISPLAYCONFIG_TARGET_DEVICE_NAME`).
   - Probe VCP code **`0x62` (Audio Speaker Volume)** via `GetVCPFeatureAndVCPFeatureReply`.
   - Write integer `0–100` via `SetVCPFeature(hMonitor, 0x62, vol)` on a dedicated serial background thread debounced at **100 ms** to avoid saturating the I²C/AUX DDC bus.
   - **Software Mute for DDC**: Store pre-mute volume (`ddcSavedVolumes`), flush immediately (`flushSync()`), set `ddcMuteStates[uid] = true`, write VCP `0x62 = 0` (and optionally VCP `0x8D` Audio Mute if supported); restore saved volume on unmute. Identity mapping (`0–100` matches monitor OSD).
3. **Tier 3: `.software` (Fallback / User Override)**:
   - Used automatically when an endpoint lacks hardware/DDC volume control, OR when the user flips **"Use FineTune's software volume"** in the Device Inspector (`deviceVolumeTierOverride[uid] = .software`).
   - Persists `softwareDeviceVolumes` / `softwareDeviceMuteStates` / `softwareDeviceSavedVolumes` in `settings.json`, applies `VolumeMapping` `x^2` perceptual gain inside single-device taps, and leaves the Windows endpoint at 100%.

### Output Priority & Auto-Switch State Machine (`AudioEngine`)
- Store `outputDevicePriority: [String]` and `inputDevicePriority: [String]` (ordered UIDs; new devices auto-register).
- On device connect (`OnDeviceAdded` / `DEVICE_STATE_ACTIVE`):
  - If connected device ranks **higher** than current default (or current default isn't alive), switch Windows default output via `IPolicyConfig::SetDefaultEndpoint(uid, eConsole | eMultimedia | eCommunications)` and record an `EchoTracker` token.
  - If connected device ranks **lower**, keep current default and enter `pendingAutoSwitch(connectedUID, gracePeriod)` (**2.0 s** wired, **5.0 s** Bluetooth) so if Windows/driver auto-switches to the newly plugged headset/HDMI monitor within the grace window, FineTune immediately overrides back to `lastConfirmedDefaultUID` (with a **1.0 s** settling heuristic distinguishing rapid driver switches from deliberate user changes in Windows Settings!).
- On device disconnect:
  - Immediately select highest-priority alive connected fallback device; move `followsDefault` apps smoothly; display Windows Toast notification (if `showDeviceDisconnectAlerts` enabled) detailing disconnected device, fallback, and affected app count.
- **Auto-Restore**: When a higher-priority device reconnects, apps previously routed to it (or following default) automatically restore with their saved volume, boost, EQ, AutoEQ, and routing intact.

### Input Device Lock
- When `lockInputDevice == true` (default `true`):
  - Persist `preferredInputDeviceUID` (user's explicit choice) and `lockedInputDeviceUID` (active lock, falling back to built-in mic if preferred is disconnected).
  - If Windows auto-switches the default capture device when a Bluetooth headset or webcam plugs in, intercept via `pendingAutoSwitch` + `EchoTracker` and restore the locked mic; when `preferredInputDeviceUID` reconnects, re-lock to it automatically.

### Bluetooth Paired Devices & A2DP ↔ HFP Sample-Rate Transitions
- Query paired-but-disconnected Bluetooth audio devices (A2DP `0x110B` / HFP `0x111E` / LE Audio) via WinRT `Windows.Devices.Enumeration` (`DeviceInformation.FindAllAsync` + `BluetoothDevice`) and show them in Edit Mode under **"PAIRED"** with **Connect** buttons (12s timeout + inline error state).
- Monitor `OnPropertyValueChanged` (`PKEY_AudioEngine_DeviceFormat`) on Bluetooth endpoints so when a call activates HFP/SCO (e.g., 48 kHz → 16 kHz) or ends back to A2DP, active taps cleanly re-initialize render streams and recompute biquad coefficients at the new sample rate.

### Windows System Sounds & Alert Volume
- Map Settings → Audio → **Alert Volume** to Windows' special System Sounds audio session (`IAudioSessionControl2::IsSystemSoundsSession() == S_OK`) on the default output endpoint via `ISimpleAudioVolume` (bidirectional sync with Windows Volume Mixer).
- For **System Sounds Device**: Windows routes system notification sounds to the Windows Default Communications/Multimedia endpoint rather than an independent hardware property like CoreAudio's `DefaultSystemOutputDevice`. Either follow system default cleanly (displaying this Windows behavior accurately) or route system notifications via policy where supported, without faking non-functional controls.

---

## 5. AutoEQ Headphone Correction, URL Schemes, Media Keys & Global Shortcuts

### AutoEQ Catalog & Parser
- **Catalog URL**: `https://raw.githubusercontent.com/jaakkopasanen/AutoEq/master/results/INDEX.md`
- **Profile URL Base**: `https://raw.githubusercontent.com/jaakkopasanen/AutoEq/master/results/<url-encoded-relativePath>/<url-encoded-name> ParametricEQ.txt`
- **Deduplication Priority**: `oratory1990` > `crinacle` > `Rtings` > `Innerfidelity` > `Super Review` > `Headphone.com Legacy`.
- **Caching**: Store `autoeq-catalog.json` (7-day TTL, background refresh when stale) and fetched `.txt` files + imported `.txt` files under `%LOCALAPPDATA%\FineTune\AutoEQ\`.
- **3-Tier Fuzzy Search**:
  1. Exact case-insensitive substring (`+100`, `+50` prefix, `+100` exact match, length bonus).
  2. Normalized alphanumeric substring (`+50`, `+25` prefix).
  3. Token-based Levenshtein distance match (max distance `1` for tokens $\le 4$ chars, `2` otherwise; capped `< 50`).
- **EqualizerAPO Parser**: Parse `Preamp: <float> dB` (clamped `±30 dB`) and `Filter N: ON <PK|PEQ|LS|LSC|HS|HSC> Fc <Hz> Hz Gain <dB> dB Q <q>` (max `10` filters).

### Media Keys & On-Screen Volume HUD
- **Media Key Interception (`MediaKeyMonitor`)**:
  - When `mediaKeyControlEnabled == true`, install a low-level keyboard hook (`SetWindowsHookExW(WH_KEYBOARD_LL, ...)` on a dedicated message-pumped thread, **never** doing heavy work inside the hook callback — post asynchronously to dispatcher and return `1` to swallow `VK_VOLUME_UP`, `VK_VOLUME_DOWN`, `VK_VOLUME_MUTE` so Windows' native top-left OSD does not double-fire!).
  - **Graceful Cleanup & Sleep/Wake Resilience**: Uninstall/reinstall hook cleanly on `WM_POWERBROADCAST` (`PBT_APMRESUMEAUTOMATIC`) and session lock/unlock (`WTSRegisterSessionNotification`).
  - **DDC Rate Limiting**: Enforce an **80 ms** minimum floor between consecutive DDC writes at key-repeat rates.
  - **Volume Feedback Sound**: Optionally play a subtle Windows volume pop sound (throttled at `0.15 s` cooldown, scaled appropriately for `.software` vs `.hardware`/`.ddc` tiers).
- **Volume HUD Windows (`HUDWindowController`)**:
  - Create non-activating always-on-top Acrylic tool windows (`WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE`), auto-hiding after `1100 ms` (paused while pointer hovers over interactive HUD).
  - **Fullscreen Suppression**: Check `SHQueryUserNotificationState` (`QUNS_BUSY`, `QUNS_RUNNING_D3D_FULL_SCREEN`, `QUNS_PRESENTATION_MODE`) or foreground window bounds == monitor bounds — skip showing HUD when a fullscreen game/video is active. Also skip HUD when the FineTune Tray Popup is open.
  - **Two Styles**:
    1. **Tahoe Style (`300 × 72`, `cornerRadius = 22`)**: Device/App name bold, wave/mute speaker icon (`0` / `1..33` / `34..66` / `67..100` / muted), interactive Acrylic slider + scroll-wheel step, right-aligned tabular percentage. Also supports Per-App Volume HUD, Per-App Mute HUD, and "No controllable app" feedback HUD.
    2. **Classic Style (`200 × 200`, `cornerRadius = 16`, click-through `WS_EX_TRANSPARENT`)**: `80 pt` centered speaker glyph + 16-tile segment bar (`7.5 × 7.5`, `2 pt` spacing).

### Global Shortcuts & Target App Resolver
- **4 Recordable Actions (`ShortcutAction`)**:
  1. `togglePopup` — Toggle FineTune Popup (opens/closes popup even over fullscreen apps).
  2. `frontmostAppVolumeUp` — App Volume Up (**supports key-repeat**: 450 ms initial delay, 60 ms interval).
  3. `frontmostAppVolumeDown` — App Volume Down (**supports key-repeat**).
  4. `frontmostAppMuteToggle` — App Mute Toggle.
- **Target Resolution (`TargetAppResolver`)**:
  1. Collect active apps currently making sound (`isAudibleNow`: active session / non-zero meter or recent render callbacks), excluding FineTune itself and Windows system audio daemons (`svchost` audio, `audiodg`, `SystemSounds`).
  2. If the foreground window's app (`GetForegroundWindow` + `GetWindowThreadProcessId`, resolved through helper/parent tree) is among audible candidates, choose it and remember as `lastTargetedApp`.
  3. Otherwise choose `lastTargetedApp` if still audible; else first audible candidate.
  4. If nothing is audible, fall back to the frontmost non-FineTune app and display the *"Not controlled / not playing audio"* feedback HUD.
- **Configurable Step Sizes (`VolumeHotkeyStep`)**: `Coarse (12.5%)`, `Normal (6.25%)`, `Fine (3.13%)`, `Extra-Fine (1.56%)`. Governs media keys, global hotkeys, and popup `←`/`→` navigation (`Shift = 2×`).
- **Auto-Unmute on Volume Up**: Pressing Volume Up while muted unmutes and applies the stepped level in one keystroke; stepping down to `<= 0.001` auto-mutes.

### URL Schemes (`finetune://`)
Register `finetune` URI protocol in `HKCU\Software\Classes\finetune` and route invocations through single-instance IPC (Named Pipe / `AppInstance.RedirectActivationToAsync`) to `URLHandler`:
- `finetune://set-volumes?app=<exe_or_aumid>&volume=<0-100>` (supports multiple paired `app`/`volume` params; works for both active and inactive apps!)
- `finetune://step-volume?app=<id>&direction=<up|down|+ |->` (5% slider step using `VolumeMapping`)
- `finetune://set-mute?app=<id>&muted=<true|false|1|0|yes|no>`
- `finetune://toggle-mute?app=<id>`
- `finetune://set-device?app=<id>&device=<deviceUID>`
- `finetune://reset` (or `finetune://reset?app=<id>` — resets to 100% and unmuted)
*(Note on Windows app identifiers: resolve apps cleanly by normalized executable name e.g. `spotify.exe`, AppUserModelID, or persistence identifier, case-insensitively!)*

---

## 6. Complete UI, Design Tokens, Keyboard Navigation & Settings Specification

### Tray Icon (`MenuBarIconCoordinator`)
Render crisp multi-DPI `HICON`s adapting automatically to Windows Taskbar light/dark theme (`SystemUsesLightTheme`):
- **5 Icon Styles**: `Default` (FineTune logo), `Speaker` (live tracks `zero` / `low <34%` / `mid <67%` / `high` / `muted` slash), `Device` (active output device glyph), `Waveform`, `Equalizer`.
- **Transient Device-Switch Flash**: On default device switch or volume/mute media-key press, briefly flash the active device's glyph for ~1.5 s before returning to baseline.

### Main Tray Popup (`TrayPopupWindow`)
- **Popup Sizes (`MenuBarPopupSize`)**:
  - `Compact`: width `470`, padding `12`, max height `560`
  - `Comfortable` (default): width `510`, padding `16`, max height `660`
  - `Spacious`: width `560`, padding `20`, max height `760`
- **Design Tokens**:
  - Surface: Win11 `DesktopAcrylicBackdrop` + `popupOverlay` (`white 50%` light / `black 40%` dark), `12 px` outer corner radius, `10 px` row radius, `6 px` button radius.
  - Flat resting rows (`clear` fill & border) revealing `hoverSurface` (`black 11.5%` light / `white 7%` dark) and hairline border on hover or keyboard focus.
  - Accent color tracks Windows System Accent Color (`UISettings.GetColorValue(UIColorType.Accent)`).
  - Mute indicator: System Red (`85%` opacity).
  - **VU Meter (`VUMeter`)**: 8 vertical segments (`10 × 24 px`), logarithmic dB thresholds `[-40, -30, -20, -14, -10, -6, -3, 0]`, bars `0–3` green, `4–5` yellow, `6` orange, `7` red (or muted gray), `0.5 s` peak hold with `~24 dB / 2.8 s` decay at 30 fps — pause polling when popup is hidden!
- **Header Bar**:
  - Left: Output (`speaker`) / Input (`mic`) segmented pill toggle (`26 × 26` buttons with smooth indicator slide).
  - Center: Current default Output · Input names (or `"Drag or type a number to set priority"` during Edit Mode).
  - Right: Edit Mode toggle (`pencil` ↔ `checkmark`) and Settings gear (`gearshape`).
- **Devices Section (Normal Mode)**:
  - **Output Tab**: Priority-sorted non-hidden devices (default always visible). Clicking a row sets system default output. Each row has `DeviceBadge` (accent gradient when default), device name + AutoEQ subtitle (`"Profile"` or `"Profile (off)"`), `AutoEQPicker` wand button (if `supportsAutoEQ`), `MuteButton`, hover-thumb `LiquidGlassSlider` with scroll-wheel stepping, and click-to-type `EditablePercentage` (`0–100%`).
  - **Input Tab**: Priority-sorted non-hidden input devices; clicking sets locked/default input device + volume slider + mute.
  - **AutoEQ Popover (`AutoEQPicker` / `AutoEQSearchPanel`)**: Search input, `"No correction"` option, `"Correction"` enable/disable toggle, `"Preamp"` toggle, `"Favorites"` star list, search results with `measuredBy` subtitle, and `"Import ParametricEQ.txt..."` file picker (dismissing/re-anchoring popup cleanly around the OS file dialog).
- **Devices & Apps in Edit Mode**:
  - **Devices**: Drag handle, clickable/editable 1-based priority index (`EditablePriority`), clickable icon (`DeviceIconPicker` custom icon override gallery), device name + `DEFAULT` capsule pill, Eye hide toggle (disabled on default device), and `info.circle` ↔ `xmark` toggle expanding inline **`DeviceDetailSheet`** (`Transport`, `Sample rate` picker, `Format`, `Device ID` with one-click copy, `Hog/Exclusive Mode` warning banner when locked by another app, `Auto: Hardware/DDC/Software` badge + `"Use FineTune's software volume"` toggle).
  - **Paired Bluetooth Section** (Output tab in Edit Mode): Lists paired disconnected BT audio devices with `Connect` buttons, spinner, or `"Turn on Bluetooth to connect devices"` hint.
  - **Apps Grid (2-column compact edit grid)**: Pin toggle (`pin.fill` / `pin`) and Ignore toggle (`eye` / `eye.slash` — ignored apps tear down taps and disappear from Normal Mode).
- **Apps Section (Normal Mode)**:
  - Lists active audio apps + pinned inactive apps (muted/dimmed state badge, still configurable for volume, boost, mute, routing, and EQ before launch!).
  - Row controls: `VUMeter` | clickable App Icon (brings app window to foreground / restores minimized window!) | App Name + routing subtitle (shown when not following default) | `MuteButton` | `LiquidGlassSlider` + scroll-wheel | `EditablePercentage` | `BoostChevrons` (`1x → 2x → 3x → 4x → 1x` cycling chevrons) | `DevicePicker` popover (Segmented `Single` vs `Multi` mode; Single includes `"System Audio (Follows Windows default)"` + devices; Multi shows device checkboxes + count badge) | `EQ` button (`sliders` ↔ `xmark`).
  - **Expanded Inline EQ Panel (`EQPanelView`)**: Recessed card with `EQ` enable switch, Preset picker (grouped by 5 categories + `"User Presets"` with inline Save `+` for custom curves, Rename `pencil`, and Delete), and 10 vertical band sliders (`-12` to `+12 dB`, `0 dB` center tick, scroll-wheel & double-click reset to 0 dB).
- **Footer**: `"Donate"` heart button (`https://ko-fi.com/ronitsingh10`) on left, `"Quit"` (`Ctrl+Q` / button) on right.
- **Full Popup Keyboard Navigation**:
  - `↑` / `↓`: Move selection across visible devices + apps (autoscroll focused row to center; first keypress wakes focus onto current default device).
  - `←` / `→`: Adjust focused row's volume (`Shift` = 2× step; respects `VolumeMapping` on apps and tier mapping on devices).
  - `0`–`9`: Direct percentage typing into focused row (`Backspace` deletes digit, `Enter` commits, `Esc` cancels buffer).
  - `M`: Toggle mute on focused row.
  - `Return` / `Space`: Set focused device as default (and close popup) OR toggle EQ panel on focused app.
  - `Tab`: Toggle Output ↔ Input tab when focused on a device row.
  - `Esc` (layered): Cancel digit entry → Collapse Device Inspector → Exit Edit Mode → Collapse App EQ → Close Popup.

### Settings Window (`720 × 560`, 5 Tabs)
1. **General**: `Launch at Login` toggle (`HKCU\...\Run`), `Theme` tile picker (`System` / `Light` / `Dark`), `Device Disconnect Alerts` toggle, `Icon Style` 5-way segmented control, `Popup Size` 3-tile preview (`Compact` / `Comfortable` / `Spacious`), `Reset All Settings` destructive button with confirmation dialog.
2. **Audio**: `Default Volume` slider (`10%–100%`) for new apps, `Loudness Compensation` unified toggle, `Lock Input Device` toggle, `System Sounds` picker / info, `Alert Volume` slider (`0–100%`), plus Virtual Sink Driver status / 1-click installer when in Driverless fallback mode.
3. **Shortcuts**: `Volume Step` dropdown, `Media Keys Control` toggle + hook/status indicator + `HUD Style` tile selector (`Tahoe` vs `Classic`), `Hotkeys` recorder rows for the 4 `ShortcutAction` bindings (clearable, persisted in `settings.json`).
4. **Updates**: `Automatic updates` toggle, `Last checked` relative timestamp + `"Check Now"` button (GitHub Releases / WinSparkle / Velopack).
5. **About**: App icon, `"FineTune"`, Version/Build, `"Donate"` & `"Star on GitHub"` link chips, `"GPL-3.0 · © 2026 Ronit Singh"` (+ port attribution).

### Settings JSON Persistence (`%LOCALAPPDATA%\FineTune\settings.json`)
Mirror FineTune's v12 schema (atomic temp-file write + replace, 300ms debounce, `flushSync()` on shutdown/critical mute):
- `version`, `appVolumes`, `appDeviceRouting`, `appMutes`, `appBoosts`, `appEQSettings`, `appDeviceSelectionMode`, `appSelectedDeviceUIDs`, `lockedInputDeviceUID`, `preferredInputDeviceUID`, `pinnedApps`/`pinnedAppInfo`, `ignoredApps`/`ignoredAppInfo`, `ddcVolumes`, `ddcMuteStates`, `ddcSavedVolumes`, `softwareDeviceVolumes`, `softwareDeviceMuteStates`, `softwareDeviceSavedVolumes`, `deviceVolumeTierOverride`, `deviceIconOverrides`, `outputDevicePriority`, `inputDevicePriority`, `hiddenOutputDeviceUIDs`, `hiddenInputDeviceUIDs`, `deviceAutoEQ`, `favoriteAutoEQProfiles`, `autoEQPreampEnabled`, `userEQPresets`, and `appSettings` (`launchAtLogin`, `menuBarIconStyle`, `defaultNewAppVolume`, `lockInputDevice`, `showDeviceDisconnectAlerts`, `loudnessCompensationEnabled`, `loudnessEqualizationEnabled`, `hudStyle`, `mediaKeyControlEnabled`, `volumeHotkeyStep`, `customShortcuts`, `appearance`, `popupSize`).

---

## 7. Phased Implementation Plan & Verification Requirements

Execute in strict order, verifying tests at each milestone before advancing:

1. **Phase 1 — C++20 DSP Core & Math Suite**:
   - Implement `BiquadMath`, `BiquadProcessor` (atomic swap + 500ms deferred delete + NaN guard), `EQProcessor`, `AutoEQProcessor`, `SoftLimiter`, `ISO226Contours`, `LoudnessCompensator` (Gauss-Jordan 4-section fitter), `KWeightingFilter`, `LoudnessDetector`, `GainComputer`, `GainSmoother`, `LoudnessEqualizer`, `CrossfadeState`, `OutputGate`.
   - **Verify**: Write comprehensive C++ GoogleTest/Catch2 suite matching FineTune's unit & adversarial tests (`BiquadMath`, signal stability, Nyquist safety, `SoftLimiter` bounds, ISO 226 table & fitting accuracy, `LoudnessEqualizer` dynamic behavior, `OutputGate`, `CrossfadeState`).
2. **Phase 2 — Windows Audio, Policy Routing & Virtual Sink Engine**:
   - Implement `FineTuneVirtualSink` (minimal WDK WaveRT null render endpoint) + driver setup/detection + **CrashGuard / OrphanedSinkCleanup**.
   - Implement `AudioDeviceMonitor`, `AudioSessionMonitor` (process-tree helper grouping + system blocklist), `DeviceVolumeMonitor` (WASAPI + `dxva2.dll` DDC + software fallback), `IPolicyConfig` / `IAudioPolicyConfigFactory` wrapper, `ProcessLoopbackTap` (`ActivateAudioInterfaceAsync`), and `MultiDeviceRenderer` (synced SPSC ring buffers + drift compensation), plus Driverless Fallback Mode.
   - **Verify**: Integration test on real WASAPI loopback & multi-device playback, verify clean teardown on simulated kill + startup orphan cleanup.
3. **Phase 3 — App Services, Persistence, AutoEQ, Shortcuts & URL Handler**:
   - Implement `SettingsManager` (with v10/v11/v12 schema compatibility tests), `VolumeMapping` & `VolumeState`, `AutoEQFetcher`/`Parser`/`ProfileManager`, `ShortcutsRegistry` + `TargetAppResolver`, `MediaKeyMonitor` (`WH_KEYBOARD_LL`), `BluetoothDeviceMonitor`, and `URLHandler` + single-instance pipe.
   - **Verify**: xUnit tests for `VolumeMapping`, `EQPreset`, `AutoEQParser`, `AutoEQProfileManager` search ranking, `TargetAppResolver`, `ShortcutsRegistry`, `URLHandler`, and `SettingsManager`.
4. **Phase 4 — WinUI 3 Tray Popup, Design System, EQ, AutoEQ & Edit Mode**:
   - Implement `DesignTokens`, Acrylic tray popup (`TrayPopupWindow`), dynamic DPI-aware `HICON` tray icon coordinator, Output/Input tabs, `DeviceRow`, `AppRow`, `InactiveAppRow`, `VUMeter`, hover-thumb `LiquidGlassSlider`, `EditablePercentage`, `BoostChevrons`, `DevicePicker` (Single/Multi), `EQPanelView` + User Presets, `AutoEQSearchPanel`, Edit Mode + `DeviceDetailSheet` + `DeviceIconPicker` + `PairedDeviceRow`, and full keyboard navigation (`PopupKeyboardNavModel`).
5. **Phase 5 — Settings Window, HUD Windows & Polish**:
   - Implement `SettingsWindow` (5 tabs), `TahoeStyleHUD` & `ClassicStyleHUD` (`WS_EX_NOACTIVATE` + fullscreen detection), Windows Toast alerts, Launch at Login, and GitHub Releases update checker.
6. **Phase 6 — Packaging, Signing & CI**:
   - GitHub Actions CI building C++20 `FineTune.Engine.dll`, `FineTune.App`, running all C++ & C# test suites, and producing clean installer/portable releases (MSIX/Inno Setup/Velopack + signed virtual audio sink inf/cab).

### Non-Negotiable Engineering Invariants
- **Never** allocate memory, lock mutexes, log, or call COM/UI APIs inside real-time WASAPI capture/render callbacks.
- **Never** apply `VolumeMapping` `x^2` on `.hardware` or `.ddc` endpoint scalars (avoid double-taper).
- **Never** leave orphaned `SetPersistedDefaultAudioEndpoint` entries pointing to `FineTune Virtual Sink` after exit or crash.
- **Never** let HUD windows steal focus (`WS_EX_NOACTIVATE`) or render over fullscreen games/videos.
- **Never** leak memory or crash on rapid device plug/unplug, Bluetooth A2DP↔SCO rate switches, or USB DAC quantization loops.
