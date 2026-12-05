<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh. -->
# Volume HUD API (shell-hud → shell-app)

Owner: Shell agent (shell-hud part). Spec: `docs/MASTER_PROMPT.md` §5 "Volume HUD Windows".
Files: `src/FineTune.App/HudController.cs`, `ViewModels/HudViewModel.cs`, `Views/TahoeHudWindow.xaml(.cs)`,
`Views/ClassicHudWindow.xaml(.cs)`, `Views/HudWindowChrome.cs` (shared Win32 chrome helper).

## Construction (UI thread, after `coord.Start()`)

```csharp
var hud = new FineTune.HudController(coord, DispatcherQueue.GetForCurrentThread());
hud.IsPopupOpen = () => popup.IsOpen;      // HUD is suppressed while the tray popup is open (spec §5)
hud.PopupHwnd   = () => popup.Hwnd;        // ignored by the fullscreen check
coord.VolumeHudRequested += (_, e) => hud.Show(e);   // media keys + global shortcuts (raised on the UI thread)
// shutdown: hud.Dispose();
```

Subscribe **one** path to `coord.VolumeHudRequested` (the coordinator already raises it for engine media keys
and for `ExecuteShortcut`). Calling a `Show*` method again while visible just updates the content and restarts
the 1100 ms timer, so an accidental double call is harmless.

## Members (`FineTune.HudController : IDisposable`)

| Member | Meaning |
|---|---|
| `HudController(AudioEngineCoordinator coordinator, DispatcherQueue dispatcherQueue)` | Windows are created lazily on first show. |
| `Func<bool>? IsPopupOpen`, `Func<IntPtr>? PopupHwnd` | Popup suppression / fullscreen-check exclusion. |
| `void Show(VolumeHudEventArgs e)` | Routes by `e.Kind`: DeviceVolume → `ShowDeviceVolume`, AppVolume → `ShowAppVolume`, NoControllableApp → `ShowNoControllableApp`. |
| `void ShowDeviceVolume(VolumeHudEventArgs e)` / `ShowDeviceVolume(AudioDevice device)` | Default-device volume HUD (media keys). |
| `void ShowAppVolume(VolumeHudEventArgs e)` / `ShowAppVolume(AudioApp app)` | Per-app volume HUD (hotkeys). |
| `void ShowAppMute(VolumeHudEventArgs e)` / `ShowAppMute(AudioApp app)` | Per-app mute HUD (`frontmostAppMuteToggle`). |
| `void ShowNoControllableApp(string appName)` / `ShowNoControllableApp(VolumeHudEventArgs e)` | "Not controlled / not playing audio" feedback. |
| `void Hide()` | Hides immediately. |
| `bool IsVisible` | True while a HUD is on screen. |
| `HudStyle CurrentStyle` | Style read from `settings.appSettings.hudStyle` at each show. |

All `Show*` methods may be called from any thread (they marshal to the dispatcher queue). They return without
showing when the popup is open or a fullscreen app / game / presentation is in the foreground
(`Win32.IsFullscreenAppActive(PopupHwnd())`).

## Behaviour
* Windows: borderless WinUI 3 windows with `WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE`
  (`Win32.MakeHudWindow`), shown with `SW_SHOWNA`, never activated; rounded with a window region
  (Tahoe r22, Classic r16, scaled by the monitor DPI).
* Tahoe (300 × 72 DIP, `DesktopAcrylicBackdrop`): bold title, speaker glyph (0 / 1..33 / 34..66 / 67..100 / muted;
  click = toggle mute), interactive slider (writes `SetDeviceVolume` / `SetAppVolume`, unmuting when moved above 0),
  mouse-wheel step (`StepDeviceVolume` / `StepAppVolume`, Shift = 2×), right-aligned tabular percentage.
  Auto-hide 1100 ms, paused while the pointer hovers. Bottom-centre of the foreground window's monitor work area.
* Classic (200 × 200 DIP, click-through `WS_EX_TRANSPARENT | WS_EX_LAYERED`): 80 pt glyph, 16 tiles
  7.5 × 7.5 with 2 pt spacing; caption for app / no-app variants. Centred horizontally, 120 DIP above the work-area bottom.
* Theme follows `appSettings.appearance` (System / Light / Dark).
* The HUD tracks the shown `AudioDevice` / `AudioApp` live (`PropertyChanged`) while visible.
* Implementation notes (verified at runtime on Windows 11, 125 % scale: Tahoe 375 × 90 px, Classic 250 × 250 px):
  * WinUI generates `Window` x:Bind code that initializes on `Window.Activated`; a HUD is never activated, so both
    HUD constructors call `Bindings.Initialize()` right after `InitializeComponent()`. Any other never-activated
    WinUI `Window` that uses x:Bind needs the same call.
  * `HudWindowChrome.Configure` restyles the HWND to `WS_POPUP` (no caption / `WS_THICKFRAME`) so the XAML
    content fills the whole window (OverlappedPresenter otherwise leaves a 3 px inset), and topmost is re-asserted
    once after each show.
  * The Classic HUD is layered with constant alpha 255 (opaque): layered windows get no backdrop blur.
