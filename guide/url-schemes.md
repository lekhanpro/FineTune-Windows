# `finetune://` URL scheme

FineTune registers the `finetune:` URL protocol for the current user
(`HKCU\Software\Classes\finetune`). Opening a `finetune://` URL from anywhere (a script, a
shortcut, Stream Deck, AutoHotkey, the Run dialog, a browser) sends it to the running FineTune
over its single-instance pipe. If FineTune is not running, Windows starts it and the URL is
handled once it is ready.

URLs only change FineTune's own per-app audio settings. They never run programs or touch files.

## App identifiers

`app=` takes the same identifier FineTune uses internally:

- the **executable name**, e.g. `spotify.exe`, `chrome.exe`, `discord.exe` (the `.exe` matters), or
- the **AppUserModelID** of a packaged (Store/MSIX) app, e.g.
  `SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify`.

Matching is case-insensitive. Commands also work for apps that are not playing audio right now:
the setting is stored and applied when the app starts playing, exactly like configuring a pinned
app in the popup.

## Commands

| URL | Effect |
|---|---|
| `finetune://set-volumes?app=<id>&volume=<0-100>[&app=<id>&volume=<0-100>...]` | Set one or more app volumes. `app`/`volume` pairs are matched in order. |
| `finetune://step-volume?app=<id>&direction=<up\|down>` | Step an app's volume by 5 % of the slider. |
| `finetune://set-mute?app=<id>&muted=<true\|false>` | Mute or unmute an app. |
| `finetune://toggle-mute?app=<id>` | Toggle an app's mute. |
| `finetune://set-device?app=<id>&device=<deviceUID>` | Route an app to an output device. |
| `finetune://reset` | Reset every known app to 100 % and unmuted. |
| `finetune://reset?app=<id>` | Reset one app to 100 % and unmuted. |

### Parameter details

- **Command names and parameter names** are case-insensitive (`SET-VOLUMES`, `App=` work).
  `set-volume` is accepted as an alias of `set-volumes`.
- **`volume`** is a percentage of the app slider, `0`-`100`. Decimals (`37.5`) and a trailing
  `%` (URL-encoded as `%25`) are accepted; values outside the range are clamped. The slider uses
  FineTune's square-law curve, so `50` means about -12 dB, the same as dragging the slider to the
  middle.
- **`direction`** accepts `up`, `down`, `+`, `-`, `increase`, `decrease`, `inc`, `dec`. A literal
  `+` is not turned into a space by FineTune, so `direction=+` works.
- **`muted`** (or `mute`) accepts `true`/`false`, `1`/`0`, `yes`/`no`, `on`/`off`.
- **`device`** is the Windows endpoint ID of an output device, e.g.
  `{0.0.0.00000000}.{a1b2c3d4-...}`. Copy it from the device inspector: open the popup, enter
  Edit Mode (pencil), expand the device's info panel and click the copy button next to
  **Device ID**. URL-encode it (`{` = `%7B`, `}` = `%7D`) if your tool does not do it for you.
- **`step-volume`** and **`toggle-mute`** accept several `app` parameters and apply to each.
- Invalid pairs in `set-volumes` are skipped and the valid ones applied; an unknown command or a
  missing required parameter is rejected and logged.

## Examples

PowerShell:

```powershell
Start-Process "finetune://set-volumes?app=spotify.exe&volume=40&app=discord.exe&volume=80"
Start-Process "finetune://step-volume?app=chrome.exe&direction=down"
Start-Process "finetune://toggle-mute?app=msedge.exe"
Start-Process "finetune://reset"
```

Command Prompt (the empty `""` is the window title that `start` expects; quote the URL because
of the `&`):

```bat
start "" "finetune://set-mute?app=spotify.exe&muted=yes"
```

AutoHotkey v2:

```autohotkey
^!Up::Run "finetune://step-volume?app=spotify.exe&direction=up"
^!Down::Run "finetune://step-volume?app=spotify.exe&direction=down"
^!m::Run "finetune://toggle-mute?app=spotify.exe"
```

Stream Deck: use the *System > Website* action with the URL, and untick
*Access in background* if your Stream Deck version opens a browser for unknown schemes.

Desktop shortcut: right-click the desktop, **New > Shortcut**, and enter the URL as the location.

## Troubleshooting

- **Nothing happens**: make sure FineTune has been started at least once after installation (it
  registers the protocol on start). Check `HKCU\Software\Classes\finetune\shell\open\command`
  points to the current `FineTune.exe`.
- **A browser asks whether to open FineTune**: that prompt comes from the browser; tick *Always
  allow* to skip it for `finetune:` links.
- **The app does not react**: check the identifier. The popup shows each app's name; the
  executable name is visible in Task Manager (Details tab). Packaged apps need the AUMID.
- **Driverless mode**: volume and mute work in both engine modes. Routing with `set-device` works
  in both modes for a single device.
