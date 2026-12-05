<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh. -->
# Shell composition API (shell-app ↔ shell-settings / shell-hud / UI-Popup)

Owner: shell-app (`Program.cs`, `App.xaml(.cs)`, `app.manifest`, `TrayIconCoordinator.cs`, `MediaKeyRouter.cs`).
This lists exactly what the composition root (`App.xaml.cs`) constructs and calls on the parallel agents' types,
and what it exposes to them. If you own one of these types, please match these signatures (extra optional
members are fine).

## What App.xaml.cs calls (namespace in parentheses)

### shell-settings
```csharp
// FineTune.ViewModels
public SettingsViewModel(AudioEngineCoordinator coordinator, ShortcutsRegistry shortcuts, GlobalHotkeyService? hotkeys,
                         ILaunchAtLoginService launchAtLogin, UpdateCoordinator updates, IDispatcher dispatcher); // IDisposable
// FineTune.Views
public SettingsWindow(SettingsViewModel viewModel);          // a Microsoft.UI.Xaml.Window (720 x 560)
public void ShowAndActivate(string tag);                     // "general" | "audio" | "shortcuts" | "updates" | "about"
```
The shell keeps ONE SettingsViewModel for the app lifetime (disposed on Quit) and at most one SettingsWindow: it
creates the window on demand, calls `ShowAndActivate(tag)`, and drops its reference on `Window.Closed` (the next
request creates a fresh window over the same view model). The shell also sets the window root's `RequestedTheme`
from `AppSettings.Appearance` (and on changes).

### shell-hud
```csharp
// FineTune (root namespace, file HudController.cs)
public HudController(AudioEngineCoordinator coordinator, DispatcherQueue dispatcherQueue);   // as implemented by shell-hud
public Func<bool>? IsPopupOpen { get; set; }                 // shell sets: () => popup.IsOpen  (suppress HUD)
public Func<IntPtr>? PopupHwnd { get; set; }                 // shell sets: () => popup.Hwnd  (fullscreen check ignore)
public void ShowDeviceVolume(VolumeHudEventArgs e);          // media keys (Kind == DeviceVolume)
public void ShowAppVolume(VolumeHudEventArgs e);             // hotkeys app volume up/down (Kind == AppVolume)
public void ShowAppMute(VolumeHudEventArgs e);               // hotkey app mute toggle (Kind == AppVolume)
public void ShowNoControllableApp(VolumeHudEventArgs e);     // Kind == NoControllableApp
public void Hide();
public void Dispose();                                       // IDisposable
```

`MediaKeyRouter(AudioEngineCoordinator, ShortcutsRegistry, HudController, TrayIconCoordinator?)` + `Start()` also OWNS
the `shortcuts.ActionInvoked → coord.ExecuteShortcut(action, isRepeat)` wiring (do not wire it elsewhere, or
actions would run twice).

Routing is done by `FineTune.MediaKeyRouter` (shell-app): it subscribes to `coord.VolumeHudRequested`
(raised for media keys and global hotkeys), distinguishes app *mute* from app *volume* by the last executed
`ShortcutAction`, calls the matching `Show*` method, and flashes the tray icon for device-volume keys.

### UI-Popup (per docs/UI_POPUP_API.md)
`new TrayPopupViewModel(coord, autoEq, bluetooth, SystemClock.Instance, dispatcher)`, `new TrayPopupWindow(vm, icons)`,
`Toggle(RECT?, POINT)`, `ShowAt(RECT?, POINT)`, `HidePopup()`, `IsOpen`, `Hwnd`, `Opened`/`Closed`,
vm events `SettingsRequested`, `QuitRequested`, `InstallFullDspRequested`;
`FineTune.DesignSystem.AccentColorService.Start(Application.Current.Resources, DispatcherQueue)`;
App.xaml merges `ms-appx:///DesignSystem/ThemeResources.xaml` after `XamlControlsResources`.

## What the shell exposes

`FineTune.App` (`Application.Current as App`, or the static `App.Instance`):

| Member | Meaning |
|---|---|
| `AudioEngineCoordinator Coordinator` | started coordinator |
| `SettingsManager Settings` | loaded settings |
| `ShortcutsRegistry Shortcuts`, `GlobalHotkeyService Hotkeys` | shortcut registry / RegisterHotKey service |
| `UpdateCoordinator Updates`, `ILaunchAtLoginService LaunchAtLogin` | Settings tabs |
| `AutoEQProfileManager AutoEQ`, `AppIconService Icons`, `IDispatcher Dispatcher` | shared services |
| `TrayIconCoordinator Tray` | tray icon (`FlashDevice()`, `Refresh()`) |
| `void ShowSettings(string? tag = null)` | open / focus Settings at a tab |
| `void TogglePopup()` / `void ShowPopup()` | tray popup |
| `void Quit()` | clean shutdown (FlushSync + FT_Shutdown) and exit |
| `void ApplyTheme()` | re-apply `AppSettings.Appearance` to open windows (Settings calls it after a change; the shell also follows `SettingsManager.Changed`) |

`TrayIconCoordinator` (root namespace): `TrayIconCoordinator(AudioEngineCoordinator coord, SettingsManager settings, IDispatcher dispatcher)`,
`Start()`, events `LeftClicked(TrayIconClickEventArgs)`, `OpenRequested`, `SettingsRequested`, `QuitRequested`, `SessionEnding`;
`GetIconBounds()`, `FlashDevice()`, `Refresh()`, `Dispose()`.
