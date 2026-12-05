<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh. -->
# Tray Popup API (Shell agent + popup component authors)

Owner: UI-Popup agent. Spec: `docs/MASTER_PROMPT.md` §6 "Main Tray Popup". Everything here lives in
`src/FineTune.App/{DesignSystem,Components,ViewModels,Views/TrayPopupWindow*}`. Design system + primitive controls:
`docs/UI_COMPONENTS_API.md`. Core models / coordinator: `docs/CORE_API.md`.

Sections 1–4 are for the **Shell** (how to construct / show / toggle the popup). Section 5 is the **view-model API**
the popup components (`DeviceRow`, `AppRow`, `InactiveAppRow`, `EQPanel`, `AutoEQSearchPanel`, `DevicePicker`,
`DeviceDetailPanel`, `DeviceIconPicker`, `PairedDeviceRow`) and `TrayPopupWindow` bind to.

## 1. App.xaml resources (required)

The popup's brushes, styles and tokens are in `DesignSystem/ThemeResources.xaml` (Light/Dark `ThemeDictionaries`).
Merge it **after** `XamlControlsResources` in `App.xaml`:

```xml
<Application.Resources>
  <ResourceDictionary>
    <ResourceDictionary.MergedDictionaries>
      <XamlControlsResources xmlns="using:Microsoft.UI.Xaml.Controls" />
      <ResourceDictionary Source="ms-appx:///DesignSystem/ThemeResources.xaml" />
    </ResourceDictionary.MergedDictionaries>
  </ResourceDictionary>
</Application.Resources>
```

Call `FineTune.DesignSystem.AccentColorService.Start(Application.Current.Resources, dispatcherQueue)` once in
`App.OnLaunched` (keeps `FineTuneAccentColor` / `FineTuneAccentBrush` in sync with the Windows accent colour via
`UISettings.ColorValuesChanged`). HUD / Settings windows may use the same resources (`FineTune*` keys).

## 2. Construction (UI thread, after `coord.Start()`)

```csharp
using FineTune.ViewModels;
using FineTune.Views;

var popupVm = new TrayPopupViewModel(coord, autoEq, bluetooth, SystemClock.Instance, dispatcher);
var popup   = new TrayPopupWindow(popupVm, icons);         // icons: AppIconService; window stays hidden

popupVm.SettingsRequested       += (_, _) => ShowSettingsWindow();          // gear button
popupVm.QuitRequested           += (_, _) => QuitApplication();             // Quit button / Ctrl+Q
popupVm.InstallFullDspRequested += (_, _) => ShowSettingsWindow("audio");   // Tier B callout action
// Donate (https://ko-fi.com/ronitsingh10) and "bring app to front" are handled inside TrayPopupWindow
// (it subscribes to popupVm.OpenUriRequested / popupVm.ActivateAppRequested).
```

`TrayPopupViewModel(AudioEngineCoordinator coordinator, AutoEQProfileManager autoEq, IBluetoothDeviceMonitor bluetooth,
IClock clock, IDispatcher dispatcher)`. The view model is WinUI-free (no P/Invoke, no Microsoft.UI types); it reads
popup size and appearance from `coordinator.Settings.AppSettings` and follows `SettingsManager.Changed` /
`DataReplaced` automatically. Dispose it on shutdown (`popupVm.Dispose()` unsubscribes from the coordinator).

## 3. Showing / toggling

```csharp
tray.Invoked += (_, e) => popup.Toggle(e.IconBounds, e.Anchor);            // left click / NIN_SELECT / NIN_KEYSELECT
coord.TogglePopupRequested += (_, _) =>                                   // global "togglePopup" shortcut
    popup.Toggle(tray.GetIconBounds(), CursorPosition());
single.ActivationReceived += (_, a) => dispatcher.Post(() =>
    { if (a.ShowPopup) popup.ShowAt(tray.GetIconBounds(), CursorPosition()); });
toasts.ActivationRequested += (_, _) => dispatcher.Post(() => popup.ShowAt(tray.GetIconBounds(), CursorPosition()));
```

| Member (`TrayPopupWindow`) | Meaning |
|---|---|
| `void ShowAt(RECT? iconBounds, POINT anchor)` | Positions next to the tray icon (taskbar edge from `SHAppBarMessage(ABM_GETTASKBARPOS)`, monitor work area, per-monitor DPI), shows, activates and focuses. `iconBounds == null` → anchors at `anchor` (physical px). Also works over fullscreen apps (topmost). |
| `void Toggle(RECT? iconBounds, POINT anchor)` | Hides when open; shows otherwise. A click on the tray icon that arrives ≤ 300 ms (`DesignTokens.ReopenDebounce`) after the popup was light-dismissed (because that same click deactivated it) is treated as "close" and does not reopen. |
| `void HidePopup()` | Hides (also used by Esc, row activation of a device, Quit). |
| `bool IsOpen` | True while visible. **HUD must not be shown while `popup.IsOpen`** (spec §5). |
| `IntPtr Hwnd` | Popup HWND (pass to `Win32.IsFullscreenAppActive(ignoreWindow)`). |
| `event EventHandler Opened / Closed` | Visibility changes (VU polling starts/stops internally; the shell may flash the tray icon etc.). |

Light dismiss: the popup hides when it is deactivated (click outside, Alt+Tab, Win key), except while
`popupVm.IsExternalDialogOpen` (AutoEQ "Import ParametricEQ.txt…" file dialog); after the dialog closes the window
re-shows and re-anchors itself (`popupVm.ExternalDialogClosed`).

## 4. Behaviour owned by the popup

* 30 fps VU polling only while visible: the window runs a `DispatcherQueueTimer` (`DesignTokens.VUPollInterval`,
  33 ms) and calls `popupVm.UpdateMeters()` (which calls `coord.UpdatePeaks()` and feeds every row's
  `VUMeterBallistics`). `popupVm.OnOpened()` / `popupVm.OnClosed()` are called by the window on show / hide.
* Full keyboard navigation (`PopupKeyboardNavModel`): ↑/↓, ←/→ (+Shift), 0–9/Backspace/Enter, M, Enter/Space, Tab,
  layered Esc, Ctrl+Q. The popup closes itself on Esc at the last layer and after a device row is activated.
* Theme: `AppSettings.Appearance` (System/Light/Dark) → root `RequestedTheme`; size: `AppSettings.PopupSize`
  (Compact 470/12/560, Comfortable 510/16/660, Spacious 560/20/760 DIPs) — content height grows up to the max height.
* Donate opens `https://ko-fi.com/ronitsingh10` with `Launcher.LaunchUriAsync`.

## 5. View-model API (namespace `FineTune.ViewModels`, `src/FineTune.App/ViewModels`)

All view models derive from CommunityToolkit `ObservableObject`, raise `PropertyChanged` on the UI thread and never
P/Invoke. `[RelayCommand]` commands are `IRelayCommand` / `IAsyncRelayCommand` properties named `…Command`.
Glyph properties are Segoe Fluent Icons strings from `FineTune.DesignSystem.Glyphs`. Bind with `x:Bind … Mode=OneWay`
unless "TwoWay" is noted. Every component is a `UserControl` in `FineTune.Components` with a `ViewModel` dependency
property of the type given in the table below.

| Component | `ViewModel` type |
|---|---|
| `DeviceRow` | `DeviceRowViewModel` |
| `AppRow`, `InactiveAppRow` | `AppRowViewModel` |
| `EQPanel` | `EQPanelViewModel` (`AppRowViewModel.EQ`) |
| `DevicePicker` | `DevicePickerViewModel` (`AppRowViewModel.DevicePicker`) |
| `AutoEQSearchPanel` | `AutoEQPickerViewModel` (`DeviceRowViewModel.AutoEQPicker`) |
| `DeviceDetailPanel` | `DeviceInspectorViewModel` (`DeviceRowViewModel.Inspector`) |
| `DeviceIconPicker` | `DeviceRowViewModel` (uses `Glyph`, `IconOverride`, `SetIconOverride`) |
| `PairedDeviceRow` | `PairedDeviceRowViewModel` |
| `TrayPopupWindow` | `TrayPopupViewModel` (constructor argument, property `ViewModel`) |

### 5.1 `TrayPopupViewModel : ObservableObject, IPopupNavHost, IDisposable`

| Member | Notes |
|---|---|
| `AudioEngineCoordinator Coordinator`, `AutoEQProfileManager AutoEQ`, `IBluetoothDeviceMonitor Bluetooth`, `IClock Clock`, `IDispatcher Dispatcher` | Services passed to the constructor. |
| `PopupKeyboardNavModel Nav` | Keyboard model (5.8). |
| `int SelectedTabIndex` (TwoWay) | 0 = Output, 1 = Input (header `SegmentedPill`). Changing it rebuilds `DeviceRows` and clears keyboard focus. |
| `bool IsOutputTab`, `bool IsInputTab`, `DataFlow CurrentFlow` | |
| `string DevicesSectionTitle` | "OUTPUT" / "INPUT". `string AppsSectionTitle` = "APPS". |
| `bool IsEditMode` (TwoWay) | Edit Mode. Leaving it collapses every Device Inspector. |
| `string EditModeGlyph`, `string EditModeToolTip` | `pencil` ↔ `checkmark`; "Edit" / "Done". |
| `string HeaderTitle` | "<Output name> · <Input name>" (either may be missing), or `DesignTokens.EditModeHint` ("Drag or type a number to set priority") in Edit Mode. `string? DefaultOutputName`, `string? DefaultInputName`. |
| `ObservableCollection<DeviceRowViewModel> DeviceRows` | Current tab. Normal Mode: priority-sorted non-hidden devices + default (`coord.GetVisibleDevices`). Edit Mode: every device of the flow (hidden ones dimmed via `DeviceRowViewModel.RowOpacity`). Rows are reused per device uid (stable instances). |
| `bool HasDevices`, `string NoDevicesText` | Empty state ("No output devices" / "No input devices"). |
| `ObservableCollection<AppRowViewModel> AppRows` | Normal Mode: active apps + pinned inactive apps (not ignored), coordinator order. Edit Mode: all apps incl. ignored (2-column grid). |
| `bool HasApps`, `string NoAppsText` | "No apps are playing audio". |
| `ObservableCollection<PairedDeviceRowViewModel> PairedDevices` | Paired, disconnected Bluetooth audio devices. |
| `bool ShowPairedSection` | Edit Mode && Output tab && (paired devices present or Bluetooth off). `string PairedSectionTitle` = "PAIRED". |
| `bool IsBluetoothAvailable`, `bool ShowBluetoothOffHint`, `string BluetoothOffHint` | "Turn on Bluetooth to connect devices". |
| `bool IsFullDspAvailable`, `bool IsDriverless` | Engine tier (Tier B = driverless). |
| `string TierBCalloutText`, `string TierBCalloutDetail` | "Enable Full DSP Engine (Install Virtual Audio Sink)" + detail (from `DesignTokens`). |
| `PopupSize PopupSize`, `PopupSizeMetrics Metrics`, `double PopupWidth`, `double ContentPadding`, `double MaxPopupHeight` | From `AppSettings.PopupSize`. |
| `AppearanceMode Appearance` | From `AppSettings.Appearance` (window maps to `ElementTheme`). |
| `bool IsOpen` | Set by `OnOpened()` / `OnClosed()`. |
| `bool IsExternalDialogOpen`; `void BeginExternalDialog()`; `void EndExternalDialog()` | Suppresses light dismiss around the OS file dialog (calls are counted). `event EventHandler? ExternalDialogClosed` fires when the count returns to 0. |
| `IRelayCommand ToggleEditModeCommand`, `OpenSettingsCommand`, `QuitCommand`, `DonateCommand`, `InstallFullDspCommand`, `ClosePopupCommand`, `SelectOutputTabCommand`, `SelectInputTabCommand` | Header / footer / callout buttons. |
| `event EventHandler? SettingsRequested`, `QuitRequested`, `InstallFullDspRequested`, `CloseRequested` | `CloseRequested`: the window must hide (Esc last layer, device activation via keyboard). |
| `event EventHandler<Uri>? OpenUriRequested` | Donate → `https://ko-fi.com/ronitsingh10` (window: `Launcher.LaunchUriAsync`). `Uri DonateUri`. |
| `event EventHandler<AudioApp>? ActivateAppRequested` | App icon click → window calls `Win32.ActivateProcessWindow(app.ProcessIds)` (fallback `PrimaryProcessId`). |
| `event EventHandler<INavigableRow>? ScrollIntoViewRequested` | Forwarded from `Nav`: scroll the row's container to the centre of the viewport. |
| `bool HandleKey(PopupNavKey key, bool shift, bool control)` | Window-level `KeyDown` → returns handled. Do **not** route keys while a `TextBox` / inline editor has focus (they handle their own Enter/Esc). |
| `void OnOpened()` | Rebuilds rows, refreshes Bluetooth (`RefreshAsync`), resets meters. |
| `void OnClosed()` | Clears keyboard focus + digit buffer, exits Edit Mode, collapses inspectors / EQ panels, resets meters. |
| `void UpdateMeters()` | 30 fps while open: `coord.UpdatePeaks()` + `VUMeterBallistics.Update` for every visible row. |
| `void CommitDeviceOrder()` | Edit Mode drag-reorder finished (`ListView.CanReorderItems` moved items inside `DeviceRows`): persists the new order with `coord.SetDevicePriorityOrder`. |
| `void MoveDeviceRow(DeviceRowViewModel row, int newIndex)` | Programmatic reorder (0-based within `DeviceRows`) + persist. |
| `IReadOnlyList<INavigableRow> NavigableRows` | Visible devices then visible apps (IPopupNavHost). |
| `void Dispose()` | Unsubscribes and detaches all rows. |

### 5.2 `DeviceRowViewModel : ObservableObject, INavigableRow`

Display: `AudioDevice Device`, `TrayPopupViewModel Owner`, `VUMeterBallistics Meter`, `string Uid`, `string Name`,
`bool IsOutput`, `bool IsInput`, `bool IsDefault`, `string Glyph` (icon override wins), `string? IconOverride`,
`string? Subtitle` / `bool HasSubtitle` (AutoEQ "Profile" / "Profile (off)", output only), `bool ShowAutoEQButton`
(output && `SupportsAutoEQ`), `bool IsAutoEQActive`, `double Volume` (TwoWay, 0..1; local while dragging),
`int VolumePercent`, `string PercentText` ("75%" or digit buffer "7%"), `bool IsMuted`, `bool IsHidden`,
`bool CanToggleHidden` (false for default), `string HiddenGlyph`, `string HiddenToolTip`, `int PriorityNumber`
(1-based), `int PriorityMaximum`, `bool IsEditMode`, `bool IsNormalMode`, `double RowOpacity` (hidden devices dimmed in
Edit Mode), `bool IsInspectorExpanded` (TwoWay; only one inspector open at a time), `string InspectorToggleGlyph`
(`info.circle` ↔ `xmark`), `DeviceInspectorViewModel Inspector`, `AutoEQPickerViewModel AutoEQPicker` (lazy, output
only), `bool IsKeyboardFocused`, `string? DigitBuffer`.

Commands / methods: `SetDefaultCommand` (row click: set system default; input = also lock), `ToggleMuteCommand`,
`ToggleHiddenCommand`, `ToggleInspectorCommand`, `void SetPriorityNumber(int number)` (EditablePriority commit),
`void SetIconOverride(string? key)` (DeviceIconPicker; null = automatic), `void SetVolumePercent(int percent)`
(EditablePercentage commit), `void StepVolume(int direction, bool largeStep)` (wheel), `void BeginVolumeDrag()`,
`void EndVolumeDrag()` (slider `DragStarted` / `DragCompleted`).

### 5.3 `DeviceInspectorViewModel` (DeviceDetailPanel)

`AudioDevice Device`, `string TransportDisplayName`, `string FormatDescription`, `string Uid`,
`bool ExclusiveInUse` + `string ExclusiveWarning` (Hog / Exclusive Mode banner), `string VolumeTierBadge`
("Auto: Hardware" / "Auto: DDC" / "Auto: Software" …), `ObservableCollection<SampleRateOption> SampleRates`
(`record SampleRateOption(uint Rate, string Label)`), `bool HasSampleRates`, `SampleRateOption? SelectedSampleRate`
(TwoWay; reverts and sets `ErrorMessage` when refused), `bool UseSoftwareVolume` (TwoWay, "Use FineTune's software
volume"), `string? ErrorMessage`, `bool HasError`, `bool ShowCopied`, `void NotifyCopied()` (call after the view put
`Uid` on the clipboard with `DataPackage`; shows "Copied" for 1.5 s), `void Refresh()`.

### 5.4 `AppRowViewModel : ObservableObject, INavigableRow` (AppRow / InactiveAppRow / Edit grid)

Display: `AudioApp App` (for `AppIconService.GetIconAsync(App)`), `TrayPopupViewModel Owner`, `VUMeterBallistics Meter`,
`string AppId`, `string DisplayName`, `bool IsActive`, `bool IsInactive`, `string? StatusText` ("Not running" for
pinned inactive apps), `bool IsPinned`, `bool IsIgnored`, `double RowOpacity` (`DesignTokens.InactiveOpacity` for
inactive / ignored), `double Volume` (TwoWay), `int VolumePercent`, `string PercentText`, `bool IsMuted`,
`BoostLevel Boost` (TwoWay), `string BoostLabel`, `bool IsBoostAvailable` (Full DSP only; BoostChevrons dims
otherwise), `string? RoutingSubtitle` / `bool HasRoutingSubtitle` (shown when not following default),
`bool IsEQExpanded` (TwoWay; one EQ panel open at a time), `string EQToggleGlyph` (`sliders` ↔ `xmark`),
`string EQToolTip`, `EQPanelViewModel EQ` (lazy), `DevicePickerViewModel DevicePicker` (lazy), `string PinGlyph`
(`pin.fill` / `pin`), `string PinToolTip`, `string IgnoreGlyph` (`eye` / `eye.slash`), `string IgnoreToolTip`,
`bool CanBringToFront`, `bool IsEditMode`, `bool IsNormalMode`, `bool IsKeyboardFocused`, `string? DigitBuffer`.

Commands / methods: `ToggleMuteCommand`, `CycleBoostCommand` (1x→2x→3x→4x→1x; bind to `BoostChevrons.Command`),
`ToggleEQCommand`, `TogglePinnedCommand`, `ToggleIgnoredCommand`, `BringToFrontCommand` (app icon click),
`void SetVolumePercent(int)`, `void StepVolume(int direction, bool largeStep)`, `void BeginVolumeDrag()`,
`void EndVolumeDrag()`.

### 5.5 `EQPanelViewModel` (EQPanel)

| Member | Notes |
|---|---|
| `bool IsEnabled` (TwoWay) | EQ switch (`SetAppEQEnabled`). |
| `IReadOnlyList<EQBandViewModel> Bands` | 10 bands. `EQBandViewModel`: `int Index`, `string Label` ("32" … "16k"), `double Frequency`, `double GainDb` (TwoWay, −12…+12; slider `Minimum`/`Maximum` = `EQBandViewModel.MinGainDb`/`MaxGainDb`, `ResetValue` 0, `FillOrigin` 0, `ShowCenterTick`), `string GainText` ("+3.5 dB"), `ResetCommand` (0 dB). |
| `IReadOnlyList<EQPresetGroup> PresetGroups` | 5 built-in categories then "User Presets". `EQPresetGroup`: `string Header`, `bool IsUserGroup`, `ObservableCollection<EQPresetItem> Items`. |
| `ObservableCollection<EQPresetItem> UserPresets` | Same instance as the user group's `Items`. `bool HasUserPresets`. |
| `EQPresetItem` | `EQPresetItemKind Kind` (`BuiltIn` / `User`), `EQPreset? Preset`, `UserEQPreset? UserPreset`, `string Id`, `string DisplayName`, `bool IsSelected`, `bool IsUser`. |
| `string CurrentPresetName` | Matching built-in / user preset name, else "Custom". |
| `bool CanSaveUserPreset` | Current curve matches no preset (inline Save `+`). |
| `ApplyPresetCommand(EQPresetItem)` | Applies a built-in or user preset. |
| Inline naming | `bool IsNamingPreset`, `string PresetNameDraft` (TwoWay), `EQPresetItem? NamingTarget` (null = new preset), `string NamingTitle` ("Save Preset" / "Rename Preset"), `BeginSavePresetCommand`, `BeginRenamePresetCommand(EQPresetItem)`, `CommitPresetNameCommand`, `CancelPresetNameCommand`, `bool CanCommitPresetName`. |
| `DeletePresetCommand(EQPresetItem)` | Deletes a user preset. |
| Direct methods | `EQPresetItem? SaveUserPreset(string name)`, `bool RenameUserPreset(EQPresetItem item, string name)`, `bool DeleteUserPreset(EQPresetItem item)`, `void ApplyPreset(EQPresetItem item)`, `void ResetBands()`. |
| `ResetBandsCommand` | Flat curve. |
| `bool ShowTierBCallout`, `string TierBCalloutText`, `InstallFullDspCommand` | Driverless tier. |

### 5.6 `DevicePickerViewModel` (DevicePicker popover)

| Member | Notes |
|---|---|
| `int SelectedModeIndex` (TwoWay) | 0 = Single, 1 = Multi (`SegmentedPill`). `bool IsSingleMode`, `bool IsMultiMode`. |
| `ObservableCollection<DeviceChoiceViewModel> SingleOptions` | First item = "System Audio (Follows Windows default)" (`Uid == null`, `IsFollowDefault`), then output devices. |
| `ObservableCollection<DeviceChoiceViewModel> MultiOptions` | Output devices with check boxes. |
| `DeviceChoiceViewModel` | `string? Uid`, `string Name`, `string? Subtitle` (current default name for the follow-default entry, "Default" for the default device), `string Glyph`, `bool IsFollowDefault`, `bool IsDefault`, `bool IsSelected` (single), `bool IsChecked` (TwoWay, multi), `bool IsEnabled` (false when 8 devices are already selected), `SelectCommand`. |
| `SelectCommand(DeviceChoiceViewModel)` | Single-mode selection. |
| `int MultiCount`, `string CountBadgeText`, `bool ShowCountBadge` | Multi count badge. |
| `string ButtonGlyph`, `string ButtonToolTip` | Picker button (routed device glyph / speaker / multi). |
| `bool ShowTierBCallout`, `string TierBCalloutText`, `InstallFullDspCommand` | Multi mode while driverless. |
| `void Refresh()` | Re-reads devices (call when the popover opens). |

### 5.7 `AutoEQPickerViewModel` (AutoEQSearchPanel)

| Member | Notes |
|---|---|
| `string SearchText` (TwoWay) | Live fuzzy search (`autoEq.Search`, 50 results). `string SearchPlaceholder`. |
| `ObservableCollection<AutoEQEntryViewModel> Results`, `ObservableCollection<AutoEQEntryViewModel> Favorites` | `AutoEQEntryViewModel`: `AutoEQCatalogEntry Entry`, `string Id`, `string Name`, `string MeasuredBy`, `bool IsFavorite`, `string FavoriteGlyph`, `bool IsSelected`, `SelectCommand`, `ToggleFavoriteCommand`. |
| `bool ShowFavorites`, `bool ShowResults`, `bool ShowNoResults`, `string NoResultsText`, `string FavoritesTitle` ("Favorites") | |
| `bool IsNoCorrectionSelected`, `SelectNoCorrectionCommand` | "No correction". |
| `bool IsCorrectionEnabled` (TwoWay), `bool CanToggleCorrection` | "Correction". |
| `bool IsPreampEnabled` (TwoWay) | "Preamp" (global). |
| `string? CurrentProfileName`, `bool HasProfile` | |
| `bool IsCatalogLoaded`, `string? StatusText` | "Loading catalog…" until loaded. |
| `bool IsBusy`, `string? ErrorMessage`, `bool HasError` | |
| `string ImportButtonText` ("Import ParametricEQ.txt..."), `IReadOnlyList<string> ImportFileTypes` (".txt") | File picker (view: `FileOpenPicker` + `WinRT.Interop.InitializeWithWindow`). |
| `void BeginImportDialog()` / `void EndImportDialog()` | Wrap the picker call (forwards to `TrayPopupViewModel.Begin/EndExternalDialog`). |
| `Task<bool> ImportFileAsync(string path)` | Imports, selects and enables the profile; on failure sets `ErrorMessage`. |
| `bool ShowTierBCallout`, `string TierBCalloutText`, `InstallFullDspCommand` | AutoEQ needs Full DSP. |

### 5.8 `PairedDeviceRowViewModel` (PairedDeviceRow)

`PairedBluetoothDevice Device`, `string Name`, `string Glyph`, `bool IsConnecting`, `string? ErrorMessage`,
`bool HasError`, `bool CanConnect`, `string ConnectText` ("Connect"), `IAsyncRelayCommand ConnectCommand` (12 s timeout
handled by `IBluetoothDeviceMonitor.ConnectAsync`).

### 5.9 `PopupKeyboardNavModel`

`bool HandleKey(PopupNavKey key, bool shift = false, bool control = false)`, `bool HandleEscape()`,
`void Focus(INavigableRow row)` (mouse click on a row also moves keyboard focus), `void ClearFocus()`, `void Resync()`,
`string? FocusedKey`, `INavigableRow? FocusedRow`, `string Digits`, `bool IsEnteringDigits`,
`event EventHandler<INavigableRow>? ScrollIntoViewRequested`. Key map for the window: `VirtualKey.Up/Down/Left/Right`,
`Number0..9` and `NumberPad0..9` → `Digit0..9`, `Back` → `Backspace`, `Enter`, `Space`, `Escape`, `Tab`, `M`, `Q`
(only with Ctrl). Layered Esc: digit entry → Device Inspector → Edit Mode → App EQ → close popup.

## 6. Design tokens for other windows

`FineTune.DesignSystem.DesignTokens` (C#) mirrors spec §6 tokens (radii, overlay/hover colours, VU thresholds and
colours, popup metrics, Donate URL). `FineTune.DesignSystem.Glyphs` has the Segoe Fluent Icons code points
(speaker levels 0 / 1..33 / 34..66 / 67..100 / muted, device glyphs). `AcrylicWindowHelper` can also be used by HUD
windows: `AcrylicWindowHelper.ApplyBorderlessToolWindow(window, topmost: true)`, `ApplyAcrylic(window)`,
`ApplyRoundedCorners(hwnd, radiusDip)`.

## 7. Row / window hosting contract (ui-window: `DeviceRow`, `AppRow`, `InactiveAppRow`, `TrayPopupWindow`)

* `TrayPopupWindow` sets `FineTune.Components.RowSupport.Icons = icons` (the `AppIconService` passed to its
  constructor); app rows load icons through it. `TrayPopupWindow.Closed` is declared `new` (hides `Window.Closed`)
  and means "popup hidden"; the shell can still `Close()` the window at shutdown (call `HidePopup()` first: a system
  close of the *visible* popup, e.g. Alt+F4, is cancelled and turned into a hide).
* Window item templates: devices → `<c:DeviceRow ViewModel="{x:Bind}" ReorderDrag="…"/>`; Normal Mode apps →
  `AppRow` when `IsActive`, `InactiveAppRow` when `IsInactive` (`x:Load`); Edit Mode apps → `AppRow` in a
  `TwoColumnPanel` (AppRow switches to its pin / ignore grid cell when `IsEditMode`); paired devices →
  `<c:PairedDeviceRow ViewModel="{x:Bind}"/>`.
* Self-contained pickers (button + flyout inside the component): `DevicePicker` (in `AppRow` / `InactiveAppRow`,
  bound eagerly to `AppRowViewModel.DevicePicker`) and `DeviceIconPicker` (Edit Mode device rows,
  `ViewModel` = the `DeviceRowViewModel`). Content panels hosted by the rows: `EQPanel` (inline under the app row,
  `x:Load` on `IsEQExpanded`), `DeviceDetailPanel` (inline under the device row, `x:Load` on `IsInspectorExpanded`),
  `AutoEQSearchPanel` (created lazily in the device row's wand flyout with `HostFlyout` = that flyout and
  `FlyoutAnchor` = the wand button; the flyout is windowed, `ShouldConstrainToRootBounds=False`).
* Row click: device row (Normal Mode) → `SetDefaultCommand`; any other row click → `Owner.Nav.Focus(row)`. Taps on
  inner controls (anything deriving from `Control` except `DeviceBadge` / `VUMeter`) are ignored by the row.
* Edit Mode reorder: drag handle on `DeviceRow` raises `ReorderDrag` (`ReorderDragEventArgs`: `Row`, `Phase`
  Started/Moved/Completed/Canceled, `Position` relative to the window content); the window animates the gap and calls
  `TrayPopupViewModel.MoveDeviceRow(row, targetIndex)` on drop.
* Boost in the driverless tier: the chevrons still cycle (stored for later) and a flyout shows
  `DesignTokens.RequiresFullDspToolTip`, `TierBCalloutDetail` and the `TierBCalloutText` button
  (`TrayPopupViewModel.InstallFullDspCommand`); built by `RowSupport.CreateTierBCalloutFlyout(owner)`.
* Keyboard: `RootGrid.PreviewKeyDown` maps keys (see 5.9) and calls `ViewModel.HandleKey`, except while a
  `TextBox` / `PasswordBox` / `RichEditBox` has focus, while Alt is down, for Ctrl+Tab, and for Enter/Space on a
  keyboard-focused `ButtonBase` / `ToggleSwitch` / `ComboBox`. Keyboard-driven focus moves centre the row; mouse-driven
  focus moves only scroll the row fully into view. Hiding the popup closes every open flyout of its XamlRoot.
