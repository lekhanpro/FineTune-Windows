# Troubleshooting

Start here when something does not work. If your problem is not listed, open an issue with the
[bug report](https://github.com/lekhanpro/FineTune-Windows/issues/new?template=bug_report.yml)
or [audio device](https://github.com/lekhanpro/FineTune-Windows/issues/new?template=audio_device_issue.yml)
form and attach the newest log from `%LOCALAPPDATA%\FineTune\Logs\`.

## Where FineTune keeps things

| Path | Contents |
|---|---|
| `%LOCALAPPDATA%\FineTune\settings.json` | All settings (FineTune v12 schema) |
| `%LOCALAPPDATA%\FineTune\AutoEQ\` | AutoEQ catalog cache, downloaded and imported profiles |
| `%LOCALAPPDATA%\FineTune\active_tapped_pids.json` | CrashGuard journal of apps routed to the FineTune Audio Sink |
| `%LOCALAPPDATA%\FineTune\Logs\` | Log files |
| `%LOCALAPPDATA%\lekhanpro.FineTune\` | The installed app (installer builds) |
| `HKCU\Software\Classes\finetune` | `finetune://` URL protocol registration |
| `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (value `FineTune`) | Launch at login |

## An app is silent after FineTune crashed or was killed

In full DSP mode FineTune points each managed app at the silent *FineTune Audio Sink* and plays
the processed audio itself. Windows remembers that per-app choice. FineTune restores it on exit
and also on the next start, so the quickest fix is:

1. **Start FineTune again.** Its startup cleanup restores every app listed in the CrashGuard
   journal and any per-app setting that still points at the sink.
2. Or run the cleanup without the UI:

   ```powershell
   & "$env:LOCALAPPDATA\lekhanpro.FineTune\current\FineTune.exe" --cleanup-orphans
   ```

   (For the portable build, run `FineTune.exe --cleanup-orphans` from its folder.) The command
   does nothing while FineTune is running, because the running instance owns the routing; quit
   FineTune first.
3. Last resort, without FineTune: **Settings > System > Sound > Volume mixer**, scroll down and
   click **Reset** under *Reset sound devices and volumes for all apps*.

## Boost, EQ, AutoEQ, loudness or multi-device output are unavailable

These features change the audio samples, which on Windows needs the **full DSP engine**:

- Windows build **20348 or later** (Windows 11). Check with `winver`.
- The optional **FineTune Audio Sink** driver. Install it from **Settings > Audio** (*Enable Full
  DSP Engine*), which asks for administrator rights once.

Driver releases may be test-signed. If **Device Manager** shows the sink with *Code 52*, Windows
refused the signature; see [docs/BUILDING.md](../docs/BUILDING.md#test-signing-the-driver).

## An app is missing from the popup

- The popup lists apps that have an **active audio session**. Start playback and the app
  appears; pin it (Edit Mode > pin) to keep it listed when it is quiet.
- Check it is not **ignored**: in Edit Mode, ignored apps show a crossed-out eye. Ignored apps
  are left completely to Windows.
- Some apps play through a helper process (browsers, Electron apps, games with launchers).
  FineTune groups helpers under the main app; if an app shows up under an unexpected name,
  report it with the executable names from Task Manager.
- System sounds are controlled by **Settings > Audio > Alert Volume**, not as an app.

## Volume keys do not show the FineTune HUD

- Turn on **Settings > Shortcuts > Media Keys Control** and check that the status indicator
  says the hook is active.
- Some keyboard utilities (vendor software, remappers, other volume apps such as EarTrumpet's
  hotkeys) intercept the keys first. Quit them to test.
- The HUD is intentionally hidden while a full-screen game or video is in front, and while the
  FineTune popup is open.
- After sleep or a session lock FineTune reinstalls the hook automatically. If the keys stop
  working, toggle Media Keys Control off and on and report it with the log.

## Monitor (HDMI/DisplayPort) volume does not change

FineTune controls monitor speakers through **DDC/CI** (VCP code 0x62):

- Enable **DDC/CI** in the monitor's on-screen menu (often under *System* or *Other*).
- DDC/CI often does not pass through docks, KVM switches, some USB-C adapters, or the HDMI ports
  of some laptops.
- If the monitor does not answer, FineTune falls back to software volume. You can force the
  software tier in the device inspector (*Use FineTune's software volume*).

## The volume slider jumps or fights with the device

USB DACs and some headsets support only a few hardware volume steps. FineTune locks the slider
while you drag and ignores the echo from the device, but some drivers still report odd values.
Switch the device to software volume in the device inspector, set the device to 100 % in
Windows, and report the model with the audio device form.

## Windows keeps switching my output or microphone

- Output: drag your devices into the order you want in Edit Mode. FineTune switches to the
  highest-priority connected device and reverts Windows' own switches to lower-priority devices
  within the grace period (2 s wired, 5 s Bluetooth). A change you make yourself in Windows
  Settings more than a second after a device appears is respected.
- Input: turn on **Settings > Audio > Lock Input Device** and pick your microphone in the Input
  tab. FineTune restores it when a headset or webcam takes over.

## Bluetooth headphones sound bad during calls

When an app opens the headset microphone, Windows switches the headset from A2DP (stereo, high
quality) to the hands-free profile (mono, 16 kHz). That is a Bluetooth limitation. FineTune
re-initializes its streams at the new rate; quality returns when the call ends. To avoid it,
choose a different microphone in your calling app.

## Crackles or dropouts with multi-device output

- Prefer devices that share a sample rate (e.g. all at 48 kHz) in the device inspector.
- Bluetooth devices have much higher latency than wired ones; FineTune compensates for clock
  drift but cannot remove Bluetooth's delay, so combining Bluetooth and wired outputs in the
  same room sounds like an echo.
- A device in **exclusive mode** (the inspector shows a warning) cannot be shared; close the
  app that holds it (DAWs, some players).

## The tray icon is hidden

Windows 11 puts new tray icons in the overflow menu. Open **Settings > Personalization >
Taskbar > Other system tray icons** and turn **FineTune** on. Assign a global hotkey for
*Toggle FineTune Popup* in **Settings > Shortcuts** to open it from anywhere.

## Resetting FineTune

- **Settings > General > Reset All Settings** restores defaults (it asks first).
- Or quit FineTune and delete `%LOCALAPPDATA%\FineTune\settings.json`.

## Uninstalling cleanly

Uninstall from **Settings > Apps** (or `winget uninstall lekhanpro.FineTune` /
`scoop uninstall finetune`). If you installed the FineTune Audio Sink, remove it first from
**Settings > Audio** (or `FineTuneSinkSetup.exe uninstall` as administrator) after FineTune has
restored all apps. Delete `%LOCALAPPDATA%\FineTune` to remove your settings.
