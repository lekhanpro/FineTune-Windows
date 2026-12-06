<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh. -->
# Tray Popup API (Shell agent + popup component / feature authors)

Owner: popup-frame agent. Specs: `docs/superpowers/specs/2026-12-06-material-expressive-jam-room-design.md` (Material 3
Expressive redesign + Jam Room; wins where different), `docs/MASTER_PROMPT.md` §6 "Main Tray Popup", parity audit
`docs/parity/popup.md`. Files: `src/FineTune.App/{DesignSystem/**,ViewModels/TrayPopupViewModel*,ViewModels/PopupKeyboardNavModel*,Views/TrayPopupWindow*}`.
M3 design system: `docs/MATERIAL_API.md`. Core models / coordinator: `docs/CORE_API.md`, `docs/CORE_API_V2.md`.

Sections 1–4 are for the **Shell** (construct / show / toggle). Section 5 lists the **slots and hooks** feature agents plug
into (Jam tab, header chips, overflow menu, app-row feature hooks §5.5). Section 6 is the view-model API, section 7 the keyboard model, section 8 the
legacy design-system aliases, section 9 the row hosting contract.

## 1. App.xaml resources (required)

```xml
<ResourceDictionary.MergedDictionaries>
  <XamlControlsResources xmlns="using:Microsoft.UI.Xaml.Controls" />
  <ResourceDictionary Source="ms-appx:///DesignSystem/ThemeResources.xaml" />   <!-- legacy FineTune* aliases -->
  <ResourceDictionary Source="ms-appx:///Material/MaterialResources.xaml" />    <!-- M3* roles, shapes, type -->
</ResourceDictionary.MergedDictionaries>
```

`App.OnLaunched` (UI thread, before any window): `AccentColorService.Start(Resources, queue)` then
`ThemeService.Current.Start(Resources, queue)` (either order works; the aliases are bound on `ThemeService.ThemeChanged`
with reason `Started`). The popup attaches its own root to `ThemeService` (`ThemeService.Current.Attach(RootGrid)`).

## 2. Construction (UI thread, after `coord.Start()`)

```csharp
_popupViewModel = _resolver.Create<TrayPopupViewModel>();   // (coordinator, autoEq, bluetooth, clock, dispatcher)
_popup          = _resolver.Create<TrayPopupWindow>();      // (viewModel, AppIconService icons); stays hidden
_popupViewModel.SettingsRequested       += (_, _) => ShowSettings();
_popupViewModel.QuitRequested           += (_, _) => Quit();
_popupViewModel.InstallFullDspRequested += (_, _) => ShowSettings("audio");
_popupViewModel.JamRoomRequested        += (_, _) => ShowJamRoom();   // NEW: overflow "Open Jam Room window", Jam-tab pop-out
```

`TrayPopupViewModel(AudioEngineCoordinator, AutoEQProfileManager, IBluetoothDeviceMonitor, IClock, IDispatcher)` is
WinUI-free. Dispose it on shutdown. Donate and "bring app to front" are handled by the window.

## 3. Showing / toggling

| Member (`TrayPopupWindow`) | Meaning |
|---|---|
| `void ShowAt(RECT? iconBounds, POINT anchor)` | Positions next to the tray icon (taskbar edge, work area, per-monitor DPI), shows topmost, activates, focuses the keyboard anchor. |
| `void Toggle(RECT? iconBounds, POINT anchor)` | Hide when open, else show. A tray click ≤ 300 ms (`DesignTokens.ReopenDebounce`) after a light dismiss counts as "close". |
| `void HidePopup()` | Hides (Esc at the last layer, device activation, Settings, Quit). Closes every open flyout / menu of the popup. |
| `bool IsOpen`, `IntPtr Hwnd`, `event Opened`, `new event Closed` | Visibility. **HUD must not show while `IsOpen`.** `Closed` = popup hidden (hides `Window.Closed`). |
| `void ShowForCapture(ElementTheme theme)`, `FrameworkElement CaptureRoot` | `ICaptureTarget` (screenshot mode): lays the popup out off-screen (x = −32000), never activated, sized to content. |

Light dismiss: hides on deactivation except while `ViewModel.IsExternalDialogOpen` or while the foreground window is
owned by the popup (windowed flyouts, menus, dialogs).

## 4. Frame, surface and behaviour owned by the popup

* **Surface** (spec "Surfaces"): solid `M3SurfaceContainer`, 28 dp corners (`M3ShapePopup`) — the HWND is clipped with a
  rounded window region recomputed on every resize / DPI change (DWM rounding off), plus a 1 dp `M3OutlineVariant`
  hairline. `AppSettings.TranslucentBackground` ("Translucent background", off by default): Mica (fallback desktop
  acrylic) behind the surface at `DesignTokens.TranslucentSurfaceOpacity` (0.78). No Fluent/acrylic styling otherwise.
* **Header** (row 1): connected M3 segmented group (icon-only, 40 dp) **Output** (`volume_up`, label "Output Devices") ·
  **Input** (`mic`, "Input Devices") · **Jam** (`piano`, "Jam Room") — spring pill on the selected segment; then
  `M3IconButton` toggle **Edit** (`edit` ↔ `check`, "Reorder devices" ↔ "Done reordering"; device tabs only),
  **Settings** (`settings`, "Settings"), **More** (`more_vert`, "More options", opens the overflow menu §5.3).
* **Status line** (row 2, normal mode, device tabs): `volume_up` + output name · `mic` + input name, each name
  middle-ellipsized (`MiddleEllipsis.Text`), fallbacks "No Output" / "No Input", tooltip = full names. Edit mode: the hint
  "Drag or type a number to set priority". Jam tab: hidden.
* **Header chips** (row 3, `HeaderChipsHost`, §5.2): centred, horizontally scrollable when they overflow; the row is collapsed while every chip is collapsed.
* **Body**: device tab → devices (no section title, parity) · divider · [paired (edit, output)] · apps header "APPS" +
  "*N* ignored" (normal mode, N > 0) · apps / empty state (`volume_off` + "No apps playing audio" + "*N* ignored · edit to
  manage") · edit mode: visible-apps grid · divider · "IGNORED" header · ignored apps A→Z grid. Jam tab → `JamTabHost`.
  WinUI auto-hiding thin scroll indicator. Tier B: dismissible `M3SecondaryContainer` banner "Enable Full DSP Engine (Install Virtual Audio Sink)" with an "Install Virtual Audio Sink" filled button.
* **Footer** (pinned, divider above): Donate (`favorite` outline in `M3OnSurfaceVariant` → filled `M3Tertiary` on hover;
  tooltip + Narrator "Donate to FineTune") · Quit (tonal pill "Quit" + `M3OnSurfaceVariant` "Ctrl+Q" hint; Narrator
  "Quit FineTune", tooltip "Quit FineTune (Ctrl+Q)").
* **Springy transitions** (`M3Motion`, instant when "Animation effects" are off): tab switch = body slides ±32 dp in the
  direction of travel + fades (`DefaultSpatial` / `DefaultEffects`); edit-mode toggle = body fades in from 40 % and lifts 12 dp
  (`FastSpatial` / `FastEffects`); edit-mode drag reorder = neighbours spring out of the way, dragged row scales to 1.02;
  Donate heart cross-fades outline → filled with a 1.1 spring. Height changes follow content (window resize).
* 30 fps VU polling while visible (`DesignTokens.VUPollInterval`); size from `AppSettings.PopupSize`
  (Compact 470/12/560, Comfortable 510/16/660, Spacious 560/20/760 DIPs), height grows with content up to the max.
* Theme: `ThemeService` mode (`AppSettings.Appearance`) on the root; frame dark-mode flag follows `ActualTheme`.

## 5. Slots and hooks (feature agents)

All slots are public fields / properties of `TrayPopupWindow` (UI thread only). Create content lazily where possible.

### 5.1 Jam tab — `ContentPresenter JamTabHost`

* Shown while `ViewModel.IsJamTab`. Set `popup.JamTabHost.Content = new JamTabView { ... }`, or set
  `popup.JamTabContentFactory = () => new JamTabView { ... }` (called once, the first time the Jam tab is shown).
* On the Jam tab the popup takes its **max height** (`MaxPopupHeight`) and `JamTabHost` (stretch / stretch) gets the
  remaining bounded height — it is **not** inside a popup ScrollViewer, so the hosted view scrolls internally and may pin
  a bottom bar.
* Convention: if the content exposes a public settable `bool IsViewActive` property, the popup keeps it equal to
  `ViewModel.IsJamTabVisible` (true only while the popup is open on the Jam tab; true during screenshot capture of the tab).
* While empty the popup shows its own fallback: an M3 card "Jam Room" with the latency tip text and a filled button
  "Open Jam Room window" (raises `ViewModel.JamRoomRequested`).
* Visibility hook for polling: `ViewModel.IsJamTabVisible` (true while the popup is open **and** the Jam tab is selected;
  `PropertyChanged`) — start/stop `JamRoomService.SetVisible(...)` from it.
* Keyboard: in the Jam tab the row navigation is inactive, so arrows / Enter / Space / digits / Tab reach the hosted
  controls (normal XAML focus navigation). Esc closes the popup (after the hosted control had its chance: the popup
  only sees Esc if nobody handled it), Ctrl+Tab / Ctrl+Shift+Tab / Ctrl+1–3 switch tabs, Ctrl+Q quits.
  When the Jam tab is selected by keyboard, focus moves to the first focusable element of `JamTabHost` content.

### 5.2 Header chips — `StackPanel HeaderChipsHost`

Horizontal, 8 dp spacing, centred below the status line (inside a horizontally scrolling row). The window adds, in this order: `SceneChip`, `RecorderChip`,
`SleepTimerChip` (each binds to its `…ViewModel.Shared` and collapses itself while idle / unavailable). Others may
append: `popup.HeaderChipsHost.Children.Add(chip)` or `popup.AddHeaderChip(chip)` (same, ignores duplicates). The row
collapses when every child is `Collapsed` (re-evaluated on child `Visibility` / layout changes).

### 5.3 Overflow menu — `IList<MenuFlyoutItemBase> OverflowMenuItems`

`More` opens an M3 `MenuFlyout` (`M3Menu.Create()`), rebuilt on every open:

1. every item of `popup.OverflowMenuItems` (an `ObservableCollection<MenuFlyoutItemBase>`; style hand-built items with
   `M3Menu.Style(...)` / `M3Menu.Icon(...)`), then a separator if any;
2. `event EventHandler<MenuFlyout> OverflowMenuOpening` — last chance to add dynamic items (raised after step 1);
3. built-ins: **Scenes** submenu (`SceneMenu.AddTo`), **Sleep timer** submenu (`SleepTimerMenu.AddTo`), separator,
   **Open Jam Room window** (`piano`, raises `ViewModel.JamRoomRequested`), **Settings** (`settings`), separator,
   **Quit FineTune** (`power_settings_new`, accelerator text "Ctrl+Q").

Items of `OverflowMenuItems` are detached from the previous menu instance before being re-added. `MenuFlyout OverflowMenu`
exposes the current instance (null until first opened). The menu is windowed (`ShouldConstrainToRootBounds=False`), so
it does not light-dismiss the popup.

### 5.4 Other hooks

| Hook | Meaning |
|---|---|
| `TrayPopupViewModel.JamRoomRequested` | Open / focus `JamRoomWindow` (overflow item, Jam fallback card). |
| `TrayPopupViewModel.ShowJamTab()` | Selects the Jam tab (also used by the screenshot harness). |
| `TrayPopupViewModel.IsJamTabVisible` | See 5.1. |
| `TrayPopupWindow.AddHeaderChip(UIElement)` | See 5.2. |

### 5.5 Feature hooks — app rows (owner: popup-rows)

Every **active** `AppRow` (normal mode) ends with an `M3IconButton` **More options** (`more_vert`). It opens an M3
`MenuFlyout` (`AppRow.Menu`, `M3Menu.Create(BottomEdgeAlignedRight)`) that is **rebuilt on every opening**; the same menu
is the row card's `ContextFlyout` (right click, Shift+F10 / context-menu key). Order:

1. **Record this app** ↔ **Stop recording** — `RecorderAppMenuItem { App = row }` (Components/RecorderAppMenuItem.cs,
   recorder agent) → `RecorderViewModel.ToggleAppRecordingCommand` → `RecordingService.TryStartAppRecording(appId, name)`
   (WAV via process loopback, Tier A and B). Collapsed when `RecorderViewModel.Shared` is null, so the composition root
   **must** set `RecorderViewModel.Shared = new RecorderViewModel(recordingService)` to enable it. Separator after it.
2. **Open *App*** (`open_in_new`, only when `CanBringToFront`) → `BringToFrontCommand`.
3. **Pin app** / **Unpin app** (`push_pin`, filled when pinned) → `TogglePinnedCommand`.
4. Items added by subscribers of the static event
   `AppRow.OverflowMenuOpening` (`EventHandler<AppRowMenuOpeningEventArgs>`; `args.Menu` = the `MenuFlyout` holding 1–3,
   `args.Row` = the `AppRowViewModel`). Subscribe **once** from the composition root (static event); add items with the
   `M3Menu.Add*` helpers. The menu hides itself if it ends up empty.

`AppRow.ShowOverflowMenu()` opens it programmatically. While `RecorderViewModel.Shared.IsRecordingApp(appId)` the row shows
a small filled `fiber_manual_record` dot in `M3Error` after the app name (Narrator name "Recording", tooltip "Recording this
app"); it follows `RecorderViewModel.AppRecordingChanged`. `InactiveAppRow` has no overflow menu (nothing to record); it
keeps an empty 32 dp column so its controls line up with `AppRow`.

Row surfaces and focus (all rows): one 20 dp card per row holding the header **and** the inline EQ panel / Device
Inspector (fade + 0.98 → 1 scale on expand, `DefaultSpatial`); transparent at rest, `M3SurfaceContainerHigh` on hover /
keyboard highlight / expanded, `M3SecondaryContainer` for the default device row (normal mode), 2 dp `M3Secondary` outline
while keyboard-highlighted. Keyboard focus entering any row control (Tab) calls `Nav.FocusFromKeyboard(row)` so ← / → / M /
digits act on that row. Row glyph properties of `DeviceRowViewModel` / `AppRowViewModel` are Material Symbols code points
(`M3Glyphs`) since the M3 redesign.

## 6. View-model API (namespace `FineTune.ViewModels`)

All view models derive from CommunityToolkit `ObservableObject`, raise `PropertyChanged` on the UI thread and never
P/Invoke. Row view models (`DeviceRowViewModel`, `AppRowViewModel`, `EQPanelViewModel`, `DevicePickerViewModel`,
`AutoEQPickerViewModel`, `DeviceInspectorViewModel`, `PairedDeviceRowViewModel`) are documented in
`docs/UI_PANELS_API.md` / `docs/UI_COMPONENTS_API.md` and owned by their agents; the popup only hosts them (§9).

### 6.1 `TrayPopupViewModel : ObservableObject, IPopupNavHost, IDisposable`

| Member | Notes |
|---|---|
| `Coordinator`, `AutoEQ`, `Bluetooth`, `Clock`, `Dispatcher`, `PopupKeyboardNavModel Nav` | Services / keyboard model. |
| `const int OutputTab = 0, InputTab = 1, JamTab = 2, TabCount = 3` | Tab indices. |
| `int SelectedTabIndex` (TwoWay) | 0 Output, 1 Input, 2 Jam (clamped). Switching tab **exits edit mode** (parity §16), clears keyboard focus, collapses the inspector, rebuilds rows. |
| `bool IsOutputTab`, `IsInputTab`, `IsJamTab`, `IsDeviceTab`; `DataFlow CurrentFlow` | `CurrentFlow` = Render on Output and Jam, Capture on Input. |
| `int PreviousTabIndex` | Tab before the last switch (drives the slide direction). |
| `void ShowJamTab()`, `SelectOutputTabCommand`, `SelectInputTabCommand`, `SelectJamTabCommand`, `void SelectTab(int)`, `void CycleTab(int delta)` | Tab selection (cycle wraps). |
| `bool IsJamTabVisible` | `IsOpen && IsJamTab`. |
| `bool IsEditMode` (TwoWay), `bool IsNormalMode`, `bool CanEdit` (= device tab) | Entering edit mode clears keyboard focus (no row navigation while editing). Leaving it collapses every inspector. |
| `string EditModeGlyph` (`MaterialSymbols.Edit` ↔ `Check`), `string EditModeToolTip` ("Reorder devices" ↔ "Done reordering") | Edit button. |
| `string? DefaultOutputName`, `DefaultInputName`; `string OutputStatusText` ("No Output" fallback), `InputStatusText` ("No Input"); `string HeaderStatusToolTip` | Status line. |
| `bool ShowStatusLine` (normal mode && device tab), `bool ShowEditHint` (edit mode), `string EditHint` | Row 2. |
| `string HeaderTitle` | Legacy one-line text ("Out · In" or the edit hint). |
| `ObservableCollection<DeviceRowViewModel> DeviceRows`, `bool HasDevices`, `string NoDevicesText` | Current device flow. Normal mode: visible devices + default; **falls back to every device when the filter leaves none** (parity §3.1). Edit mode: all devices of the flow. Rows are reused per uid. |
| `ObservableCollection<AppRowViewModel> AppRows`, `bool HasApps` | Normal mode: active + pinned inactive, not ignored. **Edit mode: visible apps only** (active + pinned, not ignored). |
| `ObservableCollection<AppRowViewModel> IgnoredAppRows`, `bool HasIgnoredApps`, `string IgnoredSectionTitle` ("IGNORED") | Edit mode only: ignored apps, case-insensitive A→Z (models come from the coordinator, which loads the settings ignore list). Empty in normal mode. |
| `int IgnoredAppCount`, `string IgnoredCountText` ("*N* ignored"), `bool ShowIgnoredCount` (normal mode && N > 0) | Apps header counter, N = settings `ignoredApps` count. |
| `string NoAppsText` ("No apps playing audio"), `string NoAppsIgnoredText` ("*N* ignored · edit to manage"), `bool ShowNoAppsIgnoredLine`, `bool ShowNoApps` | Empty state (normal mode). `const NoAppsMessage`. |
| `ObservableCollection<PairedDeviceRowViewModel> PairedDevices` | Paired, disconnected BT audio devices whose **name** is not already a connected output. |
| `bool ShowPairedSection` (edit && output && (BT off ∨ paired > 0)), `bool ShowPairedHeader` (… BT on && paired > 0), `bool ShowBluetoothOffHint`, `string PairedSectionTitle`, `string BluetoothOffHint`, `bool IsBluetoothAvailable` | Parity §16. |
| `bool IsFullDspAvailable`, `bool IsDriverless`, `string TierBCalloutText`, `TierBCalloutDetail`; `bool ShowTierBBanner`, `DismissTierBBannerCommand` | Tier B banner (dismissed until the next app start). |
| `PopupSize`, `Metrics`, `PopupWidth`, `ContentPadding`, `MaxPopupHeight`, `AppearanceMode Appearance`, `bool TranslucentBackground` | From `AppSettings` (live). |
| `bool IsOpen`; `bool IsExternalDialogOpen`; `BeginExternalDialog()`, `EndExternalDialog()`, `event ExternalDialogClosed` | |
| `ToggleEditModeCommand`, `OpenSettingsCommand`, `QuitCommand`, `DonateCommand`, `InstallFullDspCommand`, `ClosePopupCommand`, `OpenJamRoomCommand` | Header / footer / overflow. |
| events `SettingsRequested`, `QuitRequested`, `InstallFullDspRequested`, `CloseRequested`, `JamRoomRequested`, `OpenUriRequested(Uri)`, `ActivateAppRequested(AudioApp)`, `ScrollIntoViewRequested(INavigableRow)` | `Uri DonateUri` = `https://ko-fi.com/ronitsingh10`. |
| `bool HandleKey(PopupNavKey key, bool shift, bool control)` | Window-level key routing (§7). |
| `OnOpened()`, `OnClosed()`, `UpdateMeters()`, `CommitDeviceOrder()`, `MoveDeviceRow(row, index)`, `Dispose()` | Lifecycle / edit-mode reorder. |
| `IReadOnlyList<INavigableRow> NavigableRows` | Device rows then app rows — **empty in edit mode and on the Jam tab**. |

## 7. Keyboard (`PopupKeyboardNavModel`)

`HandleKey(PopupNavKey key, bool shift = false, bool control = false)`, `HandleEscape()`, `Focus(INavigableRow row)`
(pointer: remembers the row but shows the highlight only once the keyboard is engaged), `FocusFromKeyboard(row)`,
`ClearFocus()`, `Resync()`, `FocusedKey`, `FocusedRow`, `Digits`, `IsEnteringDigits`, `bool IsEngaged`,
`event ScrollIntoViewRequested`, `event TabSelectedByKeyboard`.

| Key | Action |
|---|---|
| ↑ / ↓ | First key wakes onto the current tab's default device (no move); then previous / next, no wrap. |
| ← / → (+Shift ×2) | Volume step of the focused row (wakes first). |
| 0–9, numpad | Up to 4 digits into the row's % label; Backspace deletes (empty = cancel); Enter commits **only if 0–100** (otherwise unchanged, parity §10); Esc cancels. |
| Enter / Space | Device row: set default (+ close). App row: toggle EQ. |
| M | Mute of the focused row. |
| Tab | On a device row: Output ↔ Input, focus the new tab's default device. Otherwise normal focus navigation. |
| Ctrl+Tab / Ctrl+Shift+Tab | Next / previous tab (Output → Input → Jam → Output). |
| Ctrl+1 / Ctrl+2 / Ctrl+3 | Output / Input / Jam. |
| Esc | Layered: digits → inspector → edit mode → app EQ → close. |
| Ctrl+Q | Quit. |

Window rules: keys are not routed while a `TextBox` / `PasswordBox` / `RichEditBox` has focus or Alt is down; Enter/Space
on a keyboard-focused `ButtonBase` / `ToggleSwitch` / `ComboBox` / M3 control (`M3ControlBase`) belong to that control;
on the Jam tab only Esc, Ctrl+Tab, Ctrl+digits and Ctrl+Q are routed.

## 8. Design system aliases (`FineTune.DesignSystem`)

The Fluent / acrylic tokens are retired. Kept for existing call sites, all resolving to M3:

* `ThemeResources.xaml` keys (`FineTune*Brush`, `FineTune*Style`, radii, sizes) still exist; brush keys are **aliases of
  the live M3 brushes** (same instances, re-bound by `AccentColorService` when `ThemeService` starts, updated in place on
  seed / theme changes). Mapping = `ThemeBrushes.LegacyAliases` (e.g. `FineTuneHoverSurfaceBrush` → `M3SurfaceContainerHigh`,
  `FineTuneAccentBrush` → `M3Primary`, `FineTuneMuteRedBrush` → `M3Error`, `FineTuneTextSecondaryBrush` → `M3OnSurfaceVariant`,
  `FineTuneTextTertiaryBrush` → `M3OnSurfaceVariant` (≥ 4.5:1), `FineTuneVU*Brush` → `M3Vu*`). Styles use Roboto Flex and
  the M3 shape scale (rows 20, inner cards 16, buttons full). `FineTuneIconFontFamily` / `FineTuneGlyphTextStyle` stay on
  Segoe Fluent Icons because legacy glyph strings are Segoe code points — new code uses `MaterialIcon` / `M3SymbolsFontFamily`.
* `ThemeBrushes.Get(element, key | role)`, `ThemeBrushes.WithOpacity(element, role, opacity)`, `ThemeBrushes.LegacyAliases`.
* `AccentColorService` (`Current`, `Light1`, `Dark1`, `AccentChanged`) mirrors M3 Primary.
* `DesignTokens` (sizes, behaviour constants, texts; `PopupCornerRadius` = 28, `RowCornerRadius` = 20), `Glyphs` (Segoe, tray
  GDI icon + HUD), `M3Glyphs` / `DeviceIconCatalog` (Material Symbols), `RowHover` (hover/focus = `M3SurfaceContainerHigh`,
  pressed = `M3SurfaceContainerHighest`, no hairline), `XamlHelpers`, `PopupPlacement`.
* `AcrylicWindowHelper`: `GetHwnd`, `ApplyBorderlessToolWindow`, `ApplyRoundedCorners` (DWM), `ApplyRoundedRegion(hwnd, radiusDip)`
  (window region, re-apply after every resize), `ApplySurfaceBackdrop(window, translucent)` (Mica → acrylic → none; returns
  whether a backdrop is active), `ApplyAcrylic`, `ApplyFrameTheme`, `GetScale`, `PositionNearTray`, `Resize`, `ComputeRect`.
* `MiddleEllipsis` attached property: `<TextBlock ds:MiddleEllipsis.Text="{x:Bind Name, Mode=OneWay}" />` elides in the
  middle to fit the available width ("Speakers (Rea…k Audio)").

## 9. Row / window hosting contract

* `TrayPopupWindow` sets `FineTune.Components.RowSupport.Icons = icons` before creating rows.
* Item templates: devices → `<c:DeviceRow ViewModel="{x:Bind}" ReorderDrag="…"/>`; normal-mode apps → `AppRow` when
  `IsActive`, `InactiveAppRow` when `IsInactive` (`x:Load`); edit-mode visible apps and ignored apps → `AppRow` in a
  `TwoColumnPanel` (the row switches to its pin / ignore cell when `IsEditMode`; ignored rows hide the pin); paired →
  `<c:PairedDeviceRow ViewModel="{x:Bind}"/>`.
* Row click: device row (normal mode) → `SetDefaultCommand`; other clicks → `Owner.Nav.Focus(row)` (no highlight until
  the keyboard is engaged).
* Edit-mode reorder: `DeviceRow.ReorderDrag` (`Row`, `Phase`, `Position`); the window animates the gap and calls
  `MoveDeviceRow(row, target)` on drop.
* EQ expansion by mouse scrolls the row's top to the viewport top; keyboard focus moves centre the row.
* Hiding the popup closes every open flyout / menu of its XamlRoot.
