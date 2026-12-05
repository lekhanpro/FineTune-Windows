# AutoEQ headphone correction

AutoEQ corrects the frequency response of your headphones towards a neutral target using
measurements from the [AutoEq](https://github.com/jaakkopasanen/AutoEq) project by Jaakko
Pasanen. FineTune applies the correction **per output device**: pick a profile for your
headphones once and FineTune uses it whenever audio plays through that device.

> AutoEQ processes the audio samples, so it needs the **full DSP engine** (the optional FineTune
> Audio Sink driver, Windows build 20348 or later). In driverless mode the AutoEQ button shows an
> *Enable Full DSP Engine* prompt instead. See the
> [README](../README.md#how-it-works).

## Which devices support AutoEQ?

The AutoEQ wand button appears on devices that can be headphones: wired headphones and headsets
(3.5 mm jacks reported as *Headphones*/*Headset*), Bluetooth audio devices, and USB DACs and
dongles. It is hidden for HDMI, DisplayPort, S/PDIF, virtual devices and known monitor speakers,
because correcting speakers with a headphone profile makes no sense.

## Choosing a profile

1. Click the FineTune tray icon to open the popup.
2. On the **Output** tab, click the **wand** button on your headphones' row.
3. Type the model in the search box, e.g. `hd 600`, `xm5` or `airpods pro`.
4. Pick a result. The subtitle shows who measured it (oratory1990, crinacle, Rtings, ...).
5. The device row now shows the profile name as its subtitle.

The AutoEQ panel also has:

- **No correction**: removes the profile from this device.
- **Correction** toggle: temporarily bypasses the profile without forgetting it (the subtitle
  shows *Profile (off)*).
- **Preamp** toggle: applies the profile's negative preamp so boosted bands cannot clip. With the
  preamp off, FineTune's soft limiter catches peaks instead; this sounds louder but can soften
  transients on heavily boosted profiles. Leave it on if unsure.
- **Favorites**: star profiles you switch between; they are listed at the top.
- **Import ParametricEQ.txt...**: use a profile file you made or downloaded yourself (below).

### How search works

FineTune ranks results in three tiers, so partial and slightly misspelt queries still work:

1. exact case-insensitive substring matches (prefix and exact matches rank higher);
2. matches after removing spaces and punctuation (`wh1000xm4` finds *Sony WH-1000XM4*);
3. word-by-word fuzzy matches that tolerate one typo in short words and two in longer words.

When several sources measured the same model, FineTune keeps one entry, preferring
oratory1990, then crinacle, Rtings, Innerfidelity, Super Review and Headphone.com Legacy.

## Importing your own profile

FineTune reads the EqualizerAPO **ParametricEQ** text format that AutoEq produces:

```text
Preamp: -6.2 dB
Filter 1: ON LSC Fc 105 Hz Gain 5.5 dB Q 0.70
Filter 2: ON PK Fc 180 Hz Gain -3.1 dB Q 0.55
Filter 3: ON PK Fc 2650 Hz Gain 4.0 dB Q 2.10
Filter 4: ON HSC Fc 10000 Hz Gain -2.4 dB Q 0.70
```

Rules:

- Filter types: `PK`/`PEQ` (peaking), `LS`/`LSC` (low shelf), `HS`/`HSC` (high shelf). Other
  types and filters marked `OFF` are skipped.
- At most **10 filters**; extra filters are ignored with a warning.
- Each filter needs a frequency above 0 Hz, a Q above 0 and a gain within ±30 dB.
- The preamp is clamped to ±30 dB.

Imported files are copied to `%LOCALAPPDATA%\FineTune\AutoEQ\Imported\` so the profile keeps
working if you delete the original.

## Sample rates

AutoEq profiles are designed for 48 kHz. When your device runs at another rate (44.1, 96,
192 kHz, or 16 kHz during a Bluetooth call), FineTune pre-warps every filter frequency so the
correction sounds the same, and bypasses any filter that would fall above the device's Nyquist
frequency. You do not need different profiles per sample rate.

## Where AutoEQ sits in the audio chain

For each app, FineTune processes audio in this order: output gate and volume/boost, the app's
10-band EQ, **the device's AutoEQ correction**, loudness equalization, loudness compensation,
and finally the soft limiter. So the per-app EQ is your taste, and AutoEQ corrects the
headphones underneath it.

## Caching and offline use

- The catalog (`autoeq-catalog.json`) is cached in `%LOCALAPPDATA%\FineTune\AutoEQ\` for
  **7 days**. A stale catalog is used immediately and refreshed in the background.
- Downloaded profiles are cached in `%LOCALAPPDATA%\FineTune\AutoEQ\Profiles\`, so a profile
  you already use keeps working offline.
- To force a fresh catalog, quit FineTune and delete `autoeq-catalog.json`.

## Data and credit

Measurements and profiles come from the AutoEq project (MIT licence) and its measurement
sources. FineTune downloads them from GitHub only when you use AutoEQ search; nothing is
bundled with the app. See [THIRD_PARTY_NOTICES.md](../THIRD_PARTY_NOTICES.md).
