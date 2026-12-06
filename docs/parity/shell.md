<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh. -->
# Parity audit: shell surfaces (Settings, HUDs, tray icon, permissions, notifications, URL scheme, shortcuts)

Audit date 2026-12-06. Upstream: `ronitsingh10/FineTune@main`, read from raw.githubusercontent.com. Windows tree: working copy on top of `97d8ff9`, including the redesign's uncommitted files.
This file goes deeper than `docs/UI_PARITY.md` §9–§11 and replaces it where they differ. Upstream paths are relative to `FineTune/`. "Ours" paths are relative to `src/`.
Status values: **match**, **partial**, **missing**, **n/a** (macOS-only, with the Windows equivalent named), **extra** (Windows-only; keep).
Visual styling follows the M3 Expressive spec. Parity means the same structure, texts, states and behaviour, not the macOS look.

Priority: **P1** = user-visible behaviour or text is wrong or missing. **P2** = a state or behaviour detail. **P3** = polish.

---

## 0. Gap list (do these first)

| # | Gap | Upstream ref | Owner file(s) | P |
|---|---|---|---|---|
| 1 | Only the disconnect toast exists. Add the **reconnect** and **default-device-changed** toasts, and change the disconnect texts to upstream (§6). | `Audio/Engine/AudioEngine.swift` L1432, L1516, L1640–1792 | `FineTune.Core/Services/AudioEngineCoordinator.Devices.cs` (+ new events), `FineTune.App/Services/ToastService.cs`, `App.xaml.cs` L254 | P1 |
| 2 | HUD slider drag never **auto-mutes at 0** (it only unmutes) and plays no volume-feedback sound. | `FineTuneApp.swift` `hud.volumeWriter` | `FineTune.App/ViewModels/HudViewModel.cs` `ApplySliderVolume` | P1 |
| 3 | Per-app (hotkey) HUDs are suppressed by the fullscreen check. Upstream bypasses that check for them (the user asked explicitly). Upstream also always renders per-app HUDs as the **Tahoe** pill, click-through, whatever the HUD style setting. | `Views/HUD/HUDWindowController.swift` `presentPerApp` | `FineTune.App/HudController.cs` `ShowCore`/`IsSuppressed`/`GetWindow` | P1 |
| 4 | Settings › Shortcuts: **HUD Style row must be hidden** when Media Keys Control is off. Add the "Media keys offline" card with Retry when the keyboard hook is not active. | `Views/Settings/Tabs/ShortcutsTab.swift`, `MediaKeyOfflineCard.swift` | `Views/SettingsWindow.xaml`, `ViewModels/SettingsViewModel.cs` | P1 |
| 5 | Settings › General section order, section names and texts differ from upstream (General / Menu Bar→"Notification Area" / Data). The reset dialog texts differ, and the "Reset" button label differs (§1.2). | `Tabs/GeneralTab.swift` | `Views/SettingsWindow.xaml(.cs)` | P1 |
| 6 | `finetune://set-volumes` semantics: upstream `volume=N` means **linear gain N/100**; ours treats N as a slider percentage. A decision is needed (§7.2). | `Utilities/URLHandler.swift` L69–120 | `FineTune.Core/Services/UrlHandler.cs` | P2 |
| 7 | The tray device glyph has no **priority-order fallback** when the default device is unavailable. The flash lasts 1.5 s; upstream uses 1.1 s, in step with the HUD hide delay. | `Views/MenuBar/MenuBarDeviceIconResolver.swift`, `MenuBarIconCoordinator.swift` `flashDuration` | `FineTune.App/TrayIconCoordinator.cs`, `FineTune.Core/Models/MenuBarIconStyle.cs` `DeviceFlashDuration` | P2 |
| 8 | HUD screen-reader **announcement** on every show is missing. Upstream posts NSAccessibility `announcementRequested`. Windows equivalent: `AutomationPeer.RaiseNotificationEvent`. | `HUDWindowController.swift` `postAccessibilityAnnouncement` | `Views/TahoeHudWindow.xaml.cs`, `Views/ClassicHudWindow.xaml.cs` | P2 |
| 9 | Volume feedback sound can never play. `AudioEngineCoordinator.PlayVolumeFeedbackSound` defaults to false and nothing sets it. Upstream follows the system preference, and Shift inverts it (§8.3). | `Audio/Feedback/VolumeFeedbackPlayer.swift` | `App.xaml.cs` / `SettingsViewModel.cs` (+ new setting) | P2 |
| 10 | Audio tab: the Default Volume and Alert Volume sliders need an **editable percentage field** (upstream `VolumeSlider` = Slider + `EditablePercentage`). Alert volume also needs a **2 s poll** while the tab is visible. | `Settings/Components/VolumeSlider.swift`, `Tabs/AudioTab.swift` | `Views/SettingsWindow.xaml`, `SettingsViewModel.cs` | P2 |
| 11 | Hotkey subtitles must use the upstream descriptions. The display name for mute is "App Mute" (ours: "App Mute Toggle"). | `Tabs/ShortcutsTab.swift` `description(for:)`, `Shortcuts/ShortcutAction.swift` | `SettingsViewModel.cs` `HotkeyRowViewModel`, `FineTune.Core/Models/ShortcutAction.cs` `DisplayName` | P2 |
| 12 | About tab: the footer must be a "GPL-3.0" link plus "© {years} Ronit Singh" (year range). The version must be the single line "Version X (build)". The chips need hover icon swaps (§1.6). | `Tabs/AboutTab.swift`, `Components/AboutLinkChip.swift` | `Views/SettingsWindow.xaml`, `SettingsViewModel.cs` | P3 |
| 13 | Toast-permission analog: when Windows notifications are off for FineTune, show an inline strip under "Device Disconnect Alerts" (§5.3). | `Components/AccessibilityPromptStrip.swift` (pattern) | `SettingsWindow.xaml`, `ToastService.cs` | P3 |
| 14 | M3 redesign items required by the spec but absent from Settings: Appearance **Color** (6 swatches + "Windows accent") and **Translucent background**. They map to `AppearanceSettings.Swatches` / `TranslucentBackground`. | spec §Design decisions | `SettingsWindow.xaml`, `SettingsViewModel.cs` | P1 (spec) |

---

## 1. Settings window

Upstream: `Views/Settings/SettingsRootView.swift`, `Tabs/{General,Audio,Shortcuts,Updates,About}Tab.swift`, `Components/*`, `MediaKeyOfflineCard.swift`.
Ours: `FineTune.App/Views/SettingsWindow.xaml(.cs)`, `FineTune.App/ViewModels/SettingsViewModel.cs`, `Components/HotkeyRecorder.xaml(.cs)`. The redesign moves navigation to `Material/M3NavigationRail.cs`.

### 1.1 Window shell — **partial**

| Element | Upstream | Ours | Action |
|---|---|---|---|
| Title | `WindowTitleBridge(title: "FineTune Settings")` | "FineTune Settings" | match |
| Size | fixed `720 × 560` | 720×560, not resizable, not maximizable | match |
| Tabs (order, label, icon) | General `gearshape` · Audio `speaker.wave.2` · Shortcuts `command` · Updates `arrow.triangle.2.circlepath` · About `info.circle` | same order and labels in NavigationView with Segoe glyphs | On `M3NavigationRail` use Material Symbols `settings`, `volume_up`, `keyboard_command_key`, `sync`, `info`. Use FILL=1 for the selected item. |
| Initial tab | `.general` on every open (`@State selection = .general`) | — | Open on General unless the caller asks for a specific tab. A deep link to Shortcuts from the hook-failure state is allowed. |
| Theme | `.preferredColorScheme(appearance)` + `WindowAppearanceBridge`: follows the Theme setting live | follows `AppearanceMode` | match (verify a live switch while the window is open) |
| Closing | `applicationShouldTerminateAfterLastWindowClosed = false`: closing never quits | window destroyed, app keeps running | match |
| Open paths | popup gear button (`openSettingsWindow`: exits edit mode saving → popup resigns key → app activates → `openSettings()`), and ⌘, | popup gear + tray context menu "Settings…" | match. Optional: add Ctrl+, inside the popup as the ⌘, analog (P3). |
| Page layout | ScrollView, padding 20, sections spaced 24. **No page title**: the tab label is the only heading. Scroll indicators hidden. | Page title TextBlock per page, padding 24 | Page headline is allowed in M3. Section order and texts below are what matters. |
| Section chrome | `SettingsSection`: title 13 pt semibold, 10 pt gap, card radius 10, 0.5 pt separator border. Rows: `SettingsRow` (title 13 medium, description 11 secondary, trailing control, padding 16×12, min height 52), separated by an inset `SettingsRowDivider` (leading 16). | Fluent cards | Rebuild as M3 cards: section title (titleSmall), rows with min height 52 and a trailing control, inset dividers. |

### 1.2 General tab — **partial** (P1 on structure and texts)

Upstream sections, in this exact order:

**Section "General"**
| Row title | Description (exact) | Control | Ours | Action |
|---|---|---|---|---|
| Launch at Login | "Start FineTune when you log in" | switch (small) | same, description "Start FineTune in the notification area when you sign in to Windows." | ok. The Windows wording is acceptable. |
| Theme | "Match macOS, or lock to Light or Dark" | `ThemeTilePicker` | in the "Appearance" section, no description | Move it into **General** after Launch at Login. Description: **"Match Windows, or lock to Light or Dark"**. |
| Device Disconnect Alerts | "Show notification when an audio device disconnects" | switch | "Show a notification when an output device disconnects." | Use the upstream text. The setting also gates the reconnect and default-changed toasts (§6), so keep "audio device". |

**Section "Menu Bar"** → rename **"Notification Area"** (Windows term)
| Row | Description | Control | Ours | Action |
|---|---|---|---|---|
| Icon Style | "How FineTune appears in your menu bar" → **"How FineTune appears in the notification area"** | `IconStyleSegmentedControl` | Segmented, icon + caption, tooltips | ok. Upstream is icon-only, 30×30 per option, selected = accent tint 15 % fill + 1.5 pt accent stroke, `easeInOut 0.15` on change, accessibility label = style name. An M3 connected button group with icon-only segments (tooltip = name) is the parity form. |
| Popup Size | "Smaller fits more on screen; larger leaves more breathing room." | `PopupSizeTilePicker` | tiles, no description | Add the description. |

**Section "Data"**
| Row | Description | Control | Ours | Action |
|---|---|---|---|---|
| Reset All Settings | "Clear all volumes, EQ, and device routings" | bordered small destructive button labelled **"Reset"** (red tint) | "Restores app volumes, routing, EQ, …" + filled red "Reset All Settings…" in a section named "Reset" | Rename the section to **"Data"**, the button to **"Reset"** (M3 outlined/tonal with error colour), and use the upstream description. |

Reset confirmation (upstream `confirmationDialog`):
- Title **"Reset all settings?"** (title visible)
- Message **"This cannot be undone."**
- Buttons **"Reset"** (destructive) and **"Cancel"** (cancel role, default focus)
- Ours: title "Reset All Settings?" with a long body text. Change it to the exact upstream strings. A one-line list of what is reset may stay under the message, but keep "This cannot be undone." as its own line.
- Behaviour on confirm (upstream `onResetAll` → `SettingsManager.resetAllSettings()` + `audioEngine.handleSettingsReset()` + `deviceVolumeMonitor.setSystemFollowDefault()`) clears: app volumes, boosts, routing, mutes, EQ, pinned, ignored, AppSettings → defaults, system-sounds follows default, locked/preferred input, DDC + software device volumes/mutes/saved volumes, tier overrides, icon overrides, output/input priority, hidden devices, AutoEQ selections/favourites (preamp → on), selection modes, multi-device UIDs, user EQ presets, and unregisters launch at login. Verify that ours (`SettingsViewModel` reset → coordinator) also clears **user EQ presets**, **hidden devices**, **icon overrides** and **AutoEQ favourites**, and re-registers the default hotkeys. Windows v13 additions (scenes, jam room, recorder, sleep timer) should also return to defaults. Document the choice.

Tile pickers (Theme / Popup Size), upstream `Components/ThemeTilePicker.swift`:
- Tile = preview 72×46, radius 6, stroke `separator` 0.5 pt, **selected = accent stroke 2 pt**. Label under it 11 pt: **semibold + primary colour when selected**, regular + secondary when not. `easeOut 0.15` animation on selection (off with reduced motion). The whole tile is a button with the selected trait. Narrator name = "System"/"Light"/"Dark" or "Compact"/"Comfortable"/"Spacious".
- Theme previews: System = left half light window + right half dark window. Light / Dark = one mock window (title bar 9 pt with three dots, three stripe bars 18/26/14 wide). On Windows use a mock window with a caption-button cluster at top right instead of traffic lights.
- Popup-size previews: always **three mock rows**. Only the popup width (52/62/70), padding (3/4.5/6) and row spacing (2.5/4/5.5) change. Ours: 3 rows. ok.

### 1.3 Audio tab — **partial**

Upstream sections:

**Section "Volume"**
| Row | Description | Control | Ours | Action |
|---|---|---|---|---|
| Default Volume | "Initial volume for new apps" | `VolumeSlider` range **0.1…1.0**, width 280, followed by `EditablePercentage` (width 44, typed entry clamped 10…100) | slider 10–100 + read-only % text, description "Starting volume for apps FineTune has not seen before." | Replace the read-only % with the shared `EditablePercentage` component (click → type → Enter/blur commits, Esc cancels, clamp to 10–100). Use the upstream description. |
| Loudness Compensation | "Boost low frequencies at low volume" | one switch driving both `loudnessCompensationEnabled` and `loudnessEqualizationEnabled` (on only if both are on) | same, plus Tier B caution line | match. Keep the Tier B line (extra). The upstream description is the short one: move the ISO/BS.1770 detail to a tooltip. |

**Section "Devices"**
| Row | Description | Control | Ours | Action |
|---|---|---|---|---|
| Lock Input Device | "Prevent auto-switching when devices connect" | switch. Turning it on calls `handleInputLockEnabled()` (locks the current input now). | dynamic description | ok. Verify that turning it on locks the current input immediately. |
| System Sounds | "Where alerts and effects play" | `SystemSoundsDevicePicker` = popup `DevicePicker` (single mode, trigger width 160): "follow default" entry plus every output device, priority-sorted, with icon overrides | read-only device name in a separate "System Sounds" section | **partial**. Move it under "Devices". Keep it read-only unless the engine can route the `@systemsounds` session (Engine decision, see UI_PARITY §9). Read-only form: show the device icon + name in the same 160-wide trigger shape, disabled, with tooltip "Windows plays system sounds on the default output device". |
| Alert Volume | "Volume for alerts and notifications" | `VolumeSlider` 0…1, width 280, + `EditablePercentage`. **Polled every 2 s** while visible (`.task` loop calling `refreshAlertVolume()`). | slider + read-only %, no polling | Add `EditablePercentage`. Add a 2 s DispatcherQueueTimer running while the Audio page is visible and the window is open. The Volume Mixer can change the value outside FineTune. |

**Extra (keep):** the "Audio Engine" section (Full DSP / Driverless status, install/remove virtual sink, "Locate setup…", "Get the driver package"). Place it after "Devices".

### 1.4 Shortcuts tab — **partial**

**Section "Volume"**
| Row | Description (exact upstream) | Control | Ours | Action |
|---|---|---|---|---|
| Volume Step | "How much each keypress changes the volume. Applies to media keys, configured hotkeys, and arrow-key nav in the popup." | menu picker: "Coarse (12.5%)", "Normal (6.25%)", "Fine (3.13%)", "Extra-Fine (1.56%)" (default Normal) | ComboBox, same items. Description "Used by media keys, hotkeys and the popup's ← / → keys (Shift doubles it)." | Use the upstream sentence. Ours adds "Shift doubles it": keep it only if the popup really does that. |

**Section "Media Keys"** (rows appear conditionally, in this order):
1. **Media Keys Control**: "Use F11/F12 (or volume keys) to control FineTune" → Windows: **"Use the volume keys to control FineTune"**. Switch. A change calls `mediaKeyMonitor.reconcile()`. Ours: switch + status dot + status text. Keep the status line (extra), but see 2.
2. **AccessibilityPromptStrip**, only if Accessibility is not trusted: **n/a**. The Windows LL keyboard hook needs no permission. Do not port the strip itself. Its "Granted" flourish pattern is reused in §5.3.
3. **MediaKeyOfflineCard**, only if `mediaKeyStatus.isOffline` (tap disabled by the OS twice inside the watchdog window). **missing**. Windows trigger: the engine's WH_KEYBOARD_LL hook failed to install or was silently removed (hook timeout), i.e. our "Not active — the keyboard hook could not be installed" state. Card layout:
   - leading icon `exclamationmark.circle.fill`, 18 pt, system **orange** (M3: `error`/warning custom colour), 2 pt top inset
   - title **"Media keys offline"** (row name bold)
   - body (caption, tertiary): upstream "The system disabled FineTune's event tap — usually after a sleep/wake cycle or a main-thread stall. Retry to reinstall it." → Windows: **"Windows removed FineTune's keyboard hook — usually after sleep/wake or when the app stopped responding. Retry to reinstall it."**
   - button: `arrow.clockwise` + **"Retry"** (glass/tonal). Reinstalls the hook (`AudioEngineCoordinator` media-key re-enable). Hint "Reinstalls the media-key event tap." → "Reinstalls the media-key keyboard hook."
   - card: material fill, radius = button radius, 0.5 pt orange stroke at 35 %. Narrator name "Media keys offline. Retry to reinstall the event tap." (Windows: "…keyboard hook.")
4. **HUD Style**: shown **only when** `mediaKeyControlEnabled` (upstream: `&& accessibility trusted`, which is always true on Windows). Description **"How the volume indicator appears"**. Control `HUDStyleSegmentedControl`: two thumbnail buttons of 60×26 (thumb 52×22, radius 6). Selected = accent 15 % fill + 1.5 pt accent stroke. Animation `easeInOut 0.15`. Labels "Tahoe"/"Classic" as accessibility labels. Thumbnails: Tahoe = rounded pill with a dot plus a track with a 14 pt fill. Classic = 22×22 square with a speaker glyph above 4 tiles (2 filled). Ours: large tiles, always visible, no description. **Hide the row when Media Keys Control is off** (collapse with an M3 expand/fade). Add the description. Thumbnails may stay larger in M3, but should depict the M3 HUDs (pill radius 36 / square radius 48).

**Section "Hotkeys"**: one row per `ShortcutAction`, in this order:
| Title (exact) | Description (exact) | Ours title / subtitle | Action |
|---|---|---|---|
| Toggle FineTune Popup | "Show or hide the menu bar popup" → **"Show or hide the FineTune popup"** | same / "Works over fullscreen apps" | Use the upstream description. Optionally keep our hint as tooltip text. |
| App Volume Up | "Raise volume for the app playing audio" | same / "Hold to repeat" | Use the upstream description. "Hold to repeat" may go in a tooltip. |
| App Volume Down | "Lower volume for the app playing audio" | same / "Hold to repeat" | same |
| App Mute | "Mute or unmute the app playing audio" | **"App Mute Toggle"** / "Targets the app you are using" | Rename the display name to **"App Mute"** (`ShortcutAction.DisplayName`; persistence keys unchanged). |

Recorder (upstream `KeyboardShortcuts.Recorder`): placeholder **"Record Shortcut"**. While recording, shows the pressed modifiers. Esc cancels, Backspace/Delete clears, a clear (×) button appears when set, a conflicting system shortcut shows an alert. Ours (`HotkeyRecorder`): placeholder "Record Shortcut", Esc cancels, Backspace/Delete clears, clear button with tooltip "Clear shortcut", status line for conflicts / "Already used by another app — record a different shortcut.", and "Moved from …"/"Now used by …" when reassigning inside FineTune. **match + extra**. Our trailing explanatory text under the card ("App shortcuts control the app that is playing audio…") is extra. Keep it.

### 1.5 Updates tab — **match + extra**

Upstream: section **"Software Updates"**:
- Row **"Automatic updates"**, description **"Check for new versions automatically"**, switch bound to the updater's automatic checks.
- Row **"Last checked"**, description **"Version {short} · {relative}"**, using an abbreviated relative date (Foundation `RelativeDateTimeFormatter.abbreviated`, e.g. "2 hr. ago"), or **"Version {short} · Never checked"**. Trailing bordered small button **"Check Now"**.

Ours: no section title. "Automatic updates" with "Check GitHub Releases for a new version once a day.". Row title = dynamic status, detail = "Last checked: …". Plus available / downloading / ready-to-install / release notes / manual-update InfoBar (extra).
Action (P3): add the section title "Software Updates". Make the second row's **title** "Last checked" and its description "Version X · 2 hr. ago" / "Version X · Never checked" (use `RelativeTimeFormatter`). Show the dynamic status (up to date / available / error) as a separate line or InfoBar. Keep the Velopack flows.

### 1.6 About tab — **partial**

| Element | Upstream (exact) | Ours | Action |
|---|---|---|---|
| Layout | vertically centred block (Spacer above and below), chips row, footer pinned to the bottom (16 top / 16 bottom) | top-aligned stack | Centre the icon/name/version block vertically. Pin the chips + footer at the bottom. |
| Icon | app icon 96×96, high-quality interpolation | 96×96 | match |
| Name | "FineTune" 22 pt semibold | TitleTextBlock | match (M3 headlineSmall) |
| Version | **"Version {CFBundleShortVersionString} ({CFBundleVersion})"**, 12 pt monospaced, secondary | "Version X" + separate "Build … · arch · engine" line | Make the main line "Version 1.2.3 (456)" in monospaced tabular figures. Keep "x64 · Full DSP" as a smaller extra line. |
| Chip "Donate" | primary chip: icon `heart.fill` always filled pink. Capsule fill pink 12 % (18 % hover), stroke pink 35 % (55 % hover) 0.5 pt. Text primary. Opens `https://ko-fi.com/ronitsingh10`. | Fluent button, red heart, tooltip = URL | Restyle as an M3 tonal "primary" chip with pink-tinted container, hover state as listed, `easeOut 0.12` hover animation (off with reduced motion). Tooltip optional. |
| Chip "Star on GitHub" | outlined chip: icon `star` → **`star.fill` yellow on hover** (symbol replace transition). Text secondary → primary on hover. Fill white 6 % on hover. Opens `https://github.com/ronitsingh10/FineTune`. | button, static star | Add the hover icon swap (Material Symbol `star` FILL 0→1, colour → yellow). |
| Chip "Star the Windows port" | — | extra | keep (same hover behaviour as Star) |
| Chip metrics | icon + label 11 pt medium, gap 6, padding 10×6, capsule | 12×5, radius 14 | M3 assist chip (height 32, full radius). |
| Footer | **"GPL-3.0"** (plain button → opens `https://github.com/ronitsingh10/FineTune/blob/main/LICENSE`) · "·" · **"© {years} Ronit Singh"**, where years = "2026" or "2026-{current}". 10 pt, tertiary. | "GPL-3.0 · © 2026 Ronit Singh" static text + port attribution + warranty paragraph | Make "GPL-3.0" a link. Compute the year range. Keep the port attribution and warranty text (GPL requirement, extra) as small text under the footer. |

---

## 2. HUDs

Upstream: `Views/HUD/TahoeStyleHUD.swift`, `ClassicStyleHUD.swift`, `HUDWindowController.swift` (incl. private `PerAppHUD`).
Ours: `Views/TahoeHudWindow.xaml(.cs)`, `Views/ClassicHudWindow.xaml(.cs)`, `Views/HudWindowChrome.cs`, `ViewModels/HudViewModel.cs`, `HudController.cs`, `FineTune.Core/Models/HudStyle.cs`.

### 2.1 Controller behaviour — **partial**

| Behaviour | Upstream | Ours | Action |
|---|---|---|---|
| Auto-hide | 1100 ms after the last show, for both styles | `HudStyleExtensions.AutoHideDelay` 1100 ms | match |
| Hover | Tahoe: hover cancels the hide timer, leaving reschedules the full 1100 ms | hover pauses | match |
| Fade in | alpha 0→1, 0.12 s easeOut (0.08 s with reduce motion). Only when not already visible; a visible HUD just updates. | 120 ms, skipped when animations are off | Reduced motion: upstream still fades, in 0.08 s. Ours skips the fade. Acceptable. P3 |
| Fade out | 0.11 s easeInEaseOut (0.08 reduced), then orderOut | 110 ms | match |
| Suppress: popup visible | device and per-app HUDs both skipped while the popup is visible | suppressed | match |
| Suppress: fullscreen | **device HUD only**. Per-app HUDs (hotkeys) **bypass** the fullscreen guard. | `IsSuppressed()` applies to all variants | **Gap (P1)**: skip the fullscreen check for `AppVolume`/`AppMute`/`NoControllableApp` variants. |
| Per-app HUD style | always the Tahoe-size pill (300×72), **click-through** (`ignoresMouseEvents = true`), even when the setting is Classic | `GetWindow(settings.HudStyle)` for all variants | **Gap (P1)**: always route per-app variants to `TahoeHudWindow` in non-interactive mode (no slider drag; volume shown as a 4 pt progress bar, see 2.3). |
| Device HUD interactivity | Tahoe takes mouse events (drag + hover). Classic is click-through. | same (Metrics.ClickThrough) | match |
| Position | Tahoe top-right, 8 pt inset from the visible frame. Classic bottom-centre, +140 pt. (When native-HUD suppression is degraded, Tahoe moves to 25 % width; macOS only.) | Tahoe bottom-centre +56, Classic bottom-centre +120 | Intentional Windows placement (UI_PARITY §10). The suppression-degraded shift is **n/a**: our hook swallows the keys, so the Windows flyout never shows. |
| Theme | panel appearance refreshed on **every show** | `ShowHud(settings.Appearance)` per show | match |
| Screen-reader announcement | every show posts `announcementRequested` (medium priority): device = "{device}, volume {n} percent" / "{device}, muted" ("Unknown device" when the name is empty). Per-app = "{title}, volume {n} percent" / "{title}, muted" / "{title}, unmuted" / "{title}, not controlled by FineTune". | only `AutomationProperties.Name` | **Gap (P2)**: on show, call `FrameworkElementAutomationPeer.FromElement(RootGrid)?.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, text, "FineTuneHud")` with these exact strings. |
| HUD slider writes (device) | slider fraction → mute logic: **muted and fraction > 0.001 → unmute; not muted and fraction ≤ 0.001 → mute**. Then gain via the device tier mapping, then the **volume feedback pop** (`VolumeFeedbackPlayer.requestFeedback`). | unmute only, no auto-mute, no feedback | **Gap (P1)**: add the auto-mute at ≤ 0.001 (`VolumeMapping.MuteThreshold`) for the device variant. Request feedback (`IAudioEngine.PlayVolumeFeedback`, throttled 0.15 s in the engine) when the feedback setting is on (§8.3). |
| Sticky drag value | while dragging, the HUD shows the drag value. Any external change of volume or mute drops it. | `_suppressSliderWrite` + RefreshFromModel | match |
| Scroll wheel | `.scrollWheelStep` on the Tahoe slider (wheel steps the value) | M3Slider wheel | verify M3Slider in the HUD handles PointerWheelChanged, and the wheel also restarts the hide timer (`UserInteracted`). |
| Shutdown | `shutdown()` on willTerminate hides without animation | `Hide()` / dispose | match |

### 2.2 Tahoe (device) — **partial (M3 restyle, intentional extras)**

Upstream layout, 300×72, radius 22, `.regularMaterial`, 1 pt `hudBorder` (black 15 % light / white 8 % dark), padding 14 h, 14 top, 12 bottom:
- Row 1: device name, row-name bold, primary, one line, **tail truncation**. A single space when empty (keeps the height).
- Row 2 (spacing 8): speaker glyph 13 pt in an 18×18 frame. Glyph by percent: 0 → `speaker.fill`, 1–33 → `wave.1`, 34–66 → `wave.2`, ≥ 67 → `wave.3`, muted → `speaker.slash.fill`. Colour `mutedIndicator` (red) when muted, else `hudTileActive` (primary 70 %). Glyphs hard-swap, no crossfade. Then the slider (no unity marker), **opacity 0.5 when muted**. Then the percentage **"{n}%"**, 11 pt semibold monospaced digits, secondary, width 36, right-aligned.
- When dragged to 0 % the display counts as muted (icon + dim).

Ours (M3 per spec): 300×72, radius 36, leading 48 dp tonal icon button (mute toggle, label "Mute"/"Unmute", destructive when muted), title + percent row, then M3Slider. Extras: click-to-mute on the icon. Check:
- Percentage text: upstream always shows "{n}%". Ours shows **"Muted"** while muted. Change it to always show the number, and keep the muted state on the icon + dimming. P3
- Empty device name → keep the row height (ours: verify `DisplayTitle` is never empty-collapsed). P3
- Upstream Narrator label: "{device}, volume {n} percent" / "{device}, muted, volume at {n} percent" (ours `AccessibleText`: verify the exact wording). P3

### 2.3 Per-app HUD (`PerAppHUD`, private in HUDWindowController.swift) — **partial**

Upstream, 300×72, radius 22, same material/border/padding, HStack spacing 10:
- Leading app icon 28×28. Fallback symbol `app.dashed` 20 pt, secondary (Material Symbol suggestion: `apps` / `deployed_code`).
- Title (row-name bold, one line, tail truncation), then spacing 6, then the content row:
  - **volume**: glyph (same buckets, muted red at 0 %), a **non-interactive 4 pt capsule progress bar** (track secondary 25 %, fill `hudTileActive`, dimmed 0.5 at 0 %), then "{n}%" width 36.
  - **mute**: glyph `speaker.slash.fill` (red) or `speaker.wave.2.fill`, then the text **"Muted"** / **"Unmuted"** 11 pt semibold secondary.
  - **notControlled**: single line **"Not controlled by FineTune"** 11 pt medium secondary.
- Title fallback for notControlled: running app `localizedName` → bundle id → **"FineTune isn't controlling this app yet"**. When no target app resolves at all, upstream shows the HUD with no name/icon, so the title is that fallback sentence.
- Shown for hotkeys even with Media Keys Control off.

Ours: `HudVariant.AppVolume/AppMute/NoControllableApp`. Texts "Muted"/"Unmuted" and `NotControlledText` match. Gaps:
- Use the fallback title "FineTune isn't controlling this app yet" when there is no app name. Ours shows just "Not controlled by FineTune". P2
- Volume variant must be read-only (no draggable slider, click-through) to match upstream. If an interactive slider is kept for app volume, document it as an extra. It must still not block clicks when the setting is Classic (see 2.1). P2
- Fallback icon when the app icon is missing: ours `AppFallbackIcon` glyph E5C3 → ok.

### 2.4 Classic — **match (M3 restyle pending)**

Upstream: 200×200, radius 16, regular material, 1 pt hudBorder, click-through, **no percentage label**. Top 100 pt area: 56 pt spacer, 80 pt glyph (same buckets, `speaker.slash.fill` when muted), y-offset +2 pt when muted or 0 %. Bottom 80 pt area: 40 pt spacer, then a row of **16 square tiles 7.5 pt, spacing 2, side inset 20**. Filled count = round(display × 16) (0 when muted). Active `hudTileActive` (primary 70 %), inactive `hudTileInactive` (primary 20 %). The tile change animates with `quick` spring (response 0.2, damping 0.85). Narrator: "Muted" / "Volume {n} percent".
Ours: constants in `HudStyleExtensions` match. M3 spec: radius 48, rounded tiles. Check that the filled-count change animates (an M3 fast-effects spring on tile colour/scale). Use M3 `onSurface`-based tones for the active/inactive tiles, matching the 70 % / 20 % contrast. P3

---

## 3. Tray icon (upstream menu bar icon)

Upstream: `Views/MenuBar/MenuBarIconState.swift`, `MenuBarIconCoordinator.swift`, `MenuBarDeviceIconResolver.swift`, `MenuBarIconImage+NSImage.swift`, `Settings/Types/SettingsUITypes.swift` (`MenuBarIconStyle`).
Ours: `FineTune.App/TrayIconCoordinator.cs`, `Interop/TrayIcon.cs`, `FineTune.Core/Models/MenuBarIconStyle.cs`. Status: **partial**.

| Aspect | Upstream | Ours | Action |
|---|---|---|---|
| Styles (order, raw value) | Default (`MenuBarIcon` asset), Speaker (`speaker.wave.2.fill`), Device (`headphones` placeholder), Waveform (`waveform`), Equalizer (`slider.vertical.3`). Default style = **Default**. | same 5, JSON lowercase | match |
| Speaker style | muted → `speaker.slash.fill`. Volume buckets: **< 0.01 zero, < 0.34 low, < 0.67 mid, else high**. NaN → zero. | `SpeakerIconLevelHelper`: pct ≤ 0, < 34, < 67 | match (percent rounding ≈ thresholds) |
| Device style symbol resolution | 1) the **current default output device**, if alive: icon override (if it resolves) or the derived symbol. 2) else the **first alive device in output priority order**: override or derived. 3) else the default ID: override by UID or derived. 4) else the neutral "unknown transport" symbol. | `DefaultOutputDevice` → `Glyphs.ForDevice` (honours `IconOverride`), else `Glyphs.Speakers` | Add step 2 (priority-order fallback). Validate the override key: an unknown key falls back to the derived glyph, never a blank icon. P2 |
| Device flash | on every media-key volume/mute event and on every default-output change to a valid device. Shows the device symbol for **1.1 s** (= HUD hide delay). If the same symbol is already flashing, only the timer is extended (no re-render). Applies to every style. | 1.5 s, all styles, on media keys + default change | Change `MenuBarIconStyleExtensions.DeviceFlashDuration` to **1.1 s** (or reference `HudStyleExtensions.AutoHideDelay`). Make sure a repeated flash with the same glyph does not re-render. P2 |
| Change animation | 0.18 s CATransition fade on every image change | instant swap | Windows tray icons cannot crossfade. **n/a**; acceptable. |
| Stable size | fixed 22×18 canvas so the status item never changes width | fixed system icon sizes | n/a (Windows icons are fixed-size) |
| Template rendering | template image (system tints for light/dark menu bar) | renders light/dark variants on WM_SETTINGCHANGE "ImmersiveColorSet" | match |
| Launch frame | the first status-item image already uses the chosen style (no speaker flash at launch) | `Render(force)` at Start | verify no Default→style flicker on start. P3 |
| Accessibility | image accessibilityDescription "FineTune" | tooltip "FineTune\n{device} · {n}%/Muted" | extra (richer tooltip). Keep it ≤ 127 chars. |
| Click | left click toggles the popup. **No context menu.** | left = popup. Right = menu "Open FineTune", "Settings…", "Quit FineTune". | extra (keep; Windows convention). In the M3 redesign the native Win32 menu stays (a XAML menu needs a window). |
| Settings re-tracking | observes volume, mute, icon style, HUD style, priority order, icon overrides and output-device list. Any change re-applies. | observes coordinator + device + settings | verify that **icon override** and **priority order** changes re-render the Device-style icon. P3 |

---

## 4. Onboarding / first run

Upstream has **no onboarding window or wizard**. The first-run surfaces are:
1. `LSUIElement` agent: no Dock icon and no window at launch. Only the menu bar icon appears.
2. `AudioRecordingPermission.request()` at launch when the TCC status is unknown (system dialog). `Info.plist` usage strings: Audio capture "FineTune needs access to control volume levels for individual applications.", Microphone "FineTune needs microphone access to capture audio from apps using input-capable devices.", Bluetooth "FineTune uses Bluetooth to connect paired audio devices from the menu bar."
3. Notification authorization request (`.alert`) at launch. A denial is silently accepted.
4. Accessibility trust polling starts at launch (distributed notification `com.apple.accessibility.api`, 250 ms debounce), so Settings shows the live state.
5. Launch at Login default **off**. Media keys default **on**. HUD Tahoe. Theme System. Popup Comfortable. Default new-app volume 100 %. Lock input **on**. Disconnect alerts **on**. Loudness off. Volume step Normal.

Ours (`Program.cs`, `App.xaml.cs`): manual launch shows the popup once the tray icon exists, and `--background` (Launch at Login) stays silent. Toast registration happens at startup. `finetune://` registration runs on every start. Driverless/Full DSP detection runs too.
| Item | Status | Action |
|---|---|---|
| No wizard | match | Do not add one. |
| Popup on manual launch | extra | keep (discoverability of the tray icon on Windows, which hides icons in overflow). Consider a one-time toast on the **first** launch only: "FineTune is running in the notification area" / "Select the FineTune icon to adjust app volumes. Drag it out of the overflow (^) to keep it visible." P3 |
| Permission prompts | n/a | Windows needs no capture permission for loopback/session control. Microphone privacy matters only for Jam Room capture (see 5.4). |
| Defaults | verify | `AppSettings` defaults must equal the upstream list in item 5 above (Core owner). `LockInputDevice` default true, `MediaKeyControlEnabled` true, `DefaultNewAppVolume` 1.0. |

---

## 5. Permissions and permission UI

### 5.1 Audio capture (`Views/Components/PermissionBannerView.swift`) — **n/a**
Upstream shows the banner in the popup apps section when the status ≠ authorized: icon `speaker.slash` (title size, tertiary), **"Audio capture access required"** (callout, secondary). When denied, it adds "Enable in System Settings → Privacy & Security → Screen & System Audio Recording" (caption, tertiary, centred) and button **"Open System Settings"**; otherwise button **"Grant Access"** (bordered small). The status refreshes on app activation.
Windows has no equivalent permission. The structural analog is the Tier B (Driverless) callout. Keep it popup-owned (UI_PARITY §1.4).

### 5.2 Accessibility (`Coordination/AccessibilityPermissionService.swift`, `Settings/Components/AccessibilityPromptStrip.swift`) — **n/a**
The LL keyboard hook needs no permission. Do not port the strip.

### 5.3 Notifications (Windows analog of the UN authorization) — **missing** (P3)
Upstream requests `.alert` authorization at launch and presents banners even when the app is frontmost (`willPresent → .banner`).
Windows: query `AppNotificationManager.Default.Setting` when Settings › General opens and on window activation. If it is not `Enabled` and "Device Disconnect Alerts" is on, show an inline strip under that row, built like `AccessibilityPromptStrip`: leading 28-wide icon (`notifications_off`, warning tint), message (rowDescription, secondary, up to 2 lines), trailing text button with an external-link icon.
- `DisabledForUser` → **"Notifications for FineTune are turned off in Windows Settings."**, button **"Open Settings"** → `ms-settings:notifications`.
- `DisabledForApplication` → same text, same button.
- `DisabledByGroupPolicy` → **"Notifications are turned off by your organization."**, no button.
- After it becomes enabled: show a 1.2 s "Granted" flourish (icon swaps to a check in green, a pill with a 5 pt green dot + "Granted" 9 pt semibold), then hide the strip. Spring 0.35/0.85 (linear 0.15 s with reduced motion).
- Requires `ToastService` to expose `NotificationSetting`.

### 5.4 Microphone (Jam Room / input capture) — new, Windows-only
If capture activation fails with E_ACCESSDENIED (Settings › Privacy › Microphone off for desktop apps), the Jam Room input card should show: "Microphone access is off for desktop apps." + "Open Settings" → `ms-settings:privacy-microphone`. (Not a parity item. It mirrors the upstream permission-banner pattern for the new feature.)

---

## 6. Alerts / notifications

Upstream `Audio/Engine/AudioEngine.swift`. All three are gated by `appSettings.showDeviceDisconnectAlerts`. All are silent (`sound = nil`), delivered immediately (`trigger: nil`), and shown as banners even when FineTune is frontmost. A notification identifier per device replaces an older one with the same id.

| Event | When (upstream condition) | Title (exact) | Body (exact) | Identifier | Ours |
|---|---|---|---|---|---|
| Output disconnected | an output device disconnects **and ≥ 1 app was affected** (switched to fallback or removed from multi-output) | **"Audio Device Disconnected"** | `"\"{device}\" disconnected. {N} app(s) switched to {fallback}"` (fallback name = "none" when there is none) | `device-disconnect-{device}` | **partial**: title "{device} disconnected", body "Switched to {fallback} · N apps moved" / "No other output device available…". Ours also fires when no app was affected but the device was the recent default. |
| Output reconnected | a device reconnects and **≥ 1 app is switched back** to it (persisted routing restored) | **"Audio Device Reconnected"** | `"\"{device}\" is back. {N} app(s) switched back."` | `device-reconnect-{device}` | **missing**. Coordinator `OnDeviceConnected` → `RepushAppsReferencing` restores the routing but raises no event. |
| Default output changed | system default changes to a **live** device (not a FineTune echo, not a dead device) and **≥ 1 follows-default app** was re-routed | **"Default Audio Device Changed"** | `"{N} app(s) switched to \"{device}\""` (device name fallback "Default Output") | `default-device-changed` (single slot) | **missing** |

Actions:
- Core (`AudioEngineCoordinator.Devices.cs`): add `DeviceReconnected` (device uid/name, restored app count) and `DefaultDeviceAppsSwitched` (device name, follows-default app count) events. Raise them only when count ≥ 1 and the alerts setting is on, and never for FineTune's own echo changes (EchoTracker) or the `initial` enumeration. Change `DeviceDisconnected` to fire only when affected > 0, or keep our "recent default" extension and document it.
- App (`ToastService`): use the upstream titles/bodies verbatim. Keep "app(s)" or use correct plurals ("1 app" / "N apps"). Plurals are acceptable, but keep the sentence shapes. Use `AppNotification.Tag` = upstream identifier and `Group` = "devices" so a newer toast replaces an older one. Set `AppNotificationBuilder.MuteAudio()` (silent). Wire in `App.xaml.cs` next to L254.
- Windows-only (keep, not parity): recorder "Recording saved" currently only logs (`App.xaml.cs` `RecordingFinished`). Since `RecorderSettings.NotifyOnFinish` exists, show a toast "Recording saved" / "{file name}" with an "Open folder" button.

---

## 7. URL scheme

Upstream: `Info.plist` `CFBundleURLTypes` (scheme `finetune`, name `com.finetuneapp.FineTune`). `AppDelegate.application(_:open:)` → `Utilities/URLHandler.swift`. URLs are ignored (dropped) when the engine is not ready. No UI feedback; logging only.
Ours: `FineTune.Core/Services/UrlHandler.cs`, registered by `SingleInstanceService.RegisterUrlProtocol()` (HKCU\Software\Classes\finetune, refreshed each start, removed on uninstall), forwarded from secondary instances over the pipe. Status: **partial** (semantics differences below).

### 7.1 Commands

| Command | Upstream parameters and behaviour | Ours | Status |
|---|---|---|---|
| `set-volumes` | ordered `app=<id>&volume=<0..100>` pairs. `volume` without a preceding `app` → skipped. Invalid/out-of-range volume → that pair is skipped. A trailing app without a volume → warning. No valid pair → error. Active app → `setVolume(gain)`. Unknown/inactive app → **persisted for when it launches** (`setVolumeForInactive`). | `set-volumes` / alias `set-volume`, persists for unknown apps | partial (see 7.2) |
| `step-volume` | `app` (first), `direction` = `up`/`+`/`down`/`-` (case-insensitive). **Active apps only** (unknown → warning, nothing persisted). Step **5 % of slider position**: `gainToSlider` → ±0.05 → `sliderToGain`. Mute unchanged. | `VolumeMapping.UrlStep` 0.05 on the slider value, mute unchanged. Extra directions `increase`/`inc`/… | match (+ extra aliases). Multiple `app` values are all stepped in ours (upstream: first only), an extension. |
| `set-mute` | ordered `app=<id>&muted=<bool>` pairs. Bool: `true/1/yes`, `false/0/no`. Inactive → persisted. | also `on/off` | match (+ extra) |
| `toggle-mute` | one or more `app`. Inactive → toggles the persisted mute. | — | match (verify the inactive path) |
| `set-device` | `app` + `device=<deviceUID>`. **Active app only.** Routes to that device (single mode). | same | match. Windows device UIDs are MMDevice endpoint IDs, so document them in `guide/url-schemes.md`. |
| `reset` | `app` list → each set to 100 % gain and unmuted (inactive → persisted). **No apps → all active apps** to 100 % unmuted. | no apps → `KnownAppIds` (may include persisted, non-running apps) | partial: with no `app`, reset only currently active apps, or document the broader behaviour. P3 |
| `scene` / `apply-scene` | — | Windows-only (`name=`/`scene=`) | extra |
| unknown host | warning logged, ignored | error result | match |

### 7.2 Decision needed: `set-volumes` value domain (P2)
Upstream: `volume=50` → gain 0.50 → the popup slider shows **71 %** (gain → slider is a square root). Ours: `VolumeMapping.FromPercent(50)` = slider 0.50 → gain 0.25 → the popup shows **50 %**.
Recommendation: keep ours (what you type is what the slider shows; more intuitive). Document the difference prominently in `guide/url-schemes.md` under "Differences from macOS FineTune", with a note that `volume=100` behaves the same on both. If strict compatibility is preferred, convert with `GainToSlider(percent/100)` in `UrlHandler.Execute` SetVolumes/Reset. (Owner: Core.)

---

## 8. Shortcuts (behaviour behind the Shortcuts UI)

Upstream: `Shortcuts/ShortcutAction.swift`, `ShortcutsRegistry.swift`, `TargetAppResolver.swift`, `MenuBarPopupController.swift`, `ShortcutCodable.swift`. Library KeyboardShortcuts (Carbon hotkeys, no permission).
Ours: `FineTune.Core/Services/ShortcutsRegistry.cs`, `TargetAppResolver.cs`, `FineTune.Core/Models/ShortcutAction.cs`/`KeyBinding.cs`, `FineTune.App/Services/GlobalHotkeyService.cs`, `MediaKeyRouter.cs`, `AudioEngineCoordinator.Keys.cs`.

### 8.1 Actions and persistence — **match**
| Action | rawValue (settings key) | Stable hotkey ID | Repeat | Default binding |
|---|---|---|---|---|
| togglePopup | `togglePopup` | `toggle-popup` | no | none |
| targetAppVolumeUp | `frontmostAppVolumeUp` | `frontmost-app-volume-up` | yes | none |
| targetAppVolumeDown | `frontmostAppVolumeDown` | `frontmost-app-volume-down` | yes | none |
| targetAppMuteToggle | `frontmostAppMuteToggle` | `frontmost-app-mute-toggle` | no | none |
Ours: same keys in `customShortcuts`. Only the display name "App Mute Toggle" → **"App Mute"** differs (P2).
Upstream ships with **no default bindings**. Verify that ours ships none either, or document our defaults.

### 8.2 Dispatch — **match**, with checks
- Software key-repeat: initial **450 ms**, then every **60 ms** while held, volume up/down only. Ours: `KeyRepeatInitialDelay` 450 / `KeyRepeatInterval` 60. match.
- Volume up/down: target app via the resolver. Slider delta = `volumeHotkeyStep.sliderDelta` × direction, clamped to [0,1]. **Up** while muted → unmute. **Down**: muted and next > 0.001 → unmute; not muted and next ≤ 0.001 → mute. Then set the volume and show the per-app volume HUD (slider fraction). Ours: `AudioEngineCoordinator.ExecuteShortcut`. Verify these exact mute rules. Note the upstream step is **not grid-snapped** for app hotkeys (plain add). Ours `VolumeState.Stepped` snaps to the grid, a small difference; keep or align (P3).
- Mute: `toggleMute` → per-app mute HUD with the new state.
- Target resolution (`TargetAppResolver`): candidates = FineTune-managed apps that are **audible now**, excluding FineTune itself and system daemons. Pick: 1) frontmost app, if it is a candidate; 2) the last targeted app, if still a candidate; 3) the first candidate. If there are no candidates → frontmost non-FineTune app, else the last frontmost non-FineTune app. If the resolved app is not managed by FineTune → **not-controlled HUD** with the running app's name + icon. No resolution at all → not-controlled HUD with no name ("FineTune isn't controlling this app yet"). Ours: `TargetAppResolver` + `WindowsForegroundAppProvider`. Verify the fallback chain and that `@systemsounds` is excluded (the Windows analog of `systemsoundserverd`/`coreaudiod`).
- Toggle popup: upstream activates the app, then synthesises a click on the status item (reuses the popup's own toggle and placement logic). It is a no-op before the status item exists. Ours: `TogglePopupRequested` → App toggles `TrayPopupWindow` anchored to the tray icon rect. match.
- Registration timing: upstream registers hotkeys after the status item exists (first popup `.task`). Ours registers at startup after the tray icon. match. While a recorder is active, global hotkeys are suspended. Ours: `SettingsViewModel` suspends/resumes `GlobalHotkeyService`. match.

### 8.3 Media keys (Settings › Media Keys) — **partial**
Upstream `Audio/Keys/MediaKeyMonitor.swift`: intercepts F10/F11/F12 (mute/down/up) via CGEventTap and swallows them. Up from muted → unmute. Down: muted and audible → unmute; reaching silent → auto-mute. Shows the device HUD, then `iconCoordinator.flashDevice()`. Volume feedback pop on up/down: `shouldPlay(prefOn, shift, option)` = **Shift alone inverts** the system "Play feedback when volume is changed" preference. Wake/suspend re-arm the tap (ghost-tap probe). Offline after the OS disables the tap twice → offline card (§1.4).
Ours: the engine WH_KEYBOARD_LL hook swallows VK_VOLUME_UP/DOWN/MUTE → `AudioEngineCoordinator.Keys` → HUD + tray flash.
- **Feedback sound: missing in practice.** `PlayVolumeFeedbackSound` is never set. Windows has no system preference to mirror. Add an `AppSettings` bool `playVolumeFeedback` (default **true**: Windows plays a sound when the volume changes via the flyout) as a row under Media Keys: title **"Play feedback when volume is changed"**, description "Plays a short sound on volume key presses. Hold Shift to invert." Implement the Shift inversion with `GetKeyState(VK_SHIFT)` in the key handler (Shift alone, without Alt). Also use it for HUD slider drags (§2.1). Owners: Core (setting + keys), Shell (UI). P2
- Hook re-arm on resume from sleep (`WM_POWERBROADCAST`/`PBT_APMRESUMEAUTOMATIC`) and the offline state that drives the offline card. Verify the engine exposes "hook active" (ours has `MediaKeyStatusText` "Not active — the keyboard hook could not be installed"), and add a retry entry point. P2

---

## 9. Windows-only shell items (keep; not gaps)
Tray context menu (Open FineTune / Settings… / Quit FineTune). Rich tray tooltip. Audio Engine (Tier A/B) section with driver install/remove. Velopack update flows (download progress, restart to update, release notes, manual-update InfoBar). "Star the Windows port" chip, port attribution and GPL warranty text. Hotkey conflict status lines. `finetune://scene`. URL aliases (`set-volume`, `on/off`, `increase/decrease`). Popup shown on manual launch.

## 10. Ownership
- Shell (Settings/HUD/tray, `Views/Settings*`, `Views/*Hud*`, `ViewModels/SettingsViewModel*`, `ViewModels/HudViewModel*`, `HudController.cs`, `TrayIconCoordinator.cs`): §0 items 2–5, 7, 8, 10–14. §1, §2, §3.
- App-Core / Core (`FineTune.Core/**`, `Services/ToastService.cs`): §0 items 1, 6, 9. §6 events, §7.2 decision, §8.1 display name, §8.3 feedback setting + Shift inversion, the reset scope in §1.2.
- Engine: media-key hook status + retry (§1.4 card, §8.3), optional system-sounds routing (§1.3).
