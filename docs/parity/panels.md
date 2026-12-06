<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh. -->
# Parity audit: panels (EQ, presets, AutoEQ, edit mode, device inspector, paired Bluetooth, keyboard navigation)

Audit date: 2026-12-06. Upstream is `ronitsingh10/FineTune@main`. Every upstream path below is relative to `FineTune/` in that repo.
Ours is the working tree of `C:\FineTune-Windows` (base `97d8ff9` plus the uncommitted redesign work). Other agents were still
editing some of these files while this audit ran, so line numbers can move. Search by the member names given here.

Scope: the upstream EQ panel and its presets and user presets, the AutoEQ picker (search and import), edit mode (priority,
hide, pin/ignore, icon picker), the device inspector, paired Bluetooth devices and the popup keyboard navigation model.
`docs/UI_PARITY.md` covers the rest of the app at a higher level. This file goes deeper on these panels, and where the two
disagree this file wins for the panels above.

What "parity" means here: function, structure, text, states, tooltips, empty states, behaviours and motion intent. Visual
style follows the Material 3 Expressive spec (`docs/superpowers/specs/2026-12-06-material-expressive-jam-room-design.md`).
SF Symbol names are given so you can pick the nearest Material Symbols Rounded glyph. Read "macOS popover" as "WinUI Flyout",
"⌘" as "Ctrl" and "NSOpenPanel" as "FileOpenPicker".

Status: **match** = nothing user-visible is missing. **partial** = it exists, but the listed items are missing or different.
**missing** = there is no counterpart. Priority: **P1** = users meet it in normal use or it is a behaviour bug. **P2** = a visible
gap in a secondary flow. **P3** = polish.

---

## 0. Summary table

| # | Upstream view / model | Ours | Status | Top gaps |
|---|---|---|---|---|
| 1 | `Views/EQPanelView.swift` | `Components/EQPanel.xaml(.cs)`, `ViewModels/EQPanelViewModel.cs`, `ViewModels/EQPanelBackends.cs` | partial | A disabled EQ must block band input (ours turns the EQ back on). There is no "Preset" label. The rename pencil should sit in the header. The naming field should be inline with check/xmark icons. The save field should start empty. |
| 2 | `Views/EQSliderView.swift` | `EQPanel.xaml` band `DataTemplate` + `Components/LiquidGlassSlider` (to become `M3VerticalSlider`) | partial | The dB bubble should show only while dragging, as an integer "+3dB". The "Hz" second label line, the 5 tick marks on each side and the continuous values are missing. |
| 3 | `Views/Components/EQPresetPicker.swift` + `GroupedDropdownMenu` in `Views/Components/DropdownMenu.swift` | `EQPanel.xaml.cs` `RebuildPresetList()` | partial | "My Presets" should be at the TOP and hidden when empty. Delete should be a hover-revealed xmark. Rename does not belong in the row. The flyout should scroll the selection into view. |
| 4 | `Models/EQPreset.swift` | `src/FineTune.Core/Models/EQPreset.cs` | match | Verified: the 20 presets, 5 categories, display names and all 200 gains are identical. |
| 5 | `Models/UserEQPreset.swift` + `Settings/SettingsManager.swift` (`getUserPresets`, `createUserPreset`, `updateUserPreset`, `uniquePresetName`, `deleteUserPreset`) | `Core/Models/UserEQPreset.cs`, `AudioEngineCoordinator.SaveUserEQPreset/RenameUserEQPreset/DeleteUserEQPreset` | partial | Presets should be ordered newest-first. Duplicate names should get Finder-style "Name (2)" suffixes. An empty name should become "Untitled". Applying a user preset should keep the app's EQ on/off state. |
| 6 | `Views/Components/AutoEQPicker.swift` | `Components/DeviceRow.xaml` `AutoEQButton` + `AutoEQFlyout`, `DeviceRow.xaml.cs` `OnAutoEQFlyoutOpening` | partial | The tooltip text and the 4 icon colour states differ. Selecting a profile should close the flyout. Width should be 260. |
| 7 | `Views/Components/AutoEQSearchPanel.swift` | `Components/AutoEQSearchPanel.xaml(.cs)`, `ViewModels/AutoEQPickerViewModel.cs` | partial (major) | Missing: the status zone (profile card, empty-state card, loading card), the remove xmark (instead of a "No correction" row) and the browse-zone empty and error texts. Also missing: favorites-first results with a divider, the result count label, ↑/↓/Enter list navigation, the per-row spinner, the 150 ms debounce, 3 s auto-clearing errors and hover-only stars. |
| 8 | `Audio/AutoEQ/AutoEQProfileManager.swift` (`search`, `importProfile`) | `Core/Services/AutoEQProfileManager.cs`, `Core/Services/AutoEQSearch.cs` | partial | `Search` returns no total count. Favorites are not sorted A–Z. Some score constants differ. |
| 9 | `Views/Rows/DeviceEditRow.swift` (+ private `EditablePriority`) | `Components/DeviceRow.xaml` `EditLayout`, `Components/EditablePriority.xaml(.cs)`, `ViewModels/DeviceRowViewModel.cs` | partial | Missing: name tap toggles the inspector, the name tooltip showing the device ID, the hide tooltips and colours, a hidden-row opacity of 0.5, inspector for output devices only, and the info↔xmark rotate animation. Priority: clicking outside should cancel (ours commits). |
| 10 | `Views/Components/DeviceIconPicker.swift` + `Models/DeviceIconCatalog.swift` | `Components/DeviceIconPicker.xaml(.cs)` (12-tile `Glyphs.DeviceIconGallery`); a catalog already exists in `DesignSystem/M3Glyphs.cs` (`DeviceIconCatalog`) but is unused | partial (major) | Missing: search, "Suggested" plus 5 category sections, a 6-column grid, the current-icon highlight, "No matching icons" and "Restore Default". The flyout should stay open after a pick. The pencil hover badge is missing. |
| 11 | `Views/Sheets/DeviceDetailSheet.swift` + `Views/Rows/DeviceInspector/*` | `Components/DeviceDetailPanel.xaml(.cs)`, `ViewModels/DeviceInspectorViewModel.cs` | partial | Missing: the picker-only-when-settable rule, the "24-bit PCM" format row (hidden when unknown), the hog row naming the owning process and PID, the exact error text with a 3 s auto-clear and the callout text. The toggle should hide when the auto tier is Software. The badge should always read "Auto: …". |
| 12 | `Views/Rows/PairedDeviceRow.swift` + `Audio/Monitors/BluetoothDeviceMonitor.swift` | `Components/PairedDeviceRow.xaml(.cs)`, `ViewModels/PairedDeviceRowViewModel.cs`, `Services/BluetoothDeviceMonitor.cs`, `TrayPopupViewModel.RebuildPairedRows` | partial | Missing: the "Connection timed out" text, a 4 s error auto-clear, the inline error styling, the dimmed badge while connecting and the filter that drops connected names. |
| 13 | `Views/Rows/AppEditRow.swift` + `MenuBarPopupView.appEditModeContent` | `Components/AppRow.xaml` `EditLayout`, `AppRowViewModel` pin/ignore, `TrayPopupWindow.xaml` `AppsGrid` | partial | Ignored apps need a separate A–Z "Ignored" section. Pin should be hidden for ignored apps. The "N ignored" captions are missing. |
| 14 | `Views/MenuBar/PopupKeyboardNavModel.swift` + `MenuBarPopupView.handleKeyPress/handleEscape` | `ViewModels/PopupKeyboardNavModel.cs`, `TrayPopupViewModel` (`IPopupNavHost`), `TrayPopupWindow.OnRootPreviewKeyDown` | partial | Navigation must be off in edit mode. Digit entry must swallow every other key. Values out of range must be rejected (ours clamps to 100). |
| 15 | Edit-mode orchestration in `MenuBarPopupView.swift` (`toggleDevicePriorityEdit`, `exitEditModeSaving`, `mergeDeviceChanges`) | `TrayPopupViewModel.IsEditMode`, `CommitDeviceOrder`, `MoveDeviceRow` | partial | The edit button tooltips differ. Switching tabs should leave edit mode. Saving on every move is an accepted deviation (see §9.3). |

---

## 1. EQ panel — `Views/EQPanelView.swift` → `Components/EQPanel.xaml(.cs)` + `ViewModels/EQPanelViewModel.cs`: **partial**

### 1.1 Upstream structure (top to bottom)
1. Recessed card: `RoundedRectangle(cornerRadius: 10)` filled with `recessedBackground`, inner padding 12 horizontal / 10 vertical,
   VStack spacing 12. Ours uses `FineTuneRecessedCardStyle`, which matches. M3: `surfaceContainerHighest`, radius large (16).
2. **Header row**, from left to right:
   - An **EQ switch** (`Toggle`, scaled to 0.7) followed by the text **"EQ"**. Upstream puts the switch left of the label; ours has "EQ" then the switch. Either order is fine, but put the switch first to match.
   - **Middle slot**, one of four:
     - the rename field, when renaming;
     - the save field, when saving;
     - otherwise a spacer plus a **rename button** (SF `pencil`, size 12, tooltip **"Rename preset"**, a11y "Rename current preset"), shown when the current curve matches a user preset;
     - or a spacer plus a **save button** (SF `plus.circle`, size 13, tooltip **"Save current EQ as preset"**, a11y "Save current EQ curve as a new preset"), shown when the curve is custom.
   - The middle slot cross-fades between these with `.blurReplace + opacity` (quick animation).
   - **Right**: the caption **"Preset"** (secondary text), then the preset dropdown, 100 wide (popover 170 wide, max height 320). The trigger shows the selected preset's name, or **"Custom"**.
3. **Bands row**: 10 `EQSliderView`, each 26 × 100, spread evenly. When the EQ is off, the row is at **opacity 0.3 with hit-testing disabled**, animated with easeInOut 0.2 s.

### 1.2 Gaps

| # | Item | Upstream | Ours | Fix | P |
|---|---|---|---|---|---|
| 1.2.1 | Bands while the EQ is off | Opacity 0.3, **no interaction** (`allowsHitTesting(false)`) | `AvailableOpacity` = 0.45, and dragging a band **re-enables the EQ** (`EQPanelViewModel.OnBandEdited` sets `IsEnabled = true`) | Bind `ItemsRepeater.IsHitTestVisible` (and the sliders' `IsEnabled`, so keyboard and wheel are blocked too) to `IsEnabled`. Remove the auto-enable branch in `OnBandEdited`. Use opacity 0.3 (M3: also lower the track to the disabled role at 38 %). Animate the opacity over 200 ms. | P1 |
| 1.2.2 | "Preset" label | Secondary caption "Preset" left of the picker | Missing; the picker only has a tooltip | Add a `TextBlock` "Preset" (label-medium, `onSurfaceVariant`) before `PresetButton`. | P2 |
| 1.2.3 | Rename entry point | Header pencil, visible only when the curve matches a user preset; tooltip "Rename preset" | Rename icon on every user row inside the flyout | Add `CanRenameUserPreset => SelectedItem?.IsUser == true` and a header pencil button bound to `BeginRenamePresetCommand` with `SelectedItem`. Remove the in-flyout rename button (keep it only if a design call says so; upstream has none). | P2 |
| 1.2.4 | Save / rename field placement | Inline in the header, replacing the spacer. Plain text field, placeholder **"Preset name"**, font 11 medium, inside a material capsule with a hairline border. | A separate row below the header with the caption "Save Preset" / "Rename Preset" and a text "Save" button | Show the editor in header column 2 while `IsNamingPreset` (hide the picker's left part, or collapse the "Preset" caption). Drop the `NamingTitle` caption. | P2 |
| 1.2.5 | Confirm / cancel controls | Icons: SF `checkmark` (accent when the name is non-blank, tertiary and **disabled** when blank) and SF `xmark` (tertiary). Tooltips: save **"Save preset"**, rename **"Confirm rename"**, both cancels **"Cancel"**. A11y: "Confirm save preset" / "Cancel saving preset" / "Confirm rename preset" / "Cancel renaming preset". | A text "Save" button and a close-glyph button with the tooltip "Cancel" | Replace "Save" with a check icon button (M3 standard icon button, `primary` when enabled) and set the tooltips and a11y names above. | P2 |
| 1.2.6 | Initial save name | Empty field, focused (`savePresetName = ""`) | Pre-filled with "Custom", "Custom 2"… (`NextCustomName`) and selected | Start with `PresetNameDraft = ""`. Keep the focus behaviour. | P3 |
| 1.2.7 | Enter / Esc in the field | `onSubmit` commits, `onExitCommand` cancels | Enter commits, Esc cancels (`OnNameEditorKeyDown`) | match | — |
| 1.2.8 | Saved preset state | Saved with `isEnabled = true`; only the gains matter | `SaveUserEQPreset(name, gains)` | match | — |
| 1.2.9 | "Reset" text button | Not upstream | `ResetBandsCommand`, tooltip "Flat (0 dB on every band)" | Windows addition: keep it, but if header space gets tight, choosing "Flat" in the picker does the same job. | — |
| 1.2.10 | Tier B callout | Not upstream | `ShowTierBCallout` | Windows addition: keep. | — |
| 1.2.11 | Live spectrum behind the bands | Not upstream | The design spec asks for a 48-bar spectrum behind the bands (`Components/SpectrumView.cs`), but it is not placed in `EQPanel.xaml` | Owned by the spectrum feature agent. Listed here only so the EQ layout leaves a layer for it. | — |

### 1.3 Behaviours that must stay
- The preset name is derived from the curve, not stored. Upstream checks built-in presets first (exact `bandGains ==`), then user presets, otherwise "Custom". Ours (`UpdateSelection`) checks built-ins first, then user presets within ±0.01 dB. This matches; keep the built-in priority.
- Choosing a built-in preset applies `preset.settings`, which has `isEnabled = true`, so it turns the EQ on. Ours does the same (`ToSettings(enabled: true)`). match.
- Choosing a user preset is **inconsistent upstream**: the persisted path (`MenuBarPopupView.onUserPresetSelected`) copies only `bandGains` and **keeps the app's current `isEnabled`**. Ours forces enabled. Follow the persisted upstream behaviour in `EQPanelViewModel.ApplyPreset` for `EQPresetItemKind.User`: `new EQSettings(item.Gains, enabled: _isEnabled)`. P3.

---

## 2. EQ band slider — `Views/EQSliderView.swift` → band `DataTemplate` in `EQPanel.xaml`: **partial**

| # | Item | Upstream | Ours | Fix | P |
|---|---|---|---|---|---|
| 2.1 | Range | −12…+12 dB | −12…+12 | match | — |
| 2.2 | Value label | Shown **only while dragging**, floating 10 pt above the thumb, 9 pt medium monospaced digits, format `"+3dB"` / `"-4dB"` / `"+0dB"`. The value is rounded to an integer, there is no space before "dB", and 0 shows as "+0dB". | `GainText` above each band, always shown, "+3.5 dB" / "−2 dB" / "0 dB" | Show `GainText` only while that band's slider is pressed (the M3 slider "value indicator" bubble is the natural fit). Use the upstream integer format for the bubble. Keep the precise value in the tooltip (`ToolTip`) and in the a11y value. | P2 |
| 2.3 | Frequency label | Two lines: `"32"`…`"16k"` (eqLabel, secondary), then **`"Hz"`** (caption, tertiary) | One line, `Label` only | Add a second `TextBlock` "Hz" (label-small, `onSurfaceVariant` at 70 %). | P3 |
| 2.4 | Tick marks | 5 ticks of 3 × 1 pt on **each** side of the track, evenly spread over the travel, tertiary at 40 % | Centre tick only (`ShowCenterTick`) | `M3VerticalSlider`: draw 5 stop indicators (M3 "stop indicator" dots or ticks) at −12, −6, 0, +6, +12, plus the 0 dB line across the ticks (`unityMarker`, 1.5 pt). | P3 |
| 2.5 | Thumb | Knob: a themed circle with a centre dot at 35 % size and a shadow | `AlwaysShowThumb` | M3 handle. The handle narrows on press (design spec). No upstream text to match. | — |
| 2.6 | Value precision | Continuous `Float` (drag maps pixels to dB without snapping) | Rounded to 0.1 dB (`EQBandViewModel.GainDb`) | OK. 0.1 dB is not audible and keeps the persisted JSON tidy. Accepted deviation. | — |
| 2.7 | Wheel | `scrollWheelStep(range)`: a 200-pt trackpad swipe covers the whole range (sensitivity = span/200 = 0.12 dB/pt). One mouse-wheel notch is in line units. | `WheelStep="0.5"` per notch | OK. Accepted. | — |
| 2.8 | Double-click reset to 0 dB | Not upstream | `ResetValue="0"` | Windows addition: keep. | — |
| 2.9 | Keyboard | None upstream (the popup anchor owns the keys) | `KeyboardStep="0.5"` | Windows addition: keep (Narrator / keyboard users). | — |

---

## 3. Preset picker — `Views/Components/EQPresetPicker.swift` + `GroupedDropdownMenu` → `EQPanel.xaml.cs RebuildPresetList()`: **partial**

### 3.1 Upstream structure
- Sections in this order: **"My Presets"** (only when at least one user preset exists), then **"Utility"**, **"Speech"**, **"Listening"**, **"Music"**, **"Media"**. A section header is 10 pt semibold, secondary, 24 high, with a top padding of 2 for the first section and 8 for the others.
- Items are 22 high. A built-in row shows the name (1 line) and a trailing accent `checkmark` when selected.
- A user row shows the name, the checkmark when selected, then a **delete button** (SF `xmark.circle.fill`, size 10). The button is **invisible until the row is hovered** (`foregroundStyle(isHovered ? interactiveHover : .clear)`), has the tooltip **"Delete preset"** and the a11y name **"Delete preset <name>"**.
- The hovered row gets an accent fill at 15 %. Clicking applies the preset and closes the popover (easeOut 0.15). The trigger chevron rotates 180° while open (easeInOut 0.25).
- There is **no empty-state row** for "My Presets"; the section is simply absent.

### 3.2 Gaps

| # | Item | Upstream | Ours | Fix | P |
|---|---|---|---|---|---|
| 3.2.1 | User section position and title | First, titled "My Presets" | Last, titled "User Presets" (`EQPanelViewModel.UserPresetsHeader`) | Move the user group to index 0 of `PresetGroups` and rename it to "My Presets". | P2 |
| 3.2.2 | Empty user section | Hidden | Header plus the hint "Shape a custom curve, then use + to save it" | Hide it. The hint is a Windows addition and may stay only if the design keeps it; upstream has none. | P3 |
| 3.2.3 | Delete affordance | Hover-revealed `xmark.circle.fill`, deleted at once, popover stays open | Always-visible trash icon, deleted at once, list rebuilt | Show the delete button only on pointer-over or keyboard focus of the row (WinUI: `PointerEntered`/`Exited` + `GotFocus`, opacity 0→1). Tooltip "Delete preset"; a11y name "Delete preset <name>". | P2 |
| 3.2.4 | Rename in the row | None (rename lives in the header, §1.2.3) | Rename icon per row | Remove it (see 1.2.3). | P2 |
| 3.2.5 | Selected row | Accent checkmark at the trailing edge | Leading check plus semibold name | OK (M3 menu items put the check leading). Accepted. | — |
| 3.2.6 | Open position | No scroll-into-view in the grouped menu (the plain `DropdownMenu` does `scrollPosition(selected, .center)`) | Opens at the top | Optional: bring the selected item into view on `Opening` (nicer for "Movie" at the bottom). | P3 |
| 3.2.7 | Max height / width | 320 high, 170 wide | `MaxHeight` 380, `MinWidth` 220 | Either is fine. Keep 380/220 for touch targets. | — |

---

## 4. User presets data — `Models/UserEQPreset.swift` + `SettingsManager.swift` → Core: **partial**

| # | Item | Upstream | Ours | Fix | P |
|---|---|---|---|---|---|
| 4.1 | Order in the picker | `getUserPresets()` sorts by `createdAt` **descending** (newest first) | Insertion order (`AudioEngineCoordinator.UserEQPresets`, oldest first) | Sort newest-first in `EQPanelViewModel.SyncUserPresets` (or in the coordinator). `UserEQPreset` needs a `CreatedAt` (see 4.4). | P2 |
| 4.2 | Duplicate names | `uniquePresetName`: if the name exists, append Finder-style **" (2)"**, " (3)", … (on create and on rename, excluding the preset being renamed) | Duplicates allowed | Add `UniquePresetName(string, string? excludeId)` to `AudioEngineCoordinator` and use it in `SaveUserEQPreset` and `RenameUserEQPreset`. This belongs to the Core owner; it is pure logic with a unit test. | P2 |
| 4.3 | Blank name on save | Trimmed; empty becomes **"Untitled"** | Empty becomes "Custom" (`SaveUserEQPreset`). Note that the UI blocks blank commits anyway. | Change the fallback to "Untitled". | P3 |
| 4.4 | Stored fields | `id: UUID`, `name`, `settings: EQSettings` (isEnabled stored true), `createdAt: Date` | `Core/Models/UserEQPreset.cs` has `Id`, `Name`, `BandGains` and **no `CreatedAt`** (verified) | Add `CreatedAt` (JSON `createdAt`, ISO-8601) additively to the v13 schema and copy it in `Clone()`. Migration: presets without it get `UtcNow − index seconds`, so the current order survives. Core owner. | P2 |
| 4.5 | Rename of a blank name | No-op | `RenameUserEQPreset` returns false | match | — |

---

## 5. AutoEQ trigger — `Views/Components/AutoEQPicker.swift` → `DeviceRow` wand + flyout: **partial**

| # | Item | Upstream | Ours | Fix | P |
|---|---|---|---|---|---|
| 5.1 | Glyph | SF `wand.and.sparkles`, 16 pt, in a minimum touch target | `Glyphs.AutoEQ` | match (Material `auto_fix_high`). | — |
| 5.2 | Tooltip | **"AutoEQ correction"**; **"Close AutoEQ"** while open | "AutoEQ headphone correction" (static) | Use the upstream strings and switch them on `Flyout.Opened/Closed`. Keep a descriptive a11y name. | P3 |
| 5.3 | Icon colour states | open → accent; profile assigned and correction on → accent; profile assigned and correction off → default; hovered → hover; otherwise default | Accent only when `IsAutoEQActive` (`UpdateAutoEQAccent`) | Also go accent while the flyout is open. Add the hover state (M3: icon-button state layer). | P3 |
| 5.4 | Selecting a profile | Closes the popover (easeOut 0.15) after the profile resolves | The flyout stays open | After `SelectEntryAsync` succeeds, raise a `CloseRequested` event on `AutoEQPickerViewModel`; `AutoEQSearchPanel` then calls `HostFlyout.Hide()`. | P1 |
| 5.5 | Import | Closes the popover, then shows the open panel | Suspends light dismiss, runs `FileOpenPicker`, re-opens the flyout afterwards | Windows deviation, fine (the re-open shows the result or the error). | — |
| 5.6 | Width | 260 | `AutoEQSearchPanel Width="300"` | Either. Keep 300 if M3 type needs it. | — |
| 5.7 | Shown when | `device.supportsAutoEQ` and the output tab | `ShowAutoEQButton => IsOutput && SupportsAutoEQ` | match | — |
| 5.8 | Row subtitle | `autoEQSubtitle`: `name`, or `"<name> (off)"` | `AudioDevice.AutoEQSubtitle` | match | — |

---

## 6. AutoEQ search panel — `Views/Components/AutoEQSearchPanel.swift` → `AutoEQSearchPanel.xaml(.cs)` + `AutoEQPickerViewModel.cs`: **partial (major)**

### 6.1 Upstream layout (top to bottom; Divider = hairline inset 4)
1. **Status zone**, one of three states:
   - **Profile card** (a profile is selected and its info has resolved):
     - Name: `cardProfileName` type, primary when correction is on and secondary when it is off, 1 line.
     - Source below it, tertiary: **"Imported"** for imported profiles, otherwise `measuredBy`.
     - Trailing: a **star button** (`star` / `star.fill`, 11 pt, 20 × 20, scales to 1.1 on hover; a11y "Add to favorites" / "Remove from favorites") and a **remove button** (`xmark`, 9 pt medium, tertiary, secondary on hover; a11y **"Remove correction profile"**, hint "Returns to no correction state"). Remove calls `onSelect(nil)`.
     - Below them, a row of **mini toggles**: "Correction" (switch) and "Preamp" (switch), labels 10 pt.
   - **Loading card** (a profile id is selected but its info has not resolved yet): a small spinner, **"Loading profile..."** and a 1 pt border.
   - **Empty state** (no profile): a wand icon (20 pt), **"No correction active"** (11 medium, tertiary), **"Search or pick a favorite below"** (9 pt, quaternary). It sits in a **dashed** rounded border (dash 5/3) and has the a11y label "No correction active. Search or pick a favorite below.".
   - The states cross-fade (opacity).
2. Divider.
3. **Search field**: a magnifier, a plain field with the placeholder **"Search headphones..."** (a11y "Search headphones") and, when it is non-empty, a clear button (`xmark.circle.fill`, label "Clear search"). It is focused on appear.
4. Divider.
5. **Browse zone**, a list 6 rows high (row height 28, so the list is 168 tall), in one of these states:
   - Catalog loading and empty: a spinner and **"Loading headphone catalog..."**.
   - Query empty and no favorites: **"Type to search headphones"**.
   - Query empty with favorites: the header **"FAVORITES"** (9 pt bold, tracking 1.0, tertiary), then the favorites sorted **A–Z**, **excluding the selected profile**.
   - Query with no hits: **"No profiles found"**.
   - Query with hits: the results with **favorites first, then a Divider, then the rest**, followed by the **result count label**. It reads **"Showing 50 of 312 results"** when results are truncated, otherwise **"312 results"** (9 pt, tertiary, centred).
6. **Catalog error** (only when the catalog failed and is empty): `exclamationmark.triangle` plus the message, in red at 90 %.
7. Divider.
8. **Import row**: `square.and.arrow.down` plus **"Import ParametricEQ.txt..."** (a11y "Import custom profile", hint "Opens file picker for ParametricEQ.txt files"), with a hover fill.
9. **Error line** (fetch error or import error), red at 90 %, fades in and out (0.2 s).

**Catalog row** (both lists): the name (11 pt, **semibold when selected**) over `measuredBy` (9 pt, tertiary). Trailing items:
- a mini spinner while this row's profile is being fetched; otherwise
- the star, visible **only if the row is favorited or hovered or keyboard-highlighted**;
- an accent `checkmark` (10 bold) when the row is selected.

The row fill is accent at 15 % when hovered or highlighted. Hovering a row clears the keyboard highlight. The row's a11y hint is "Apply this correction profile".

### 6.2 Upstream behaviour
- The search is **debounced 150 ms**. When the debounced query changes, the highlight resets and `search(query)` runs (limit 50, with a total count).
- **Selecting a catalog row**: ignored if any fetch is in flight. Otherwise it shows that row's spinner, resolves the profile (memory → cache → network), then calls `onSelect(profile)` and closes the popover. On failure it shows **"Failed to load <name>"**, which **auto-clears after 3 s**.
- **Keyboard** (on the panel): ↓/↑ move the highlight through the navigable items without wrapping. With no highlight, ↓ selects the first item and ↑ the last. The navigable items are the results excluding the selected profile, or the favorites when the query is empty. **Return** activates the highlighted item. **Esc** dismisses the popover. The highlighted row scrolls to the centre (easeOut 0.1).
- **Import**: the panel message is **"Select an AutoEQ ParametricEQ.txt file"**, the filter is plain text and multi-select is off. The profile name is the file name without its extension. On success the profile is selected and enabled for the device. On failure the error is **"Could not read profile — check file format"**, which **auto-clears after 3 s**.
- Selecting a profile always sets `isEnabled = true` (`AudioEngine.setAutoEQProfile`). Ours does the same (`SetDeviceAutoEQProfileAsync` writes `Enabled = true`). match.

### 6.3 Gaps

| # | Item | Ours | Fix | P |
|---|---|---|---|---|
| 6.3.1 | Status zone | The "Correction" and "Preamp" switches are always visible. "Correction" is disabled with no profile and shows the profile name as its subtitle. | Add a status-zone `ContentControl` with 3 states driven by `HasProfile` / `IsProfileLoading` (new). **Card**: `CurrentProfileName` (title-small; `onSurface` when correction is on, `onSurfaceVariant` when off), `CurrentProfileSource` (new: "Imported" or `AudioDevice.AutoEQSource`), a star toggle for the current profile (new `ToggleCurrentFavoriteCommand`) and a remove icon button (new `RemoveProfileCommand` = `SelectNoCorrection`, tooltip and a11y "Remove correction profile"). Below them, an inline row with the two compact switches "Correction" and "Preamp". **Empty**: the wand icon plus "No correction active" plus "Search or pick a favorite below" in a dashed `outlineVariant` border (WinUI: `Rectangle` with `StrokeDashArray="5,3"`, radius medium). **Loading**: a `ProgressRing` plus "Loading profile...". Hide the switches in the empty state. | P1 |
| 6.3.2 | "No correction" list row | A row at the top of the list | Remove it; the remove xmark replaces it (upstream has no such row). | P2 |
| 6.3.3 | Order | Search box first, then the switches | Put the status zone first, then a divider, the search box, a divider and the list. | P2 |
| 6.3.4 | Placeholder | "Search headphones" | **"Search headphones..."** (keep the a11y name "Search headphones"). | P3 |
| 6.3.5 | Debounce | Immediate on every keystroke (`SearchText` setter → `RunSearch`) | 150 ms debounce in the VM through `IClock.Schedule` (cancel the previous schedule). This is testable with `FakeClock`. | P2 |
| 6.3.6 | Catalog loading text | "Loading catalog…" | **"Loading headphone catalog..."**, shown in the list area (min height 168) only while the catalog is not loaded **and** empty. | P3 |
| 6.3.7 | Empty query, no favorites | The list area shows only "No correction" | Show **"Type to search headphones"**, centred in the list area. | P2 |
| 6.3.8 | No results text | "No profiles match “q”" | **"No profiles found"** (ours is clearer and could stay, but use the upstream text for parity). | P3 |
| 6.3.9 | Results ordering | Score order only; favorites not hoisted; a "RESULTS" header | Partition the results so favorites come first, then put a divider before the first non-favorite. Drop the "RESULTS" header (upstream has none). | P2 |
| 6.3.10 | Result count | Missing | `AutoEQSearch.Search` must also return the total match count (§7.1). Show "Showing {shown} of {total} results" when total > shown, otherwise "{total} results" (hidden when 0). | P2 |
| 6.3.11 | Favorites list | Insertion order; includes the selected profile | Sort with `StringComparer.CurrentCultureIgnoreCase` (A–Z) and exclude `_device.AutoEQProfileId`. | P2 |
| 6.3.12 | Star visibility | Always visible on every row | Visible when `IsFavorite` or the row is pointer-over or keyboard-highlighted. Animate a 1.1 scale on star hover (M3 icon-button state layer is fine). | P3 |
| 6.3.13 | Per-row loading | A global `ProgressRing` plus "Applying…" | Add `AutoEQEntryViewModel.IsLoading`. While any fetch is in flight, ignore further selects (`guard loadingProfileID == nil`). Show a 12 px `ProgressRing` in place of the star and check on the loading row. | P2 |
| 6.3.14 | Close on select | Stays open | See 5.4. Close only after the profile resolved successfully. | P1 |
| 6.3.15 | Fetch error text and lifetime | `ex.Message` or "Couldn't download the profile. Check your connection."; it persists | On a failed fetch use **"Failed to load <name>"** and auto-clear after 3 s (`IClock`). Keep the more specific connection message only in the log. | P2 |
| 6.3.16 | Import error text and lifetime | "Not a valid ParametricEQ file: …" / "Couldn't read the file: …"; persists | Use **"Could not read profile — check file format"** for both failure kinds (append nothing) and auto-clear after 3 s. | P2 |
| 6.3.17 | Catalog error | No dedicated line | When the catalog fetch failed and no entries exist, show a warning glyph and the fetch error (needs `AutoEQProfileManager.CatalogError`, a string or null; Core owner). | P2 |
| 6.3.18 | Import picker | `FileOpenPicker`: `.txt` filter, commit text "Import", Downloads | OK. `FileOpenPicker` has no message line; the upstream message "Select an AutoEQ ParametricEQ.txt file" can't be shown. Accepted. | — |
| 6.3.19 | List keyboard navigation | Only Esc (clears the query; a second Esc closes) | Handle `Down`/`Up`/`Enter` in `SearchBox.KeyDown` (preview): keep `HighlightedIndex` in the VM over `NavigableEntries` (results minus the selected profile, or the favorites when the query is empty). There is no wrap: with no highlight, Down → 0 and Up → last. Enter activates. Pointer-over a row clears the highlight. Bring the highlighted item into view (`StartBringIntoView` with vertical alignment ratio 0.5). Keep our first-Esc-clears behaviour (Windows addition); the second Esc closes as upstream does. | P1 |
| 6.3.20 | Row visuals | Leading check column, name and subtitle | Trailing check per upstream (or keep leading per M3 list conventions, which is accepted). The selected name must be **semibold**. | P3 |
| 6.3.21 | List height | `MaxHeight="230"` | Fixed 6 rows (≈168 at 28 per row; M3 rows 40 → 240). Use a fixed height so the panel does not jump between states. | P3 |
| 6.3.22 | "Preamp" subtitle "Prevents clipping (applies to every device)" | Windows addition | Keep it as a tooltip on the compact Preamp switch in the card (the card has no space for a subtitle). | — |
| 6.3.23 | Tier B callout | Windows addition | Keep. | — |

---

## 7. AutoEQ search and import logic — `Audio/AutoEQ/AutoEQProfileManager.swift` → Core: **partial**

| # | Item | Upstream | Ours | Fix | P |
|---|---|---|---|---|---|
| 7.1 | Search result shape | `AutoEQSearchResult(entries, totalCount)`, limit 50 | A list of up to `limit` results; no total | Add `AutoEQSearch.SearchWithTotal(...)`, returning `(IReadOnlyList<AutoEQSearchResult> Results, int TotalCount)`, or an overload with `out int total`. Keep the current API for existing callers. Core owner. | P2 |
| 7.2 | Tier 1 score | 100, +50 for a prefix, +100 for an exact match, + max(0, 50 − name length) | 100, +50, +100, + max(0, 20 − (name length − query length)) | Rank order is equivalent for practical queries. Accepted, or align the constants for exact parity. | P3 |
| 7.3 | Tier 2 score | 50, +25 for a prefix, + max(0, 25 − normalized length) | 50, +25 | Add the length bonus so shorter names win ties. | P3 |
| 7.4 | Tier 3 score | Per token: substring → 40, else edit distance ≤ (len ≤ 4 ? 1 : 2) → max(1, 30 − 10·d); averaged; capped at 49 | Edit distance only; 40 + 2·tokens − 10·Σd, clamped 1…49 | Accepted (same tolerance, similar ranking). Make sure a **substring token** ("hd" in "HD 600") still matches in tier 3. | P3 |
| 7.5 | Tie-break | Score, then name (ordinal) | Score, then name length, then name, then source rank | Accepted (better). | — |
| 7.6 | Imported entries in search | `measuredBy = "Imported"` | `AutoEQCatalogEntry.Imported(name)` with `ImportedSource` | match | — |
| 7.7 | Delete imported | `deleteImportedProfile(id)` exists; no UI in upstream panels | `RemoveImported(id)` | match (no UI needed). | — |

---

## 8. Device edit row — `Views/Rows/DeviceEditRow.swift` → `DeviceRow.xaml` `EditLayout` + `EditablePriority`: **partial**

### 8.1 Upstream row (height `rowContentHeight`, inside `ExpandableGlassRow`)
1. Drag-handle glyph: SF `line.3.horizontal`, 12 medium, tertiary, 16 wide.
2. `EditablePriority`: the 1-based number, 11 semibold monospaced digits.
3. Icon button: the device icon (or a fallback `mic` / `speaker.wave.2`). On hover it shows an overlay badge (SF `pencil.circle.fill`, 9 pt, white over accent, offset +3/+3 at the bottom-right). Tooltip and a11y **"Change icon"**. Click opens the `DeviceIconPicker` popover (arrow at the bottom).
4. Name (rowName, 1 line). Its **tooltip is the device UID** (`.help(device.uid)`). Then a **"DEFAULT"** capsule when it is the default device (9 pt semibold, secondary, glassFillStrong capsule, padding 6/2). **Tapping the name area toggles the inspector** (a11y "Expand device details" / "Collapse device details").
5. Hide toggle: `eye` / `eye.slash` (11 pt). The colour is tertiary at 40 % when the device is default (and the toggle is disabled), `mutedIndicator` when hidden, otherwise tertiary. The symbol swaps with `.replace`. Tooltips: **"Cannot hide the default device"** when default, otherwise **"Show in main view"** when hidden and **"Hide from main view"** when visible. The a11y name drops the "Cannot…" variant.
6. Info button: `info.circle` ↔ `xmark`, cross-faded with rotation (info turns 0→90° and fades out; xmark turns −90→0° and fades in) on a spring (response 0.3, damping 0.75). The colour is `interactiveActive` when expanded, hover when hovered, default otherwise. Tooltip **"Device inspector"** / **"Close device inspector"**; a11y "Open device inspector" / "Close device inspector".
7. The whole header is at **opacity 0.5 when hidden and not default** (easeOut 0.2).
8. **The inspector exists only for output devices** (`onToggleExpand` returns early on the input tab). Only one device is expanded at a time (`expandedDeviceUID`). Expand and collapse use a spring (0.35, 0.85). The expanded content enters with opacity plus a 0.98 scale anchored at the top.

### 8.2 Gaps

| # | Item | Ours | Fix | P |
|---|---|---|---|---|
| 8.2.1 | Name tap toggles the inspector | A row tap in edit mode only moves keyboard focus (`DeviceRow.OnRowTapped`) | In edit mode, a tap on the name/badge area runs `ToggleInspectorCommand` when the inspector is available (8.2.6). | P2 |
| 8.2.2 | Name tooltip | The device name | The **device UID** (matches upstream and helps support). Narrator name stays the device name. | P3 |
| 8.2.3 | Hide tooltips | "The default device is always visible" / "Show device" / "Hide device" (`HiddenToolTip`) | "Cannot hide the default device" / "Show in main view" / "Hide from main view". A11y: "Show in main view" / "Hide from main view". | P3 |
| 8.2.4 | Hidden glyph colour | Default icon colour | When hidden, use the muted indicator colour (M3 `error` or `tertiary` role, design call). When disabled (default device), 38 % per M3. | P3 |
| 8.2.5 | Hidden row opacity | `RowOpacity` = `InactiveOpacity` (0.6) when hidden, bound on the whole row `StackPanel` (so it also dims the expanded inspector), and applied even to the default device | Apply 0.5 to the **header only**, and only when `IsHidden && !IsDefault`. Animate it over 200 ms. | P3 |
| 8.2.6 | Inspector for input devices | Inspector button shown on both tabs | Upstream: output only. Decision: on Windows the sample rate and format are meaningful for capture endpoints too, so **showing the inspector for inputs is acceptable, but hide the software-volume section** for inputs (it only exists for output). If the Windows engine cannot set capture formats, hide the button on the input tab instead (`ShowInspectorButton => Device.IsOutput`). | P2 |
| 8.2.7 | Info ↔ xmark animation | The glyph swaps instantly (`InspectorToggleGlyph`) | Two stacked glyphs with opacity and a rotation spring (`Material/Motion.cs` fast-spatial). | P3 |
| 8.2.8 | Inspector tooltips | Static "Device details" | "Device inspector" / "Close device inspector"; a11y "Open device inspector" / "Close device inspector". | P3 |
| 8.2.9 | Icon hover badge | Tooltip "Change icon" only | Add the pencil overlay badge on hover or focus (Material `edit`, filled, on a `primary` circle, 12 px, bottom-right). | P3 |
| 8.2.10 | Drag source | Handle only (`DragHandle` pointer capture) | Upstream lets the whole row be dragged and dropped on another row. Handle-only is the better Windows pattern (it avoids clashing with taps). Accepted. Keep the tooltip "Drag to reorder". | — |
| 8.2.11 | Single expanded inspector | `TrayPopupViewModel.OnInspectorExpanded` | match | — |
| 8.2.12 | Expand motion | `x:Load` swap | Fade plus a 0.98→1 scale from the top, under the M3 default-spatial spring. | P3 |

### 8.3 `EditablePriority` (private struct in `DeviceEditRow.swift`) → `Components/EditablePriority.xaml(.cs)`

| # | Item | Upstream | Ours | Fix | P |
|---|---|---|---|---|---|
| 8.3.1 | Display | 1-based number, 16 wide, centred. Hover: primary text plus an 8 % fill. Editing: accent text, accent 12 % fill and an accent 40 % border (radius 4). | Capsule with hover fill | OK (M3 restyle). | — |
| 8.3.2 | Start editing | Click; the field is pre-filled with the current number and focused | Tap; `BeginEdit` selects all | match | — |
| 8.3.3 | Commit | Enter. Valid 1…count and different from the current position → reorder. **Out of range → nothing happens** (and editing ends). | Enter, Tab or **focus loss** commit. `NumericEntry.TryParse(text, 1, max)` **clamps** (verified: "9" with 3 devices moves the row to 3) | In `EditablePriority.EndEdit`, parse with `int.TryParse` and commit only if 1 ≤ value ≤ Maximum. Leave `NumericEntry` alone; `EditablePercentage` relies on its clamping. | P3 |
| 8.3.4 | Click outside | **Cancels** (`ClickOutsideCoordinator`) | `LostFocus` **commits** | Make `LostFocus` call `EndEdit(commit: false)`. Enter and Tab still commit. | P2 |
| 8.3.5 | Esc | Cancels | Cancels (handled; does not reach the popup's layered Esc) | match | — |
| 8.3.6 | Cursor / a11y | Pointing-hand cursor on hover; a11y "Edit priority position" | Narrator "Priority N" | Add `ProtectedCursor = Hand` and a tooltip/HelpText "Edit priority position". | P3 |

---

## 9. Edit-mode orchestration — `MenuBarPopupView.swift` → `TrayPopupViewModel` / `TrayPopupWindow`: **partial**

### 9.1 Upstream
- Header button: `pencil` ↔ `checkmark` (the check is **bold**), with a spring (0.3, 0.75). Tooltip and label **"Reorder devices"** / **"Done reordering"**.
- While editing, the header centre text is replaced by **"Drag or type a number to set priority"** (11 pt, secondary). Ours: `DesignTokens.EditModeHint`, which matches.
- Entering edit mode copies the **full device list of the current tab, including hidden devices**. Ours does the same (`Coordinator.Devices(flow)`). match.
- **Exit and save** happens on: the button, Esc (after collapsing the inspector), **switching the Output/Input tab**, opening Settings, app deactivation (the popup closing) and device-list changes merged live (`mergeDeviceChanges`: removed devices are dropped, renamed ones refreshed, reconnecting ones inserted at their saved priority).
- Entering edit mode clears the keyboard selection and **disables keyboard navigation** (`syncOrder(isEditingPriority: true)` empties the order).
- The apps section switches to the edit grid (§10). The "N ignored" caption is hidden.

### 9.2 Gaps

| # | Item | Ours | Fix | P |
|---|---|---|---|---|
| 9.2.1 | Button tooltips | "Edit" / "Done" (`EditModeToolTip`) | "Reorder devices" / "Done reordering". The bold check maps to an M3 filled or tonal icon button while active. | P3 |
| 9.2.2 | Tab switch while editing | Stays in edit mode and rebuilds for the other flow | Upstream exits edit mode (saving first). Either set `IsEditMode = false` in the `SelectedTabIndex` setter, or keep ours deliberately. **Recommend matching upstream**, so the hint text and the paired section never refer to the wrong tab. | P3 |
| 9.2.3 | Keyboard navigation in edit mode | `RebuildNavRows` still adds every device and app row, so arrows, digits and M work while editing | In `RebuildNavRows`, leave `_navRows` empty when `_isEditMode` and call `Nav.ClearFocus()` on entering edit mode. Esc layering keeps working because `HandleEscape` does not use rows. | P1 |
| 9.2.4 | Order persistence | Every drag or priority commit persists at once (`CommitDeviceOrder` → `Coordinator.SetDevicePriorityOrder`) | Accepted deviation (nothing is lost if the process dies). Requirement: `SetDevicePriorityOrder` must keep **disconnected devices' positions** with upstream's anchor algorithm (`SettingsManager` "anchored to the last connected UID that preceded it"). The Core owner should verify this with a unit test. | P2 |

### 9.3 Accepted deviation summary
Saving priority on every change (instead of on exit) and handle-only dragging are deliberate Windows choices. Everything else above should match.

---

## 10. App edit grid — `Views/Rows/AppEditRow.swift` + `appEditModeContent` → `AppRow.xaml` `EditLayout` + `TrayPopupWindow.xaml` `AppsGrid`: **partial**

### 10.1 Upstream
- A two-column grid of **visible apps** (active plus pinned-inactive). Then, if any apps are ignored: a Divider, the header **"Ignored"** (section-header style) and a second two-column grid of the ignored apps, **sorted A–Z by display name**.
- Each cell: the icon (opacity **0.4** when ignored), the name (secondary when ignored, primary otherwise), then a **pin button** that is **hidden for ignored apps**. Pin glyph `pin` / `pin.fill`; accent when pinned (accent at 80 % on hover); scales to 1.1 on hover; tooltip **"Pin app"** / **"Unpin app"**. Then the **eye button**: `eye` / `eye.slash`, tooltip **"Ignore app"** / **"Stop ignoring"**, scales to 1.1 on hover. The cell is a hoverable row.
- Pin on a pinned-inactive app unpins it (it disappears from the grid). Eye on a pinned-inactive app ignores it (it moves to the Ignored grid).
- Normal mode: when ignored apps exist, the caption **"N ignored"** sits right of the APPS header (not in edit mode). The empty state has a `speaker.slash` icon, **"No apps playing audio"** and, when apps are ignored, **"N ignored · edit to manage"**.

### 10.2 Gaps

| # | Item | Ours | Fix | P |
|---|---|---|---|---|
| 10.2.1 | Ignored section | One grid with every app (ignored mixed in, dimmed) | Split `AppRows` in edit mode into `EditVisibleApps` (`!IsIgnored`) and `EditIgnoredApps` (`IsIgnored`, sorted with `CurrentCultureIgnoreCase`). Add a divider and the header "IGNORED" (section-header style uppercases it) plus a second `TwoColumnPanel`. Hide the header and grid when the ignored list is empty. | P2 |
| 10.2.2 | Which apps appear | Every `Coordinator.Apps` entry in edit mode | Visible grid: active plus pinned-inactive only (the same set as normal mode). Known-but-unpinned inactive apps must not appear. Ignored grid: the ignored apps. | P2 |
| 10.2.3 | Pin for ignored apps | Always visible | Collapse the pin button when `IsIgnored`. | P2 |
| 10.2.4 | Opacity | `RowOpacity` = `InactiveOpacity` for inactive or ignored | Upstream dims **only ignored** apps (icon 0.4, name secondary). Pinned-inactive apps are not dimmed in the edit grid. Keep the "Not running" subtitle (a Windows addition). | P3 |
| 10.2.5 | Tooltips | "Pin app (keep it listed when not running)" / "Unpin app"; "Ignore app (FineTune leaves it alone)" / "Stop ignoring app" | Fine as richer text. For strict parity use "Pin app" / "Unpin app" / "Ignore app" / "Stop ignoring". Keep the long versions as Narrator `HelpText`. | P3 |
| 10.2.6 | "N ignored" caption | Missing | Add `IgnoredCount` to `TrayPopupViewModel` and show `"{n} ignored"` next to the APPS header in normal mode when n > 0. | P2 |
| 10.2.7 | Empty state | "No apps are playing audio" (text only) | An icon (Material `volume_off`), **"No apps playing audio"** and, when n > 0, **"{n} ignored · edit to manage"** (caption). | P2 |

---

## 11. Device icon picker — `Views/Components/DeviceIconPicker.swift` + `Models/DeviceIconCatalog.swift` → `Components/DeviceIconPicker.xaml(.cs)`: **partial (major)**

### 11.1 Upstream
- Popover content 300 wide, padding 12.
- **Search field** at the top: a magnifier plus **"Search icons"** in a recessed rounded field (radius 7).
- A scroll area **300 high** without indicators, showing one of:
  - Empty query: **"Suggested"** (section header), then **"Headphones & Earbuds"**, **"Speakers"**, **"Computers & Displays"**, **"Microphones"** and **"Connectors & Other"**, each with a **6-column** grid (spacing 4).
  - Non-empty query: the matches in one grid (keyword or symbol substring, case-insensitive), or **"No matching icons"** (caption, tertiary, centred).
- **Cells**: the symbol at 15 pt, min height 34, radius 7. Fill: `glassFillStrong` when highlighted, `hoverSurface` on hover. A **1.5 pt accent border** marks the highlighted (current) cell. Tooltip = the symbol name; a11y = the first keyword, capitalised. Hover state is **per cell**, because the Suggested section repeats catalog icons.
- **Highlighted (current) cell**: the override if set. Otherwise the automatic symbol, **unless the automatic icon is a driver-provided image** (then no cell is highlighted).
- **Suggested** = the automatic guess for the device (name and transport) first, then a transport family list, de-duplicated. Inputs get the input guess first. Families:
  - Bluetooth: headphones, airpodspro, airpodsmax, airpods.gen3, earbuds, beats.headphones, hifispeaker.fill, headset
  - USB: headphones, mic.fill, cable.connector, amplifier, hifispeaker.fill, headset, slider.vertical.3
  - Built-in: macbook, laptopcomputer, desktopcomputer, hifispeaker, mic.fill
  - HDMI and DisplayPort: tv, display, tv.and.hifispeaker.fill, display.2, videoprojector.fill
  - AirPlay: airplayaudio, homepod.fill, homepodmini.fill, appletv.fill, tv.and.hifispeaker.fill, homepod.2.fill
  - Virtual: waveform, waveform.circle.fill, dot.radiowaves.left.and.right, music.note
  - Thunderbolt: bolt.horizontal, amplifier, cable.connector, hifispeaker.fill
  - Aggregate: speaker.wave.2.fill, hifispeaker.2.fill, waveform
  - Unknown: hifispeaker, headphones, speaker.wave.2.fill
- **Selection applies immediately and the popover stays open** for more browsing.
- **"Restore Default"** button (small, full width) at the bottom, **disabled when there is no override**. It calls `onSelect(nil)`.
- The catalog has ~85 SF Symbols in 5 categories with keywords (upstream `Models/DeviceIconCatalog.swift`).

### 11.2 Ours
A 4-column wrap grid of 12 tiles (`Glyphs.DeviceIconGallery`), an "ICON" header and an "Automatic" row with a check. The flyout closes on every pick. There is no search and there are no sections. `DesignSystem/M3Glyphs.cs` already has a Material catalog (`DeviceIconCatalog`: `Categories` with the same 5 upstream names, `All` entries with `Key`, `Label`, `Glyph`, `Category`, `Keywords`, `SegoeGlyph`, plus `Find`, `InCategory`, `Search` and `Suggestions(AudioDevice)`), and `Glyphs.GlyphForIconKey` already resolves catalog keys. **The picker simply does not use it yet.**

### 11.3 Fix list

| # | Item | Fix | P |
|---|---|---|---|
| 11.3.1 | Data source | Rebuild the flyout from `DeviceIconCatalog` (M3Glyphs) instead of `Glyphs.DeviceIconGallery`. Persist `entry.Key` through `DeviceRowViewModel.SetIconOverride(key)`. Keep the legacy 12 keys resolvable through `GlyphForIconKey` (already done). | P1 |
| 11.3.2 | Search | Add a `TextBox` "Search icons" at the top. Filter with `DeviceIconCatalog.Search(query)`; an empty query shows the sections. No hits → "No matching icons". | P2 |
| 11.3.3 | Sections | "Suggested" (`DeviceIconCatalog.Suggestions(device)`, automatic guess first) plus the 5 category headers (section-header style), each over a **6-column** grid (`ItemsRepeater` + `UniformGridLayout` `MaximumRowsOrColumns=6`) in a `ScrollViewer` of height 300. | P2 |
| 11.3.4 | Highlight | Highlight the override cell if set, else the automatic key (`M3Glyphs.AutomaticForDevice`). Use a 1.5 px `primary` border plus a `secondaryContainer` fill. Hover is per cell. Highlight every twin of a key that appears in both Suggested and its category; upstream only highlights by symbol, so both twins light up as well. | P2 |
| 11.3.5 | Stay open | Do **not** call `GalleryFlyout.Hide()` on a tile click. Update the highlight in place. | P2 |
| 11.3.6 | Restore Default | Replace the "Automatic" row with a bottom **"Restore Default"** button (M3 text or tonal button, full width), disabled when `IconOverride` is null. It calls `SetIconOverride(null)`. | P2 |
| 11.3.7 | Tile tooltips / a11y | Tooltip = `entry.Label`; Narrator name = `entry.Label`. | P3 |
| 11.3.8 | Width | 300 (6 × ~44 plus padding). | P3 |

---

## 12. Device inspector — `Views/Sheets/DeviceDetailSheet.swift` + `Views/Rows/DeviceInspector/{DeviceInspectorInfo,DeviceInspectorInfoGrid,DeviceInspectorViewModel}.swift` → `DeviceDetailPanel.xaml(.cs)` + `DeviceInspectorViewModel.cs`: **partial**

### 12.1 Upstream
- A recessed card (radius 10, padding 12/10, VStack spacing 8) with these parts in order:
  1. **Info grid**. Labels are pickerText in secondary; values are pickerText in primary, right-aligned, 1 line. Rows (`InfoGridLayout`):
     - **"Transport"**: one of `Built-in`, `USB`, `Bluetooth`, `Bluetooth LE`, `AirPlay`, `HDMI`, `Virtual`, `Other`.
     - **"Sample rate"**: a **picker only when the rate is settable AND more than one rate is available**, otherwise plain text. Format `"48 kHz"` for whole kHz, `"44.1 kHz"` otherwise, `"—"` for 0. The picker is a glass button with the current value and a `chevron.down`, opening a menu of all rates. A11y: "Sample rate: 48 kHz. Activate to change.".
     - **"Format"**: shown **only** for linear PCM with bits > 0, as `"24-bit PCM"`. Hidden otherwise (for example on Bluetooth).
     - **"Device ID"**: the UID, middle-truncated, with the full UID as its tooltip. An inline copy button follows it: `doc.on.doc` → `checkmark` (accent) for **1.5 s**, tooltip **"Copy device ID"** / **"Copied"**, a11y "Copy device ID" / "Device ID copied".
  2. **Error banner**, shown when a sample-rate write failed: `exclamationmark.triangle.fill` (muted indicator colour) plus **"Couldn't change sample rate. The device refused."** (caption, secondary). It **auto-clears after 3 s**.
  3. If another process holds the device exclusively: a **separator**, then `lock.fill` plus **"In exclusive use by <process> (PID <n>)"**, or **"In exclusive use by PID <n>"** when the name is unknown. Hidden when the owner is FineTune itself or nobody.
  4. Only if the **auto-detected tier is not Software**: a separator, then a row with the capsule **"Auto: Hardware"** / **"Auto: DDC"** / **"Auto: Software"** (always the *auto* tier), the text **"Use FineTune's software volume"** and a switch. On = pin the software tier; off = clear the override (auto-detect runs again). Under it, the callout **"Turn on only if the volume slider doesn't work. FineTune remembers this for each device."** (caption, tertiary, wraps).
- **Live refresh**: listeners on the sample rate and hog mode start when the panel appears and stop when it disappears. A successful write refreshes at once.

### 12.2 Gaps

| # | Item | Ours | Fix | P |
|---|---|---|---|---|
| 12.2.1 | Sample-rate control | A ComboBox whenever any rate is known, disabled while exclusive; "Unknown" text when none | Show the picker only when `Device.SupportedSampleRates.Count > 1` **and** the rate is settable (`AudioDevice` needs `CanSetSampleRate`, or treat "exclusive in use" as not settable). Otherwise show the formatted rate as text, with "—" for 0 instead of "Unknown". | P2 |
| 12.2.2 | Format row | Always shown, e.g. "48 kHz · 24-bit · Float · 2 ch" | Upstream: "24-bit PCM", hidden when unknown. On Windows, show **"{bits}-bit PCM"** for integer formats and **"32-bit float"** for float. Hide the row when `BitsPerSample == 0`. Drop the rate and channels from this row (the rate has its own row). Adding a separate "Channels" row is acceptable as a Windows addition. | P3 |
| 12.2.3 | Exclusive / hog row | A top callout with the generic text "Another app is using this device in exclusive mode. Format changes and FineTune processing are unavailable until it releases the device." | Move it **below** the grid, after a separator: a lock glyph plus **"In exclusive use by {process} (PID {pid})"**. This needs the engine/Core to expose the owner PID if WASAPI can provide it. If it can't, use **"In exclusive use by another app"**. Keep the current long sentence as the tooltip. | P2 |
| 12.2.4 | Error text and lifetime | `result.Describe()`, persists | **"Couldn't change sample rate. The device refused."** with the warning glyph, auto-cleared after 3 s through `IClock`. Log the `Describe()` detail. | P2 |
| 12.2.5 | Software-volume section visibility | Always shown | Hide the separator, badge, switch and callout when `Device.AutoVolumeTier == Software`. Also hide them for input devices (see 8.2.6). | P2 |
| 12.2.6 | Badge text | "Software (override)" while overridden | Always "Auto: {AutoVolumeTier}" (`AudioDevice.VolumeTierBadge` is Core-owned; add an `AutoVolumeTierBadge` property or change the UI binding). | P3 |
| 12.2.7 | Callout | Missing | Add the caption under the switch: **"Turn on only if the volume slider doesn't work. FineTune remembers this for each device."** | P2 |
| 12.2.8 | Copy feedback | A "Copied" label appears next to the copy button for 1.5 s | Swap the button glyph copy → check (accent) for 1.5 s and switch the tooltip and a11y to "Copied" / "Device ID copied". Drop the separate label (or keep it as the visible confirmation; acceptable). | P3 |
| 12.2.9 | Device ID truncation | End ellipsis | Middle truncation (`TextTrimming` has no middle mode: format it in the VM as `first 18 + "…" + last 18` when longer than 40 characters; the full text stays in the tooltip and selection). | P3 |
| 12.2.10 | Live refresh | Refreshes on visibility and on `AudioDevice` property changes | match, provided the engine raises `SampleRate` and `ExclusiveInUse` changes while the panel is open. | — |

---

## 13. Paired Bluetooth — `Views/Rows/PairedDeviceRow.swift` + `Audio/Monitors/BluetoothDeviceMonitor.swift` → `PairedDeviceRow.xaml`, `PairedDeviceRowViewModel.cs`, `Services/BluetoothDeviceMonitor.cs`: **partial**

### 13.1 Upstream
- Shown only in **edit mode, Output tab**, below the device list:
  - Bluetooth off: the caption **"Turn on Bluetooth to connect devices"** (in place of the section).
  - Bluetooth on: paired devices **minus any whose name equals a connected device in the list** (this works around a timing mismatch). If any remain, show the header **"Paired"** (section-header style, so it renders as "PAIRED") and then the rows.
- Row (`rowContentHeight`, hoverable):
  - `DeviceBadge` in the unselected state, at **opacity 0.5 while connecting**.
  - The name (secondary while connecting, primary otherwise).
  - An **inline error label** between the name and the button: `exclamationmark.triangle.fill` plus the message (caption, **tertiary**, 1 line, not wrapping).
  - Then either a **spinner** (small, min touch target) while connecting, or a **"Connect"** button (11 pt medium, material capsule with a hairline border).
- Monitor:
  - The paired list refreshes when the popup opens and when a CoreAudio device appears.
  - Connect timeout: **12 s** → **"Connection timed out"**.
  - The open call failing → **"Couldn't connect"**.
  - Errors **auto-clear after 4 s**.
  - When the device appears in CoreAudio, its connecting state clears and it leaves the paired list.

### 13.2 Gaps

| # | Item | Ours | Fix | P |
|---|---|---|---|---|
| 13.2.1 | Timeout message | Every failure becomes `BluetoothDefaults.ConnectFailedMessage` ("Couldn't connect") | A timeout (the `Task.Delay` branch wins) → **"Connection timed out"**; an explicit failure or exception → "Couldn't connect". Add `BluetoothDefaults.ConnectTimedOutMessage`. | P2 |
| 13.2.2 | Error lifetime | Persists until the next connect | Auto-clear `device.ErrorMessage` after **4 s** (inject `IClock`, or a dispatcher timer in the monitor). | P2 |
| 13.2.3 | Error placement and style | A red subtitle under the name, up to 2 lines | An inline warning glyph plus the message between the name and the button, caption, `onSurfaceVariant` (not error-red), 1 line, ellipsis. The full text goes in the tooltip. | P3 |
| 13.2.4 | Connecting visuals | A "Connecting…" subtitle; the badge is always at 0.8 opacity | Badge at 0.5 while connecting, otherwise 1.0. Name in secondary colour while connecting. Drop the "Connecting…" subtitle (the spinner says it; keep the spinner's Narrator name "Connecting"). | P3 |
| 13.2.5 | Name filter | Filters only `device.IsConnected` | Also drop paired devices whose `Name` equals (`OrdinalIgnoreCase`) the name of any device in the current output list (upstream workaround for the window between "connected" and "endpoint appears"). | P3 |
| 13.2.6 | Refresh triggers | On popup open (`OnOpened`) and on entering edit mode | match. Also refresh when the output device collection changes (upstream `notifyDeviceAppearedInCoreAudio`), so a device connected elsewhere leaves the list at once. | P3 |
| 13.2.7 | Bluetooth-off hint | `ShowBluetoothOffHint`, with a glyph | match (the glyph is a Windows addition). | — |
| 13.2.8 | Header | "PAIRED" | match | — |

---

## 14. Keyboard navigation — `Views/MenuBar/PopupKeyboardNavModel.swift` + `MenuBarPopupView.handleKeyPress/handleEscape` → `ViewModels/PopupKeyboardNavModel.cs` (+ `TrayPopupViewModel`, `TrayPopupWindow.OnRootPreviewKeyDown`): **partial**

### 14.1 Upstream model
- **Order** = the visible devices of the current tab (sorted, hidden filtered) followed by the displayable apps (active plus pinned-inactive), in on-screen order. It is **empty while editing priority**. It re-syncs on device, app and tab changes and when edit mode toggles.
- `next(after:)`: no current row → first; unknown current → first; at the end → nil (the key is unhandled and the selection stays). `previous(before:)`: no current → nil; at the start → nil.
- `defaultFocus(defaultOutputUID:)` (also used on the input tab with the default input UID) = that device row if present, otherwise the first row.
- **Engagement**: when the popup opens or hides, the selection is cleared and "engaged" is false. The first **recognised** key (↑ ↓ ← → Return Space Tab M or a digit) engages and selects `defaultFocus` **in the same press**:
  - ↑ and ↓ only wake (they do not move);
  - action keys wake and act on the default row.
- **Keys**:
  - ↑/↓ move.
  - ←/→ step the volume by `volumeHotkeyStep.sliderDelta` (Shift doubles it). Apps use the mute-edge rules: raising unmutes; lowering to silence (≤ 0.001) mutes; lowering a muted app to a non-silent level unmutes. Devices clamp to 0…1.
  - Return/Space: on a device row, set the default (input: lock the input device) **and close the popup**; on an app row, toggle its EQ.
  - Tab: only on a device row, toggles Output ↔ Input, then re-selects the new tab's default device.
  - M toggles mute.
  - A digit 0–9 (key-down only, no ⌘/⌃/⌥, a row selected) starts **percentage entry** with that digit.
- **Percentage entry**:
  - While the buffer exists, **every key is consumed**: digits append (at most **4** characters); Backspace (DEL) deletes, and an empty buffer exits entry; Return commits; Esc cancels; **all other keys, arrows included, are swallowed**.
  - The commit applies only if the value is **within the row's range (0…100)**; otherwise it is discarded.
  - The buffer shows in the focused row's percentage label.
- **Esc order**: cancel the digit buffer → collapse the expanded device inspector → exit edit mode → collapse the expanded app EQ → close the popup.
- Keys are **ignored while a text field has focus** (EQ preset name, AutoEQ search…), so Return commits the field.
- The focused row gets the hover-surface fill. The selection **scrolls to the centre** (hover animation).
- ⌘Q quits (the Quit button tooltip "Quit FineTune (⌘Q)").

### 14.2 Gaps

| # | Item | Ours | Fix | P |
|---|---|---|---|---|
| 14.2.1 | Edit mode | Navigation rows stay populated | See 9.2.3: an empty `NavigableRows` while editing, and `ClearFocus()` on entry. | P1 |
| 14.2.2 | Keys during digit entry | ↑/↓/←/→ cancel the digits and then navigate or step; Space cancels and activates; M cancels and mutes; Tab works | In `HandleKey`, when `IsEnteringDigits`: digits append, Backspace deletes, Enter commits, Escape cancels, and **every other key returns true without acting**. | P1 |
| 14.2.3 | Out-of-range entry | Values above 100 clamp to "100" as you type (`TypeDigit`); `MaxDigits = 3` | Allow up to 4 characters with no clamping while typing. On Enter, commit only if 0 ≤ value ≤ 100, otherwise just clear. Keep the leading-zero collapse (harmless). | P2 |
| 14.2.4 | Digit start on key repeat | Every `KeyDown` counts | Ignore auto-repeat for the **first** digit (upstream `phase == .down`): in `TrayPopupWindow.OnRootPreviewKeyDown`, pass `e.KeyStatus.WasKeyDown` and skip digit seeding when it is true. | P3 |
| 14.2.5 | End of list | `Move` clamps and returns true (consumed) | Equivalent for the user. Accepted. | — |
| 14.2.6 | Row disappears | `Resync` drops the focus | Upstream keeps the ID; the next ↓ goes to the first row. Equivalent. Accepted. | — |
| 14.2.7 | Wake on ←/→/M/Enter/digit | `EnsureFocus` focuses the default and acts | match | — |
| 14.2.8 | Tab | Device rows only; re-focuses the new tab's default | match | — |
| 14.2.9 | Activate device | Sets the default and closes | match | — |
| 14.2.10 | App volume step semantics | `StepAppVolume` → `VolumeState.Stepped` with `VolumeStep` = `VolumeHotkeyStep.Fraction()` | Verify that `VolumeState.Stepped` implements the three mute-edge rules above (shared with the hotkeys). Core test owner. | P2 |
| 14.2.11 | Esc layering | Digits → inspector → edit mode → app EQ → close | match | — |
| 14.2.12 | Text-field yield | `OnRootPreviewKeyDown` returns early for TextBox / PasswordBox / RichEditBox | match. Also yield while `EditablePercentage` / `EditablePriority` editors are focused (they are TextBoxes, so covered). | — |
| 14.2.13 | Clear on show/hide | `OnClosed` → `ClearFocus`; `OnOpened` → `RebuildAll` | Also call `Nav.ClearFocus()` in `OnOpened`, so a stale key never survives a reopen. | P3 |
| 14.2.14 | Focus visual | `RowHover.IsHighlighted` = `IsKeyboardFocused` | match. M3: the `surfaceContainerHigh` state layer plus a 2 px focus ring for keyboard focus (accessibility goal in the design spec). | — |
| 14.2.15 | Quit | Ctrl+Q | match (Windows mapping). | — |

---

## 15. Suggested ownership (for the orchestrator)
- **EQ UI** (`EQPanel.*`, `EQPanelViewModel`): §1, §2, §3; plus §4.1 for ordering in the VM.
- **Core** (`AudioEngineCoordinator`, `UserEQPreset`, `AutoEQSearch`, `AutoEQProfileManager`, `AudioDevice`, `SettingsMigrator`): §4.2–4.4, §7.1, §7.3, §6.3.17 (`CatalogError`), §9.2.4 test, §12.2.1 (`CanSetSampleRate`), §12.2.3 (exclusive owner PID), §12.2.6 badge, §14.2.10 test.
- **AutoEQ UI** (`AutoEQSearchPanel.*`, `AutoEQPickerViewModel`, `DeviceRow` wand): §5, §6.
- **Device rows / edit mode** (`DeviceRow.*`, `DeviceRowViewModel`, `EditablePriority`, `DeviceIconPicker`, `DeviceDetailPanel`, `DeviceInspectorViewModel`): §8, §11, §12.
- **Popup shell** (`TrayPopupViewModel`, `TrayPopupWindow`, `AppRow` edit cell, `PopupKeyboardNavModel`): §9, §10, §14.
- **Bluetooth** (`BluetoothDeviceMonitor`, `PairedDeviceRow*`): §13.

## 16. P1 checklist (fix first)
1. A disabled EQ must block band input and must not turn itself back on (§1.2.1).
2. AutoEQ: add the status zone (profile card with remove/star/compact switches, dashed empty state, loading state) (§6.3.1).
3. AutoEQ: the flyout closes after a profile resolves (§5.4 / §6.3.14).
4. AutoEQ: ↑/↓/Enter navigation in the results and favorites (§6.3.19).
5. Device icon picker: use the existing `DeviceIconCatalog` (M3Glyphs) (§11.3.1).
6. Keyboard navigation: off in edit mode (§9.2.3 / §14.2.1).
7. Keyboard digit entry swallows every other key (§14.2.2).
