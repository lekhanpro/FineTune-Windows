<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh. -->
# Parity audit: tray popup (upstream menu-bar popup)

**Scope:** the popup shell, header, device rows (output and input), app rows, inactive (pinned) app rows, VU meter, volume
slider and wheel stepping, percentage editing, boost, the per-app device picker, mute buttons, the footer, and popup keyboard
navigation. Edit mode is covered only as far as the popup composes it (§13). The EQ panel, the AutoEQ popover, the device
inspector body, Settings and the HUDs are covered in other parity documents.

**Upstream:** `ronitsingh10/FineTune@2285279` (`main`, fetched 2026-12-06). File references are written `File.swift:line` and
resolve under `FineTune/Views/**`, `FineTune/Models/**` or `FineTune/Settings/Types/**`.
**Ours:** working tree on top of `97d8ff9`. None of the popup files below had local changes when this audit ran.

**Rules.** This is parity of *function and structure*: texts, states, behaviours, tooltips, empty states and transitions. The
visuals follow the Material 3 Expressive spec (`docs/superpowers/specs/2026-12-06-material-expressive-jam-room-design.md`), so
an upstream "glass" fill becomes an M3 surface role. SF Symbol names are listed so you can pick the closest Material Symbols
Rounded glyph. Where upstream says "macOS", "⌘" or "menu bar", we say "Windows", "Ctrl" and "notification area".
**Status:** match = nothing user-visible is missing · partial = exists, but the listed items differ · missing = no counterpart.
**Priority:** P1 = users see it in normal use · P2 = wrong text or behaviour in a secondary path · P3 = cosmetic or motion.

---

## 0. Summary

| # | Upstream view | Our file(s) | Status | Headline gaps |
|---|---|---|---|---|
| 1 | `MenuBarPopupView.swift` (shell, sizing, lifecycle) | `Views/TrayPopupWindow.xaml(.cs)`, `ViewModels/TrayPopupViewModel.cs` | partial | no dividers; no empty-list fallback for hidden devices; switching tab does not exit edit mode; keyboard nav still runs in edit mode |
| 2 | Header (`deviceTabsHeader`, `defaultDevicesStatus`, `editPriorityButton`, `settingsButton`) | `TrayPopupWindow.xaml` header, `SegmentedPill` | partial | status lacks icons, middle truncation and "No Output"/"No Input"; tooltips "Edit"/"Done" and "Output"/"Input" are wrong |
| 3 | `Rows/DeviceRow.swift` + `Components/DeviceBadge.swift` | `Components/DeviceRow.xaml(.cs)`, `ViewModels/DeviceRowViewModel.cs`, `Components/DeviceBadge.xaml(.cs)` | partial | 0 % does not count as muted; unmute-from-0 does not restore 50 %; slider does not dim; AutoEQ button texts |
| 4 | `Rows/InputDeviceRow.swift` | `DeviceRow` with `IsInput` | partial | microphone tooltips; the same 0 % rules as row 3 |
| 5 | Apps section (`appsSection`, `emptyStateView`, `PermissionBannerView`) | `TrayPopupWindow.xaml` apps block | partial | no "*N* ignored" counter; empty state has the wrong text, no icon and no ignored line |
| 6 | `Rows/AppRow.swift`, `AppRowControls.swift`, `AppRowWithLevelPolling.swift`, `Components/ExpandableGlassRow.swift` | `Components/AppRow.xaml(.cs)`, `ViewModels/AppRowViewModel.cs` | partial | EQ panel sits outside the row card; 0 % rules; unmute-from-0 does not restore 100 %; "Multi" subtitles; icon button texts |
| 7 | `Rows/InactiveAppRow.swift` | `Components/InactiveAppRow.xaml(.cs)` | partial | whole header should be 0.6 opacity (ours dims only icon and name); VU column empty instead of a 0-level meter |
| 8 | `Components/VUMeter.swift` | `Components/VUMeter.xaml(.cs)`, `ViewModels/VUMeterBallistics.cs` | partial | at 0 % the meter should take the muted colour; our muted meter is always blank because the level is forced to 0 |
| 9 | `Components/LiquidGlassSlider.swift`, `ScrollWheelStep*.swift` | `Components/LiquidGlassSlider.xaml(.cs)` (being replaced by `Material/M3Slider`) | partial | dim to 0.5 at 0 %/muted; smooth touchpad stepping |
| 10 | `Components/EditablePercentage.swift` (+ `PopupTextEntryCoordinator`) | `Components/EditablePercentage.xaml(.cs)`, `Components/NumericEntry.cs` | partial | out-of-range values are clamped (upstream rejects them); click outside commits (upstream cancels); keyboard entry has no "editing" visual |
| 11 | `Components/BoostChevrons.swift`, `Models/BoostLevel.swift` | `Components/BoostChevrons.xaml(.cs)` | partial | three chevrons always visible (unlit = faint); tooltip text |
| 12 | `Components/DevicePicker.swift`, `ModeToggle.swift` | `Components/DevicePicker.xaml(.cs)`, `ViewModels/DevicePickerViewModel.cs` | partial | globe icon when following the default; "System Audio" row text and disabled state in Multi; default ★; multi trigger icon and badge |
| 13 | `Components/MuteButton.swift` (+ `VolumeBucket` in `MenuBar/MenuBarIconState.swift`) | `Components/MuteButton.xaml(.cs)`, `DesignSystem/Glyphs.cs` | partial | pulse/press motion; microphone tooltips; muted glyph at 0 % |
| 14 | Footer (`mainContent` footer `HStack`) | `TrayPopupWindow.xaml` footer | partial | heart outline → filled pink on hover; tooltip texts; inline "Ctrl+Q" hint |
| 15 | `MenuBar/PopupKeyboardNavModel.swift` + `handleKeyPress` | `ViewModels/PopupKeyboardNavModel.cs`, `TrayPopupWindow.xaml.cs` | partial | mouse clicks show the keyboard highlight; nav runs in edit mode; volume step snaps to a grid; 4-digit buffer and reject-on-commit |
| 16 | `MenuBarPopupController.swift`, `PopupVisibilityService` | `App.xaml.cs` tray toggle, `HudController.IsPopupOpen` | match | — |

---

## 1. Popup shell — upstream `MenuBarPopupView.swift`

| Element | Upstream (exact) | Ours (current) | Gap / action | Pri |
|---|---|---|---|---|
| Vertical structure | `VStack(spacing 8)`: header row (bottom padding 4) → `ScrollView` { devices → **Divider** (v-padding 4) → apps → **Divider** → footer }. `MenuBarPopupView.swift:108-139, 334-385` | Header / ScrollViewer(devices, paired, apps) / footer, sections separated only by spacing. **The footer sits outside the scroll area.** | Add the two separators (M3 `outlineVariant` 1 px hairline). Keeping the footer pinned outside the scroll is fine (a Windows improvement), but it still needs the divider above it. | P3 |
| Section title above the devices | **None**: device rows come straight after the header | "OUTPUT" / "INPUT" title (`DevicesSectionTitle`) | Drop it for strict parity, or keep it as an M3 label. Decide once and apply it to both tabs. | P3 |
| Size presets | `MenuBarPopupSize` compact 470 / padding 12 / max content height 560; comfortable 510/16/660; spacious 560/20/760. `SettingsUITypes.swift:106-129` | same numbers (`PopupSize.Metrics()`) | match | — |
| Scroll | Scroll indicators hidden (`.scrollIndicators(.never)`). Keyboard selection scrolls the row to the **centre** with the hover animation (ease-out 0.12 s). `:126-138` | `VerticalScrollBarVisibility=Auto`. Keyboard → centre, mouse → minimal scroll. | Hide the bar, or use a thin auto-hiding M3 bar. | P3 |
| Popup appears | Refreshes Bluetooth, resyncs nav order, `hasKeyboardEngaged=false`, `selectedRow=nil`, focuses the key anchor, clears any keyboard percentage buffer. `:199-215` | `OnOpened`: rebuild, reset meters, refresh BT. `OnClosed` clears focus. | match | — |
| Popup hides | `isPopupVisible=false` (VU polling stops and meters reset to 0), keyboard state cleared. `:216-224` | `OnClosed`: stops the timer, resets meters, collapses EQ/inspector, exits edit mode | match. Upstream keeps an expanded EQ open across reopen; we collapse it. Acceptable. | — |
| App deactivation | Exits edit mode **saving**. In-popup menus (sample-rate picker) must **not** exit it. `:225-231` | Light dismiss → `OnClosed` exits edit mode | match. Check that the inspector's sample-rate dropdown and the AutoEQ/DevicePicker flyouts do not light-dismiss the popup. | P2 |
| Escape layering | buffer → expanded device detail → edit mode → expanded app EQ → close popup. `:301-322` | `PopupKeyboardNavModel.HandleEscape`, same order | match | — |
| Open Settings | Exits edit mode (saving), closes the popup, activates the app, opens Settings. `:324-329` | `OpenSettings` → SettingsRequested + CloseRequested; `OnClosed` exits edit mode | match | — |
| HUD suppression | While the popup is visible the media-key HUD is skipped (`PopupVisibilityService`) | `HudController.IsPopupOpen` | match | — |

## 2. Header

| Element | Upstream (exact) | Ours (current) | Gap / action | Pri |
|---|---|---|---|---|
| Layout | `HStack(alignment: .top)`: [device tabs] · Spacer · [status *or* edit hint] · Spacer · [edit button] [settings button]. `:110-123` | Grid: pill · status (centre, *) · edit · settings | match | — |
| Output/Input tabs | Two icon-only 26×26 buttons, icon 13 pt medium: `speaker.wave.2.fill` / `mic.fill`. Selected icon = primary text colour, unselected = tertiary. The selection background (radius 6, `glassFillStrong`) **slides** between them (matchedGeometry, spring response 0.3, damping 0.75). Container padding 3, radius 9. Tooltips **"Output Devices"** / **"Input Devices"**. `:438-498` | `SegmentedPill` with a sliding indicator. Tooltips **"Output"** / **"Input"**; Narrator names "Output devices" / "Input devices". `TrayPopupWindow.xaml.cs:78-79` | Change the tooltips to "Output Devices" / "Input Devices". M3: `M3SegmentedButtonGroup`, icon-only, with the spring indicator. **The Jam Room spec adds a third "Jam" segment; keep the first two exactly as above.** | P2 |
| Status, normal mode | Two pairs: `speaker.wave.2.fill` (9 pt) + output name, then a "·" separator, then `mic.fill` (9 pt) + input name. Font 11 pt, secondary colour. **Each name is truncated in the middle.** Fallbacks **"No Output"** / **"No Input"** when there is no default. `:390-433` | One `TextBlock` with `HeaderTitle` = "Out · In", 12 pt, ellipsis at the end, no icons. Shows the single name, or an empty string, when one side is missing. `TrayPopupViewModel.cs:177-187` | Show two icon+name pairs, each name with its own middle ellipsis (write a small `MiddleEllipsis` helper, because `TextTrimming` cannot elide in the middle), and add the fallback texts. Keep the tooltip with the full names. | P2 |
| Status, edit mode | "Drag or type a number to set priority" (11 pt secondary). `:113-117` | `DesignTokens.EditModeHint`, same text | match | — |
| Edit button | Icon-only. Glyph `pencil` ↔ `checkmark`; **bold** weight while editing. Label and tooltip **"Reorder devices"** ↔ **"Done reordering"**. Colour `interactiveDefault`. Glyph swap uses spring 0.3 / 0.75. Min hit target 16. `:259-276` | Glyph Edit ↔ CheckMark. Tooltip and Narrator name **"Edit"** ↔ **"Done"**. `TrayPopupViewModel.cs:170` | Change the texts to "Reorder devices" / "Done reordering". M3: `M3IconButton` toggle (`Glyph` edit, `CheckedGlyph` check, round↔square morph). | P2 |
| Settings button | `gearshape.fill`, label "Settings", icon-only, no tooltip set (the label serves as the accessibility name). `:280-294` | Glyph Settings, tooltip "Settings", Narrator "Settings" | match | — |

## 3. Device list (normal mode) and output device row — upstream `MenuBarPopupView.swift:503-629`, `Rows/DeviceRow.swift`, `Components/DeviceBadge.swift`

### 3.1 List behaviour
| Behaviour | Upstream | Ours | Gap / action | Pri |
|---|---|---|---|---|
| Hidden devices | Filtered out, **except the current default**, which always stays. **If filtering leaves nothing, the unfiltered list is shown** (covers the brief moment during a default switch when no default is known). `:1142-1161` | `AudioEngineCoordinator.GetVisibleDevices` keeps the default but has **no empty fallback** (`AudioEngineCoordinator.Devices.cs:60-64`) | Add the fallback (in `RebuildDeviceRows` or in Core: `visible.Count == 0 ? all : visible`). | P2 |
| No devices at all | n/a on macOS | "No output devices" / "No input devices" caption | Keep (Windows can genuinely have no endpoints). | — |
| Order | Priority order (`prioritySortedOutputDevices`) | Core priority order | match | — |

### 3.2 Output device row
| Element | Upstream (exact) | Ours (current) | Gap / action | Pri |
|---|---|---|---|---|
| Row container | `hoverableRow`: padding h 8 / v 6, radius 6. Flat at rest; `hoverSurface` fill on hover **or** keyboard focus (ease-out 0.12 s). Header height 28. `ViewModifiers.swift` `HoverableRowModifier` | `FineTuneRowBorderStyle` + `RowHover` (hover, pressed, keyboard highlight) | match (restyle: M3 `surfaceContainerHigh` on hover/focus; the selected/default row uses `secondaryContainer` per the M3 spec) | — |
| Click | **Tapping anywhere** on the row (not on a control) sets the device as default if it isn't already. `DeviceRow.swift:124-138` | `OnRowTapped` → `SetDefault` | match | — |
| Badge | 28 pt circle with a 20 pt glyph. Default device: accent gradient (accent → accent at 0.78, top-left → bottom-right) with a white glyph. Otherwise a mono fill (black/white at 10 %) with a 65–70 % glyph. Glyph = icon override ▸ driver icon ▸ name-derived symbol; fallback `speaker.wave.2.fill`. Hidden from accessibility. `DeviceBadge.swift` | `DeviceBadge` (glyph-only; default = accent) | match (M3: default = `primary`/`onPrimary`, others `surfaceContainerHighest`/`onSurfaceVariant`) | — |
| Name | `rowName` 13 pt regular, 1 line, tooltip = name. `:153-156` | same | match | — |
| AutoEQ subtitle | 9 pt tertiary: "*Profile*" when on, **"*Profile* (off)"** when off; hidden when there is no profile. `:158-163, 269-272` | `AutoEQSubtitle`, same strings | match | — |
| AutoEQ button | Sits inside the name area, after a flexible spacer, so the slider position stays the same with or without it. Shown only when the device supports AutoEQ. Popover contents are covered in the AutoEQ parity doc. **Tooltip "AutoEQ correction"** ↔ **"Close AutoEQ"** while the popover is open (`AutoEQPicker.swift:80`). Use the same text for the Narrator name. | Own grid column; tooltip and Narrator name **"AutoEQ headphone correction"** (static) | Change the texts and make the tooltip toggle with the popover. | P2 |
| Mute button | `MuteButton(isMuted: showMutedIcon, levelFraction: slider)`, where **`showMutedIcon = isMuted || displayedPercent == 0`**. Click while showing muted: if the displayed value is 0 %, set the slider to **0.5** first (and suppress the slider's own auto-unmute so mute is not toggled twice); then, if the system mute is on, toggle it off. Click while unmuted: toggle mute on. `DeviceRow.swift:62-65, 191-206` | `MuteButton IsMuted=ViewModel.IsMuted`; command = `ToggleDeviceMute` only. At 0 % it shows the speaker-no-waves glyph, not the muted glyph. | Add `IsSilent => IsMuted \|\| VolumePercent == 0` and bind the mute icon, the slider dim and the % colour to it. Rewrite `ToggleMute`: `if (IsSilent) { if (VolumePercent == 0) SetVolume(0.5); if (IsMuted) SetMuted(false); } else SetMuted(true);` | **P1** |
| Slider | Fills the remaining width (no fixed width), no unity marker. **Opacity 0.5 while `showMutedIcon`.** External volume changes are ignored **while dragging**, and a sync from the device does not write the value back (prevents a USB-DAC quantisation feedback loop). Moving above 0 while muted unmutes. Tier mapping: hardware/DDC = identity, software = x² (`VolumeMapping.sliderFraction(forSystemGain:tier:)`). Scroll wheel: §9. `DeviceRow.swift:208-232, 245-265` | Fixed `FineTuneRowSliderWidth`; muted → grey fill only; drag-local value; tier mapping in Core; moving while muted unmutes | Dim to 0.5 on `IsSilent` (or use `M3Slider.ActiveRole` = muted role plus 0.5 opacity). Width difference: upstream device sliders stretch, app sliders are fixed at 140. Optional. | P2 |
| Percentage | `EditablePercentage` 0–100 (§10) | same | see §10 | — |

## 4. Input device row — upstream `Rows/InputDeviceRow.swift`

| Element | Upstream (exact) | Ours (current) | Gap / action | Pri |
|---|---|---|---|---|
| Content | Badge (fallback `mic`) · name (**no subtitle, no AutoEQ**) · `InputMuteButton` · slider · % | `DeviceRow` with `IsInput`; AutoEQ and subtitle are already hidden for inputs | match | — |
| Mute | Glyph `mic.fill` / `mic.slash.fill`. Tooltip **"Mute microphone"** / **"Unmute microphone"**. Same 0 % rules as §3.2 (restores **0.5**). `MuteButton.swift:32-47`, `InputDeviceRow.swift:98-111` | Glyph ok; tooltip and Narrator name "Mute" / "Unmute" (`MuteButton.xaml.cs:99`) | Use the microphone texts when `IsInput`. Apply the 0 % rules. | P2 / P1 |
| Slider | Linear (no tier mapping); otherwise as §3.2 | linear | match | — |
| Click | Sets the default input (`setLockedInputDevice`, which also locks it) | `SetDefaultDevice(…Capture)` also locks | match | — |

## 5. Apps section — upstream `MenuBarPopupView.swift:717-764`, `Components/PermissionBannerView.swift`, `Components/SectionHeader.swift`

| Element | Upstream (exact) | Ours (current) | Gap / action | Pri |
|---|---|---|---|---|
| Section header | "Apps" rendered uppercase: 12 pt bold, letter spacing 1.2, `sectionHeaderText` colour (black 65 % / white 40 %). `ViewModifiers.swift` `SectionHeaderStyleModifier` | "APPS", `FineTuneSectionHeaderTextStyle` | match | — |
| Ignored counter | Right-aligned caption (10 pt tertiary) **"*N* ignored"**, shown when N > 0 **and** not in edit mode. N = `settingsManager.getIgnoredAppInfo().count`: every ignored app in settings, running or not. `:743-752` | missing | Add `IgnoredAppCount` to `TrayPopupViewModel` (taken from the settings ignored list, not only `Coordinator.Apps`), plus a right-aligned label in the header row. | **P1** |
| Permission banner | When capture permission isn't granted: `speaker.slash`, "Audio capture access required", optional "Enable in System Settings → …", and a "Grant Access" / "Open System Settings" button. | n/a (Windows needs no permission) | None. Windows analogue: in driverless (Tier B) mode, consider a dismissible M3 banner in this slot ("Enable Full DSP Engine"). Today the Tier B callout only appears inside the DevicePicker and AutoEQ flyouts. | P3 |
| Empty state | Centred: `speaker.slash` (title size, tertiary) → **"No apps playing audio"** (callout, secondary) → if N > 0, **"*N* ignored · edit to manage"** (caption, tertiary). Vertical padding 20. `:717-739` | Left-aligned caption **"No apps are playing audio"** (`TrayPopupViewModel.NoAppsMessage`), no icon, no ignored line | Change the text, add the icon (Material `volume_off`) and the ignored line, and centre the block. | **P1** |
| Normal content | `displayableApps` in order: active apps (`AppRowWithLevelPolling`) and pinned-inactive apps (`InactiveAppRow`), interleaved as the engine orders them. `:844-858` | `AppRows`: active + pinned inactive (ignored apps filtered out) | match | — |
| EQ expansion | One expanded at a time. **0.4 s debounce** after each toggle. On expand, scroll the row to the **top** of the viewport inside spring (0.35, 0.85). `:999-1020` | One at a time. No debounce. Mouse toggle → minimal scroll-into-view. Keyboard → centre. | Add the 400 ms guard in `AppRowViewModel.ToggleEQ`. On expand by mouse, scroll the row's top to the viewport top. | P2 |
| Level polling | 30 fps timer per active row, only while the popup is visible; meter reset to 0 on hide. `AppRowWithLevelPolling.swift:140-175` | One 30 fps window timer (`VUPollInterval`) while open; reset on close | match | — |

## 6. App row — upstream `Rows/AppRow.swift`, `Rows/AppRowControls.swift`, `Components/ExpandableGlassRow.swift`

| Element | Upstream (exact) | Ours (current) | Gap / action | Pri |
|---|---|---|---|---|
| Order | VU · icon · name/subtitle (flex) · Mute · Slider (**140**) · % · Boost · DevicePicker (icon only) · EQ button. Controls spacing 8, `fixedSize`. Header height 28. `AppRow.swift:108-181`, `AppRowControls.swift:68-162` | same order, slider `FineTuneRowSliderWidth` | match. **The spec's per-app recorder belongs in a new overflow button after the EQ button; don't reorder the existing controls.** | — |
| Row container | `ExpandableGlassRow`: **one** rounded container (radius 10, padding h 8 / v 6) that holds both the header **and** the expanded EQ panel (8 pt gap). Fill `hoverSurface` when **hovered, expanded or keyboard-focused** (inset 1 pt vertically so adjacent lit rows stay separate). Expand/collapse transition: opacity + scale 0.98 anchored at the top, both ways, driven by the caller's spring (0.35, 0.85). `ExpandableGlassRow.swift` | `RowSurface` Border holds only the header; `EQPanel` is a **sibling below** (margin 8,0,8,4). The highlight shows only on hover or keyboard focus, not while expanded. `AppRow.xaml:28-138` | Move the `EQPanel` inside the row card (`M3Card`, radius 20). Keep the card highlighted while `IsEQExpanded`. Animate the expansion: fade + scale from 0.98 at the top with an M3 `DefaultSpatial` spring, and fade on collapse. | **P1** |
| VU meter | `VUMeter(level, isMuted: isMuted \|\| volume == 0)` | `IsMuted` only | Bind to `IsSilent`. | P1 |
| App icon | **Button** with icon size 24 (row height − 4). Accessibility name **"Open *App*"**. Hover: opacity **0.7** and a hand cursor. Click activates the app and restores minimised windows. `AppRow.swift:115-131` | Button with tooltip **"Bring to front"**, Narrator name = app name, disabled when there is no pid, no hover opacity or cursor. Activation restores minimised windows (`Win32.ActivateProcessWindow` → `RestoreAndActivate`) | Narrator name and tooltip "Open *App*"; 0.7 opacity on hover; `ProtectedCursor = Hand`. | P2 |
| Name | 13 pt, 1 line, tooltip = name | same | match | — |
| Routing subtitle | 9 pt tertiary, hidden when following the default. Single + routed → the device name. **Multi → "Multi" (0 valid devices) · "Multi · *Name*" (1) · "Multi · *N* devices" (≥ 2)**. Only devices currently in the list count as valid. `DevicePicker.swift:534-555` | Core `UpdateRoutingSubtitle`: Single routed → name, or **"Disconnected device · using default"**. Multi → name / "*N* devices"; 0 → **no subtitle**; a disconnected single entry → "Disconnected device". `AudioEngineCoordinator.Apps.cs:687-708` | Add the "Multi" prefix and the 0-device "Multi" case, and count only connected devices in Multi. Keep the Windows "Disconnected device · using default" wording for the Single case (extra information). | **P1** |
| Mute | `showMutedIcon = isMuted \|\| displayedPercent == 0`. Click while showing muted: **if the displayed value is 0 %, set gain 1.0 (100 %)**, then unmute. Otherwise mute. `AppRowControls.swift:52-80` | `ToggleAppMute` only | Rewrite `AppRowViewModel.ToggleMute` as in §3.2 but restore **1.0** (apps), not 0.5. Also applies to `InactiveAppRow` (same VM). | **P1** |
| Slider | x² perceptual mapping (`VolumeMapping.sliderToGain/gainToSlider`); a local drag value stops round-trips fighting the pointer; any change while muted unmutes; **opacity 0.5 while `showMutedIcon`**. Scroll wheel: §9. | Mapping and drag-local value ok; unmute ok; muted → grey fill | Dim on `IsSilent`. | P2 |
| Percentage | Shows the slider position (0–100), not the raw gain. Setting it sets gain = `sliderToGain(p/100)`. **It does not unmute** (only the slider binding unmutes). | `SetVolumePercent` also unmutes when > 0 | Ours is friendlier; keep it (document it as an intentional deviation). | — |
| Boost | §11 | | | |
| Device picker | §12, icon-only trigger | | | |
| EQ button | Glyph `slider.vertical.3` ↔ `xmark` as a **crossfade plus rotation** (outgoing 0 → 90°, incoming −90° → 0°), spring 0.3 / 0.75. Colour: active (primary) when expanded, hover colour on hover, default otherwise. Tooltip and accessibility name **"Equalizer"** ↔ **"Close Equalizer"** (capital E). `AppRowControls.swift:132-159` | Glyph swap, no animation; "Equalizer" / **"Close equalizer"** | Fix the casing. Animate with `M3IconButton` toggle (`CheckedGlyph` close) plus a rotation via `M3Motion.AnimateRotation`. | P3 |
| Local EQ state | The row keeps a local copy of the EQ settings and re-syncs whenever the engine value changes | `EQPanelViewModel.Refresh()` on expand | match (EQ details: EQ parity doc) | — |

## 7. Inactive (pinned, not running) app row — upstream `Rows/InactiveAppRow.swift`

| Element | Upstream (exact) | Ours (current) | Gap / action | Pri |
|---|---|---|---|---|
| Header opacity | The **whole header row** (meter, icon, name, every control) is at opacity **0.6**. The expanded EQ panel is **not** dimmed. `InactiveAppRow.swift:168` | Only the icon and name/status use `RowOpacity` (0.6); the controls stay at full opacity | Apply 0.6 to the whole header grid, not to the EQ panel. | P2 |
| VU meter | Present, with level always **0**; muted colour when muted or at 0 %. | Column kept empty (10 px), no meter | Render a `VUMeter` with no level, so its unlit/muted state still shows. | P3 |
| Icon | Plain image, **not** a button, no hover effect | Plain image | match | — |
| Name | `displayName`, primary colour, tooltip = name | same, plus a **"Not running"** status line | The extra status line is fine (Windows clarity). Keep it at subtitle style. | — |
| Subtitle | Same rule as AppRow, using `selectedDeviceUID ?? defaultDeviceUID` | `RoutingSubtitle` | Follows the §6 fix. | P1 |
| Controls | Mute / slider / % / boost / picker / EQ all work and persist (settings for an app that isn't running) | same | match. Apply the §6 0 % mute rules. | P1 |

## 8. VU meter — upstream `Components/VUMeter.swift`, `DesignTokens.swift`

| Element | Upstream (exact) | Ours (current) | Gap / action | Pri |
|---|---|---|---|---|
| Geometry | 8 vertical bars, 1 pt gaps, corner radius 0.5; total 10 × 24 pt (row height − 4) | 8 segments, radius 1, `VUMeterWidth` 8 × `VUMeterHeight` 28 | match. M3 spec: 8 rounded pills. | — |
| Thresholds | dBFS `[-40, -30, -20, -14, -10, -6, -3, 0]`, converted to linear amplitude with 10^(dB/20); a bar lights when level ≥ its threshold | same (`VUMeterBallistics`) | match | — |
| Colours | Bars 0–3 green (0.20, 0.78, 0.40) · 4–5 yellow (0.95, 0.75, 0.20) · 6 orange (0.95, 0.50, 0.20) · 7 red (0.90, 0.25, 0.25); unlit = primary at 15 %; muted = primary at 35 % (applied to lit bars) | Same bands; M3 harmonised semantic colours | match | — |
| Peak hold | Peak bar stays 0.5 s, then decays about 24 dB over 2.8 s (0.012 linear per frame at 30 fps), animated linearly over 0.05 s. The peak bar is drawn only while peak > level. | 0.5 s hold, 24 dB / 2.8 s decay in dB | match (dB-linear vs amplitude-linear decay; not visible in practice) | — |
| Muted look | `isMuted: muted \|\| volume == 0` → lit bars and the peak bar are drawn in **muted grey**, so the user sees "this app is playing but silenced". | `AppRowViewModel.UpdateMeter` feeds level **0** when muted, so all bars are unlit and the muted colour never shows. `AppRowViewModel.cs:257` | Feed the real pre-mute peak while muted (if the engine reports it; check that `App.PeakLevel` is measured before the mute gain) and let `VUMeter.IsMuted` (bound to `IsSilent`) colour the bars. If the engine only has a post-mute peak, document that and keep the meter blank. | P2 |

## 9. Volume slider and wheel — upstream `Components/LiquidGlassSlider.swift`, `ScrollWheelStep.swift`, `ScrollWheelStepModifier.swift`

| Element | Upstream (exact) | Ours (current) | Gap / action | Pri |
|---|---|---|---|---|
| Track | 4 pt capsule track (`sliderTrack` = primary at 15 %) with an accent fill (minimum width = track height). Optional unity marker (1.5 × 8) at the midpoint, **off** in the popup. Control height 10. | LiquidGlassSlider, being replaced by `M3Slider` (16 dp track, stops, handle) | M3 restyle by spec; no parity constraint on the look | — |
| Thumb | Visible only on **hover or drag** (otherwise opacity 0.01 but still interactive) | Thumb fades on hover (`HoverFadeDuration`) | match. With `M3Slider` the handle is always visible per M3, which is acceptable. | — |
| Editing callbacks | `onEditingChanged(true/false)` lets rows freeze external syncs while dragging | `DragStarted` / `DragCompleted` | match | — |
| Wheel, mouse | Each mouse-wheel notch = **±10 units × span/200 = ±5 %**, regardless of acceleration. Direction honours "natural scrolling". Applies only while hovered. The event is consumed (the popup does not scroll). | Notch = `VolumeWheelStep` 0.05; Shift ×2; event handled | match (Shift ×2 is a Windows extra) | — |
| Wheel, touchpad | Precise deltas are applied **continuously**: value += delta × span/200 (a 200 pt swipe ≈ full range). The momentum tail after a flick is ignored. | Fractional deltas accumulate into **whole 5 % steps** | Optional: apply precise touchpad deltas continuously (`value += delta/120 × 0.05` without truncating) for smooth trackpad feel. | P3 |

## 10. Percentage editing — upstream `Components/EditablePercentage.swift`

| Element | Upstream (exact) | Ours (current) | Gap / action | Pri |
|---|---|---|---|---|
| Display | "*N*%" in `percentage` font: **11 pt medium, monospaced**, secondary colour; primary colour on hover. Width 40, right-aligned. Hover: 8 % primary rounded fill (radius 4) and a hand cursor. Accessibility: button, **"Edit volume percentage"**. | 12 pt proportional; hover fill; tooltip "Click to type a volume"; dims to 0.6 when muted; editor named "Volume percent" | Use tabular figures (the M3 spec says percentages use tabular figures). Set the label's Narrator name to "Edit volume percentage". Add the hand cursor. Muted dimming is an extra; keep it. | P3 |
| Mouse edit | Click → inline text field pre-filled with the value, focused on the next run loop. Editing look: accent text, accent 12 % fill, accent 40 % 1 pt border, padding 6×2 (ease-out 0.15 s). **Enter commits only if the parsed value is within 0–100; otherwise the value is unchanged.** "%" is stripped. **Esc or a click outside cancels (no commit).** Leaving editing hands keyboard focus back to the popup's nav anchor. | Inline TextBox, `MaxLength` 4. Enter commits. **Focus loss commits.** Values are **clamped** (999 → 100); overflow → maximum. `NumericEntry.TryParse` | Make click-outside / focus loss **cancel**, and **reject** out-of-range input instead of clamping. Apply the accent editing style. After the editor closes, return focus to `KeyboardSink`. | P2 |
| Keyboard entry | When the row has keyboard selection, typing digits starts a popup-owned buffer (no text box; focus stays on the anchor). The row's % shows the buffer + "%" in the **editing style** (accent pill). Up to **4** digits; Backspace deletes (empties → cancel); Enter commits if within 0–100; Esc cancels. A mouse edit cancels any keyboard buffer on that row. | `PopupKeyboardNavModel` digit buffer shown through `PercentText`. **3 digits max**, and values > 100 are rewritten to "100" while typing; commit clamps. No editing style. | Show the editing style (accent pill) while `DigitBuffer != null`. Out-of-range: decide whether to reject (upstream) or keep the "100" cap (ours). Upstream rejects 101–9999 at commit, so the volume stays unchanged. | P3 |

## 11. Boost — upstream `Components/BoostChevrons.swift`, `Models/BoostLevel.swift`

| Element | Upstream (exact) | Ours (current) | Gap / action | Pri |
|---|---|---|---|---|
| Levels | 1x → 2x → 3x → 4x → 1x (click cycles); per-app; inactive apps too | same (`CycleAppBoost`) | match | — |
| Visual | **Always three** `chevron.compact.up` (12 pt heavy) stacked bottom→top with −2 spacing. Lit count 0/1/2/3 for 1x–4x; lit = accent, unlit = primary at **15 %** (25 % on hover). `.snappy(0.2)` on level change. | Chevrons are **collapsed** when not lit (1x shows only the button area); "Nx" label; accent while boosted; dimmed (0.45) without Full DSP | Render all three chevrons; unlit ones faint (M3: `onSurfaceVariant` at 38 %, 50 % on hover). Animate lit changes. | P2 |
| Tooltip / name | Tooltip **"Volume boost: *2x*"**, accessibility name **"Volume boost *2x*"** | Tooltip "Boost 2x (click for 3x)", or "Boost 2x — *requires Full DSP*". Narrator "Boost 2x". | Change to "Volume boost: 2x"; keep the Tier B suffix when unavailable. | P3 |
| Tier B | n/a | Dimmed with an explanatory tooltip | Windows extra; keep | — |

## 12. Device picker (per app) — upstream `Components/DevicePicker.swift`, `Components/ModeToggle.swift`

| Element | Upstream (exact) | Ours (current) | Gap / action | Pri |
|---|---|---|---|---|
| Trigger (app rows) | Icon-only 28 × 28, radius 6. Fill: primary at **12 %** while open, **8 %** on hover, clear otherwise. Tooltip = trigger text. **Single + following the default → `globe`.** Single + routed → that device's icon (fallback `speaker.wave.2`). **Multi with ≥ 1 valid → first device's icon with a count capsule** (9 pt semibold, white on accent, bottom-right, offset 4, 3). Multi with 0 valid → `hifispeaker.2.fill`. `DevicePicker.swift:102-176, 262-290` | Glyph: Multi stack / routed device glyph / **speaker** when following the default; a count badge whenever Multi has ≥ 1. Tooltip "Output: …" | Following default → Material `language`/globe glyph. Multi → first device glyph + badge (not the generic stack); the stack only when 0 valid. Tooltip = trigger text: "System Audio", the device name, the single Multi device's name, or "*N* devices" (drop the "Output: " prefix, or keep it as a Windows extra). | P1 |
| Popover | Width **210**, radius 8, menu material with a 0.5 pt border. Header: `ModeToggle` (padding 6/6/4), then a divider. Below, a list in a scroll view (max height 220, rows 26 high, spacing 2, padding 6 × 5, indicators hidden). | Flyout width 260 with `SegmentedPill` (Single/Multi), separate Single list and Multi check list, "OUTPUT DEVICES" header, Multi footnote "Up to 8 devices play in sync.", Tier B callout | Restructure: **one** list in both modes (see next rows). The Windows extras (8-device cap note, Tier B callout) are fine below the list. | P2 |
| Mode toggle | Two equal segments **"Single"** / **"Multi"**, each with a radio glyph (`checkmark.circle.fill` accent / `circle` tertiary) and a label (11 pt; medium when selected). Selected fill = accent at 15 %, hover = `hoverSurface`. Spring (0.25, 0.8). Mode states are independent (switching does not copy selections). | `SegmentedPill` "Single"/"Multi", tooltips "Play on one device" / "Play on several devices at once" | M3 `M3SegmentedButtonGroup` with `ShowCheckmark` covers this. | — |
| First row | Always **"System Audio"**, glyph `globe`, subtitle **"Follows macOS default"** → say **"Follows Windows default"**. In **Multi** mode the row is still listed but **disabled** (quaternary text, 0.4 icon opacity) with the subtitle **"Not available in multi mode"**. | Single list only: title = `FollowsDefaultLabel` **"System Audio (Follows Windows default)"**, glyph Speaker, subtitle = the current default device's name. Not shown in Multi. | Title "System Audio", subtitle "Follows Windows default" (the default device's name may follow after " · "), globe glyph. Show it disabled in Multi with "Not available in multi mode". | P1 |
| Device rows | Leading indicator, 16 wide: Single = `checkmark` (accent, semibold) when selected, blank otherwise. Multi = `checkmark.square.fill` (accent) / `square` (tertiary). Then the icon (16), the name (1 line), and a trailing **`star.fill` (9 pt tertiary) on the system default device**. Hover fill = accent at 15 %, radius 5. | Check glyph; subtitle **"Default"** text under the default device; Multi uses CheckBoxes | Replace the "Default" subtitle with the trailing ★ (Material `star`, FILL 1). | P2 |
| Selection | Single: picking a row applies it and **closes** the popover (ease-out 0.15 s). Multi: picking toggles membership and the popover **stays open**. | Single closes (`OnSingleChoiceClick`). Multi stays open. Max 8 (Windows engine limit, unchecked boxes disabled at 8). | match. The cap is a Windows extra. | — |
| List contents | All output devices in priority order (the popup's filtered `sortedDevices`, so hidden devices are excluded unless they are the default) | Hidden devices are excluded unless default, routed or Multi-selected | match (ours is safer) | — |

## 13. Mute button — upstream `Components/MuteButton.swift`, `MenuBar/MenuBarIconState.swift` (`VolumeBucket`)

| Element | Upstream (exact) | Ours (current) | Gap / action | Pri |
|---|---|---|---|---|
| Output glyphs | Muted: `speaker.slash.fill`. Unmuted, by level fraction: < 0.01 `speaker.fill`, < 0.34 `speaker.wave.1.fill`, < 0.67 `speaker.wave.2.fill`, else `speaker.wave.3.fill`. An invisible `speaker.wave.3.fill` reserves the width so the button doesn't jump. Rows pass `isMuted: muted \|\| pct == 0`, so the muted glyph shows at 0 %. | `Glyphs.SpeakerForVolume`: 0 % → Volume0, ≤ 33 → 1, ≤ 66 → 2, else 3; muted glyph only when `IsMuted` | Bind `IsMuted` to `IsSilent` (rows). Bucket edges: upstream 34 % → wave1 vs ours 34 % → wave2. Align them to < 34 / < 67. Use a fixed-width glyph box. | P2 |
| Input glyphs | `mic.fill` / `mic.slash.fill` | `Glyphs.MicrophoneFor` | match | — |
| Colour | Muted = **system red at 0.85** (`mutedIndicator`). Hover = primary at 0.9. Default = primary at 0.7. | Muted = `FineTuneMuteRedBrush`; default foreground otherwise | M3: muted = `error`. Add the hover colour change. | P3 |
| Motion | **Pulse**: scale 1.1 for 0.25 s on every mute change (spring 0.25 / 0.5). **Press**: scale 0.9 (spring 0.2 / 0.6). Hover colour ease-out 0.12 s. | none | Add with `M3Motion.AnimateScale` (`FastSpatial`). `M3IconButton` `IsDestructive` gives the error colour. | P3 |
| Tooltips | Output: **"Mute"** / **"Unmute"**. Input: **"Mute microphone"** / **"Unmute microphone"**. | "Mute" / "Unmute" for both | Microphone texts when `IsInput` (tooltip **and** Narrator name). | P2 |

## 14. Footer — upstream `MenuBarPopupView.swift:348-383`

| Element | Upstream (exact) | Ours (current) | Gap / action | Pri |
|---|---|---|---|---|
| Donate | `Label("Donate", heart)`, 12 pt medium, **tertiary** at rest. On hover the icon becomes **`heart.fill`** and the colour **system pink** (ease-out 0.12 s). Opens `https://ko-fi.com/ronitsingh10`. Accessibility name and tooltip **"Donate to FineTune"**. | Always a filled heart in mute red; tooltip **"Support FineTune on Ko-fi"**; Narrator **"Donate"** | Outline heart (Material `favorite`, FILL 0) in `onSurfaceVariant`, switching to FILL 1 in pink/`tertiary` on hover. Tooltip and Narrator name "Donate to FineTune". | P3 |
| Quit | Button text **"Quit"** followed by a tertiary **"⌘Q"** key hint (6 pt gap), caption font, secondary colour, glass capsule (hover border, scale 1.02 hover / 0.97 press). Accessibility name **"Quit FineTune"**, tooltip **"Quit FineTune (⌘Q)"**. | "Quit", tooltip "Quit FineTune (Ctrl+Q)", Narrator "Quit FineTune"; Ctrl+Q works (`PopupNavKey.Q`) | Add the inline tertiary **"Ctrl+Q"** hint inside the button. M3: tonal/outlined small button. | P3 |

## 15. Keyboard navigation — upstream `MenuBar/PopupKeyboardNavModel.swift`, `MenuBarPopupView.swift:1195-1441`

| Behaviour | Upstream (exact) | Ours (current) | Gap / action | Pri |
|---|---|---|---|---|
| Row order | Devices of the **current tab**, then apps (`displayableApps` order). **Empty in edit mode** (no keyboard nav while editing). Entering edit mode clears the selection. | `_navRows` = DeviceRows + AppRows, also in edit mode | In edit mode, set the nav rows to empty and call `Nav.ClearFocus()` when entering (otherwise ←/→ and M act on edit-mode rows whose controls aren't shown). | P2 |
| Wake | The first recognised key (arrows, Return, Space, Tab, M, digit) sets "engaged" and selects the **default device of the current tab** (else the first row). ↑/↓ wake **without moving**. Action keys wake **and** act on that row in the same keypress. No highlight is drawn before the first key. | `Move` wakes onto the default without moving; `EnsureFocus` for the action keys | match | — |
| Mouse vs highlight | Mouse actions never set the keyboard selection; the highlight is keyboard-only | Mouse `ToggleMute` / `ToggleEQ` / `SetDefault` call `Nav.Focus(this)`, so clicking with the mouse lights up the keyboard highlight | Keep the focus bookkeeping if it's needed, but don't show `IsKeyboardFocused` until a nav key has been pressed (add an `IsEngaged` flag to the nav model). | P3 |
| ↑ / ↓ | Previous/next; stops at the ends (no wrap); the key is ignored at the end | Clamped, still handled | match | — |
| ← / → | Step = `volumeHotkeyStep.sliderDelta` (1/8, 1/16, 1/32, 1/64), **Shift = 2×**. App rows: `next = clamp(slider + delta)` on the perceptual slider, **no grid snapping**. Mute edges: going up while muted → unmute. Going down while muted → **unmute unless the result is silent**. Going down to ≤ 0.001 while unmuted → mute. Device rows: plain clamp, no mute changes. | `VolumeState.Stepped` **snaps to the step grid**; going down while muted keeps it muted; device rows also get the auto-mute edge | Decide: grid snapping is a deliberate Windows choice (it matches the media-key behaviour). If you keep it, document it. To match upstream: unmute when stepping down while muted and the result is > 0, and don't auto-mute device rows. | P3 |
| Return / Space | Device: set default (input: lock), then **close the popup**. App: toggle EQ (spring 0.35/0.85), no scroll. | same; app toggle also scrolls to centre | match | — |
| Tab | Only when a **device** row is selected: switch Output ↔ Input. Selection moves to the new tab's default device. | same | match | — |
| M | Toggle mute of the selected row (apps: engine `toggleMute`; inactive apps: settings) | same | match | — |
| Digits | §10 keyboard entry. Ctrl/Alt/Cmd combinations are excluded. Key repeat is ignored for digits. | same, plus numpad digits | match (see the §10 4-digit vs 3-digit note) | — |
| Return when a text field has focus | Yields to the text field (its own submit) | `OnRootPreviewKeyDown` skips keys owned by inline editors | match | — |

## 16. Edit mode inside the popup (composition only) — upstream `MenuBarPopupView.swift:507-547, 766-842, 1024-1133`, `Rows/AppEditRow.swift`, `Rows/DeviceEditRow.swift`, `Rows/PairedDeviceRow.swift`

The edit-row internals (priority field, icon picker, inspector) are covered in their own parity doc. These composition gaps belong to the popup:

| Behaviour | Upstream (exact) | Ours (current) | Gap / action | Pri |
|---|---|---|---|---|
| Enter edit mode | Snapshot of the **full** priority list for the current tab (hidden devices included). The selection is cleared. | Rows rebuilt from `Coordinator.Devices(flow)` | match (plus the §15 nav clearing) | P2 |
| Switching tab while editing | **Saves and exits** edit mode (`onChange(of: showingInputDevices)` → `exitEditModeSaving`) | Stays in edit mode and rebuilds for the other tab (`SelectedTabIndex` setter) | In the `SelectedTabIndex` setter: `if (_isEditMode) IsEditMode = false;` | P2 |
| Devices change while editing | Merged: removed devices dropped, existing ones refreshed, reconnecting ones inserted before the first saved priority successor that is present (`priorityInsertionIndex`), animated with spring 0.3/0.8 | Full rebuild from Core's priority order | Functionally equivalent. Add the M3 reorder animation. | P3 |
| Paired Bluetooth (output tab only) | BT off → caption **"Turn on Bluetooth to connect devices"** only (**no** "Paired" header). BT on → **"PAIRED"** header **only if** there are paired devices whose **name** is not already in the connected list. | The "PAIRED" header shows whenever the section is visible, **including when BT is off** (`ShowPairedSection` = … `\|\| !_isBluetoothAvailable`); filtered by `IsConnected`, not by name | Hide the header when BT is off; also filter out paired entries whose name matches a connected output (timing desync). | P2 |
| Paired row | Badge (unselected) at 0.5 opacity while connecting, name in secondary while connecting; error = `exclamationmark.triangle.fill` + message (caption, tertiary, 1 line) **before** the button; spinner in place of the "Connect" button; **no "Connecting…" text** | `Connecting…` text, ProgressRing, badge 0.8 | Text is acceptable; add the 0.5 badge dim and the warning icon. | P3 |
| App edit grid | 2 columns. **Visible apps** (active + pinned) with pin and eye buttons → Divider → **"Ignored"** header → ignored apps **sorted A→Z (case-insensitive)**, built from the settings ignored list (they may not be running), eye button **only** (no pin). Ignored: icon 0.4, name secondary. Tooltips **"Pin app"/"Unpin app"**, **"Ignore app"/"Stop ignoring"**. Pin hover scale 1.1, pinned = accent. | One mixed grid over `AppRows` (no section split; ignored apps only if known to Coordinator); pin always shown; tooltips "Pin app (keep it listed when not running)" / "Unpin app", "Ignore app (FineTune leaves it alone)" / "Stop ignoring app"; one `RowOpacity` | Split into two grids with the divider and the "Ignored" header; source the ignored list from settings; hide the pin for ignored apps; use the exact tooltip texts (the long ones can become Narrator help text). | **P1** |
| Device edit row (popup-level) | Hidden + not default → header opacity **0.5**. Inspector only for **output** devices (Input tab: toggling expand is ignored). Tooltips: hide **"Cannot hide the default device"** / **"Show in main view"** / **"Hide from main view"**; inspector **"Device inspector"** ↔ **"Close device inspector"**; name tooltip = **device UID**; tapping the name toggles the inspector. Inspector lives **inside** the row card (as in §6). | `RowOpacity` 0.6 on the whole row incl. inspector; hide tooltips "The default device is always visible" / "Show device" / "Hide device"; inspector "Device details" (static); name tooltip = name; inspector shown below the card; inspector also offered for inputs | Change the texts. Dim only the header, to 0.5. Put the inspector inside the card. Decide on the input inspector (upstream: none). | P2 |

## 17. Ordered fix list for UI engineers

**P1 (normal use)**
1. `IsSilent = IsMuted || VolumePercent == 0` on `AppRowViewModel` and `DeviceRowViewModel`. Bind the mute glyph, the VU muted colour, the slider dim (0.5) and the % colour to it (§3.2, §6, §8, §13).
2. Unmute from 0 %: apps restore **100 %**, devices and microphones restore **50 %**, and only clear mute if it is set (§3.2, §6).
3. Expanded EQ panel **inside** the app row card, card highlighted while expanded, fade + scale 0.98 transition (§6). Do the same for the device inspector (§16).
4. Apps header "*N* ignored" counter, and the empty state "No apps playing audio" + icon + "*N* ignored · edit to manage" (§5).
5. Routing subtitles "Multi" / "Multi · *Name*" / "Multi · *N* devices", counting only connected devices (§6; Core `UpdateRoutingSubtitle`).
6. DevicePicker: globe glyph when following the default, a "System Audio" / "Follows Windows default" row that stays visible but disabled in Multi, and a multi trigger showing the first device's glyph + count (§12).
7. Edit-mode app grid split into visible / "Ignored" (A→Z, from settings, no pin) (§16).

**P2**
8. Header status: two icon+name pairs, middle ellipsis, "No Output" / "No Input" (§2).
9. Texts: "Reorder devices"/"Done reordering"; "Output Devices"/"Input Devices"; "AutoEQ correction"/"Close AutoEQ"; "Mute microphone"/"Unmute microphone"; "Open *App*" (§2–§6, §13).
10. EditablePercentage: click-outside cancels, out-of-range is rejected, focus returns to `KeyboardSink` (§10).
11. Hidden-device empty-list fallback (§3.1). Exit edit mode on tab switch; no keyboard nav in edit mode (§15, §16).
12. BoostChevrons: always three chevrons with faint unlit ones (§11). Inactive row: whole header at 0.6 (§7).
13. EQ toggle: 0.4 s debounce, scroll the row's top to the viewport top on mouse expand (§5).
14. Paired section: hide the header when BT is off, filter by name (§16). VU: show the muted colour with the live level (§8).

**P3**
15. Dividers; hidden scroll bar; mute pulse/press motion; EQ and inspector glyph rotation; Donate heart hover; "Ctrl+Q" hint; "Close Equalizer" casing; "Volume boost: *Nx*" tooltip; tabular-figure percentages; keyboard-entry accent pill; smooth touchpad wheel; mouse clicks must not show the keyboard highlight (§1, §6, §9–§15).

## 18. Windows-only behaviour to keep (not regressions)

- Tier B (driverless) dimming and callouts on Boost, Multi routing and AutoEQ.
- "No output devices" / "No input devices" captions.
- "Not running" status line on pinned inactive apps.
- "Disconnected device · using default" routing subtitle.
- The 8-device Multi cap and its note.
- Shift ×2 on the wheel.
- Typing a percentage unmutes.
- Ctrl+Q inside the popup.
- The footer pinned outside the scroll area.
- Numpad digits.
