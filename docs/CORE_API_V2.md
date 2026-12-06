<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
# FineTune.Core API v2 — Scenes, Jam Room, Recorder, Sleep Timer, Spectrum

Owner: Core-features agent. Pure C# in `src/FineTune.Core` (namespaces `FineTune.Models`, `FineTune.Services`).
Design: `docs/superpowers/specs/2026-12-06-material-expressive-jam-room-design.md`. Extends `docs/CORE_API.md` (v1, unchanged).

**Threading.** Every service below is UI-thread affine (like `AudioEngineCoordinator`). Timer callbacks are
marshalled through the `IDispatcher` you pass (use the App's `DispatcherQueueDispatcher`). Pass the same `IClock`
as the coordinator (`SystemClock.Instance` in the app, `ManualClock` in tests).

## Composition (App)
```csharp
var recorder = new RecordingService(engine, settings, clock, dispatcher);
var scenes   = new SceneManager(coordinator, clock, dispatcher);          // after coordinator.Start()
var jam      = new JamRoomService(engine, settings, recorder, clock, dispatcher);
var sleep    = new SleepTimerService(engine, settings, clock, dispatcher, coordinator);
var spectrum = new SpectrumService(engine, clock, dispatcher);
var urls     = new UrlHandler(coordinator, scenes);                       // enables finetune://scene?name=
// On quit: jam.Dispose(); recorder.StopAll(); sleep.Cancel(); scenes.Dispose(); spectrum.Dispose();
```

## settings.json v13 (additive; `SettingsData.CurrentVersion == 13`)
| key | type | default |
|---|---|---|
| `scenes` | `List<Scene>` | `[]` |
| `activeScene` | `string?` scene id | `null` |
| `jamRoom` | `JamRoomSettings` | see class |
| `recorder` | `RecorderSettings` (`outputFolder` null ⇒ `%USERPROFILE%\Music\FineTune Jams`, `notifyOnFinish` true, `recentCount` 10) | |
| `sleepTimer` | `SleepTimerSettings` (`defaultMinutes` 30, `lastCustomMinutes` 20, `fadeSeconds` 60, `muteOnExpiry` true) | |
| `appSettings.seedColor` | `string?` `"#RRGGBB"`, null ⇒ Windows accent | `null` |
| `appSettings.translucentBackground` | `bool` | `false` |

Migration `SettingsMigrator` v12→v13: ensures `scenes` array / string `activeScene`, creates `jamRoom`/`recorder`/`sleepTimer`
objects, `translucentBackground=false`, normalizes or drops `seedColor`. v10→v11→v12 unchanged and chained.

## Models (`FineTune.Models`)
```csharp
public sealed class Scene { string Id; string Name; string Icon /*Material Symbols name*/; DateTimeOffset CreatedAt, UpdatedAt;
    string? AutoApplyOutputDeviceUid; SceneSnapshot Snapshot; Scene Clone(); void Normalize();
    const string DefaultIcon = "tune"; static IReadOnlyList<string> SuggestedIcons; }
public sealed class SceneSnapshot { Dictionary<string,SceneAppState> Apps; Dictionary<string,SceneDeviceState> Devices;
    string? DefaultOutputDeviceUid, DefaultInputDeviceUid; bool LoudnessEnabled; Clone(); Normalize(); }
public sealed class SceneAppState { double Volume; bool Muted; BoostLevel Boost; EQSettings EQ; DeviceSelectionMode SelectionMode;
    string? DeviceUid /*null = follows default*/; List<string> SelectedDeviceUids; }
public sealed class SceneDeviceState { double Volume; bool Muted; }

public enum JamInputChannel { Left = 0, Right = 1, Stereo = 2, MonoSum = 3 }   // = FT_JamChannelMode
public enum TimeSignature { TwoFour, ThreeFour, FourFour, SixEight }   // ext: BeatsPerBar(), BeatUnit(), Label() "6/8"; TimeSignatureExtensions.All
public enum JamRecordSource { Input, Backing, Mix }
public enum JamRoomState { Idle, Starting, Live, Recording, Error }
public sealed class JamRoomSettings {   // ranges enforced by Normalize()
    string? InputDeviceUid; JamInputChannel InputChannel=MonoSum; double InputGainDb (−24..24)=0; bool GateEnabled; double GateThresholdDb (−80..0)=−50;
    EQSettings EQ (10 band, disabled); double ReverbMix (0..1)=0; double ReverbRoomSize=0.5, ReverbDamping=0.5;
    bool MonitorEnabled=true; string? MonitorDeviceUid; double MonitorLevel=0.8;
    string? BackingAppId; double BackingLevel=0.7; bool BackingMuted; bool DuckEnabled; double DuckAmountDb (0..18)=6;
    bool MetronomeEnabled; int MetronomeBpm (30..300)=100; TimeSignature TimeSignature=FourFour; bool AccentFirstBeat=true; double MetronomeLevel=0.6; int CountInBars (0..2)=1;
    bool TunerEnabled=true; double TunerA4Hz (415..466)=440; JamRecordSource RecordSource=Mix; Clone(); Normalize(); }
public sealed record JamEngineConfig {   // FT_JamConfig mirror; static JamEngineConfig FromSettings(JamRoomSettings s)
    string? InputDeviceUid /*captureDeviceUid*/; JamInputChannel InputChannel; float InputGainDb; bool GateEnabled; float GateThresholdDb;
    bool EqEnabled; IReadOnlyList<float> EqGainsDb /*10*/; bool ReverbEnabled /*mix>0*/; float ReverbMix, ReverbRoomSize, ReverbDamping;
    bool MonitorEnabled; string? MonitorDeviceUid; float MonitorLevel; string? BackingAppId; float BackingLevel; bool BackingMuted;
    bool DuckEnabled; float DuckAmountDb /*duckDepthDb*/; bool MetronomeEnabled; int Bpm; int BeatsPerBar; int BeatUnit; bool AccentFirstBeat;
    float MetronomeLevel; bool TunerEnabled; float TunerA4Hz; }
public readonly record struct JamStatus {  // FT_JamStatus mirror
    bool IsRunning /*state==RUNNING*/; bool HasFailed /*state==ERROR*/; int SampleRate; float InputPeak, OutputPeak, BackingPeak, DuckGainDb;
    float CaptureLatencyMs, RenderLatencyMs, LatencyMs /*totalLatencyMs*/; bool IsLowLatency; int MetronomeBeat /*in bar, -1 off*/; int MetronomeBar;
    int BeatIndex /*bar*beatsPerBar+beat, -1 off — NativeAudioEngine computes it*/; int CountInBeatsRemaining; bool BackingActive; int LastError;
    float TunerHz; int TunerNote /*tunerMidiNote, -1 none*/; float TunerCents, TunerConfidence; bool HasPitch; int BeatInBar(TimeSignature); static JamStatus Stopped; }
public static class TunerMath { (int Note,double Cents) FromFrequency(double hz,double a4=440); double Frequency(int midi,double a4=440);
    string NoteName(int midi) /*"C♯"*/; int Octave(int midi); string NoteLabel(int midi) /*"A4"*/; bool IsInTune(double cents) /*|c|<=5*/; const float MinConfidence=0.5f; }

public enum RecordingSource { JamInput = 0, JamBacking = 1, JamMix = 2, App = 3 }   // = FT_RecordingSource; ext FromJam(JamRecordSource), IsJam()
public enum RecordingState { CountIn = 0, Recording = 1, Stopped = 2, Failed = 3 }   // = FT_RecordingState
public sealed record RecordingRequest(RecordingSource Source, string? AppId, string FilePath) { int CountInBars { get; init; } /*0..4, jam only*/ }
public readonly record struct RecordingStatus { RecordingState State; RecordingSource Source; int SampleRate, Channels; long FramesWritten;
    double Seconds /*elapsedSeconds*/; float Peak; long DroppedFrames; EngineResult Error /*lastError≠0 ⇒ Fail*/; string? FilePath;
    bool IsActive /*CountIn|Recording*/; long BytesWritten /*computed*/; }
public sealed record RecordingInfo { required string FilePath; string FileName; string Title; RecordingSource? Source; string? AppId;
    DateTimeOffset StartedAt; TimeSpan Duration; long SizeBytes; int SampleRate, Channels; }
public sealed class RecorderSettings { string? OutputFolder; bool NotifyOnFinish=true; int RecentCount=10; static string DefaultOutputFolder; string EffectiveOutputFolder; }
public sealed class SleepTimerSettings { int DefaultMinutes=30, LastCustomMinutes=20, FadeSeconds=60; bool MuteOnExpiry=true; }
public sealed record SleepTimerState { bool IsActive; TimeSpan Duration; DateTimeOffset StartedAt, EndsAt; TimeSpan Remaining; bool IsFading;
    double FadeGain; double Progress /*0..1 elapsed*/; string RemainingLabel /*"29:59"*/; static SleepTimerState Inactive; }
// AppSettings: string? SeedColor; bool TranslucentBackground; static IReadOnlyList<string> SeedColorSwatches (6);
//              static string? NormalizeSeedColor(string?); uint? SeedColorRgb
public sealed record SeedSwatch(string Hex /*"#RRGGBB"*/, string Name /*"Violet"…*/) { uint Rgb; }
public sealed record AppearanceSettings {   // immutable view over AppSettings.{Appearance,SeedColor,TranslucentBackground}
    static IReadOnlyList<SeedSwatch> Swatches /*6, same hex as AppSettings.SeedColorSwatches*/; const string FallbackSeedColor = "#6750A4";
    static AppearanceSettings Default; AppearanceMode Mode; string? SeedColor /*normalized on init*/; bool TranslucentBackground;
    bool UsesWindowsAccent; uint? SeedColorRgb; SeedSwatch? SelectedSwatch;
    uint ResolveSeed(uint? windowsAccentRgb) /*user seed → accent → fallback*/; bool IsDark(bool systemIsDark);
    static AppearanceSettings From(AppSettings); void ApplyTo(AppSettings) /*inside SettingsManager.Update*/; static string ToHex(uint rgb); }
```

**Model file layout** (one public type family per file, `src/FineTune.Core/Models/`): `Scene.cs` (Scene),
`SceneSnapshot.cs` (SceneSnapshot, SceneAppState, SceneDeviceState), `JamRoomSettings.cs` (JamRoomSettings, JamInputChannel,
TimeSignature + TimeSignatureExtensions, JamRecordSource), `JamRoomState.cs`, `JamEngineConfig.cs`, `JamStatus.cs` (JamStatus,
TunerMath), `RecordingRequest.cs` (RecordingRequest, RecordingSource + RecordingSourceExtensions), `RecordingStatus.cs`
(RecordingStatus, RecordingState), `RecordingInfo.cs`, `RecorderSettings.cs`, `SleepTimerSettings.cs`, `SleepTimerState.cs`,
`AppearanceSettings.cs` (AppearanceSettings, SeedSwatch). Type names/namespaces are unchanged from the earlier combined files.

## IAudioEngine additions (ABI v2; default interface methods return `Unsupported` / false / 0)
```csharp
EngineResult JamConfigure(JamEngineConfig config);
EngineResult JamStart();
EngineResult JamStop();
bool TryGetJamStatus(out JamStatus status);
EngineResult StartRecording(RecordingRequest request, out int recordingId);
EngineResult StopRecording(int recordingId);
bool TryGetRecordingStatus(int recordingId, out RecordingStatus status);
int GetAppSpectrum(string appId, Span<float> bins);          // returns bins written, magnitudes 0..1
EngineResult SetSleepFade(float gain01);                     // 1 = off
```
`NativeAudioEngine` (App) must override these with the `FT_*` v2 exports (`FT_JamConfigure`, `FT_JamStart`, `FT_JamStop`,
`FT_JamGetStatus`, `FT_StartRecording`, `FT_StopRecording`, `FT_GetRecordingStatus`, `FT_GetAppSpectrum`, `FT_SetSleepFade`)
when `FT_GetAbiVersion() >= 2`; until then the defaults keep ABI-v1 builds working (Jam Room shows an error state).

### FakeAudioEngine (tests, `--fake-engine`, screenshot mode)
`AbiVersion == 2`. Implements all of the above with plausible animated data driven by `Func<double> AnimationClock`
(seconds; default = wall clock; set a constant for deterministic screenshots):
input/output peaks (strum envelope), beat index from BPM, tuner cycling E2 A2 D3 G3 B3 E4 with ±cents drift,
48-bar pink-ish spectrum scaled by the app peak, recording seconds/bytes. Extra test knobs:
`JamConfig` (last config), `IsJamRunning`, `JamStartResult`, `JamReportsRunningImmediately`, `JamLatencyMs`,
`SleepFade` (last value), `SleepFadeHistory`, `ActiveRecordingRequests`, `StartRecordingResult`,
`WriteRecordingFiles` (writes a short valid 32-bit float WAV on stop, default true), `SimulateJamStreamStarted()`,
`SimulateJamStreamLost()`, `SeedLiveJam(JamEngineConfig)` (screenshot mode: a running room without Start). Count-in is
simulated from the jam BPM/beats per bar. `FakeAudioEngine.CreateSample()` + `SetAppPeak` drives the spectrum level.

## Services (`FineTune.Services`)
### SceneManager : ObservableObject, ISceneController, IDisposable
```csharp
SceneManager(AudioEngineCoordinator coordinator, IClock? clock = null, IDispatcher? dispatcher = null);
static readonly TimeSpan DefaultRampDuration /*400 ms*/, RampTick /*30 ms*/;
ObservableCollection<Scene> Scenes; Scene? ActiveScene; string? ActiveSceneId; bool IsApplying;
TimeSpan RampDuration { get; set; } bool AutoApplyEnabled { get; set; } = true;
event EventHandler<SceneAppliedEventArgs>? SceneApplied;           // e.Scene, e.IsAutomatic
SceneSnapshot CaptureSnapshot();
Scene SaveScene(string name, string? icon = null, string? autoApplyOutputDeviceUid = null); // same name (case-insens.) ⇒ overwrite
bool UpdateSceneSnapshot(string id);  bool RenameScene(string id, string newName);  bool SetSceneIcon(string id, string icon);
bool SetSceneAutoApplyDevice(string id, string? outputDeviceUid);  bool DeleteScene(string id);  bool MoveScene(string id, int newIndex);
Scene? FindScene(string idOrName);
bool ApplyScene(string idOrName, bool animate = true);  void ApplyScene(Scene scene, bool animate = true, bool automatic = false);
void ClearActiveScene();
// ISceneController (used by UrlHandler)
IReadOnlyList<string> SceneNames; bool TryApplySceneByName(string name);
```
Apply: routing/boost/EQ/loudness/default devices immediately; app + device volumes ramp linearly over `RampDuration`
(mute→unmute unmutes at ramp start, unmute→mute mutes at ramp end). Auto-apply: when the confirmed default output
changes to a scene's `AutoApplyOutputDeviceUid` (not caused by a scene apply), that scene is applied (`IsAutomatic=true`);
an automatic apply never moves the default output away from the device that triggered it.

### UrlHandler (extended)
`UrlHandler(IAppVolumeController controller, ISceneController? scenes = null)`; `UrlCommandKind.ApplyScene`;
`UrlCommand.SceneName { get; init; }`. Verbs `scene` / `apply-scene` with `name=` (percent-decoded, case-insensitive match).
Without a scene controller or with an unknown name the result is `Success=false` with an error.

### JamRoomService : ObservableObject, IDisposable
```csharp
JamRoomService(IAudioEngine engine, SettingsManager settings, RecordingService recorder, IClock? clock = null, IDispatcher? dispatcher = null);
static readonly TimeSpan PollInterval /*33 ms*/, StartTimeout /*3 s*/, StartCheckInterval /*50 ms*/; const double LatencyWarningMs = 30;
JamRoomState State; string? ErrorMessage; JamStatus Status; JamRoomSettings Settings /*copy*/; bool IsVisible; bool IsPolling;
bool IsCountingIn; int CountInBeatsRemaining; bool IsLatencyHigh; RecordingSession? ActiveRecording; TapTempo TapTempo;
bool CanStart /*Idle|Error*/; bool CanStop /*Starting|Live|Recording*/; bool CanRecord /*Live*/;
event EventHandler<JamStatus>? StatusUpdated;
EngineResult Start(); void Stop();
EngineResult StartRecording();      // Live → Recording; with the metronome on the ENGINE counts in settings.countInBars
                                    // (IsCountingIn / CountInBeatsRemaining until writing starts). Failure keeps Live + ErrorMessage.
RecordingInfo? StopRecording();     // Recording → Live (a pending count-in is discarded)
void SetVisible(bool visible);      // polls FT_JamGetStatus at 30 Hz ONLY while visible and Starting/Live/Recording
void PollNow();
void UpdateSettings(Action<JamRoomSettings> mutate);   // persists + JamConfigure when running
double? Tap();                      // tap tempo; sets MetronomeBpm when ≥2 taps
```
State machine: Idle/Error →Start→ Starting (configure+start OK) → Live once status reports running (else Error after
`StartTimeout` or when status reports failure); Live →StartRecording→ Recording →StopRecording→ Live; any →Stop→ Idle;
a stream lost while Live/Recording (poll sees !IsRunning) finalizes the recording → Error.

### TapTempo
`TapTempo(); static readonly TimeSpan ResetGap /*2 s*/; const int MaxIntervals = 4; int TapCount; double? Bpm; double? Tap(DateTimeOffset at); void Reset();`
Averages the last ≤4 intervals; a gap > 2 s starts over; result clamped 30..300 and rounded to 0.1.

### RecordingService : ObservableObject, IDisposable
```csharp
RecordingService(IAudioEngine engine, SettingsManager settings, IClock? clock = null, IDispatcher? dispatcher = null);
static readonly TimeSpan StatusInterval /*250 ms*/;
string OutputFolder; ObservableCollection<RecordingSession> ActiveRecordings; bool IsRecording;
event EventHandler<RecordingSession>? RecordingStarted; event EventHandler<RecordingInfo>? RecordingFinished; event EventHandler<string>? RecordingFailed;
EngineResult TryStartAppRecording(string appId, string? displayName, out RecordingSession? session);  // one per app
EngineResult TryStartJamRecording(JamRecordSource source, out RecordingSession? session);
EngineResult TryStartJamRecording(JamRecordSource source, int countInBars, out RecordingSession? session);
RecordingInfo? Stop(int recordingId);  IReadOnlyList<RecordingInfo> StopAll();  RecordingSession? FindForApp(string appId);
void PollStatus();  IReadOnlyList<RecordingInfo> ListRecent(int? max = null);  void SetOutputFolder(string? folder);
static string BuildFileName(string label, DateTimeOffset localTime);   // "Spotify 2026-12-06 21-05-33.wav"
static string JamLabel(JamRecordSource source);                        // "FineTune Jam" / "FineTune Jam (input)" / "(backing)"
static string SanitizeFileName(string name);  static string UniquePath(string folder, string fileName); // " (2)", " (3)" …
static RecordingInfo? ReadWavInfo(string path);
```
`RecordingSession : ObservableObject { int Id; RecordingSource Source; string? AppId; string DisplayName; string FilePath;
DateTimeOffset StartedAt; RecordingState State; bool IsCountingIn; float Peak; TimeSpan Elapsed; long BytesWritten; string ElapsedLabel /*"01:23"*/; }`
File names: `<label> yyyy-MM-dd HH-mm-ss.wav` (local time) — label = app display name or `JamLabel(source)`; collisions get ` (2)`.
The service always passes an explicit `FilePath` (never relies on the engine's default naming).

### SleepTimerService : ObservableObject, IDisposable
```csharp
SleepTimerService(IAudioEngine engine, SettingsManager settings, IClock? clock = null, IDispatcher? dispatcher = null, AudioEngineCoordinator? coordinator = null);
static IReadOnlyList<int> PresetMinutes /*15,30,45,60,90*/; static readonly TimeSpan TickInterval /*1 s*/, FadeTickInterval /*100 ms*/;
SleepTimerState State; bool IsActive; event EventHandler? Expired;
void Start(TimeSpan duration); void StartMinutes(int minutes); void StartCustom(int minutes) /*persists lastCustomMinutes*/;
void Extend(TimeSpan by); void Cancel() /*restores SetSleepFade(1)*/;
static double FadeGain(TimeSpan remaining, TimeSpan fadeLength);   // 1 outside the window, (r/F)^2 inside, 0 at end
```
On expiry: `SetSleepFade(0)`, `Expired` raised; with `muteOnExpiry` and a coordinator the default output is muted and
the fade is restored to 1 (so the mute is visible and reversible).

### SpectrumService : IDisposable
```csharp
SpectrumService(IAudioEngine engine, IClock? clock = null, IDispatcher? dispatcher = null);
const int DefaultBinCount = 48; static readonly TimeSpan FrameInterval /*33 ms*/; const float FallPerFrame = 0.82f;
IDisposable Subscribe(string appId, Action<SpectrumFrame> onFrame, int binCount = DefaultBinCount);
bool IsPolling; int SubscriberCount; void PollNow();
static double[] LogBandCenters(int binCount, double minHz = 20, double maxHz = 20000);
public sealed record SpectrumFrame(string AppId, float[] Bins);    // bins 0..1 with fall-off smoothing
```
Polls only while at least one subscription exists (dispose the token when the EQ panel closes).
