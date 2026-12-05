# Screenshots

This folder holds the screenshots used by the README and the release pages.
**Only real captures of the running app belong here.** Do not add mock-ups, renders or edited
images presented as screenshots. If a feature cannot be captured yet, the README says
"coming soon" instead.

## What to capture

| File name | What it shows | Setup |
|---|---|---|
| `popup-light.png` | Tray popup, Output tab, light theme | 2-3 devices, 4-5 apps playing, one app with boost 2×, one muted |
| `popup-dark.png` | Same as above, dark theme | as above |
| `popup-eq.png` | An app's inline EQ panel expanded | a built-in preset (e.g. *Vocal Clarity*) selected |
| `popup-autoeq.png` | AutoEQ search panel | a search such as `hd 600` with results visible |
| `popup-edit-mode.png` | Edit Mode with the device inspector open | priority numbers visible, inspector showing format and volume tier |
| `popup-multi-device.png` | Device picker in Multi mode | two devices ticked |
| `hud-tahoe.png` | Tahoe-style volume HUD | over a plain desktop background |
| `hud-classic.png` | Classic-style volume HUD | over a plain desktop background |
| `settings-general.png` | Settings window, General tab | default settings |
| `settings-audio.png` | Settings window, Audio tab | showing the engine status (driverless or full DSP) |

## How to capture

1. Use a clean user profile or a VM: plain wallpaper, no personal app names, notifications or
   account names visible. Close apps that show personal data.
2. Set display scaling to **100 % or 150 %**, and use the **Comfortable** popup size unless the
   image is about popup sizes.
3. Use real apps that are playing audio (e.g. a browser playing a test tone, a music player).
4. Capture with **Win + Shift + S** (Snipping Tool, *Window* mode) so the Acrylic backdrop and
   rounded corners are captured exactly as Windows renders them. Do not retouch or composite.
5. Save as **PNG**, cropped to the window plus a small margin, at most 1600 px wide.
   Optimise losslessly (e.g. `oxipng -o 4`), never with lossy compression.
6. Put the Windows version and FineTune version in the PR description.

## Using them in the README

Reference images with relative paths (for example `assets/screenshots/popup-dark.png` in an image link),
and only after the file is committed, so the README never shows a broken image.
