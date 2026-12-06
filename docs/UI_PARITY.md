<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh. -->
# UI / feature parity audit: upstream macOS FineTune vs FineTune for Windows

Audit date: 2026-12-06. Upstream: `ronitsingh10/FineTune@main`, `FineTune/Views/**` plus `Settings/Types/SettingsUITypes.swift`,
`Models/DeviceIconCatalog.swift` and `Shortcuts/ShortcutAction.swift`. Ours: commit `97d8ff9`, `src/FineTune.App/{Views,Components,ViewModels,DesignSystem}`
and `src/FineTune.Core`.

This audit covers **function and structure**: texts, states, behaviours, tooltips, empty states and transitions. Visual styling follows the
Material 3 Expressive spec (`docs/superpowers/specs/2026-12-06-material-expressive-jam-room-design.md`), not the macOS look. Upstream SF Symbol
names are given so you can choose the closest Material Symbols Rounded glyph. Where macOS says "macOS", "menu bar" or "⌘", we say "Windows",
"notification area" and "Ctrl".

Status legend: **match** = nothing user-visible missing. **partial** = it exists, but the items listed are missing or different. **missing** = no counterpart.
"P1/P2/P3" = priority (P1 = users see it in normal use, P3 = cosmetic).

---

## 0. Top gaps (fix these first)

| # | Gap | Where | Pri |
|---|-----|-------|-----|
| 1 | A row that shows **0 %** must count as muted: muted speaker/mic icon, dimmed slider, VU shown as muted. Clicking mute at 0 % must **restore volume** (apps → 100 %, devices → 50 %) and unmute. | MuteButton, AppRow, DeviceRow, InactiveAppRow | P1 |
| 2 | The expanded EQ panel (and Device Inspector) must sit **inside the same row card** as its header, and the card must stay highlighted while expanded. Expand/collapse uses opacity + scale 0.98 (anchor top). Today the panel is a separate block under the row. | AppRow, InactiveAppRow, DeviceRow (edit) | P1 |
| 3 | Apps empty state: icon (`speaker.slash`) + "No apps playing audio" + "*N* ignored · edit to manage" when N > 0. The Apps header needs an "*N* ignored" counter on the right (normal mode only). | TrayPopupWindow / TrayPopupViewModel | P1 |
| 4 | Edit-mode app grid: show only visible apps (active + pinned) with pin/eye buttons, then a divider, an "Ignored" header and the ignored apps **sorted A→Z**, each with the eye button only (no pin). | TrayPopupWindow (AppsGrid), AppRow edit layout | P1 |
| 5 | AutoEQ popover structure: status zone (empty card / loading card / selected-profile card with star + remove + Correction/Preamp mini switches) → search → favorites/results → result count → Import. Also ↑/↓/Enter keyboard navigation and a 150 ms search debounce. | AutoEQSearchPanel, AutoEQPickerViewModel | P1 |
| 6 | Device icon picker: ~70 icons in 5 categories plus a "Suggested" section, a search field ("Search icons", "No matching icons") and a "Restore Default" button. The popover stays open after a pick. We have 12 icons and no search. | DeviceIconPicker, Glyphs.DeviceIconGallery | P1 |
| 7 | DevicePicker: show a **globe** icon when following the default. Row "System Audio" with subtitle "Follows Windows default". In Multi mode that row stays visible but disabled, with subtitle "Not available in multi mode". Mark the default device with a trailing ★. The multi trigger shows the first device's icon plus a count badge. App row subtitles read "Multi", "Multi · *Name*" or "Multi · *N* devices". | DevicePicker(.xaml/VM), AudioEngineCoordinator.UpdateRoutingSubtitle | P1 |
| 8 | EQ header: show a "Preset" caption before the picker. The **pencil (rename)** button appears only when the current curve matches a user preset. The **+ (save)** button appears only when the curve is custom. The picker section is called "My Presets" and comes first. Band gain bubble ("+3dB") shows only while dragging, and band labels have two lines ("1k" / "Hz"). When EQ is off, bands are 0.3 opacity **and not interactive**. | EQPanel, EQPanelViewModel | P2 |
| 9 | Header default-device status needs per-name icons (speaker `speaker.wave.2.fill`, mic `mic.fill`), with middle truncation per name and "No Output" / "No Input" fallbacks. | TrayPopupWindow header | P2 |
| 10 | Tooltip and label texts differ from upstream in many places (see the per-view tables). | various | P2 |
| 11 | Animated icon swaps: EQ button (`slider.vertical.3` ↔ `xmark`, crossfade + 90° rotation), inspector button (`info.circle` ↔ `xmark`), mute pulse (scale 1.1 spring for 0.25 s on every mute change, press scale 0.9), Donate heart outline → filled pink on hover, edit-button glyph spring. | AppRow, DeviceRow, MuteButton, footer | P3 |

---

## 1. Menu bar popup → tray popup

Upstream: `Views/MenuBarPopupView.swift` (+ `Views/MenuBar/PopupKeyboardNavModel.swift`, `Views/Components/SectionHeader.swift`).
Ours: `Views/TrayPopupWindow.xaml(.cs)`, `ViewModels/TrayPopupViewModel.cs`, `ViewModels/PopupKeyboardNavModel.cs`. Status: **partial**.

### 1.1 Layout / structure
| Element | Upstream | Ours | Action |
|---|---|---|---|
| Header row | [Output/Input icon pill] · spacer · status text · spacer · [Edit] [Settings] | same | match |
| Header status, normal mode | `HStack{ speaker.wave.2.fill(9pt) + outputName } "·" { mic.fill + inputName }`, 11 pt secondary, **each name truncated in the middle**. Fallbacks "No Output" / "No Input". | one `TextBlock` "Out · In", end-ellipsis, no icons, empty when no device | Use two icon+name pairs, middle truncation (`TextTrimming` cannot do middle: write a converter that elides in the middle, or give each name its own MaxWidth), add the fallback texts. P2 |
| Header status, edit mode | "Drag or type a number to set priority" (11 pt secondary) | `DesignTokens.EditModeHint`, same text | match |
| Output/Input pill tooltips | "Output Devices" / "Input Devices". Selection background slides between the two (spring 0.3 / 0.75). | SegmentedPill with sliding indicator | Check the tooltips say exactly "Output Devices" / "Input Devices". P3 |
| Edit button | Label/tooltip "Reorder devices" ↔ "Done reordering". Glyph `pencil` ↔ `checkmark` (bold when editing), spring 0.3 / 0.75. | "Edit" ↔ "Done" | Change texts (tooltip + Narrator name). P2 |
| Settings button | `gearshape.fill`, label "Settings" | same | match |
| Section header above devices | **none**: device rows come straight after the header | "OUTPUT" / "INPUT" section title | Optional. Keep or drop, but stay consistent with the M3 design. P3 |
| Dividers | Divider between devices and apps, and between apps and the footer (vertical padding xs) | none (spacing only) | Add separators (M3 `outlineVariant` hairline). P3 |
| Apps header | "APPS" (uppercase, letter-spaced, tertiary). Right side: "*N* ignored" caption in tertiary when N > 0 **and** not in edit mode. | "APPS" only | Add the ignored counter. Needs `IgnoredAppCount` on TrayPopupViewModel (count of apps with `IsIgnored`). P1 |
| Footer left | `Label("Donate", heart)`. Hover: icon → `heart.fill`, colour → system pink, 0.12 s ease-out. Tooltip and Narrator name "Donate to FineTune". | Red heart always. Tooltip "Support FineTune on Ko-fi", Narrator "Donate". | Outline heart in tertiary → filled pink on hover. Tooltip/Narrator "Donate to FineTune". P3 |
| Footer right | "Quit" plus a tertiary "⌘Q" key hint inside the button, glass button style. Narrator "Quit FineTune", tooltip "Quit FineTune (⌘Q)". | "Quit", tooltip "Quit FineTune (Ctrl+Q)" | Add an inline tertiary "Ctrl+Q" hint after "Quit". P3 |
| Scroll | Scroll indicators hidden. Max height = PopupSize.maxContentHeight (560/660/760). Keyboard selection scrolls the row to **centre** with the hover animation. | ScrollViewer `Auto` bars | Hide the bar, or use a thin M3 one. Centre scroll exists. P3 |
| Width / padding | 470/12, 510/16, 560/20 | same metrics | match |

### 1.2 Device list behaviour
| Behaviour | Upstream | Ours | Action |
|---|---|---|---|
| Hidden devices (normal mode) | Filtered out, **except the current default**, which always stays. If the filter leaves nothing, show the unfiltered list (prevents an empty list during a default switch). | `GetVisibleDevices` keeps the default, **no empty fallback** | Add the fallback in `AudioEngineCoordinator.GetVisibleDevices` or in `RebuildDeviceRows`. P2 |
| No devices | (never empty, see fallback) | "No output devices" / "No input devices" | keep (Windows can have none) |
| Click row | Sets the default if it is not already the default | same | match |
| Input rows | `InputDeviceRow`: badge (fallback `mic`), name, **no subtitle, no AutoEQ**, InputMuteButton, slider, percentage | DeviceRow with `IsInput` | Verify the AutoEQ wand never shows for input rows. P3 |

### 1.3 Edit mode
| Behaviour | Upstream | Ours | Action |
|---|---|---|---|
| Enter | Takes a snapshot of the **full** priority-sorted list (hidden devices included). Clears keyboard selection (`selectedRow=nil`, `hasKeyboardEngaged=false`). | `Devices(flow)` list, rows rebuilt | Make sure keyboard focus is cleared on entering edit mode. P3 |
| Exit | Saves the order, collapses the expanded device detail, refreshes the list | order saved live per move; inspector collapsed | match (functionally) |
| Switching Output/Input tab while editing | **Saves and exits edit mode** | stays in edit mode, rebuilds for the other flow | Call `ExitEditMode()` in `SelectedTabIndex` setter when `_isEditMode`. P2 |
| Opening Settings while editing | exits edit mode (saving) | settings opens, popup closes → `OnClosed` exits edit mode | match |
| App deactivation (popup loses focus to another app) | exits edit mode saving. Note: in-popup menus (sample-rate picker) must **not** exit it. | popup closes on light dismiss → exits | match; make sure the inspector's sample-rate ComboBox dropdown does not trigger light dismiss. P2 |
| Devices connect/disconnect while editing | Merged into the editable order: removed ones dropped, existing ones refreshed, **reconnecting devices inserted at their saved priority position** (`priorityInsertionIndex`, before the first saved successor that is present, else at the end). Animated with spring 0.3/0.8. | full rebuild from `Devices(flow)` (already priority-sorted by Core) | Functionally equivalent if Core keeps unknown devices in place. Add the reorder animation (M3 spring) when rows move. P3 |
| Drag reorder | Whole row is draggable (drag preview = device name in a material capsule). Drop on another row moves it there. | Drag handle only | Optional: allow dragging from anywhere in the row except buttons. P3 |
| Paired Bluetooth (output tab only) | If Bluetooth is **off**: caption "Turn on Bluetooth to connect devices" (no "Paired" header). If on: a "Paired" SectionHeader, shown **only when** there are paired devices that are not already listed (filtered by **name** against the connected list). | Header "PAIRED" shown even when BT is off, plus the hint | Hide the "PAIRED" header when BT is off; show only the caption. Also filter paired devices whose name equals a connected output's name. P2 |

### 1.4 Apps section states
| State | Upstream | Ours | Action |
|---|---|---|---|
| Permission not granted | `PermissionBannerView`: `speaker.slash`, "Audio capture access required", "Enable in System Settings → Privacy & Security → Screen & System Audio Recording" | n/a (Windows needs no permission) | none. The Tier B callout is our analog: consider a persistent, dismissible M3 banner at the top of the apps section in Driverless mode ("Enable Full DSP Engine (Install Virtual Audio Sink)"). Today it shows only on tapping a Tier A-only control. P3 |
| Empty | Centered VStack: `speaker.slash` (title size, tertiary), "No apps playing audio" (callout, secondary), then "*N* ignored · edit to manage" (caption, tertiary) when N > 0. Vertical padding xl. | single caption "No apps are playing audio" | Change the text to "No apps playing audio", add the icon and the ignored line, and centre it. P1 |
| Normal | active rows (`AppRowWithLevelPolling`) + pinned inactive rows, in `displayableApps` order | AppRow/InactiveAppRow | match |
| Edit | see §6 AppEditRow | | |

### 1.5 EQ expansion behaviour
| Behaviour | Upstream | Ours | Action |
|---|---|---|---|
| One EQ open at a time | yes | yes | match |
| Toggle debounce | Ignores toggles for 0.4 s after a toggle (animation guard) | none | Add a 400 ms guard in `AppRowViewModel.ToggleEQ`. P3 |
| Scroll on expand | Scrolls the row to the **top** of the viewport (spring 0.35/0.85) | `ScrollIntoViewRequested` (centre) | For EQ expand, scroll so the row's top is at the viewport top. P2 |
| VU polling | 30 fps only while the popup is visible; meters reset to 0 when hidden | same | match |

### 1.6 Keyboard navigation (`handleKeyPress`)
Status: **match** in practice (`PopupKeyboardNavModel`): wake on the first recognised key (↑/↓ wake without moving), ←/→ step (Shift ×2, step = `volumeHotkeyStep`), mute-edge semantics, M = mute, Enter/Space = activate (device → set default + close; app → toggle EQ), Tab = Output↔Input only when a device row is focused, digits = type a percentage, Backspace, Enter commits, Esc layers (digit entry → device detail → edit mode → EQ → close). Remaining differences:
- Upstream allows a 4-digit buffer and rejects values outside 0–100 on commit. We cap at 3 digits. Fine; make sure out-of-range input is **rejected**, not clamped. P3
- When the popup opens, the selection highlight stays hidden until the first nav key (`hasKeyboardEngaged`). Check that we don't highlight the default device on open. P3

### 1.7 AutoEQ import
| Upstream | Ours | Action |
|---|---|---|
| The popup hides so the file panel is not covered. Message "Select an AutoEQ ParametricEQ.txt file". Profile name = file name without extension. On success the profile is selected for the device. On failure the error "Could not read profile — check file format" shows in the AutoEQ popover and **clears itself after 3 s** (fade). | FileOpenPicker (CommitButtonText "Import"). Errors "Not a valid ParametricEQ file: …" / "Import failed: …" / "Couldn't read the file: …", which stay until the next action. | Use the upstream text as the primary message (keep the exception detail in the tooltip or log) and add the 3 s auto-clear. P2 |

---

## 2. App row

Upstream: `Views/Rows/AppRow.swift`, `AppRowControls.swift`, `AppRowWithLevelPolling.swift`, `Components/ExpandableGlassRow.swift`.
Ours: `Components/AppRow.xaml(.cs)`, `ViewModels/AppRowViewModel.cs`. Status: **partial**.

| Element | Upstream | Ours | Action |
|---|---|---|---|
| Order | VU · icon · name/subtitle · Mute · Slider(140) · % · Boost · DevicePicker(icon only) · EQ button | same | match |
| VU meter muted state | `isMuted || volume == 0` | `IsMuted` only | Pass "muted or 0 %" (add `IsSilent` = `IsMuted || VolumePercent == 0`). P1 |
| App icon | Button with Narrator name **"Open *App*"**. Hover: opacity 0.7 + hand cursor. Click activates the app and restores minimised windows. | Tooltip "Bring to front", Narrator name = app name, disabled without a pid | Narrator name "Open *App*", tooltip "Open *App*", 0.7 hover opacity, `ProtectedCursor = Hand`. P2 |
| Name | 1 line, tooltip = name | same | match |
| Routing subtitle (9 pt tertiary) | Single + following default → none. Single + routed → device name. Multi → "Multi" (0 valid) / "Multi · *Name*" (1) / "Multi · *N* devices" (≥2). **Only currently connected devices count.** | Single routed → name, or "Disconnected device · using default". Multi → name / "*N* devices" / none for 0. | Add the "Multi" prefix and the 0-device case. Keep our disconnected wording (extra info). P1 |
| Mute button | `MuteButton(isMuted: muted || pct==0, levelFraction: slider)`. Muted → if pct == 0 set volume to **1.0 (100 %)**, then unmute. Unmuted → mute. | toggles mute only | Implement the 0 % restore (VM `ToggleMute`: if `VolumePercent == 0` → `SetAppVolume(1.0)`, then unmute). P1 |
| Slider | Width 140, no unity marker. **Opacity 0.5 while muted or at 0 %**. Wheel stepping (sensitivity = span/200 per precise delta; a line notch = 10 units ⇒ 5 %). Dragging unmutes. | IsMuted → grey fill. Wheel ok. Drag unmutes. | Also dim when at 0 %. Check the wheel notch = 5 %. P2 |
| Percentage | 0–100, see §8.4 | | |
| Boost | see §8.2 | | |
| EQ button | Glyph `slider.vertical.3` ↔ `xmark` with crossfade + rotation (0→90° out, −90→0° in), spring 0.3/0.75. Colour: active accent when expanded, hover colour on hover. Tooltip/Narrator "Equalizer" ↔ **"Close Equalizer"** (capital E). | glyph swap, "Equalizer" / "Close equalizer" | Text casing; animate the swap (M3: icon-button toggle morph). P3 |
| Row container | `ExpandableGlassRow`: one rounded card (radius 10, padding h 8 / v 6). Background `hoverSurface` when hovered, **expanded** or keyboard-focused. The expanded content is inside the same card, 8 pt below the header. Transition opacity + scale 0.98, anchor top, both ways. | Border row + separate `EQPanel` sibling with margin 8,0,8,4 | Move the EQPanel inside the row card and keep the highlight while expanded. P1 |
| Row height | header content 28 | | match tokens |

### InactiveAppRow (pinned, not running)
Upstream: `Views/Rows/InactiveAppRow.swift`. Ours: `Components/InactiveAppRow.xaml`. Status: **partial**.
- Upstream: the whole header row is at **opacity 0.6**, VU level is always 0 (muted look when muted or 0 %), the icon is **not** a button, and there is **no** "Not running" badge. All controls (mute/slider/%/boost/picker/EQ) work. Subtitle as in AppRow, using `selected ?? defaultDeviceUID`.
- Ours adds a "Not running" status text. That extra is acceptable, but make sure the icon is not clickable and the 0 %-as-muted rules apply. P2

---

## 3. Device row (output) and input device row

Upstream: `Views/Rows/DeviceRow.swift`, `Views/Rows/InputDeviceRow.swift`, `Components/DeviceBadge.swift`. Ours: `Components/DeviceRow.xaml(.cs)`, `ViewModels/DeviceRowViewModel.cs`. Status: **partial**.

| Element | Upstream | Ours | Action |
|---|---|---|---|
| Badge | 28 pt badge with a 20 pt glyph. Selected (default) = accent fill at 0.78. Icon = override ▸ driver icon ▸ name-based symbol. Input fallback `mic`. | DeviceBadge | match |
| Name | Tooltip = name | same | match |
| AutoEQ subtitle (output) | "*Profile*" or "*Profile* (off)" | same | match |
| AutoEQ wand | Only if the device supports AutoEQ. 16 pt `wand.and.sparkles`. Colour: accent while the popover is open, **or** while a profile is selected and correction is on; default colour when a profile is selected but off; hover colour on hover. Tooltip **"AutoEQ correction"** ↔ **"Close AutoEQ"**. Popover width 260. | Tooltip/Narrator "AutoEQ headphone correction" | Change the texts, add the open-state toggle text and the colour states. P2 |
| Mute (output) | Shows muted when muted or at 0 %. Muted+0 % click → slider to **0.5 (50 %)** and unmute without the slider's auto-unmute firing twice. Muted with pct > 0 → unmute. Unmuted → mute. | toggle only | Implement the 50 % restore. P1 |
| Mute (input) | `InputMuteButton`: `mic.fill` / `mic.slash.fill`. Tooltip "Mute microphone" / **"Unmute microphone"**. Same 0 % → 50 % rule. | glyph ok, tooltip "Mute"/"Unmute" | Input-specific tooltips + Narrator names. P2 |
| Slider | Dims to 0.5 when muted or at 0 %. Device volume changes from outside are ignored **while dragging**. Moving above 0 while muted unmutes. Output slider uses the tier mapping (`VolumeMapping.sliderFraction(forSystemGain:tier:)`). Input slider is linear. | drag-local value, tier mapping in Core | add the 0 % dim. P2 |
| Percentage | see §8.4 | | |

---

## 4. Device edit row (edit mode) + device inspector

Upstream: `Views/Rows/DeviceEditRow.swift` (incl. private `EditablePriority`), `Views/Sheets/DeviceDetailSheet.swift`, `Views/Rows/DeviceInspector/*`.
Ours: `Components/DeviceRow.xaml` (EditLayout), `Components/EditablePriority.xaml(.cs)`, `Components/DeviceDetailPanel.xaml(.cs)`, `ViewModels/DeviceInspectorViewModel.cs`. Status: **partial**.

### 4.1 Edit row
| Element | Upstream | Ours | Action |
|---|---|---|---|
| Drag handle | `line.3.horizontal`, 12 pt medium, tertiary, width 16, **no tooltip** | handle with tooltip "Drag to reorder" | ok (extra tooltip fine) |
| Priority number | Monospaced 11 pt semibold, width 16. Hover: primary colour, 8 % fill, hand cursor. Editing: accent text in an accent 12 % fill with an accent 40 % border. Narrator name **"Edit priority position"**. Enter commits **only if the value is in 1…count**, otherwise it is ignored. **Click outside or Esc = cancel (no commit).** | Narrator "Priority *n*". Focus loss **commits**. | Focus loss/click outside → cancel. Reject out-of-range values. Narrator name "Edit priority position". P2 |
| Icon | 22 pt button (driver icon or `speaker.wave.2` / `mic` fallback). Hover shows a `pencil.circle.fill` overlay badge at bottom-right (white on accent, offset 3,3). Tooltip/Narrator **"Change icon"**. Opens the icon picker popover (arrow at bottom). | DeviceIconPicker badge button, tooltip "Change icon", Narrator "Change device icon" | Add the pencil hover badge. P3 |
| Name | Tooltip = **device UID** (not the name). **Tapping the name area toggles the inspector.** Narrator: "Expand device details" / "Collapse device details". | Tooltip = name; name not clickable | Tooltip = UID, make the name area a button that toggles the inspector (output only). P2 |
| DEFAULT capsule | "DEFAULT", 9 pt semibold, secondary, strong glass capsule | same | match |
| Hide toggle | `eye` / `eye.slash` with a symbol-replace transition. Colour: default device → tertiary at 0.4 (disabled). Hidden → **muted red**. Otherwise tertiary. Tooltip: **"Cannot hide the default device"** / **"Show in main view"** / **"Hide from main view"**. | "The default device is always visible" / "Show device" / "Hide device" | Change the texts. Hidden eye in the error colour. P2 |
| Hidden row dim | Header opacity **0.5** when hidden and not default (ease-out 0.2 s) | `RowOpacity` = InactiveOpacity on the whole row incl. inspector | Dim the header only, 0.5, animated. P3 |
| Inspector button | `info.circle` ↔ `xmark` crossfade + rotation, spring. Colour active/hover/default. Tooltip **"Device inspector"** ↔ **"Close device inspector"**. Narrator "Open device inspector" / "Close device inspector". | constant tooltip "Device details" | Change the texts and animate. P2 |
| Input devices | **No inspector**: toggle-expand is ignored on the Input tab | inspector available for inputs | Decide: hide the info button for input rows (upstream parity) or keep it as a Windows extra (sample rate/format are meaningful for inputs). If kept, hide the software-volume section for inputs. P3 |
| Container | ExpandableGlassRow (inspector inside the same card, see §2) | separate panel below | Same fix as AppRow. P1 |

### 4.2 Inspector content (`DeviceDetailSheet`)
| Element | Upstream | Ours | Action |
|---|---|---|---|
| Card | Recessed background, radius 10, padding 12×10 | Border | match (restyle M3 surfaceContainerHighest) |
| Grid rows | "Transport" · "Sample rate" · "Format" (**only if known**) · "Device ID", labels secondary, values primary, right-aligned | same 4 rows; Format shows "Unknown" | Hide the Format row when unknown. P3 |
| Sample-rate value | Picker **only when settable and >1 rates**. Otherwise plain text. Unknown → "—". Picker label: current rate + `chevron.down` in a material capsule with a hover border. Narrator "Sample rate: *48 kHz*. Activate to change." Format "48 kHz" / "44.1 kHz". | ComboBox when rates exist, else "Unknown" | Use "—" for unknown and the upstream Narrator text. P3 |
| Format text | "24-bit PCM" (linear PCM only) | "48 kHz · 24-bit · Float · 2 ch" | Keep ours (richer). |
| Device ID | UID with middle truncation, tooltip = UID. Copy button `doc.on.doc` → `checkmark` (accent) for 1.5 s. Tooltip "Copy device ID" → "Copied". Narrator "Copy device ID" → "Device ID copied". | copy + "Copied" text for 1.5 s | Swap the button glyph instead of / as well as the text, and update tooltip/Narrator. Middle truncation. P3 |
| Sample-rate error | Banner: `exclamationmark.triangle.fill` (muted red) + caption | `ErrorMessage` text | Add the warning icon. P3 |
| Exclusive-use line | Separator, then `lock.fill` + **"In exclusive use by *Process* (PID *n*)"** or "In exclusive use by PID *n*", shown only when another process owns the device | long warning sentence, no owner | If the engine can report the owner, use the upstream text. Otherwise keep ours but add the lock icon. P3 |
| Software-volume toggle | Shown **only when the auto-detected tier ≠ Software**. Row: badge "Auto: Hardware/DDC/Software" (9 pt capsule, Narrator "Auto-detected volume control: *X*") + "Use FineTune's software volume" + switch. Below it a caption: **"Turn on only if the volume slider doesn't work. FineTune remembers this for each device."** | badge + toggle always shown; badge reads "Software (override)" when overridden; no caption | Hide the section when the auto tier is Software. Badge always shows the **auto** tier. Add the caption. P2 |

---

## 5. Paired Bluetooth row

Upstream: `Views/Rows/PairedDeviceRow.swift`. Ours: `Components/PairedDeviceRow.xaml`, `ViewModels/PairedDeviceRowViewModel.cs`. Status: **partial**.
- Badge at opacity 0.5 and name in secondary colour **while connecting**. P3
- Error: `exclamationmark.triangle.fill` + message (caption, tertiary, one line) placed **before** the button. Check the icon is present. P3
- While connecting: small spinner in place of the button. **There is no "Connecting…" text upstream** (ours shows "Connecting…"; acceptable). The button reads "Connect" (11 pt medium, material capsule).

---

## 6. App edit row (edit mode grid cell)

Upstream: `Views/Rows/AppEditRow.swift` + `MenuBarPopupView.appEditModeContent`. Ours: `Components/AppRow.xaml` (EditLayout). Status: **partial**.

| Element | Upstream | Ours | Action |
|---|---|---|---|
| Grid | 2 flexible columns, spacing xs | TwoColumnPanel | match |
| Content | icon 22 (opacity 0.4 if ignored), name (secondary if ignored), pin button (**hidden for ignored apps**), eye button | icon, name + "Not running" subtitle, pin always, eye | Hide pin for ignored apps. Ignored icon 0.4 opacity and secondary name colour (ours uses one RowOpacity for both). P2 |
| Pin | `pin` / `pin.fill`. Pinned = accent (0.8 on hover). Hover scale 1.1 (quick spring). Tooltip **"Pin app"** / **"Unpin app"**. | "Pin app (keep it listed when not running)" / "Unpin app" | Tooltip "Pin app" (the long text can be the Narrator help text). P3 |
| Eye | `eye` / `eye.slash`. Hover scale 1.1. Tooltip **"Ignore app"** / **"Stop ignoring"**. | "Ignore app (FineTune leaves it alone)" / "Stop ignoring app" | Texts. P3 |
| Sections | Visible apps grid → Divider → "Ignored" header → ignored apps sorted case-insensitively A→Z | one mixed grid | Split into two grids. Ignored entries come from settings (they may not be running), so build them from the ignored list, not only from `Coordinator.Apps`. P1 |

---

## 7. EQ panel

Upstream: `Views/EQPanelView.swift`, `Views/EQSliderView.swift`, `Views/Components/EQPresetPicker.swift`. Ours: `Components/EQPanel.xaml(.cs)`, `ViewModels/EQPanelViewModel.cs`. Status: **partial**.

| Element | Upstream | Ours | Action |
|---|---|---|---|
| Header left | switch (0.7 scale) + "EQ" | ToggleSwitch + "EQ" (Narrator "Equalizer enabled") | match |
| Header middle | Exactly one of: rename field / save field / **pencil "Rename preset"** (only when the curve equals a user preset) / **`plus.circle` "Save current EQ as preset"** (only when the curve is custom) / nothing. Blur+fade transition. | "+" always ("Save as preset") + "Reset" button; rename/delete live inside the preset flyout | Show "+" only for custom curves and add the header pencil for user presets. "Reset" is a Windows extra (keep). P2 |
| Header right | "Preset" caption + picker. Picker label = preset name or **"Custom"**. | picker (tooltip "Preset"), no caption | Add the "Preset" caption. P3 |
| Picker sections | **"My Presets"** first (user presets, each with checkmark when selected and an `xmark.circle.fill` delete button: tooltip "Delete preset", Narrator "Delete preset *Name*"), then the built-in categories | "User Presets" header; rename + delete buttons per row | Rename to "My Presets" and put it first. Upstream renames from the header only (keeping the flyout rename is acceptable). P2 |
| Save field | Placeholder "Preset name". Checkmark disabled (tertiary) when the trimmed name is empty, else accent. Tooltips "Save preset" / "Cancel". Narrator "Confirm save preset" / "Cancel saving preset". Enter = save, Esc = cancel. **Saved preset stores isEnabled = true.** | "Save Preset"/"Rename Preset" title, "Save" button, cancel | Check the empty-name disable and isEnabled=true. Texts. P3 |
| Rename field | Same pattern. Tooltip "Confirm rename", Narrator "Confirm rename preset" / "Cancel renaming preset". | inline naming | texts P3 |
| Picking a user preset | Applies **band gains only** and keeps the app's current enabled state | check | Verify `EQPanelViewModel` keeps `IsEnabled` when applying a user preset. P2 |
| Bands | 10 × (26×100), −12…+12 dB. Ticks: 5 on each side of the track (3×1, 40 % tertiary). Unity line across at 0 dB. Thumb = circle + centre dot with a shadow. Gain bubble **"+3dB"/"−3dB" (integer) only while dragging**, above the thumb. Frequency label two lines: "1k" + "Hz". Wheel stepping (span/200). | gain text always above, one-line label, tooltip "1 kHz: +3 dB", wheel 0.5 dB, double-click reset | Show the gain only while dragging (or keep it always visible but match the format). Add the "Hz" second line. Optional: ticks. P3 |
| EQ off | Bands opacity **0.3** and `allowsHitTesting(false)`, eased 0.2 s | opacity via `AvailableOpacity`, still interactive | Set `IsHitTestVisible=false` on BandsRepeater when disabled. Check the opacity = 0.3. P2 |
| Tier B | n/a | warning callout "Enable Full DSP Engine…" | keep (Windows) |

---

## 8. Shared components

### 8.1 MuteButton — upstream `Components/MuteButton.swift`, ours `Components/MuteButton.xaml(.cs)`: **partial**
- Unmuted glyph follows the volume bucket: `<0.01` `speaker.fill`, `<0.34` `speaker.wave.1.fill`, `<0.67` `speaker.wave.2.fill`, else `speaker.wave.3.fill`. Muted: `speaker.slash.fill`. Ours: `Glyphs.SpeakerForVolume`, ok. Reserve the widest glyph's width so the layout does not jump.
- **Pulse**: on every IsMuted change, scale to 1.1 for 0.25 s (spring 0.25/0.5). **Press**: scale 0.9 (spring 0.2/0.6). Missing. P3
- Colour: muted = muted red, hover = interactiveHover. P3
- Input variant tooltips "Mute microphone" / "Unmute microphone". P2

### 8.2 BoostChevrons — upstream `Components/BoostChevrons.swift`, ours `Components/BoostChevrons.xaml(.cs)`: **match**
- Upstream tooltip **"Volume boost: 2x"**, Narrator "Volume boost 2x". Ours: "Boost 2x (click for 3x)". Optional text alignment. Snappy 0.2 s animation on level change. P3

### 8.3 VUMeter — upstream `Components/VUMeter.swift`, ours `Components/VUMeter.xaml(.cs)` + `VUMeterBallistics`: **match**
- 8 bars, thresholds −40/−30/−20/−14/−10/−6/−3/0 dB, 0.5 s peak hold, decay. Muted look also applies at volume 0 (see §2).

### 8.4 EditablePercentage — upstream `Components/EditablePercentage.swift`, ours `Components/EditablePercentage.xaml(.cs)`: **partial**
- Narrator name **"Edit volume percentage"**. P3
- Commit accepts only 0…100 (strips "%"). **Out of range → rejected (old value kept)**, not clamped. P3
- **Click outside = cancel** (no commit). Ours commits on focus loss. P2
- Keyboard digit buffer shows as "*digits*%" in accent with the editing background (accent 12 % fill, 40 % border). Mouse editing clears any keyboard buffer. P3

### 8.5 LiquidGlassSlider — upstream `Components/LiquidGlassSlider.swift`, ours `Components/LiquidGlassSlider.xaml(.cs)`: **match**
- Track height 4. The thumb is nearly invisible (opacity 0.01) until hover/drag but still grabbable. Optional unity marker. The M3 redesign replaces this with `M3Slider`. Keep the hover-thumb behaviour unless the M3 spec overrides it.

### 8.6 ScrollWheelStep — upstream `Components/ScrollWheelStep*.swift`: **match** (LiquidGlassSlider wheel)
- Precise deltas × span/200. A non-precise notch counts as 10 units (= 5 % of 0…1, = 1.2 dB on EQ). Momentum tail ignored. Natural-scrolling inversion respected. Check that our EQ wheel step (0.5 dB) is intended. P3

### 8.7 DeviceIconPicker — upstream `Components/DeviceIconPicker.swift` + `Models/DeviceIconCatalog.swift`, ours `Components/DeviceIconPicker.xaml(.cs)` + `Glyphs.DeviceIconGallery`: **partial (major)**
- Popover 300 wide. Search field (`magnifyingglass`, placeholder **"Search icons"**, recessed radius 7). Scroll area 300 high, no indicators. 6-column grid.
- Empty query: **"Suggested"** section (input default symbol first, then name/transport-based suggestions, no duplicates), followed by catalog categories, each under a SectionHeader: **"Headphones & Earbuds"** (headphones, earbuds, AirPods-like, over-ear, hearing aid…), **"Speakers"** (hifi speaker, stereo pair, smart speaker, radio, soundbar/TV, receiver…), **"Computers & Displays"** (laptop, desktop, mini PC, display, dual display, TV, phone, tablet, projector…), **"Microphones"** (mic variants, vocal mic…), **"Connectors & Other"** (see the upstream catalog lines 89+). Map each to Material Symbols Rounded (e.g. `headphones`, `earbuds`, `speaker`, `speaker_group`, `tv`, `laptop`, `desktop_windows`, `monitor`, `smartphone`, `tablet`, `videocam`/`mic`, `settings_input_hdmi`, `usb`, `bluetooth`, `cable`…). Persist the new keys in `deviceIconOverrides`, and keep resolving the 12 existing keys.
- Search: keyword match across the catalog. No hits → **"No matching icons"** centred.
- Cell: highlighted when it is the current override, or the automatic symbol when there is no driver icon. Hover state per cell. Tooltip = symbol key. Narrator = first keyword capitalised.
- Picking applies **immediately** and the popover **stays open**. **"Restore Default"** button (small, centred) sets the override to null; disabled when there is no override. Ours: "Automatic" row at the top. Rename it to "Restore Default" and put it at the bottom, or keep both. P1

### 8.8 DevicePicker — upstream `Components/DevicePicker.swift`, `Components/ModeToggle.swift`; ours `Components/DevicePicker.xaml(.cs)`, `ViewModels/DevicePickerViewModel.cs`: **partial**
| Element | Upstream | Ours | Action |
|---|---|---|---|
| Trigger (icon only, 28×28) | Single + following default → **`globe`**. Single routed → device icon (20). Multi with ≥1 valid device → **first device icon + accent count capsule** (9 pt semibold, offset 4,3). Multi with 0 valid → `hifispeaker.2.fill`. Background 8 % on hover, 12 % while open. Tooltip = trigger text: "System Audio" / device name / "*N* devices" / single valid name / "Select". | speaker glyph when following default, multi glyph, tooltip "Output: …" | Globe for follow-default (Material `public` or `language`). First-device icon + badge for multi. Tooltip texts. P1 |
| Popover | ModeToggle (**"Single" / "Multi"** with `circle` / `checkmark.circle.fill` radio look) + divider + list (max height 220, hidden scrollbar), material background, radius, border | SegmentedPill "Single"/"Multi" + "OUTPUT DEVICES" header + "Up to 8 devices play in sync." | ok. Keep our extras. |
| System Audio row | Always first. `globe` icon. Title "System Audio", subtitle **"Follows macOS default"** → use **"Follows Windows default"**. In Multi mode: **disabled**, icon 0.4, subtitle **"Not available in multi mode"**. Single: checkmark when following default. | "System Audio (Follows Windows default)" as one label; not shown in multi | Split into title + subtitle and show it disabled in multi mode. P1 |
| Device rows | Single: 16 pt checkmark column (blank when not selected). Multi: `square` / `checkmark.square.fill`. 16 pt icon, name. **Trailing `star.fill` for the system default device.** Hover = accent 15 % fill. Height 26. | subtitle "Default" | Replace the "Default" subtitle with a trailing star. P2 |
| Single selection | closes the popover (ease-out 0.15) | closes | match |
| Multi toggle | toggles membership and stays open | stays open, max 8 | match |

### 8.9 AutoEQ picker + search panel — upstream `Components/AutoEQPicker.swift`, `Components/AutoEQSearchPanel.swift`; ours `Components/AutoEQSearchPanel.xaml(.cs)`, `ViewModels/AutoEQPickerViewModel.cs`, wand in `DeviceRow.xaml`: **partial (major)**
Layout top→bottom, separated by dividers (horizontal inset xs), popover width 260, recessed card radius 10:
1. **Status zone** (one of three, opacity transition):
   - *Empty*: dashed border card (1 pt, dash 5/3, radius = button radius): `wand.and.sparkles` 20 pt, **"No correction active"** (11 medium, tertiary), **"Search or pick a favorite below"** (9 pt, quaternary). Narrator "No correction active. Search or pick a favorite below."
   - *Loading* (profile selected, details not loaded): spinner + **"Loading profile..."** in a solid-border card.
   - *Selected profile card*: name (primary when correction is on, secondary when off), source line ("Imported" for imported profiles, else measuredBy), a ★ button (`star`/`star.fill`, hover scale 1.1, Narrator "Add to favorites"/"Remove from favorites") and an ✕ button (Narrator **"Remove correction profile"**, hint "Returns to no correction state") that selects nil. Below: two mini switches, **"Correction"** and **"Preamp"** (10 pt labels, Narrator value On/Off). Narrator for the card: "*Name* correction profile".
   - Ours: "No correction" list row + Correction/Preamp switches always visible + "Prevents clipping (applies to every device)". → Replace with the status zone. The preamp hint can stay as a tooltip. P1
2. **Search field**: `magnifyingglass`, placeholder **"Search headphones..."**, Narrator "Search headphones", clear button **"Clear search"** (`xmark.circle.fill`) when the field is not empty. Auto-focus on open. **150 ms debounce.** Ours: placeholder "Search headphones" and no debounce/clear button. P2
3. **Browse zone**:
   - Catalog loading and empty → spinner + **"Loading headphone catalog..."**.
   - Query empty + no favorites → **"Type to search headphones"**. Query empty + favorites → **"FAVORITES"** header (tracking 1.0) + favorites sorted A→Z, **excluding the selected profile**.
   - Query + no results → **"No profiles found"** (ours: "No profiles match “…”" is fine). Query + results → favorited results first, then a divider, then the rest. Then the count label: **"Showing *n* of *N* results"** when truncated, else **"*N* results"**. Ours: "RESULTS" header, no count, no favorites-first ordering. P2
   - Entry row: name (1 line) + measuredBy subtitle. Trailing ★ is **visible only on hover or keyboard highlight**. Checkmark when selected. A mini spinner replaces the trailing icons while that profile is loading. Hover/highlight fill radius 5. Narrator = name, hint "Apply this correction profile", selected trait. P2
4. **Catalog error** (catalog failed and empty): `exclamationmark.triangle` + message. P2
5. **Import button**: `square.and.arrow.down` + **"Import ParametricEQ.txt..."**, hover surface. Narrator **"Import custom profile"**, hint "Opens file picker for ParametricEQ.txt files". P3
6. **Error line**: fetch error or import error, fades in/out (0.2 s). P2
- **Keyboard**: ↓/↑ move the highlight through the navigable items (results excluding the selected profile, or favorites), wrapping to the first/last item when nothing is highlighted, auto-scrolling. Enter applies. **Esc closes the popover.** Mouse hover clears the keyboard highlight. Ours: Esc only clears the search. P1
- Selecting a profile closes the popover (ease-out 0.15).
- Wand trigger colours/tooltips: see §3.

### 8.10 SectionHeader — upstream `Components/SectionHeader.swift`: **match** (uppercase, letter-spaced, tertiary)

### 8.11 DropdownMenu / PopoverHost / ClickOutsideCoordinator / RadioButton
Generic macOS plumbing; we use WinUI Flyouts. The behaviour that matters: popovers follow the app theme (`appearancePreference`), click-outside dismisses, and **in-popup flyouts must not light-dismiss the tray popup**. Status: match (verify with the sample-rate ComboBox and the icon picker). P2

---

## 9. Settings window

Upstream: `Views/Settings/SettingsRootView.swift`, `Tabs/*`, `Components/*`, `MediaKeyOfflineCard.swift`. Ours: `Views/SettingsWindow.xaml(.cs)`, `ViewModels/SettingsViewModel.cs`. Status: **mostly match**. Window title "FineTune Settings" and tabs General / Audio / Shortcuts / Updates / About (icons `gearshape`, `speaker.wave.2`, `command`, `arrow.triangle.2.circlepath`, `info.circle`) match. The M3 redesign moves this onto `M3NavigationRail`.

| Tab / row | Upstream | Ours | Action |
|---|---|---|---|
| General › Launch at Login | "Start FineTune when you log in" | Windows wording | ok |
| General › Theme | ThemeTilePicker: System / Light / Dark tiles with mini mockups. Description "Match macOS, or lock to Light or Dark". | tiles, no description | Add description "Match Windows, or lock to Light or Dark". P3 |
| General › Device Disconnect Alerts | "Show notification when an audio device disconnects" | ok | match |
| Menu Bar › Icon Style | Default / Speaker / Device / Waveform / Equalizer. "How FineTune appears in your menu bar". | same 5, under "Appearance" | ok |
| Menu Bar › Popup Size | Compact / Comfortable / Spacious tiles. "Smaller fits more on screen; larger leaves more breathing room." | tiles, no description | Add the description. P3 |
| Data › Reset All Settings | "Clear all volumes, EQ, and device routings". Red bordered "Reset". Confirmation title **"Reset all settings?"**, message "This cannot be undone.", buttons Reset (destructive) / Cancel. Also resets the system-sounds device to follow default. | "Reset All Settings…" + ContentDialog | Check the dialog title text. P3 |
| Audio › Default Volume | VolumeSlider 10 %…100 %, width 280. "Initial volume for new apps". | slider + % | Make sure the minimum is 10 %. P3 |
| Audio › Loudness Compensation | one switch driving both compensation and equalization. "Boost low frequencies at low volume". | same (+ Tier B note) | match |
| Audio › Lock Input Device | "Prevent auto-switching when devices connect" | dynamic text | ok |
| Audio › System Sounds | **Device picker**: follow default (globe) or an explicit output device. "Where alerts and effects play". | read-only default name | **Partial**: Windows has no supported per-session system-sounds routing in our engine. Keep read-only, or add a picker if the engine gains `IAudioPolicyConfigFactory` routing for the system-sounds session (Engine-Win decision). P3 |
| Audio › Alert Volume | slider, refreshed every 2 s | slider | Add periodic refresh while the tab is visible (external changes from the Volume Mixer). P3 |
| Shortcuts › Volume Step | Coarse (12.5 %) / Normal (6.25 %) / Fine (3.13 %) / Extra-Fine (1.56 %). Description "How much each keypress changes the volume. Applies to media keys, configured hotkeys, and arrow-key nav in the popup." | menu + shorter description | ok |
| Shortcuts › Media Keys Control | switch. Accessibility prompt strip and "Media keys offline" card (Retry) when applicable. | switch + status text | Offline card analog: when the hook fails, show an M3 error card "Media keys offline" + Retry (re-install the hook). P3 |
| Shortcuts › HUD Style | **Shown only when media keys are enabled** (and trusted). "How the volume indicator appears". Tahoe / Classic. | always shown, no description | Hide the row when Media Keys Control is off. Add the description. P2 |
| Shortcuts › Hotkeys | 4 rows: "Toggle FineTune Popup" — "Show or hide the menu bar popup". "App Volume Up" — "Raise volume for the app playing audio". "App Volume Down" — "Lower volume for the app playing audio". "App Mute" — "Mute or unmute the app playing audio". | titles ok; subtitles "Works over fullscreen apps" / "Hold to repeat" / "Targets the app you are using" | Use the upstream descriptions ("…the notification-area popup"). Keep our hints as a second line if wanted. P3 |
| Updates | "Software Updates" › "Automatic updates" ("Check for new versions automatically"), "Last checked" with description "Version X · *3 days ago*" / "Never checked" + "Check Now" | richer Velopack UI | ok |
| About | App icon (96), "FineTune", "Version X (build)". Chips: **Donate** (primary, `heart.fill` pink) and **Star on GitHub** (`star` → `star.fill` yellow on hover). Footer "GPL-3.0" link · "© 2026 Ronit Singh". | 3 chips + port attribution + licence text | Add the hover icon/colour change on the chips. P3 |

---

## 10. HUDs

Upstream: `Views/HUD/TahoeStyleHUD.swift`, `ClassicStyleHUD.swift`, `HUDWindowController.swift` (incl. private `PerAppHUD`). Ours: `Views/TahoeHudWindow.*`, `Views/ClassicHudWindow.*`, `ViewModels/HudViewModel.cs`, `HudController.cs`, `Views/HudWindowChrome.cs`. Status: **match** (M3 restyle pending per spec).
- Tahoe: 300×72 (radius 22 → M3 spec 36). Device name (bold, tail truncation, a space when empty). Speaker bucket icon (muted red when muted). Draggable slider (dim 0.5 when muted). "*n*%" right-aligned width 36. Hover pauses auto-hide. Narrator "*Device*, volume *n* percent" / "*Device*, muted, volume at *n* percent". Ours: ok.
- Classic: 200×200, 80 pt icon (offset +2 when muted/0), 16 tiles of 7.5 pt, click-through, no percentage. Narrator "Muted" / "Volume *n* percent". Ours: ok.
- Per-app HUD: app icon (28, fallback `app.dashed`) + title. Content: volume bar + %, or "Muted"/"Unmuted", or **"Not controlled by FineTune"**. Ours: "Not playing audio" variants. Optionally align the text. P3
- Timing: hide after 1100 ms. Fade in 0.12 s (0.08 with reduced motion), fade out 0.11 s. Skipped when a fullscreen app is in front or the popup is visible (per-app HUDs bypass the fullscreen check). Ours: 1100 ms, 180 ms fade. Reduced-motion variant missing (use `UISettings.AnimationsEnabled`). P3
- Position: upstream Tahoe top-right, Classic bottom-centre (+140). Ours bottom-centre for both (Windows convention). Intentional.

---

## 11. Menu bar icon → tray icon

Upstream: `Views/MenuBar/MenuBarIconState.swift`, `MenuBarIconCoordinator.swift`, `MenuBarDeviceIconResolver.swift`. Ours: `TrayIconCoordinator.cs`. Status: **match**. Five styles. Speaker style follows volume buckets (<0.01 / <0.34 / <0.67 / else) and muted. Device style shows the default device symbol and flashes the new device on a switch. Waveform/equalizer are static. Keep the bucket thresholds identical in the M3 icon set.

---

## 12. Items present only on Windows (keep)
Tier B / Driverless callouts and Full DSP install flow; "Reset" EQ button; multi-device "Up to 8 devices play in sync."; inspector richer format string; "Not running" badge on pinned inactive apps; tray context menu; Velopack update UI; port attribution in About. These are not gaps.

## 13. Suggested ownership
- UI-Popup agent: §0 items 1–9, §1–§8.
- Shell agent: §9, §10, §11.
- App-Core (Core): ignored-app list for the edit grid (§6), the `GetVisibleDevices` empty fallback (§1.2), the multi routing subtitle wording (§2), and an `IgnoredAppCount` source.
