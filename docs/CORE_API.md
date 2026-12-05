<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
# FineTune Core / App-Services API (for UI agents)

Owner: App-Core agent. Everything UI code needs from `src/FineTune.Core` (pure .NET 8, namespaces
`FineTune.Models` / `FineTune.Services`) and from `src/FineTune.App/{Interop,Services}` (WinUI / Win32).
The **Signature index** at the bottom is generated from the sources (`sh .tools/gen-api-index.sh`) and lists every
public member with its exact signature. Read the source file when in doubt; do not P/Invoke from ViewModels.

## 1. Composition root (Shell agent: `App.xaml.cs` / `Program.cs`)

```csharp
// Program.Main — first line:
Velopack.VelopackApp.Build().Run();
// Single instance (before creating any window):
var single = new SingleInstanceService();                  // FineTune.Services (App)
if (!single.TryClaim(args)) return;                        // forwarded args to the running instance → exit
single.RegisterUrlProtocol();                              // HKCU\Software\Classes\finetune

// App.OnLaunched (UI thread):
var dispatcher = new DispatcherQueueDispatcher(DispatcherQueue.GetForCurrentThread()); // IDispatcher
var settings   = new SettingsManager();                    // %LOCALAPPDATA%\FineTune\settings.json
settings.Load();                                           // migrates v10/v11, recovers corrupt files
var http       = new HttpClient();
var fetcher    = new AutoEQFetcher(http);
var autoEq     = new AutoEQProfileManager(fetcher, settings);
var foreground = new WindowsForegroundAppProvider();       // IForegroundAppProvider
var resolver   = new TargetAppResolver(foreground);
var engine     = new NativeAudioEngine();                  // IAudioEngine (FakeAudioEngine for design-time)
var coord      = new AudioEngineCoordinator(engine, settings, SystemClock.Instance, dispatcher, autoEq, resolver);
coord.Start();                                             // FT_Initialize + enumerate + apply persisted state
_ = autoEq.LoadAsync();
var shortcuts  = new ShortcutsRegistry(settings);
var hotkeys    = new GlobalHotkeyService(shortcuts, dispatcher);   // RegisterHotKey + 450/60 ms key-repeat
shortcuts.ActionInvoked += (_, e) => coord.ExecuteShortcut(e.Action, e.IsRepeat);
hotkeys.Start();                                          // own STA thread + message-only window
var urls       = new UrlHandler(coord);
single.ActivationReceived += (_, a) => dispatcher.Post(() => { foreach (var u in a.Urls) urls.Handle(u); if (a.ShowPopup) ShowPopup(); });
single.StartServer();
var toasts     = new ToastService();                       // INotificationService
toasts.Register();
coord.DeviceDisconnected += (_, e) => toasts.ShowDeviceDisconnected(e);
var bluetooth  = new BluetoothDeviceMonitor(dispatcher);   // IBluetoothDeviceMonitor
var login      = new LaunchAtLoginService();               // ILaunchAtLoginService
var updates    = new UpdateCoordinator(new VelopackUpdateService(), settings, SystemClock.Instance, dispatcher);
updates.Start();
var icons      = new AppIconService();                     // exe/AUMID → ImageSource cache
var tray       = new TrayIcon();                           // FineTune.Interop: own NOTIFYICONDATAW icon (create on the UI thread)
tray.SetIcon(hIcon); tray.SetTooltip("FineTune"); tray.Show();
tray.Invoked += (_, e) => TogglePopup(e.IconBounds, e.Anchor);   // also ContextMenuRequested, ThemeChanged, DisplayChanged
tray.SessionEnding += (_, _) => { coord.Stop(); settings.FlushSync(); };
toasts.ActivationRequested += (_, _) => dispatcher.Post(ShowPopup);
if (settings.AppSettings.LaunchAtLogin) login.RepairIfStale();
bluetooth.Start();
// Shutdown (Quit / WM_QUERYENDSESSION): updates.ApplyPendingOnExit(); coord.Stop(); settings.Dispose(); hotkeys.Dispose(); single.Dispose();
```

## 2. Threading rules
* `AudioEngineCoordinator`, `SettingsManager.Update`, `UpdateCoordinator`, `ShortcutsRegistry`: call on the UI thread.
  Engine callbacks and timers are marshalled by the coordinator through `IDispatcher`.
* All observable models (`AudioApp`, `AudioDevice`, `PairedBluetoothDevice`) raise `PropertyChanged` on the UI thread.
* `coord.UpdatePeaks()` — call at 30 fps ONLY while the popup is visible (VU meters).

## 3. What each UI surface binds to

| Surface | Bind to |
|---|---|
| Output / Input tabs | `coord.OutputDevices` / `coord.InputDevices` (priority-sorted); Normal Mode: `coord.GetVisibleDevices(flow)` (non-hidden + default). Row: `AudioDevice.Name`, `IsDefault`, `Volume` (0..1), `VolumePercent`, `IsMuted`, `AutoEQSubtitle`, `SupportsAutoEQ`, `PeakLevel`, `IconOverride`, `Transport`, `IsBluetooth`. |
| Device actions | `coord.SetDefaultDevice(uid, flow)`, `SetDeviceVolume(uid, v)`, `SetDeviceMuted(uid, m)`, `ToggleDeviceMute(uid)`, `StepDeviceVolume(uid, dir, shift)` |
| Edit Mode devices | `MoveDevicePriority(flow, uid, newIndex)`, `SetDevicePriorityOrder(flow, uids)`, `SetDeviceHidden(uid, hidden)` (false for default), `SetDeviceIconOverride(uid, glyph?)`, `AudioDevice.PriorityNumber` (1-based) |
| DeviceDetailSheet | `AudioDevice.TransportDisplayName`, `FormatDescription`, `SampleRate`, `SupportedSampleRates`, `Uid`, `ExclusiveInUse`, `VolumeTierBadge`, `HasSoftwareVolumeOverride`; actions `SetDeviceSampleRate(uid, rate)`, `SetDeviceSoftwareVolumeOverride(uid, bool)`; `AudioDevice.FormatSampleRate(uint)` for picker labels |
| Apps list | `coord.Apps` (active A→Z, pinned inactive, ignored). Normal Mode filters `!IsIgnored`. Row: `DisplayName`, `ExePath`, `Volume`, `VolumePercent`, `IsMuted`, `Boost`/`BoostLabel`, `EQ`, `SelectionMode`, `RoutedDeviceUid`, `SelectedDeviceUids`, `MultiDeviceCount`, `FollowsDefault`, `RoutingSubtitle`, `IsActive`/`IsInactive`, `IsPinned`, `IsIgnored`, `PeakLevel`, `PrimaryProcessId` |
| App actions | `SetAppVolume(id, v)`, `SetAppMuted(id, m)`, `ToggleAppMute(id)`, `StepAppVolume(id, dir, shift)`, `CycleAppBoost(id)`, `SetAppBoost(id, level)`, `SetAppOutputDevice(id, uid?)` (null = "System Audio (Follows Windows default)"), `SetAppDeviceSelectionMode(id, mode)`, `SetAppMultiDeviceSelected(id, uid, bool)` (max 8), `SetAppPinned(id, bool)`, `SetAppIgnored(id, bool)` |
| EQ panel | `EQSettings.Frequencies`, `EQSettings.BandLabels`, `MinGainDb`/`MaxGainDb`; presets `EQPresets.Categories`, `EQPresets.InCategory(cat)`, `preset.DisplayName()`, `category.DisplayName()`, `app.EQ.MatchingPreset()`; actions `SetAppEQEnabled`, `SetAppEQBand(id, band, db)`, `ApplyEQPreset(id, preset)`, `ApplyUserEQPreset(id, preset)`; user presets `coord.UserEQPresets`, `SaveUserEQPreset(name, gains)`, `RenameUserEQPreset(id, name)`, `DeleteUserEQPreset(id)` |
| Tier B callout | `coord.IsFullDspAvailable` (false → show "Enable Full DSP Engine (Install Virtual Audio Sink)"), `coord.IsVirtualSinkInstalled`, `coord.Tier` |
| AutoEQ popover | `autoEq.Search(query)` → `AutoEQSearchResult(Entry, Score, Tier)`; `Entry.Name`, `Entry.Source` (measuredBy); `autoEq.Favorites`, `IsFavorite(id)`, `ToggleFavorite(id)`, `ImportFile(path)` (throws `FormatException`), `CatalogChanged`; apply: `coord.SetDeviceAutoEQProfileAsync(uid, entry?)` (null = "No correction"), `SetDeviceAutoEQEnabledAsync(uid, bool)` ("Correction"), `SetAutoEQPreampEnabledAsync(bool)` / `coord.AutoEQPreampEnabled` ("Preamp") |
| Paired Bluetooth (Edit Mode) | `bluetooth.PairedDevices` (`PairedBluetoothDevice.Name`, `IsConnecting`, `ErrorMessage`), `bluetooth.IsBluetoothAvailable`, `ConnectAsync(device)` |
| Keyboard nav | `coord.VolumeStep`, `StepDeviceVolume/StepAppVolume(…, largeStep: shift)`, `VolumeState`, `VolumeMapping.ToPercent/FromPercent` |
| Settings → General | `settings.AppSettings.*` read; write via `settings.Update(s => s.AppSettings.X = …)`; `login.IsEnabled/SetEnabled` (also persist `LaunchAtLogin`); `AppearanceModeExtensions.All`, `MenuBarIconStyleExtensions.All`, `PopupSizeExtensions.All` + `.Metrics()`; Reset: `settings.ResetToDefaults()` (coordinator reloads itself; call `shortcuts.Reload()`) |
| Settings → Audio | `SetDefaultNewAppVolume(v)` (0.1..1), `IsLoudnessEnabled` / `SetLoudnessEnabled(bool)` (unified), `SetLockInputDevice(bool)`, `AlertVolume` / `SetAlertVolume(v)`, `IsFullDspAvailable` |
| Settings → Shortcuts | `VolumeHotkeyStepExtensions.All` + `.DisplayName()`, `coord.SetVolumeHotkeyStep(step)`, `coord.SetMediaKeyControlEnabled(bool)`, `coord.IsMediaKeyHookActive`, HUD style via `settings.Update`; hotkeys `shortcuts.Bindings`, `SetBinding(action, KeyBinding)` (returns displaced action), `ClearBinding(action)`, `ShortcutActionExtensions.All` + `.DisplayName()`, `KeyBinding.KeyCaps`, `KeyBinding.IsValid`; `hotkeys.RegistrationFailures` |
| Settings → Updates | `updates.AutomaticUpdatesEnabled` / `SetAutomaticUpdatesEnabled`, `LastCheckedDisplay`, `StatusText`, `State`, `IsBusy`, `CheckNowAsync()`, `AvailableUpdate`, `DownloadAsync()`, `DownloadProgress`, `InstallAndRestart()`, `CurrentVersion` |
| Window chrome | `Win32.MakePopupWindow(hwnd)`, `Win32.MakeHudWindow(hwnd, clickThrough)`, `Win32.ShowNoActivate(hwnd)`, `Win32.SetCornerPreference(hwnd, DwmWindowCornerPreference.Round)`, `Win32.GetTaskbarInfo()`, `Win32.GetMonitorInfoForPoint(pt)`, `Win32.GetScaleForPoint(pt)`, `Win32.GetCursorPos` |
| HUD | `coord.VolumeHudRequested` (`VolumeHudEventArgs.Kind/Title/Volume/Percent/IsMuted/SpeakerLevel/Tier`), `HudStyleExtensions.Metrics()`, `HudStyleExtensions.AutoHideDelay` (1100 ms); fullscreen check `Win32.IsFullscreenAppActive()` |
| Tray icon | `TrayIcon` (Interop): `Show/Hide/SetIcon(HICON)/SetTooltip/GetIconBounds/GetIconPixelSize`, `TrayIcon.IsTaskbarLightTheme()`, `Win32.CreateIconFromBgra(w, h, bgra)` to build HICONs; `coord.DefaultDeviceChanged` (flash 1.5 s: `MenuBarIconStyleExtensions.DeviceFlashDuration`), `SpeakerIconLevelHelper.From(volume, muted)`, `coord.TogglePopupRequested` |
| App icons | `icons.GetIconAsync(AudioApp)` → `ImageSource?` ; bring app to front: `Win32.ActivateProcessWindow(pid)` |

## 4. Additive contract notes
* `appSettings.automaticUpdateChecks` (bool, default true) and `appSettings.lastUpdateCheck` (ISO-8601) are
  Windows-port additions to the v12 schema. Unknown keys are preserved via `[JsonExtensionData]`.
* `UpdateCoordinator` = spec's "UpdateManager" (renamed to avoid clashing with `Velopack.UpdateManager`).
* App assembly name is `FineTune` (exe `FineTune.exe`); `TargetAppResolver.ExcludedAppIds` contains it.
* No changes were made to `FineTuneEngine.h`.
* Core interfaces for App services (fakeable in tests): `IUpdateService`, `ILaunchAtLoginService`, `INotificationService`,
  `IBluetoothDeviceMonitor` (+ `BluetoothDefaults.ConnectTimeout` = 12 s), `IForegroundAppProvider`, `IDispatcher`, `IClock`.
* Native callbacks use `[UnmanagedCallersOnly]` function pointers + a GCHandle `user` pointer (nothing for the GC to
  collect); `EngineNative.ValidateLayouts()` checks struct sizes at startup (72/56/44/16/180/160/8/40 bytes).
* Bluetooth "Connect" uses KSPROPERTY_ONESHOT_RECONNECT on the endpoint KS filter (managed COM in `Interop/CoreAudioInterop.cs`).
* The App project copies `build/engine/<x64|arm64>/<Configuration>/FineTune.Engine.dll` when present; without it the
  app starts in a degraded "engine unavailable" mode (`NativeAudioEngine.IsEngineAvailable == false`).

<!-- SIGNATURE-INDEX (generated; everything below is replaced by .tools/gen-api-index.sh) -->
## 5. Signature index
### `src/FineTune.Core/Models`

#### AppIdentity.cs
```csharp
public static class AppIdentity
  public static StringComparer Comparer
  public static bool IsAumid(string id)
  public static string Normalize(string? id)
  public static bool AreEqual(string? a, string? b)
  public static string DisplayNameFromId(string id)
```

#### AppSettings.cs
```csharp
public sealed class AppSettings
  public const double MinDefaultNewAppVolume = 0.10;
  public const double MaxDefaultNewAppVolume = 1.00;
  public bool LaunchAtLogin { get; ... }
  public MenuBarIconStyle MenuBarIconStyle { get; ... }
  public double DefaultNewAppVolume { get; ... }
  public bool LockInputDevice { get; ... }
  public bool ShowDeviceDisconnectAlerts { get; ... }
  public bool LoudnessCompensationEnabled { get; ... }
  public bool LoudnessEqualizationEnabled { get; ... }
  public HudStyle HudStyle { get; ... }
  public bool MediaKeyControlEnabled { get; ... }
  public VolumeHotkeyStep VolumeHotkeyStep { get; ... }
  public Dictionary<string, KeyBinding> CustomShortcuts { get; ... }
  public AppearanceMode Appearance { get; ... }
  public PopupSize PopupSize { get; ... }
  public bool AutomaticUpdateChecks { get; ... }
  public DateTimeOffset? LastUpdateCheck { get; ... }
  public Dictionary<string, JsonElement>? ExtensionData { get; ... }
  public bool IsUnifiedLoudnessEnabled
  public void SetUnifiedLoudnessEnabled(bool enabled)
  public void Normalize()
```

#### AppearanceMode.cs
```csharp
public enum AppearanceMode
public static class AppearanceModeExtensions
  public static IReadOnlyList<AppearanceMode> All { get; ... }
  public static string DisplayName(this AppearanceMode mode)
```

#### AudioApp.cs
```csharp
public sealed class AudioApp : ObservableObject
  public AudioApp(string appId, string? displayName = null)
  public string AppId { get; ... }
  public string DisplayName { get; ... }
  public string? ExePath { get; ... }
  public uint PrimaryProcessId { get; ... }
  public IReadOnlyList<uint> ProcessIds { get; ... }
  public bool IsActive
  public bool IsInactive
  public bool IsAudible { get; ... }
  public bool IsPinned { get; ... }
  public bool IsIgnored { get; ... }
  public double Volume
  public int VolumePercent
  public bool IsMuted { get; ... }
  public BoostLevel Boost
  public string BoostLabel
  public EQSettings EQ { get; ... }
  public DeviceSelectionMode SelectionMode
  public string? RoutedDeviceUid
  public IReadOnlyList<string> SelectedDeviceUids
  public int MultiDeviceCount
  public bool FollowsDefault
  public string? RoutingSubtitle { get; ... }
  public double PeakLevel { get; ... }
  public VolumeState VolumeState
```

#### AudioDevice.cs
```csharp
public sealed class AudioDevice : ObservableObject
  public AudioDevice(string uid, DataFlow flow, string? name = null)
  public string Uid { get; ... }
  public DataFlow Flow { get; ... }
  public bool IsOutput
  public bool IsInput
  public string Name { get; ... }
  public string? IconPath { get; ... }
  public string? IconOverride { get; ... }
  public DeviceTransport Transport
  public DeviceFormFactor FormFactor { get; ... }
  public bool IsDefault { get; ... }
  public bool IsDefaultComms { get; ... }
  public bool SupportsAutoEQ { get; ... }
  public VolumeTier AutoVolumeTier
  public VolumeTier EffectiveVolumeTier
  public bool HasSoftwareVolumeOverride { get; ... }
  public double Volume
  public int VolumePercent
  public bool IsMuted { get; ... }
  public uint SampleRate
  public int BitsPerSample
  public int Channels
  public bool IsFloat
  public bool ExclusiveInUse { get; ... }
  public bool IsHidden { get; ... }
  public int PriorityIndex
  public int PriorityNumber
  public string? AutoEQProfileId
  public string? AutoEQProfileName
  public string? AutoEQSource { get; ... }
  public bool AutoEQEnabled
  public string? AutoEQSubtitle
  public double PeakLevel { get; ... }
  public IReadOnlyList<uint> SupportedSampleRates { get; ... }
  public bool IsBluetooth
  public string TransportDisplayName
  public string VolumeTierBadge
  public string FormatDescription
  public static string FormatSampleRate(uint rate)
  public void UpdateFrom(AudioDeviceInfo info)
```

#### AudioDeviceInfo.cs
```csharp
public sealed record AudioDeviceInfo
  public required string Uid { get; ... }
  public string Name { get; ... }
  public string? IconPath { get; ... }
  public DataFlow Flow { get; ... }
  public DeviceTransport Transport { get; ... }
  public DeviceFormFactor FormFactor { get; ... }
  public bool IsDefault { get; ... }
  public bool IsDefaultComms { get; ... }
  public bool SupportsAutoEQ { get; ... }
  public VolumeTier VolumeTier { get; ... }
  public uint SampleRate { get; ... }
  public int BitsPerSample { get; ... }
  public int Channels { get; ... }
  public bool IsFloat { get; ... }
  public bool ExclusiveInUse { get; ... }
public sealed record AudioSessionInfo
  public uint ProcessId { get; ... }
  public required string AppId { get; ... }
  public string DisplayName { get; ... }
  public string? ExePath { get; ... }
  public string? DeviceUid { get; ... }
  public float Volume { get; ... }
  public bool Muted { get; ... }
  public bool IsActive { get; ... }
  public bool IsSystemSounds { get; ... }
  public string SessionKey
public sealed record AppAudioState
  public const int MaxMultiDevices = 8;
  public required string AppId { get; ... }
  public double SliderVolume { get; ... }
  public bool Muted { get; ... }
  public BoostLevel Boost { get; ... }
  public DeviceSelectionMode RoutingMode { get; ... }
  public bool FollowsDefault { get; ... }
  public string? DeviceUid { get; ... }
  public IReadOnlyList<string> MultiDeviceUids { get; ... }
  public EQSettings EQ { get; ... }
```

#### AudioEnums.cs
```csharp
public enum DataFlow
public enum EngineTier
public enum DeviceTransport
public enum DeviceFormFactor
public enum VolumeTier
public enum DeviceSelectionMode
public enum DeviceEventKind
public enum SessionEventKind
public enum MediaKey
public enum EngineResult
public static class EngineResultExtensions
  public static bool IsSuccess(this EngineResult result)
  public static string Describe(this EngineResult result)
public static class DeviceTransportExtensions
  public static string DisplayName(this DeviceTransport transport)
  public static string DisplayName(this VolumeTier tier)
```

#### AutoEQModels.cs
```csharp
public enum AutoEQFilterType
public sealed record AutoEQFilter(AutoEQFilterType Type, double Frequency, double GainDb, double Q);
public sealed class AutoEQProfile
  public const int MaxFilters = 10;
  public const double MaxPreampDb = 30.0;
  public const double MaxFilterGainDb = 30.0;
  public const double DefaultOptimizedSampleRate = 48000.0;
  public AutoEQProfile(string id, string name, string source, double preampDb, IReadOnlyList<AutoEQFilter> filters, bool isImported = false)
  public string Id { get; ... }
  public string Name { get; ... }
  public string Source { get; ... }
  public double PreampDb { get; ... }
  public IReadOnlyList<AutoEQFilter> Filters { get; ... }
  public double OptimizedSampleRate { get; ... }
  public bool IsImported { get; ... }
public sealed record AutoEQCatalogEntry
  public const string ImportedSource = "Imported";
  public const string ImportedPrefix = "imported/";
  public AutoEQCatalogEntry(string name, string source, string relativePath)
  public string Name { get; ... }
  public string Source { get; ... }
  public string RelativePath { get; ... }
  public string Id
  public bool IsImported
  public static AutoEQCatalogEntry Imported(string name)
public sealed class AutoEQCatalogCache
  public DateTimeOffset FetchedAt { get; ... }
  public List<AutoEQCatalogEntry> Entries { get; ... }
public sealed class DeviceAutoEQSetting
  public string ProfileId { get; ... }
  public string? ProfileName { get; ... }
  public string? Source { get; ... }
  public bool Enabled { get; ... }
  public DeviceAutoEQSetting Clone()
public sealed record AutoEQSearchResult(AutoEQCatalogEntry Entry, int Score, int Tier);
```

#### BoostLevel.cs
```csharp
public enum BoostLevel
public static class BoostLevelExtensions
  public static IReadOnlyList<BoostLevel> All { get; ... }
  public static BoostLevel Normalize(this BoostLevel level)
  public static double Multiplier(this BoostLevel level)
  public static BoostLevel Next(this BoostLevel level)
  public static string Label(this BoostLevel level)
  public static bool IsBoosted(this BoostLevel level)
  public static BoostLevel FromMultiplier(double multiplier)
public sealed class BoostLevelJsonConverter : JsonConverter<BoostLevel>
  public override BoostLevel Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
  public override void Write(Utf8JsonWriter writer, BoostLevel value, JsonSerializerOptions options)
```

#### EQPreset.cs
```csharp
public enum EQPreset
public enum EQPresetCategory
public static class EQPresets
  public static IReadOnlyList<EQPreset> All { get; ... }
  public static IReadOnlyList<EQPresetCategory> Categories { get; ... }
  public static IReadOnlyList<EQPreset> InCategory(EQPresetCategory category)
  public static float[] BandGains(this EQPreset preset)
  public static EQSettings ToSettings(this EQPreset preset, bool enabled = true)
  public static EQPresetCategory Category(this EQPreset preset)
  public static string DisplayName(this EQPreset preset)
  public static string DisplayName(this EQPresetCategory category)
  public static EQPreset? Match(IReadOnlyList<float> gains)
```

#### EQSettings.cs
```csharp
public sealed class EQSettings : IEquatable<EQSettings>
  public const int BandCount = 10;
  public const float MinGainDb = -12f;
  public const float MaxGainDb = 12f;
  public const double BandQ = 1.4;
  public static IReadOnlyList<double> Frequencies { get; ... }
  public static IReadOnlyList<string> BandLabels { get; ... }
  public EQSettings()
  public EQSettings(IEnumerable<float> gains, bool isEnabled)
  public float[] BandGains { get; ... }
  public bool IsEnabled { get; ... }
  public static EQSettings Flat
  public bool IsFlat
  public EQPreset? MatchingPreset()
  public float GainAt(int band)
  public EQSettings Clone()
  public EQSettings WithEnabled(bool enabled)
  public EQSettings WithGains(IEnumerable<float> gains)
  public EQSettings WithBand(int band, float gainDb)
  public EQSettings Normalized()
  public static float ClampGain(float gainDb)
  public static float[] NormalizeGains(IEnumerable<float>? gains)
  public bool Equals(EQSettings? other)
  public override bool Equals(object? obj)
  public override int GetHashCode()
```

#### HudStyle.cs
```csharp
public enum HudStyle
public readonly record struct HudMetrics(double Width, double Height, double CornerRadius, bool ClickThrough);
public static class HudStyleExtensions
  public static readonly TimeSpan AutoHideDelay = TimeSpan.FromMilliseconds(1100);
  public const int ClassicSegmentCount = 16;
  public const double ClassicSegmentSize = 7.5;
  public const double ClassicSegmentSpacing = 2.0;
  public const double ClassicGlyphSize = 80.0;
  public static HudMetrics Metrics(this HudStyle style)
  public static string DisplayName(this HudStyle style)
  public static int SpeakerLevel(double volume01, bool muted)
```

#### KeyBinding.cs
```csharp
public enum HotkeyModifiers
public sealed record KeyBinding
  public KeyBinding()
  public KeyBinding(HotkeyModifiers modifiers, int virtualKey)
  public HotkeyModifiers Modifiers { get; ... }
  public int VirtualKey { get; ... }
  public string DisplayString
  public IReadOnlyList<string> KeyCaps
  public bool IsValid
  public static bool IsModifierKey(int vk)
  public static bool IsStandaloneKey(int vk)
  public static string KeyName(int vk)
```

#### MenuBarIconStyle.cs
```csharp
public enum MenuBarIconStyle
public static class MenuBarIconStyleExtensions
  public static IReadOnlyList<MenuBarIconStyle> All { get; ... }
  public static string DisplayName(this MenuBarIconStyle style)
  public static readonly TimeSpan DeviceFlashDuration = TimeSpan.FromSeconds(1.5);
public enum SpeakerIconLevel
public static class SpeakerIconLevelHelper
  public static SpeakerIconLevel From(double volume01, bool muted)
```

#### PairedBluetoothDevice.cs
```csharp
public sealed class PairedBluetoothDevice : ObservableObject
  public PairedBluetoothDevice(string id, string name)
  public string Id { get; ... }
  public string Name { get; ... }
  public bool IsConnected { get; ... }
  public bool IsConnecting { get; ... }
  public string? ErrorMessage { get; ... }
  public string? Kind { get; ... }
```

#### PinnedAppInfo.cs
```csharp
public sealed class PinnedAppInfo
  public string PersistenceIdentifier { get; ... }
  public string DisplayName { get; ... }
  public string? ExePath { get; ... }
  public PinnedAppInfo Clone()
```

#### PopupSize.cs
```csharp
public enum PopupSize
public readonly record struct PopupSizeMetrics(double Width, double Padding, double MaxHeight);
public static class PopupSizeExtensions
  public static IReadOnlyList<PopupSize> All { get; ... }
  public static PopupSizeMetrics Metrics(this PopupSize size)
  public static string DisplayName(this PopupSize size)
```

#### SettingsData.cs
```csharp
public sealed class SettingsData
  public const int CurrentVersion = 12;
  public int Version { get; ... }
  public Dictionary<string, double> AppVolumes { get; ... }
  public Dictionary<string, string> AppDeviceRouting { get; ... }
  public Dictionary<string, bool> AppMutes { get; ... }
  public Dictionary<string, BoostLevel> AppBoosts { get; ... }
  public Dictionary<string, EQSettings> AppEQSettings { get; ... }
  public Dictionary<string, DeviceSelectionMode> AppDeviceSelectionMode { get; ... }
  public Dictionary<string, List<string>> AppSelectedDeviceUIDs { get; ... }
  public string? LockedInputDeviceUID { get; ... }
  public string? PreferredInputDeviceUID { get; ... }
  public List<string> PinnedApps { get; ... }
  public Dictionary<string, PinnedAppInfo> PinnedAppInfo { get; ... }
  public List<string> IgnoredApps { get; ... }
  public Dictionary<string, PinnedAppInfo> IgnoredAppInfo { get; ... }
  public Dictionary<string, int> DdcVolumes { get; ... }
  public Dictionary<string, bool> DdcMuteStates { get; ... }
  public Dictionary<string, int> DdcSavedVolumes { get; ... }
  public Dictionary<string, double> SoftwareDeviceVolumes { get; ... }
  public Dictionary<string, bool> SoftwareDeviceMuteStates { get; ... }
  public Dictionary<string, double> SoftwareDeviceSavedVolumes { get; ... }
  public Dictionary<string, VolumeTier> DeviceVolumeTierOverride { get; ... }
  public Dictionary<string, string> DeviceIconOverrides { get; ... }
  public List<string> OutputDevicePriority { get; ... }
  public List<string> InputDevicePriority { get; ... }
  public List<string> HiddenOutputDeviceUIDs { get; ... }
  public List<string> HiddenInputDeviceUIDs { get; ... }
  public Dictionary<string, DeviceAutoEQSetting> DeviceAutoEQ { get; ... }
  public List<string> FavoriteAutoEQProfiles { get; ... }
  public bool AutoEQPreampEnabled { get; ... }
  public List<UserEQPreset> UserEQPresets { get; ... }
  public AppSettings AppSettings { get; ... }
  public Dictionary<string, JsonElement>? ExtensionData { get; ... }
  public List<string> PriorityList(DataFlow flow)
  public List<string> HiddenList(DataFlow flow)
  public void Normalize()
```

#### ShortcutAction.cs
```csharp
public enum ShortcutAction
public static class ShortcutActionExtensions
  public static IReadOnlyList<ShortcutAction> All { get; ... }
  public static string Key(this ShortcutAction action)
  public static ShortcutAction? FromKey(string? key)
  public static string DisplayName(this ShortcutAction action)
  public static bool SupportsKeyRepeat(this ShortcutAction action)
```

#### UpdateModels.cs
```csharp
public sealed record UpdateInfo(string Version, string? ReleaseNotesMarkdown, long DownloadSizeBytes, bool IsDelta)
  public string? DownloadSizeDisplay
  public static string FormatBytes(long bytes)
public enum UpdateCheckStatus
public sealed record UpdateCheckResult(UpdateCheckStatus Status, UpdateInfo? Update, string? ErrorMessage)
  public static UpdateCheckResult UpToDate { get; ... }
  public static UpdateCheckResult NotSupported { get; ... }
  public static UpdateCheckResult Available(UpdateInfo info)
  public static UpdateCheckResult Failure(string message)
public enum UpdateState
public static class RelativeTimeFormatter
  public static string Format(DateTimeOffset? then, DateTimeOffset now)
```

#### UserEQPreset.cs
```csharp
public sealed class UserEQPreset
  public UserEQPreset()
  public UserEQPreset(string name, IEnumerable<float> gains)
  public string Id { get; ... }
  public string Name { get; ... }
  public float[] BandGains { get; ... }
  public EQSettings ToSettings(bool enabled = true)
  public UserEQPreset Clone()
```

#### VolumeHotkeyStep.cs
```csharp
public enum VolumeHotkeyStep
public static class VolumeHotkeyStepExtensions
  public static IReadOnlyList<VolumeHotkeyStep> All { get; ... }
  public static double Fraction(this VolumeHotkeyStep step)
  public static string DisplayName(this VolumeHotkeyStep step)
  public static VolumeHotkeyStep FromNumber(double value)
```

#### VolumeMapping.cs
```csharp
public static class VolumeMapping
  public const double MuteThreshold = 0.001;
  public const double UrlStep = 0.05;
  public static double SliderToGain(double slider)
  public static double GainToSlider(double gain)
  public static double EffectiveGain(double slider, BoostLevel boost)
  public static double Clamp01(double value)
  public static int ToPercent(double slider)
  public static double FromPercent(double percent)
  public static double GainToDecibels(double gain)
  public static double DecibelsToGain(double db)
```

#### VolumeState.cs
```csharp
public readonly record struct VolumeState(double Volume, bool Muted)
  public VolumeState Stepped(int direction, double step)
  public VolumeState SteppedLinear(int direction, double step)
  public VolumeState WithMuteToggled()
  public int Percent
```

### `src/FineTune.Core/Services`

#### AppPaths.cs
```csharp
public static class AppPaths
  public static string Root
  public static void OverrideRoot(string? root)
  public static string SettingsFile
  public static string AutoEQDirectory
  public static string AutoEQCatalogFile
  public static string AutoEQProfilesDirectory
  public static string AutoEQImportedDirectory
  public static string CrashGuardJournal
  public static string LogsDirectory
  public static string IconCacheDirectory
  public static string EnsureDirectory(string directory)
  public static string SanitizeFileName(string name)
```

#### AudioEngineCoordinator.Apps.cs
```csharp
public sealed partial class AudioEngineCoordinator
  public AudioApp? GetApp(string appId)
  public IReadOnlyCollection<string> KnownAppIds
  public string ResolveAppId(string requested)
  public VolumeState GetAppVolumeState(string appId)
  public bool TrySetAppOutputDevice(string appId, string deviceUidOrName)
  public void SetAppVolume(string appId, double sliderVolume)
  public void SetAppMuted(string appId, bool muted)
  public void ToggleAppMute(string appId)
  public void StepAppVolume(string appId, int direction, bool largeStep = false)
  public void SetAppBoost(string appId, BoostLevel boost)
  public BoostLevel CycleAppBoost(string appId)
  public void SetAppEQ(string appId, EQSettings eq)
  public EQSettings GetAppEQ(string appId)
  public void SetAppEQEnabled(string appId, bool enabled)
  public void SetAppEQBand(string appId, int band, float gainDb)
  public void ApplyEQPreset(string appId, EQPreset preset)
  public void ApplyUserEQPreset(string appId, UserEQPreset preset)
  public void SetAppOutputDevice(string appId, string? deviceUid)
  public void SetAppDeviceSelectionMode(string appId, DeviceSelectionMode mode)
  public bool SetAppMultiDeviceSelected(string appId, string deviceUid, bool selected)
  public bool SetAppSelectedDevices(string appId, IEnumerable<string> deviceUids)
  public void SetAppPinned(string appId, bool pinned)
  public void SetAppIgnored(string appId, bool ignored)
  public void ResetApp(string appId)
  public void ResetAllApps()
  public AppAudioState BuildAppState(AudioApp app)
```

#### AudioEngineCoordinator.Devices.cs
```csharp
public sealed partial class AudioEngineCoordinator
  public FlowState(DataFlow flow)
  public DataFlow Flow { get; ... }
  public string? ConfirmedDefault;
  public string? PreviousConfirmed;
  public DateTimeOffset ConfirmedAt = DateTimeOffset.MinValue;
  public PendingAutoSwitch? Pending;
  public IDisposable? PendingTimer;
  public DateTimeOffset LastTopologyChange = DateTimeOffset.MinValue;
  public DateTimeOffset LastWrite = DateTimeOffset.MinValue;
  public double? PendingValue;
  public IDisposable? Timer;
  public PendingAutoSwitch? GetPendingAutoSwitch(DataFlow flow)
  public ObservableCollection<AudioDevice> Devices(DataFlow flow)
  public AudioDevice? FindDevice(string? uid)
  public AudioDevice? FindDevice(DataFlow flow, string? uid)
  public IReadOnlyList<AudioDevice> GetVisibleDevices(DataFlow flow)
  public string? LockedInputDeviceUid
  public string? PreferredInputDeviceUid
  public EngineResult SetDefaultDevice(string uid, DataFlow flow)
  public bool SetDeviceHidden(string uid, bool hidden)
  public void SetDeviceIconOverride(string uid, string? glyph)
  public void MoveDevicePriority(DataFlow flow, string uid, int newIndex)
  public void SetDevicePriorityOrder(DataFlow flow, IReadOnlyList<string> connectedOrder)
  public void SetDeviceVolume(string uid, double volume)
  public void SetDeviceMuted(string uid, bool muted)
  public void ToggleDeviceMute(string uid)
  public void StepDeviceVolume(string uid, int direction, bool largeStep = false)
  public void SetDeviceSoftwareVolumeOverride(string uid, bool useSoftware)
  public EngineResult SetDeviceSampleRate(string uid, uint sampleRate)
  public bool AutoEQPreampEnabled
  public Task SetDeviceAutoEQProfileAsync(string uid, AutoEQCatalogEntry? entry)
  public Task SetDeviceAutoEQEnabledAsync(string uid, bool enabled)
  public Task SetAutoEQPreampEnabledAsync(bool enabled)
  public async Task ApplyDeviceAutoEQAsync(string uid)
```

#### AudioEngineCoordinator.Keys.cs
```csharp
public sealed partial class AudioEngineCoordinator
  public VolumeHudEventArgs? HandleMediaKey(MediaKey key, bool isRepeat = false)
  public VolumeHudEventArgs? ExecuteShortcut(ShortcutAction action, bool isRepeat = false)
```

#### AudioEngineCoordinator.cs
```csharp
public sealed partial class AudioEngineCoordinator : ObservableObject, IAppVolumeController, IDisposable
  public static readonly TimeSpan WiredGracePeriod = TimeSpan.FromSeconds(2.0);
  public static readonly TimeSpan BluetoothGracePeriod = TimeSpan.FromSeconds(5.0);
  public static readonly TimeSpan SettlingWindow = TimeSpan.FromSeconds(1.0);
  public static readonly TimeSpan EchoWindow = TimeSpan.FromSeconds(2.0);
  public static readonly TimeSpan DdcMinWriteInterval = TimeSpan.FromMilliseconds(80);
  public AudioEngineCoordinator(
  public ObservableCollection<AudioDevice> OutputDevices { get; ... }
  public ObservableCollection<AudioDevice> InputDevices { get; ... }
  public ObservableCollection<AudioApp> Apps { get; ... }
  public ObservableCollection<UserEQPreset> UserEQPresets { get; ... }
  public IAudioEngine Engine
  public SettingsManager Settings
  public TargetAppResolver TargetResolver
  public bool IsStarted
  public EngineTier Tier
  public bool IsFullDspAvailable
  public bool IsVirtualSinkInstalled
  public string? DefaultOutputDeviceUid
  public string? DefaultInputDeviceUid
  public AudioDevice? DefaultOutputDevice
  public AudioDevice? DefaultInputDevice
  public double AlertVolume
  public bool IsMediaKeyHookActive
  public bool PlayVolumeFeedbackSound { get; ... }
  public double VolumeStep
  public event EventHandler<DeviceDisconnectedEventArgs>? DeviceDisconnected;
  public event EventHandler<DefaultDeviceChangedEventArgs>? DefaultDeviceChanged;
  public event EventHandler<VolumeHudEventArgs>? VolumeHudRequested;
  public event EventHandler? TogglePopupRequested;
  public event EventHandler<EngineLogEventArgs>? Diagnostic;
  public EngineResult Start(string? journalPath = null)
  public void Stop()
  public void Dispose()
  public void ReloadFromSettings()
  public void SetLoudnessEnabled(bool enabled)
  public bool IsLoudnessEnabled
  public void SetDefaultNewAppVolume(double volume)
  public void SetShowDeviceDisconnectAlerts(bool enabled)
  public void SetVolumeHotkeyStep(VolumeHotkeyStep step)
  public EngineResult SetMediaKeyControlEnabled(bool enabled)
  public void SetLockInputDevice(bool enabled)
  public EngineResult SetAlertVolume(double volume)
  public void UpdatePeaks()
  public UserEQPreset SaveUserEQPreset(string name, IEnumerable<float> gains)
  public bool RenameUserEQPreset(string id, string newName)
  public bool DeleteUserEQPreset(string id)
```

#### AutoEQFetcher.cs
```csharp
public sealed class AutoEQFetcher
  public const string CatalogUrl = "https://raw.githubusercontent.com/jaakkopasanen/AutoEq/master/results/INDEX.md";
  public const string ResultsBaseUrl = "https://raw.githubusercontent.com/jaakkopasanen/AutoEq/master/results/";
  public const string ProfileFileSuffix = " ParametricEQ.txt";
  public static readonly TimeSpan CatalogTimeToLive = TimeSpan.FromDays(7);
  public static IReadOnlyList<string> SourcePriority { get; ... }
  public AutoEQFetcher(HttpClient http, string? cacheDirectory = null, IClock? clock = null)
  public string CacheDirectory { get; ... }
  public string CatalogCachePath
  public string ProfilesDirectory
  public DateTimeOffset CatalogFetchedAt
  public event EventHandler<IReadOnlyList<AutoEQCatalogEntry>>? CatalogUpdated;
  public async Task<IReadOnlyList<AutoEQCatalogEntry>> GetCatalogAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
  public bool IsStale(DateTimeOffset fetchedAt)
  public async Task<AutoEQProfile> FetchProfileAsync(AutoEQCatalogEntry entry, CancellationToken cancellationToken = default)
  public string ProfileCachePath(AutoEQCatalogEntry entry)
  public static Uri BuildProfileUri(AutoEQCatalogEntry entry)
  public static string EncodePathSegment(string segment)
  public static IReadOnlyList<AutoEQCatalogEntry> ParseCatalog(string markdown)
  public static IReadOnlyList<AutoEQCatalogEntry> ParseCatalogEntries(string markdown)
  public static IReadOnlyList<AutoEQCatalogEntry> Deduplicate(IEnumerable<AutoEQCatalogEntry> entries)
  public static int SourceRank(string? source)
```

#### AutoEQParser.cs
```csharp
public sealed class AutoEQParseResult
  public double PreampDb { get; ... }
  public bool HasPreamp { get; ... }
  public IReadOnlyList<AutoEQFilter> Filters { get; ... }
  public int SkippedLineCount { get; ... }
  public int DroppedFilterCount { get; ... }
  public bool PreampWasClamped { get; ... }
  public IReadOnlyList<string> Warnings { get; ... }
  public bool IsValid
public static class AutoEQParser
  public const int MaxFilters = AutoEQProfile.MaxFilters;
  public const double MaxPreampDb = AutoEQProfile.MaxPreampDb;
  public const double MaxFilterGainDb = AutoEQProfile.MaxFilterGainDb;
  public const double DefaultShelfQ = 0.7071;
  public static AutoEQParseResult Parse(string? text)
  public static AutoEQProfile ParseProfile(string? text, string id, string name, string source, bool isImported = false)
  public static bool TryParseProfile(string? text, string id, string name, string source, out AutoEQProfile? profile, out string? error, bool isImported = false)
  public static AutoEQFilterType? MapType(string token)
  public static string Format(AutoEQProfile profile)
```

#### AutoEQProfileManager.cs
```csharp
public interface IAutoEQProfileSource
public sealed class AutoEQProfileManager : IAutoEQProfileSource
  public AutoEQProfileManager(AutoEQFetcher? fetcher, SettingsManager? settings, string? importDirectory = null)
  public string ImportDirectory { get; ... }
  public IReadOnlyList<AutoEQCatalogEntry> CatalogEntries
  public IReadOnlyList<AutoEQCatalogEntry> ImportedEntries
  public bool IsCatalogLoaded
  public event EventHandler? CatalogChanged;
  public event EventHandler? FavoritesChanged;
  public async Task LoadAsync(CancellationToken cancellationToken = default)
  public void SetCatalog(IEnumerable<AutoEQCatalogEntry> entries)
  public IEnumerable<AutoEQCatalogEntry> AllEntries
  public IReadOnlyList<AutoEQSearchResult> Search(string? query, int limit = AutoEQSearch.DefaultLimit)
  public AutoEQCatalogEntry? FindEntry(string? id)
  public IReadOnlyList<string> FavoriteIds
  public IReadOnlyList<AutoEQCatalogEntry> Favorites
  public bool IsFavorite(string id)
  public void SetFavorite(string id, bool favorite)
  public bool ToggleFavorite(string id)
  public async Task<AutoEQProfile?> GetProfileAsync(string profileId, CancellationToken cancellationToken = default)
  public AutoEQProfile ImportFile(string path)
  public AutoEQProfile ImportText(string name, string text)
  public bool RemoveImported(string id)
```

#### AutoEQSearch.cs
```csharp
public static class AutoEQSearch
  public const int DefaultLimit = 50;
  public static IReadOnlyList<AutoEQSearchResult> Search(IEnumerable<AutoEQCatalogEntry> entries, string? query, int limit = DefaultLimit)
  public static (int Score, int Tier)? Score(string name, string query)
  public static string Normalize(string s)
  public static string[] Tokenize(string s)
  public static int Levenshtein(string a, string b, int max = int.MaxValue)
  public PreparedQuery(string raw)
  public string Raw { get; ... }
  public string Lower { get; ... }
  public string Normalized { get; ... }
  public string[] Tokens { get; ... }
```

#### CoordinatorTypes.cs
```csharp
public sealed record PendingAutoSwitch(DataFlow Flow, string DeviceUid, DateTimeOffset StartedAt, DateTimeOffset Deadline)
  public bool IsActive(DateTimeOffset now)
public sealed record EchoToken(DataFlow Flow, string DeviceUid, DateTimeOffset RecordedAt, DateTimeOffset ExpiresAt, bool IsAutomatic);
public sealed class EchoTracker
  public EchoTracker(TimeSpan window)
  public TimeSpan Window
  public void Record(DataFlow flow, string uid, DateTimeOffset now, bool isAutomatic)
  public bool TryMatch(DataFlow flow, string uid, DateTimeOffset now, out EchoToken? token)
  public bool IsEcho(DataFlow flow, string uid, DateTimeOffset now)
  public void Clear(DataFlow? flow = null)
  public int ActiveCount(DateTimeOffset now)
public sealed class DeviceDisconnectedEventArgs : EventArgs
  public DeviceDisconnectedEventArgs(DataFlow flow, string deviceUid, string deviceName, string? fallbackDeviceUid, string? fallbackDeviceName, int affectedAppCount)
  public DataFlow Flow { get; ... }
  public string DeviceUid { get; ... }
  public string DeviceName { get; ... }
  public string? FallbackDeviceUid { get; ... }
  public string? FallbackDeviceName { get; ... }
  public int AffectedAppCount { get; ... }
public sealed class DefaultDeviceChangedEventArgs : EventArgs
  public DefaultDeviceChangedEventArgs(DataFlow flow, string deviceUid, bool isAutomatic)
  public DataFlow Flow { get; ... }
  public string DeviceUid { get; ... }
  public bool IsAutomatic { get; ... }
public enum VolumeHudKind
public sealed class VolumeHudEventArgs : EventArgs
  public VolumeHudEventArgs(VolumeHudKind kind, string title, double volume, bool isMuted)
  public VolumeHudKind Kind { get; ... }
  public string Title { get; ... }
  public double Volume { get; ... }
  public bool IsMuted { get; ... }
  public string? DeviceUid { get; ... }
  public string? AppId { get; ... }
  public VolumeTier? Tier { get; ... }
  public DeviceTransport? Transport { get; ... }
  public int Percent
  public int SpeakerLevel
public interface IAppVolumeController
```

#### FakeAudioEngine.cs
```csharp
public sealed class FakeAudioEngine : IAudioEngine
  public FakeAudioEngine(EngineTier tier = EngineTier.FullDsp)
  public EngineTier ConfiguredTier { get; ... }
  public int AbiVersion
  public bool IsInitialized { get; ... }
  public EngineTier Tier
  public bool IsVirtualSinkInstalled
  public bool IsMediaKeyHookActive { get; ... }
  public bool EchoDefaultChanges { get; ... }
  public List<string> Calls { get; ... }
  public Dictionary<string, AppAudioState> AppStates { get; ... }
  public HashSet<string> IgnoredApps { get; ... }
  public Dictionary<string, (AutoEQProfile? Profile, bool Enabled, bool Preamp)> DeviceAutoEQ { get; ... }
  public (bool Compensation, bool Equalization) GlobalDsp { get; ... }
  public List<float> FeedbackPlayed { get; ... }
  public event EventHandler<DeviceChangedEventArgs>? DeviceChanged;
  public event EventHandler<SessionChangedEventArgs>? SessionChanged;
  public event EventHandler<MediaKeyEventArgs>? MediaKey;
  public event EventHandler<EngineLogEventArgs>? Log;
  public EngineResult Initialize(string journalPath)
  public EngineResult Shutdown()
  public EngineResult RunOrphanCleanup()
  public void Dispose()
  public IReadOnlyList<AudioDeviceInfo> EnumerateDevices(DataFlow flow)
  public EngineResult SetDefaultDevice(string uid, DataFlow flow)
  public bool TryGetDeviceVolume(string uid, out float volume01, out bool muted)
  public EngineResult SetDeviceVolume(string uid, float volume01)
  public EngineResult SetDeviceMute(string uid, bool muted)
  public EngineResult SetDeviceVolumeTierOverride(string uid, VolumeTier? tier)
  public VolumeTier GetEffectiveVolumeTier(string uid)
  public EngineResult FlushDdc()
  public IReadOnlyList<uint> GetSupportedSampleRates(string uid)
  public EngineResult SetDeviceSampleRate(string uid, uint sampleRate)
  public EngineResult SetDeviceAutoEQ(string uid, AutoEQProfile? profile, bool enabled, bool preampEnabled)
  public IReadOnlyList<AudioSessionInfo> EnumerateSessions()
  public EngineResult SetAppState(AppAudioState state)
  public EngineResult SetAppIgnored(string appId, bool ignored)
  public float GetAppPeak(string appId)
  public float GetDevicePeak(string uid)
  public EngineResult SetGlobalDspSettings(bool loudnessCompensationEnabled, bool loudnessEqualizationEnabled)
  public EngineResult SetSystemSoundsVolume(float volume01)
  public float? GetSystemSoundsVolume()
  public EngineResult EnableMediaKeyHook(bool enabled)
  public EngineResult PlayVolumeFeedback(float volume01)
  public void SeedDevice(AudioDeviceInfo device, float volume = 1f, bool muted = false)
  public void SimulateDeviceAdded(AudioDeviceInfo device, float volume = 1f)
  public void SimulateDeviceRemoved(string uid, string? osFallbackUid = null)
  public void SimulateOsDefaultChange(string uid, DataFlow flow)
  public void SimulateDeviceVolumeChange(string uid, float volume, bool muted)
  public void SimulateFormatChange(string uid, uint sampleRate)
  public void SeedSession(AudioSessionInfo session)
  public void SimulateSessionAdded(AudioSessionInfo session)
  public void SimulateSessionRemoved(string appId, uint processId)
  public void SimulateSessionVolume(string appId, float volume, bool muted)
  public void SimulateSessionState(string appId, bool isActive)
  public void SetAppPeak(string appId, float peak)
  public void SetDevicePeak(string uid, float peak)
  public void SetSupportedSampleRates(string uid, params uint[] rates)
  public void SimulateMediaKey(MediaKey key, bool isRepeat = false)
  public void SimulateLog(EngineLogLevel level, string message)
  public string? GetDefaultDeviceUid(DataFlow flow)
  public static FakeAudioEngine CreateSample()
```

#### FineTuneJson.cs
```csharp
public static class FineTuneJson
  public static JsonSerializerOptions Options { get; ... }
  public static JsonSerializerOptions Compact { get; ... }
```

#### IAudioEngine.cs
```csharp
public sealed class DeviceChangedEventArgs : EventArgs
  public DeviceChangedEventArgs(DeviceEventKind kind, AudioDeviceInfo device)
  public DeviceEventKind Kind { get; ... }
  public AudioDeviceInfo Device { get; ... }
public sealed class SessionChangedEventArgs : EventArgs
  public SessionChangedEventArgs(SessionEventKind kind, AudioSessionInfo session)
  public SessionEventKind Kind { get; ... }
  public AudioSessionInfo Session { get; ... }
public sealed class MediaKeyEventArgs : EventArgs
  public MediaKeyEventArgs(MediaKey key, bool isRepeat)
  public MediaKey Key { get; ... }
  public bool IsRepeat { get; ... }
public enum EngineLogLevel
public sealed class EngineLogEventArgs : EventArgs
  public EngineLogEventArgs(EngineLogLevel level, string message)
  public EngineLogLevel Level { get; ... }
  public string Message { get; ... }
public interface IAudioEngine : IDisposable
```

#### IClock.cs
```csharp
public interface IClock
public sealed class SystemClock : IClock
  public static SystemClock Instance { get; ... }
  public DateTimeOffset UtcNow
  public IDisposable Schedule(TimeSpan delay, Action callback)
  public ScheduledTimer(Action callback)
  public void Start(TimeSpan delay)
  public void Dispose()
public sealed class ManualClock : IClock
  public ManualClock() : this(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero))
  public ManualClock(DateTimeOffset start)
  public DateTimeOffset UtcNow
  public int PendingCount
  public IDisposable Schedule(TimeSpan delay, Action callback)
  public void Advance(TimeSpan by)
  public void Advance(double seconds)
  public Entry(DateTimeOffset due, long sequence, Action callback, ManualClock owner)
  public DateTimeOffset Due { get; ... }
  public long Sequence { get; ... }
  public Action Callback { get; ... }
  public bool Cancelled { get; ... }
  public void Dispose()
```

#### IDispatcher.cs
```csharp
public interface IDispatcher
public sealed class ImmediateDispatcher : IDispatcher
  public static ImmediateDispatcher Instance { get; ... }
  public bool HasThreadAccess
  public void Post(Action action)
public static class DispatcherExtensions
  public static void Run(this IDispatcher dispatcher, Action action)
```

#### IUpdateService.cs
```csharp
public interface IUpdateService
public interface ILaunchAtLoginService
public interface INotificationService
public interface IBluetoothDeviceMonitor : IDisposable
public static class BluetoothDefaults
  public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(12);
  public const string ConnectFailedMessage = "Couldn't connect";
```

#### SettingsManager.cs
```csharp
public enum SettingsLoadOutcome
public sealed class SettingsManager : IDisposable
  public static readonly TimeSpan DebounceInterval = TimeSpan.FromMilliseconds(300);
  public SettingsManager(string? settingsPath = null, IClock? clock = null)
  public string SettingsPath { get; ... }
  public string BackupPath
  public string TempPath
  public SettingsData Data { get; ... }
  public AppSettings AppSettings
  public SettingsLoadOutcome LoadOutcome { get; ... }
  public int LoadedFromVersion { get; ... }
  public string? CorruptFileBackupPath { get; ... }
  public bool IsDirty
  public event EventHandler? Changed;
  public event EventHandler? DataReplaced;
  public event EventHandler<string>? SaveFailed;
  public void Load()
  public void Update(Action<SettingsData> mutate, bool flushImmediately = false)
  public T Read<T>(Func<SettingsData, T> read)
  public void ScheduleSave()
  public void FlushSync()
  public void ResetToDefaults()
  public static string Serialize(SettingsData data)
  public static SettingsData Deserialize(string json, out int migratedFromVersion)
  public void Dispose()
```

#### SettingsMigrator.cs
```csharp
public static class SettingsMigrator
  public const int OldestSupportedVersion = 10;
  public static int Migrate(JsonObject root)
  public static int ReadVersion(JsonObject root)
```

#### ShortcutsRegistry.cs
```csharp
public sealed class ShortcutInvokedEventArgs : EventArgs
  public ShortcutInvokedEventArgs(ShortcutAction action, bool isRepeat)
  public ShortcutAction Action { get; ... }
  public bool IsRepeat { get; ... }
public sealed class ShortcutsRegistry
  public static readonly TimeSpan KeyRepeatInitialDelay = TimeSpan.FromMilliseconds(450);
  public static readonly TimeSpan KeyRepeatInterval = TimeSpan.FromMilliseconds(60);
  public ShortcutsRegistry(SettingsManager? settings = null)
  public IReadOnlyDictionary<ShortcutAction, KeyBinding> Bindings
  public event EventHandler? BindingsChanged;
  public event EventHandler<ShortcutInvokedEventArgs>? ActionInvoked;
  public void Reload()
  public KeyBinding? GetBinding(ShortcutAction action)
  public ShortcutAction? FindAction(KeyBinding binding)
  public ShortcutAction? SetBinding(ShortcutAction action, KeyBinding binding)
  public void ClearBinding(ShortcutAction action)
  public void ClearAll()
  public bool Invoke(ShortcutAction action, bool isRepeat = false)
  public static int RepeatCountAfter(TimeSpan heldFor)
  public static TimeSpan NextRepeatDelay(int repeatsFired)
  public static VolumeState ApplyVolumeStep(VolumeState current, ShortcutAction action, VolumeHotkeyStep step)
```

#### TargetAppResolver.cs
```csharp
public sealed record ForegroundAppInfo(uint ProcessId, string? AppId, string? DisplayName, IReadOnlyList<uint> ProcessChain);
public interface IForegroundAppProvider
public sealed class NullForegroundAppProvider : IForegroundAppProvider
  public ForegroundAppInfo? GetForegroundApp()
public enum TargetResolutionReason
public sealed record TargetResolution(AudioApp? App, TargetResolutionReason Reason, ForegroundAppInfo? Foreground);
public sealed class TargetAppResolver
  public const double AudiblePeakThreshold = 0.001;
  public static IReadOnlySet<string> ExcludedAppIds { get; ... }
  public TargetAppResolver(IForegroundAppProvider foreground, uint? ownProcessId = null)
  public string? LastTargetedAppId { get; ... }
  public static bool IsAudibleNow(AudioApp app)
  public bool IsCandidate(AudioApp app)
  public TargetResolution Resolve(IEnumerable<AudioApp> apps)
  public void Reset()
```

#### UpdateCoordinator.cs
```csharp
public sealed class UpdateCoordinator : ObservableObject, IDisposable
  public static readonly TimeSpan AutomaticCheckInterval = TimeSpan.FromHours(24);
  public static readonly TimeSpan StartupCheckDelay = TimeSpan.FromSeconds(30);
  public UpdateCoordinator(IUpdateService service, SettingsManager settings, IClock? clock = null, IDispatcher? dispatcher = null)
  public string CurrentVersion
  public bool IsUpdateSupported
  public UpdateState State
  public bool IsBusy
  public UpdateInfo? AvailableUpdate
  public string? ErrorMessage
  public int DownloadProgress
  public bool AutomaticUpdatesEnabled
  public DateTimeOffset? LastChecked
  public string LastCheckedDisplay
  public string StatusText
  public void Start()
  public void SetAutomaticUpdatesEnabled(bool enabled)
  public TimeSpan? NextAutomaticCheckDelay()
  public async Task<UpdateCheckResult> CheckNowAsync(CancellationToken cancellationToken = default)
  public async Task<bool> DownloadAsync(CancellationToken cancellationToken = default)
  public void CancelDownload()
  public void InstallAndRestart()
  public void ApplyPendingOnExit()
  public void RefreshRelativeTime()
  public void Dispose()
  public DispatcherProgress(Action<int> report)
  public void Report(int value)
```

#### UrlHandler.cs
```csharp
public enum UrlCommandKind
public sealed record UrlAppVolume(string AppId, double Percent);
public sealed record UrlCommand(
public sealed record UrlHandleResult(bool Success, UrlCommand? Command, IReadOnlyList<string> AffectedAppIds, IReadOnlyList<string> Errors)
  public static UrlHandleResult Fail(string error, UrlCommand? command = null)
public sealed class UrlHandler
  public const string Scheme = "finetune";
  public UrlHandler(IAppVolumeController controller)
  public static bool IsFineTuneUrl(string? text)
  public UrlHandleResult Handle(string url)
  public UrlHandleResult Execute(UrlCommand command)
  public static bool TryParse(string? url, out UrlCommand? command, out string? error)
  public static bool TryParseMuted(string? value, out bool muted)
  public static bool TryParseDirection(string? value, out int direction)
  public static bool TryParsePercent(string? value, out double percent)
  public static IReadOnlyList<KeyValuePair<string, string>> ParseQuery(string? query)
```

### `src/FineTune.App/Services`

#### AppIconService.cs
```csharp
public sealed class AppIconService
  public const int IconSize = 32;
  public Task<ImageSource?> GetIconAsync(AudioApp app)
  public Task<ImageSource?> GetIconAsync(string appId, string? exePath)
  public void Clear()
```

#### BluetoothDeviceMonitor.cs
```csharp
public sealed class BluetoothDeviceMonitor : IBluetoothDeviceMonitor
  public BluetoothDeviceMonitor(IDispatcher dispatcher)
  public ObservableCollection<PairedBluetoothDevice> PairedDevices { get; ... }
  public bool IsBluetoothAvailable
  public event EventHandler? AvailabilityChanged;
  public void Start()
  public async Task RefreshAsync()
  public async Task<bool> ConnectAsync(PairedBluetoothDevice device, CancellationToken cancellationToken = default)
  public void Dispose()
```

#### DispatcherQueueDispatcher.cs
```csharp
public sealed class DispatcherQueueDispatcher : IDispatcher
  public DispatcherQueueDispatcher(DispatcherQueue queue)
  public DispatcherQueue Queue
  public bool HasThreadAccess
  public void Post(Action action)
```

#### GlobalHotkeyService.cs
```csharp
public sealed unsafe class GlobalHotkeyService : IDisposable
  public GlobalHotkeyService(ShortcutsRegistry registry, IDispatcher dispatcher)
  public IReadOnlyList<ShortcutAction> RegistrationFailures
  public event EventHandler? RegistrationChanged;
  public bool IsRunning
  public void Start()
  public void Suspend()
  public void Resume()
  public void Dispose()
  public static uint ToWin32Modifiers(HotkeyModifiers modifiers)
```

#### LaunchAtLoginService.cs
```csharp
public sealed class LaunchAtLoginService : ILaunchAtLoginService
  public const string ValueName = "FineTune";
  public const string BackgroundArgument = "--background";
  public LaunchAtLoginService(string? executablePath = null)
  public string Command
  public bool IsEnabled
  public bool IsStale
  public bool SetEnabled(bool enabled)
  public bool RepairIfStale()
```

#### NativeAudioEngine.cs
```csharp
public sealed unsafe class NativeAudioEngine : IAudioEngine
  public NativeAudioEngine()
  public int AbiVersion
  public bool IsInitialized
  public bool IsEngineAvailable
  public EngineTier Tier
  public bool IsVirtualSinkInstalled
  public bool IsMediaKeyHookActive
  public event EventHandler<DeviceChangedEventArgs>? DeviceChanged;
  public event EventHandler<SessionChangedEventArgs>? SessionChanged;
  public event EventHandler<MediaKeyEventArgs>? MediaKey;
  public event EventHandler<EngineLogEventArgs>? Log;
  public EngineResult Initialize(string journalPath)
  public EngineResult Shutdown()
  public EngineResult RunOrphanCleanup()
  public void Dispose()
  public IReadOnlyList<AudioDeviceInfo> EnumerateDevices(DataFlow flow)
  public EngineResult SetDefaultDevice(string uid, DataFlow flow)
  public bool TryGetDeviceVolume(string uid, out float volume01, out bool muted)
  public EngineResult SetDeviceVolume(string uid, float volume01)
  public EngineResult SetDeviceMute(string uid, bool muted)
  public EngineResult SetDeviceVolumeTierOverride(string uid, VolumeTier? tier)
  public VolumeTier GetEffectiveVolumeTier(string uid)
  public EngineResult FlushDdc()
  public IReadOnlyList<uint> GetSupportedSampleRates(string uid)
  public EngineResult SetDeviceSampleRate(string uid, uint sampleRate)
  public EngineResult SetDeviceAutoEQ(string uid, AutoEQProfile? profile, bool enabled, bool preampEnabled)
  public IReadOnlyList<AudioSessionInfo> EnumerateSessions()
  public EngineResult SetAppState(AppAudioState state)
  public EngineResult SetAppIgnored(string appId, bool ignored)
  public float GetAppPeak(string appId)
  public float GetDevicePeak(string uid)
  public EngineResult SetGlobalDspSettings(bool loudnessCompensationEnabled, bool loudnessEqualizationEnabled)
  public EngineResult SetSystemSoundsVolume(float volume01)
  public float? GetSystemSoundsVolume()
  public EngineResult EnableMediaKeyHook(bool enabled)
  public EngineResult PlayVolumeFeedback(float volume01)
  internal static AudioDeviceInfo? ToDeviceInfo(FT_DeviceInfo* d)
  internal static AudioSessionInfo? ToSessionInfo(FT_SessionInfo* s)
```

#### SingleInstanceService.cs
```csharp
public sealed record ActivationArguments(IReadOnlyList<string> Urls, bool ShowPopup, bool Background)
  public static ActivationArguments Parse(IEnumerable<string>? args)
public sealed class SingleInstanceService : IDisposable
  public const string MutexName = @"Local\FineTune.SingleInstance";
  public const string PipeBaseName = "FineTune.SingleInstance";
  public const string ProtocolKeyPath = @"Software\Classes\" + UrlHandler.Scheme;
  public SingleInstanceService()
  public string PipeName { get; ... }
  public bool IsPrimaryInstance
  public event EventHandler<ActivationArguments>? ActivationReceived;
  public event EventHandler<string>? ServerError;
  public bool TryClaim(string[] args)
  public bool Forward(string[] args)
  public void StartServer()
  public bool RegisterUrlProtocol(string? executablePath = null)
  public static bool UnregisterUrlProtocol()
  public void Dispose()
  public string[] Args { get; ... }
```

#### ToastService.cs
```csharp
public sealed class ToastService : INotificationService, IDisposable
  public event EventHandler? ActivationRequested;
  public event EventHandler<string>? Failed;
  public bool IsRegistered
  public bool Register()
  public void ShowDeviceDisconnected(DeviceDisconnectedEventArgs args)
  public void Show(string title, string message)
  public async Task ClearAllAsync()
  public void Dispose()
```

#### VelopackUpdateService.cs
```csharp
public sealed class VelopackUpdateService : IUpdateService
  public const string RepositoryUrl = "https://github.com/lekhanpro/FineTune-Windows";
  public VelopackUpdateService(bool includePrereleases = false)
  public string CurrentVersion
  public bool IsUpdateSupported
  public async Task<FineTune.Models.UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
  public async Task DownloadUpdateAsync(FineTune.Models.UpdateInfo update, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
  public void ApplyUpdateAndRestart(FineTune.Models.UpdateInfo update)
  public void ApplyUpdateOnExit(FineTune.Models.UpdateInfo update)
```

#### WindowsForegroundAppProvider.cs
```csharp
public sealed class WindowsForegroundAppProvider : IForegroundAppProvider
  public ForegroundAppInfo? GetForegroundApp()
```

### `src/FineTune.App/Interop`

#### CoreAudioInterop.cs
```csharp
public struct PROPERTYKEY
  public Guid fmtid;
  public uint pid;
  public PROPERTYKEY(Guid fmtid, uint pid)
public struct PROPVARIANT
public struct KSPROPERTY
  public Guid Set;
  public uint Id;
  public uint Flags;
public interface IMMDeviceEnumerator
public interface IMMDeviceCollection
public interface IMMDevice
public interface IPropertyStore
public interface IDeviceTopology
public interface IConnector
public interface IPart
public interface IKsControl
public class MMDeviceEnumeratorComObject
public static partial class CoreAudioInterop
  public const int eRender = 0;
  public const int eCapture = 1;
  public const int eAll = 2;
  public const uint DEVICE_STATE_ACTIVE = 0x1;
  public const uint DEVICE_STATE_DISABLED = 0x2;
  public const uint DEVICE_STATE_NOTPRESENT = 0x4;
  public const uint DEVICE_STATE_UNPLUGGED = 0x8;
  public const uint CLSCTX_INPROC_SERVER = 0x1;
  public const uint CLSCTX_ALL = 0x17;
  public const uint STGM_READ = 0;
  public const ushort VT_CLSID = 72;
  public const uint KSPROPERTY_TYPE_GET = 0x1;
  public const uint KSPROPERTY_ONESHOT_RECONNECT = 0;
  public const uint KSPROPERTY_ONESHOT_DISCONNECT = 1;
  public static readonly Guid IID_IDeviceTopology = new("2A07407E-6497-4A18-9787-32F79BD0D98F");
  public static readonly Guid IID_IKsControl = new("28F54685-06FD-11D2-B27A-00A0C9223196");
  public static readonly Guid KSPROPSETID_BtAudio = new("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D");
  public static readonly PROPERTYKEY PKEY_Device_ContainerId = new(new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), 2);
  public static partial int PropVariantClear(ref PROPVARIANT pvar);
  public static int RequestBluetoothReconnect(Guid containerId)
  public static int RequestBluetoothDisconnect(Guid containerId)
```

#### EngineNative.cs
```csharp
public struct FT_DeviceInfo
  public IntPtr uid;            // const wchar_t*
  public IntPtr name;           // const wchar_t*
  public IntPtr iconPath;       // const wchar_t* (may be NULL)
  public int flow;              // FT_DataFlow
  public int transport;         // FT_Transport
  public int formFactor;        // FT_FormFactor
  public int isDefault;
  public int isDefaultComms;
  public int supportsAutoEQ;
  public int volumeTier;        // FT_VolumeTier
  public uint sampleRate;
  public ushort bitsPerSample;
  public ushort channels;
  public int isFloat;
  public int exclusiveInUse;
public struct FT_SessionInfo
  public uint pid;
  public IntPtr appId;          // const wchar_t*
  public IntPtr displayName;    // const wchar_t*
  public IntPtr exePath;        // const wchar_t* (may be NULL)
  public IntPtr deviceUid;      // const wchar_t*
  public float volume;
  public int muted;
  public int isActive;
  public int isSystemSounds;
public unsafe struct FT_EQSettings
  public int enabled;
  public fixed float bandGainsDb[EngineNative.FT_EQ_BANDS];
public struct FT_AutoEQFilter
  public int type;              // FT_AutoEQFilterType
  public float frequency;
  public float gainDb;
  public float q;
public struct FT_AutoEQFilterArray
public struct FT_AutoEQProfile
  public int enabled;
  public int preampEnabled;
  public float preampDb;            // clamped [-30, +30]
  public float optimizedSampleRate; // default 48000
  public int filterCount;           // <= FT_AUTOEQ_MAX_FILTERS
  public FT_AutoEQFilterArray filters;
public struct FT_DeviceUidArray
public struct FT_AppState
  public IntPtr appId;              // const wchar_t*
  public float sliderVolume;        // 0..1 slider; engine applies x^2
  public int muted;
  public float boost;               // 1, 2, 3, 4
  public int routingMode;           // FT_RoutingMode
  public int followsDefault;
  public IntPtr deviceUid;          // const wchar_t* (NULL if follows default)
  public int multiDeviceCount;
  public FT_DeviceUidArray multiDeviceUids;
  public FT_EQSettings eq;
public struct FT_GlobalDspSettings
  public int loudnessCompensationEnabled;
  public int loudnessEqualizationEnabled;
public unsafe struct FT_EngineCallbacks
  public delegate* unmanaged[Cdecl]<int, FT_DeviceInfo*, void*, void> onDevice;
  public delegate* unmanaged[Cdecl]<int, FT_SessionInfo*, void*, void> onSession;
  public delegate* unmanaged[Cdecl]<int, int, void*, void> onMediaKey;
  public delegate* unmanaged[Cdecl]<int, char*, void*, void> onLog;
  public void* user;
public static unsafe partial class EngineNative
  public const string DllName = "FineTune.Engine.dll";
  public const int FT_OK = 0;
  public const int FT_E_FAIL = -1;
  public const int FT_E_INVALIDARG = -2;
  public const int FT_E_NOT_INITIALIZED = -3;
  public const int FT_E_NOT_FOUND = -4;
  public const int FT_E_DRIVER_REQUIRED = -5;
  public const int FT_E_UNSUPPORTED = -6;
  public const int FT_E_DEVICE_IN_USE = -7;
  public const int FT_ENGINE_ABI_VERSION = 1;
  public const int FT_EQ_BANDS = 10;
  public const int FT_AUTOEQ_MAX_FILTERS = 10;
  public const int FT_MAX_MULTI_DEVICES = 8;
  public const int MaxSampleRates = 32;
  public static partial int FT_GetAbiVersion();
  public static partial int FT_Initialize(FT_EngineCallbacks* callbacks, string journalPath);
  public static partial int FT_Shutdown();
  public static partial int FT_GetEngineTier();
  public static partial int FT_RunOrphanCleanup();
  public static partial int FT_EnumerateDevices(int flow, delegate* unmanaged[Cdecl]<int, FT_DeviceInfo*, void*, void> cb, void* user);
  public static partial int FT_SetDefaultDevice(string uid, int flow);
  public static partial int FT_GetDeviceVolume(string uid, float* volume01, int* muted);
  public static partial int FT_SetDeviceVolume(string uid, float volume01);
  public static partial int FT_SetDeviceMute(string uid, int muted);
  public static partial int FT_SetDeviceVolumeTierOverride(string uid, int tier);
  public static partial int FT_GetEffectiveVolumeTier(string uid);
  public static partial int FT_FlushDdc();
  public static partial int FT_GetSupportedSampleRates(string uid, uint* rates, int* count);
  public static partial int FT_SetDeviceSampleRate(string uid, uint sampleRate);
  public static partial int FT_SetDeviceAutoEQ(string uid, FT_AutoEQProfile* profile);
  public static partial int FT_EnumerateSessions(delegate* unmanaged[Cdecl]<int, FT_SessionInfo*, void*, void> cb, void* user);
  public static partial int FT_SetAppState(FT_AppState* state);
  public static partial int FT_SetAppIgnored(string appId, int ignored);
  public static partial int FT_GetAppPeak(string appId, float* peak01);
  public static partial int FT_GetDevicePeak(string uid, float* peak01);
  public static partial int FT_SetGlobalDspSettings(FT_GlobalDspSettings* settings);
  public static partial int FT_SetSystemSoundsVolume(float volume01);
  public static partial int FT_GetSystemSoundsVolume(float* volume01);
  public static partial int FT_EnableMediaKeyHook(int enabled);
  public static partial int FT_IsMediaKeyHookActive();
  public static partial int FT_PlayVolumeFeedback(float volume01);
  public static partial int FT_IsVirtualSinkInstalled();
  public static bool IsEngineAvailable()
  public static void ValidateLayouts()
```

#### TrayIcon.cs
```csharp
public sealed class TrayIconClickEventArgs : EventArgs
  public TrayIconClickEventArgs(POINT anchor, RECT? iconBounds)
  public POINT Anchor { get; ... }
  public RECT? IconBounds { get; ... }
public sealed unsafe class TrayIcon : IDisposable
  public TrayIcon()
  public IntPtr Handle
  public bool IsVisible
  public event EventHandler<TrayIconClickEventArgs>? Invoked;
  public event EventHandler<TrayIconClickEventArgs>? ContextMenuRequested;
  public event EventHandler? ThemeChanged;
  public event EventHandler? DisplayChanged;
  public event EventHandler? Recreated;
  public event EventHandler? SessionEnding;
  public event EventHandler? PowerResumed;
  public event EventHandler? SessionUnlocked;
  public bool Show()
  public void Hide()
  public void SetIcon(IntPtr hIcon)
  public void SetTooltip(string tooltip)
  public void SetFocus()
  public RECT? GetIconBounds()
  public int GetIconPixelSize()
  public static bool IsTaskbarLightTheme()
  public static bool IsAppsLightTheme()
  public void Dispose()
```

#### Win32.cs
```csharp
public struct RECT
  public int Left, Top, Right, Bottom;
  public RECT(int left, int top, int right, int bottom)
  public readonly int Width
  public readonly int Height
  public readonly bool Contains(POINT p)
  public override readonly string ToString()
public struct POINT
  public int X, Y;
  public POINT(int x, int y)
public unsafe struct NOTIFYICONDATAW
  public uint cbSize;
  public IntPtr hWnd;
  public uint uID;
  public uint uFlags;
  public uint uCallbackMessage;
  public IntPtr hIcon;
  public fixed char szTip[128];
  public uint dwState;
  public uint dwStateMask;
  public fixed char szInfo[256];
  public uint uTimeoutOrVersion;
  public fixed char szInfoTitle[64];
  public uint dwInfoFlags;
  public Guid guidItem;
  public IntPtr hBalloonIcon;
  public static NOTIFYICONDATAW Create(IntPtr hwnd, uint id)
  public void SetTip(string? text)
  public void SetInfo(string? title, string? text)
public struct NOTIFYICONIDENTIFIER
  public uint cbSize;
  public IntPtr hWnd;
  public uint uID;
  public Guid guidItem;
public struct MONITORINFO
  public uint cbSize;
  public RECT rcMonitor;
  public RECT rcWork;
  public uint dwFlags;
public struct APPBARDATA
  public uint cbSize;
  public IntPtr hWnd;
  public uint uCallbackMessage;
  public uint uEdge;
  public RECT rc;
  public IntPtr lParam;
public struct ICONINFO
  public int fIcon;
  public uint xHotspot;
  public uint yHotspot;
  public IntPtr hbmMask;
  public IntPtr hbmColor;
public struct BITMAPINFOHEADER
  public uint biSize;
  public int biWidth;
  public int biHeight;
  public ushort biPlanes;
  public ushort biBitCount;
  public uint biCompression;
  public uint biSizeImage;
  public int biXPelsPerMeter;
  public int biYPelsPerMeter;
  public uint biClrUsed;
  public uint biClrImportant;
public unsafe struct SHFILEINFOW
  public IntPtr hIcon;
  public int iIcon;
  public uint dwAttributes;
  public fixed char szDisplayName[260];
  public fixed char szTypeName[80];
public unsafe struct PROCESSENTRY32W
  public uint dwSize;
  public uint cntUsage;
  public uint th32ProcessID;
  public UIntPtr th32DefaultHeapID;
  public uint th32ModuleID;
  public uint cntThreads;
  public uint th32ParentProcessID;
  public int pcPriClassBase;
  public uint dwFlags;
  public fixed char szExeFile[260];
public struct MSG
  public IntPtr hwnd;
  public uint message;
  public IntPtr wParam;
  public IntPtr lParam;
  public uint time;
  public POINT pt;
  public uint lPrivate;
public unsafe struct WNDCLASSEXW
  public uint cbSize;
  public uint style;
  public delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr> lpfnWndProc;
  public int cbClsExtra;
  public int cbWndExtra;
  public IntPtr hInstance;
  public IntPtr hIcon;
  public IntPtr hCursor;
  public IntPtr hbrBackground;
  public char* lpszMenuName;
  public char* lpszClassName;
  public IntPtr hIconSm;
public enum QueryUserNotificationState
public enum DwmWindowCornerPreference
public enum TaskbarEdge
public static unsafe partial class Win32
  public const uint WM_NULL = 0x0000;
  public const uint WM_DESTROY = 0x0002;
  public const uint WM_CLOSE = 0x0010;
  public const uint WM_QUERYENDSESSION = 0x0011;
  public const uint WM_ENDSESSION = 0x0016;
  public const uint WM_SETTINGCHANGE = 0x001A;
  public const uint WM_DISPLAYCHANGE = 0x007E;
  public const uint WM_CONTEXTMENU = 0x007B;
  public const uint WM_HOTKEY = 0x0312;
  public const uint WM_DPICHANGED = 0x02E0;
  public const uint WM_POWERBROADCAST = 0x0218;
  public const uint WM_WTSSESSION_CHANGE = 0x02B1;
  public const uint WM_LBUTTONUP = 0x0202;
  public const uint WM_RBUTTONUP = 0x0205;
  public const uint WM_MBUTTONUP = 0x0208;
  public const uint WM_LBUTTONDBLCLK = 0x0203;
  public const uint WM_MOUSEMOVE = 0x0200;
  public const uint WM_USER = 0x0400;
  public const uint WM_APP = 0x8000;
  public const uint WM_QUIT = 0x0012;
  public const uint NIM_ADD = 0x0;
  public const uint NIM_MODIFY = 0x1;
  public const uint NIM_DELETE = 0x2;
  public const uint NIM_SETFOCUS = 0x3;
  public const uint NIM_SETVERSION = 0x4;
  public const uint NIF_MESSAGE = 0x1;
  public const uint NIF_ICON = 0x2;
  public const uint NIF_TIP = 0x4;
  public const uint NIF_STATE = 0x8;
  public const uint NIF_INFO = 0x10;
  public const uint NIF_GUID = 0x20;
  public const uint NIF_SHOWTIP = 0x80;
  public const uint NIIF_NONE = 0x0;
  public const uint NIIF_INFO = 0x1;
  public const uint NIIF_WARNING = 0x2;
  public const uint NIIF_NOSOUND = 0x10;
  public const uint NOTIFYICON_VERSION_4 = 4;
  public const uint NIN_SELECT = WM_USER + 0;
  public const uint NIN_KEYSELECT = WM_USER + 1;
  public const uint NIN_POPUPOPEN = WM_USER + 6;
  public const uint NIN_POPUPCLOSE = WM_USER + 7;
  public const int GWL_STYLE = -16;
  public const int GWL_EXSTYLE = -20;
  public const long WS_POPUP = 0x80000000L;
  public const long WS_CAPTION = 0x00C00000L;
  public const long WS_THICKFRAME = 0x00040000L;
  public const long WS_SYSMENU = 0x00080000L;
  public const long WS_MINIMIZEBOX = 0x00020000L;
  public const long WS_MAXIMIZEBOX = 0x00010000L;
  public const long WS_EX_TOPMOST = 0x00000008L;
  public const long WS_EX_TRANSPARENT = 0x00000020L;
  public const long WS_EX_TOOLWINDOW = 0x00000080L;
  public const long WS_EX_LAYERED = 0x00080000L;
  public const long WS_EX_NOACTIVATE = 0x08000000L;
  public const long WS_EX_APPWINDOW = 0x00040000L;
  public static readonly IntPtr HWND_TOPMOST = new(-1);
  public static readonly IntPtr HWND_NOTOPMOST = new(-2);
  public static readonly IntPtr HWND_TOP = IntPtr.Zero;
  public static readonly IntPtr HWND_MESSAGE = new(-3);
  public const uint SWP_NOSIZE = 0x0001;
  public const uint SWP_NOMOVE = 0x0002;
  public const uint SWP_NOZORDER = 0x0004;
  public const uint SWP_NOACTIVATE = 0x0010;
  public const uint SWP_FRAMECHANGED = 0x0020;
  public const uint SWP_SHOWWINDOW = 0x0040;
  public const uint SWP_HIDEWINDOW = 0x0080;
  public const uint SWP_NOOWNERZORDER = 0x0200;
  public const int SW_HIDE = 0;
  public const int SW_SHOWNORMAL = 1;
  public const int SW_SHOWMINIMIZED = 2;
  public const int SW_SHOWMAXIMIZED = 3;
  public const int SW_SHOWNOACTIVATE = 4;
  public const int SW_SHOW = 5;
  public const int SW_MINIMIZE = 6;
  public const int SW_SHOWNA = 8;
  public const int SW_RESTORE = 9;
  public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
  public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
  public const int DWMWA_BORDER_COLOR = 34;
  public const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
  public const uint DWMWA_COLOR_NONE = 0xFFFFFFFE;
  public const uint MOD_ALT = 0x1;
  public const uint MOD_CONTROL = 0x2;
  public const uint MOD_SHIFT = 0x4;
  public const uint MOD_WIN = 0x8;
  public const uint MOD_NOREPEAT = 0x4000;
  public const int VK_SHIFT = 0x10;
  public const int VK_CONTROL = 0x11;
  public const int VK_MENU = 0x12;
  public const int VK_LWIN = 0x5B;
  public const int VK_RWIN = 0x5C;
  public const uint MONITOR_DEFAULTTONULL = 0;
  public const uint MONITOR_DEFAULTTOPRIMARY = 1;
  public const uint MONITOR_DEFAULTTONEAREST = 2;
  public const uint ABM_GETSTATE = 0x4;
  public const uint ABM_GETTASKBARPOS = 0x5;
  public const uint ABS_AUTOHIDE = 0x1;
  public const int MDT_EFFECTIVE_DPI = 0;
  public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
  public const uint TH32CS_SNAPPROCESS = 0x2;
  public const int APPMODEL_ERROR_NO_APPLICATION = 15703;
  public const int ERROR_INSUFFICIENT_BUFFER = 122;
  public const uint GA_ROOT = 2;
  public const uint GA_ROOTOWNER = 3;
  public const uint GW_OWNER = 4;
  public const uint ASFW_ANY = 0xFFFFFFFF;
  public const uint SHGFI_ICON = 0x100;
  public const uint SHGFI_LARGEICON = 0x0;
  public const uint SHGFI_SMALLICON = 0x1;
  public const uint BI_RGB = 0;
  public const uint DIB_RGB_COLORS = 0;
  public const int PBT_APMSUSPEND = 0x4;
  public const int PBT_APMRESUMEAUTOMATIC = 0x12;
  public const int WTS_SESSION_LOCK = 0x7;
  public const int WTS_SESSION_UNLOCK = 0x8;
  public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
  public static partial bool Shell_NotifyIcon(uint dwMessage, NOTIFYICONDATAW* lpData);
  public static partial int Shell_NotifyIconGetRect(NOTIFYICONIDENTIFIER* identifier, RECT* iconLocation);
  public static partial int SHQueryUserNotificationState(out QueryUserNotificationState state);
  public static partial UIntPtr SHAppBarMessage(uint dwMessage, APPBARDATA* pData);
  public static partial IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, SHFILEINFOW* psfi, uint cbFileInfo, uint uFlags);
  public static partial uint ExtractIconEx(string lpszFile, int nIconIndex, IntPtr* phiconLarge, IntPtr* phiconSmall, uint nIcons);
  public static partial uint RegisterWindowMessage(string lpString);
  public static partial int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, void* pvAttribute, int cbAttribute);
  public static partial IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);
  public static partial IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
  public static partial bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
  public static partial bool ShowWindow(IntPtr hWnd, int nCmdShow);
  public static partial bool IsWindowVisible(IntPtr hWnd);
  public static partial bool IsIconic(IntPtr hWnd);
  public static partial bool IsWindow(IntPtr hWnd);
  public static partial bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
  public static partial bool GetCursorPos(out POINT lpPoint);
  public static partial IntPtr GetForegroundWindow();
  public static partial bool SetForegroundWindow(IntPtr hWnd);
  public static partial bool BringWindowToTop(IntPtr hWnd);
  public static partial bool AllowSetForegroundWindow(uint dwProcessId);
  public static partial uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
  public static partial bool AttachThreadInput(uint idAttach, uint idAttachTo, [MarshalAs(UnmanagedType.Bool)] bool fAttach);
  public static partial uint GetCurrentThreadId();
  public static partial IntPtr GetShellWindow();
  public static partial IntPtr GetDesktopWindow();
  public static partial IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);
  public static partial IntPtr GetWindow(IntPtr hWnd, uint uCmd);
  public static partial int GetClassName(IntPtr hWnd, char* lpClassName, int nMaxCount);
  public static partial int GetWindowText(IntPtr hWnd, char* lpString, int nMaxCount);
  public static partial bool EnumWindows(delegate* unmanaged<IntPtr, IntPtr, int> lpEnumFunc, IntPtr lParam);
  public static partial bool EnumChildWindows(IntPtr hWndParent, delegate* unmanaged<IntPtr, IntPtr, int> lpEnumFunc, IntPtr lParam);
  public static partial uint GetDpiForWindow(IntPtr hwnd);
  public static partial bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
  public static partial bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);
  public static partial ushort RegisterClassEx(WNDCLASSEXW* lpwcx);
  public static partial bool UnregisterClass(string lpClassName, IntPtr hInstance);
  public static partial IntPtr CreateWindowEx(uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
  public static partial bool DestroyWindow(IntPtr hWnd);
  public static partial IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
  public static partial int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);
  public static partial bool TranslateMessage(in MSG lpMsg);
  public static partial IntPtr DispatchMessage(in MSG lpMsg);
  public static partial void PostQuitMessage(int nExitCode);
  public static partial IntPtr GetModuleHandle(string? lpModuleName);
  public static partial bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
  public static partial bool UnregisterHotKey(IntPtr hWnd, int id);
  public static partial short GetAsyncKeyState(int vKey);
  public static bool IsKeyDown(int vk)
  public static partial IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);
  public static partial IntPtr MonitorFromPoint(POINT pt, uint dwFlags);
  public static partial bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
  public static partial int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);
  public static partial IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);
  public static partial bool CloseHandle(IntPtr hObject);
  public static partial bool QueryFullProcessImageName(IntPtr hProcess, uint dwFlags, char* lpExeName, ref uint lpdwSize);
  public static partial int GetApplicationUserModelId(IntPtr hProcess, ref uint applicationUserModelIdLength, char* applicationUserModelId);
  public static partial IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);
  public static partial bool Process32First(IntPtr hSnapshot, PROCESSENTRY32W* lppe);
  public static partial bool Process32Next(IntPtr hSnapshot, PROCESSENTRY32W* lppe);
  public static partial IntPtr CreateIconIndirect(ICONINFO* piconinfo);
  public static partial bool DestroyIcon(IntPtr hIcon);
  public static partial bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);
  public static partial IntPtr CreateBitmap(int nWidth, int nHeight, uint nPlanes, uint nBitCount, void* lpBits);
  public static partial IntPtr CreateDIBSection(IntPtr hdc, BITMAPINFOHEADER* pbmi, uint usage, void** ppvBits, IntPtr hSection, uint offset);
  public static partial bool DeleteObject(IntPtr ho);
  public static partial int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint cLines, void* lpvBits, BITMAPINFOHEADER* lpbmi, uint usage);
  public static partial IntPtr GetDC(IntPtr hWnd);
  public static partial int ReleaseDC(IntPtr hWnd, IntPtr hDC);
  public static partial bool WTSRegisterSessionNotification(IntPtr hWnd, uint dwFlags);
  public static partial bool WTSUnRegisterSessionNotification(IntPtr hWnd);
  public static void CopyToFixed(char* destination, int capacity, string? text)
  public static long GetExtendedStyle(IntPtr hwnd)
  public static void SetExtendedStyle(IntPtr hwnd, long add, long remove = 0)
  public static void SetStyle(IntPtr hwnd, long add, long remove = 0)
  public static void MakeHudWindow(IntPtr hwnd, bool clickThrough)
  public static void MakePopupWindow(IntPtr hwnd)
  public static void SetTopmost(IntPtr hwnd, bool topmost)
  public static void ShowNoActivate(IntPtr hwnd)
  public static bool SetCornerPreference(IntPtr hwnd, DwmWindowCornerPreference preference)
  public static bool SetImmersiveDarkMode(IntPtr hwnd, bool dark)
  public static bool SetBorderColor(IntPtr hwnd, uint colorRef)
  public static RECT? GetTrayIconRect(IntPtr hwnd, uint id)
  public static MONITORINFO? GetMonitorInfoForPoint(POINT pt)
  public static MONITORINFO? GetMonitorInfoForWindow(IntPtr hwnd)
  public static MONITORINFO? GetMonitorInfoFor(IntPtr hmonitor)
  public static double GetScaleForPoint(POINT pt)
  public static (RECT Bounds, TaskbarEdge Edge, bool AutoHide)? GetTaskbarInfo()
  public static bool IsFullscreenAppActive(IntPtr ignoreWindow = default)
  public static string GetWindowClassName(IntPtr hwnd)
  public static string GetWindowTitle(IntPtr hwnd)
  public static uint GetWindowProcessId(IntPtr hwnd)
  public static string? GetProcessImagePath(uint pid)
  public static string? GetProcessAumid(uint pid)
  public static Dictionary<uint, (uint ParentId, string ExeName)> GetProcessTable()
  public static IReadOnlyList<uint> GetProcessAncestry(uint pid, Dictionary<uint, (uint ParentId, string ExeName)>? table = null)
  public static bool RestoreAndActivate(IntPtr hwnd)
  public static IntPtr FindMainWindow(uint pid)
  public static bool ActivateProcessWindow(IEnumerable<uint> processIds)
  public static bool ActivateProcessWindow(uint pid)
  public uint Pid;
  public IntPtr Best;
  public IntPtr Fallback;
  public static uint ResolveHostedProcessId(IntPtr hwnd)
  public uint FramePid;
  public uint HostedPid;
  public static IntPtr CreateIconFromBgra(int width, int height, ReadOnlySpan<byte> bgra)
  public static IntPtr GetFileIcon(string path, bool large)
  public static (int Width, int Height, byte[] Bgra)? GetIconPixels(IntPtr hIcon)
  public static string? GetRunKeyValue(string valueName)
  public static bool SetRunKeyValue(string valueName, string? command)
  public static string Quote(string path)
```

