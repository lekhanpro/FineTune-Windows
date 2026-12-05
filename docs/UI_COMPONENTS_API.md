<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh. -->
# Design system + primitive components API (for ui-panels / ui-window / Shell)

Owner: UI-Popup ("ui-design" part). Files: `src/FineTune.App/DesignSystem/*`, and the primitive
components in `src/FineTune.App/Components/` (`VUMeter`, `LiquidGlassSlider`, `EditablePercentage`, `MuteButton`,
`BoostChevrons`, `DeviceBadge`, `SegmentedPill`, `EditablePriority`). Spec: `docs/MASTER_PROMPT.md` §6.

Primitives are value-driven `UserControl`s (namespace `FineTune.Components`, XAML prefix
`xmlns:c="using:FineTune.Components"`): they expose plain dependency properties + events / `ICommand`s instead of a
row view-model, so the row/panel components (`DeviceRow`, `AppRow`, `EQPanel`, …) bind them to their
`ViewModel` with `x:Bind`. The only view-model-typed property is `VUMeter.Meter` (`VUMeterBallistics`).

## 1. Resources (`DesignSystem/ThemeResources.xaml`)

Merge after `XamlControlsResources` (see `docs/UI_POPUP_API.md` §1) and call
`AccentColorService.Start(Application.Current.Resources, DispatcherQueue.GetForCurrentThread())` once.

Theme brushes (Light / Dark / HighContrast `ThemeDictionaries`, use with `{ThemeResource}`):

| Key | Light | Dark |
|---|---|---|
| `FineTunePopupOverlayBrush` | white 50 % | black 40 % |
| `FineTunePopupFallbackBrush` (opaque, when acrylic unsupported) | `#F3F3F3` | `#202020` |
| `FineTuneHoverSurfaceBrush` | black 11.5 % | white 7 % |
| `FineTunePressedSurfaceBrush` | black 16 % | white 10 % |
| `FineTuneHairlineBrush` | black 8 % | white 10 % |
| `FineTuneRecessedBrush` (EQ panel / inspector card) | black 5 % | black 18 % |
| `FineTuneSeparatorBrush` | black 8 % | white 8 % |
| `FineTuneMuteRedBrush` | System Red 85 % | System Red 85 % |
| `FineTuneTextPrimaryBrush` / `…SecondaryBrush` / `…TertiaryBrush` | Fluent text fills | Fluent text fills |
| `FineTuneVUGreenBrush` `FineTuneVUYellowBrush` `FineTuneVUOrangeBrush` `FineTuneVURedBrush` `FineTuneVUMutedBrush` `FineTuneVUUnlitBrush` | spec VU colours | spec VU colours |
| `FineTuneSliderTrackBrush` `FineTuneSliderThumbBrush` `FineTuneSliderThumbBorderBrush` `FineTuneSliderMutedFillBrush` | | |
| `FineTunePillBackgroundBrush` `FineTunePillIndicatorBrush` `FineTunePillIndicatorBorderBrush` | | |
| `FineTuneBadgeBrush` (non-default device badge) | black 6 % | white 10 % |
| `FineTuneCalloutBackgroundBrush` `FineTuneCalloutBorderBrush` `FineTuneWarningBrush` | Tier B callout / exclusive-mode banner | |

Accent (not themed; colours mutated in place by `AccentColorService`, so `{StaticResource}` is fine):
`FineTuneAccentColor` (Color), `FineTuneAccentBrush`, `FineTuneAccentLight1Brush`, `FineTuneAccentDark1Brush`,
`FineTuneAccentGradientBrush` (default-device badge, Light1 → Dark1, top-left → bottom-right), `FineTuneOnAccentBrush`.

Metrics: `CornerRadius` `FineTunePopupCornerRadius` (12), `FineTuneRowCornerRadius` (10), `FineTuneButtonCornerRadius`
(6), `FineTunePillCornerRadius` (13), `FineTuneCapsuleCornerRadius` (8); `x:Double` `FineTuneRowMinHeight`,
`FineTuneRowButtonSize`, `FineTuneRowGlyphSize`, `FineTuneHeaderButtonSize`, `FineTuneSegmentButtonSize`,
`FineTuneRowSliderWidth`, `FineTunePercentageWidth`, `FineTuneAppIconSize`, `FineTuneDeviceBadgeSize`;
`Thickness` `FineTuneRowPadding`; `FontFamily` `FineTuneIconFontFamily` (Segoe Fluent Icons, MDL2 fallback).

Styles:

| Key | Target | Use |
|---|---|---|
| `FineTuneIconButtonStyle` | `Button` | 24×24 glyph button, 6 px radius, hover/pressed surfaces (rows, header). Set `Content` to a `Glyphs.*` string. |
| `FineTuneHeaderIconButtonStyle` | `Button` | same, 28×28 (Edit / Settings). |
| `FineTuneIconToggleButtonStyle` | `ToggleButton` | glyph toggle, accent foreground when checked (EQ `sliders`↔`xmark`, pin, eye…). |
| `FineTuneTextButtonStyle` | `Button` | footer "Donate" / "Quit", small text buttons ("Connect", "Copy"). |
| `FineTuneAccentTextButtonStyle` | `Button` | accent filled small button (Tier B "Enable Full DSP Engine…", Save preset). |
| `FineTuneRowTitleTextStyle` / `FineTuneRowSubtitleTextStyle` / `FineTuneSectionHeaderTextStyle` / `FineTuneCaptionTextStyle` / `FineTuneGlyphTextStyle` | `TextBlock` | 13 semibold / 11 secondary / 11 semibold tertiary / 12 secondary / icon font. |
| `FineTuneCapsuleBorderStyle` + `FineTuneCapsuleTextStyle` | `Border` / `TextBlock` | `DEFAULT` pill, count badges. |
| `FineTuneRecessedCardStyle` | `Border` | recessed card (EQ panel, Device inspector). |
| `FineTuneCalloutBorderStyle` | `Border` | Tier B callout container (text: `DesignTokens.TierBCalloutText` / `TierBCalloutDetail`). |
| `FineTuneRowBorderStyle` | `Border` | flat row container (clear fill + clear border, 10 px radius, row padding); combine with `RowHover`. |

Converters (resources): `FineTuneBoolToVisibility`, `FineTuneInverseBoolToVisibility`, `FineTuneNullToVisibility`
(null/empty string → Collapsed), `FineTuneBoolNegation`. For `x:Bind` function bindings use
`FineTune.DesignSystem.XamlHelpers` (`Visible(bool)`, `Collapsed(bool)`, `Not(bool)`, `VisibleIfText(string?)`,
`Opacity(bool dimmed)`, `Percent(int)`).

### `RowHover` attached behaviour (`FineTune.DesignSystem.RowHover`)
Flat resting row that reveals `FineTuneHoverSurfaceBrush` + `FineTuneHairlineBrush` on pointer hover **or** keyboard
focus (spec §6):
```xml
<Border Style="{StaticResource FineTuneRowBorderStyle}"
        ds:RowHover.IsEnabled="True"
        ds:RowHover.IsHighlighted="{x:Bind ViewModel.IsKeyboardFocused, Mode=OneWay}" />
```
`xmlns:ds="using:FineTune.DesignSystem"`. Also `RowHover.IsPointerOver` (read-only attached, for code-behind that
wants to reveal hover-only controls) and `RowHover.HoverChanged` static event.

## 2. C# design system

* `DesignTokens` — every spec §6 constant (popup sizes via `PopupSize.Metrics()`, radii, overlay / hover / mute /
  VU colours, VU thresholds / hold / decay / fps, row metrics, EQ ±12 dB, motion durations, Donate URL, texts
  incl. `TierBCalloutText`). Helpers: `PopupOverlay(bool dark)`, `HoverSurface(bool dark)`, `VUColor(band, dark, muted)`,
  `VUSegmentBand(i)`.
* `Glyphs` — Segoe Fluent Icons code points; `SpeakerForVolume(v, muted)`, `MicrophoneFor(muted)`, `ForDevice(AudioDevice)`,
  `DeviceIconGallery`, `GlyphForIconKey(key)`.
* `AccentColorService` (static) — `Start(ResourceDictionary, DispatcherQueue)`, `Stop()`, `Current`, `Light1`, `Dark1`,
  `event EventHandler? AccentChanged`.
* `AcrylicWindowHelper` (static, Win32 lives here, never in view-models):
  * `IntPtr GetHwnd(Window)`
  * `void ApplyBorderlessToolWindow(Window, bool topmost)` — no title bar / border / resize, not in Alt+Tab or taskbar
    (`WS_EX_TOOLWINDOW`), optional topmost.
  * `bool ApplyAcrylic(Window, bool alwaysActive = true)` — `DesktopAcrylicBackdrop` look (via `FineTuneAcrylicBackdrop`
    which keeps the acrylic "active" so it does not flatten while the popup/HUD is not the foreground window); returns
    false when unsupported → use `FineTunePopupFallbackBrush` on the root.
  * `bool ApplyRoundedCorners(IntPtr hwnd, double radiusDip)` — DWM corner preference (≥ 8 → Round, > 0 → RoundSmall,
    0 → DoNotRound), keeping the native DWM hairline border + shadow; Win11 only (false on Win10). ApplyFrameTheme(hwnd, dark) sets DWM dark-mode frame colours. DWM draws its system radius; give the
    root XAML element `FineTunePopupCornerRadius` as well so the content clip matches.
  * `double GetScale(IntPtr hwnd)` (1.0 = 96 DPI).
  * `RECT PositionNearTray(Window, RECT? iconBounds, POINT anchor, double widthDip, double heightDip, double marginDip = 12)`
    — computes (via `PopupPlacement.Compute`) and applies the physical rect: taskbar edge from `SHAppBarMessage`
    (`Win32.GetTaskbarInfo`) for the monitor of the icon/anchor (secondary monitors: inferred from the work area),
    per-monitor DPI, clamped into the work area (auto-hide taskbars respected). Returns the applied rect.
  * `void Resize(Window, double widthDip, double heightDip)` keeps the edge that touches the taskbar fixed.
* `PopupPlacement.Compute(PopupPlacementInput) → RECT` — pure placement math (unit-testable).
* `FineTuneAcrylicBackdrop : SystemBackdrop` — custom `DesktopAcrylicController` backdrop (`AlwaysActive`, theme-tracking).

## 3. Primitive components (`FineTune.Components`)

| Control | Dependency properties | Events / commands |
|---|---|---|
| `VUMeter` (10 × 24) | `Meter` (`VUMeterBallistics?`), `IsMuted` (bool) | — (redraws on `Meter.PropertyChanged`) |
| `LiquidGlassSlider` | `Value` (double, TwoWay), `Minimum` (0), `Maximum` (1), `WheelStep` (0.01; Shift ×2), `KeyboardStep` (0.01), `Orientation` (Horizontal), `ResetValue` (double, NaN = no double-click reset), `FillOrigin` (double, NaN = Minimum; EQ uses 0), `ShowCenterTick` (bool), `IsMuted` (grey fill), `AlwaysShowThumb` (bool), `TrackThickness` (4), `IsDragging` (read-only) | `ValueChanged` (`SliderValueChangedEventArgs` OldValue/NewValue/IsUserInput), `DragStarted`, `DragCompleted`; `DragStartedCommand`, `DragCompletedCommand` (ICommand) |
| `EditablePercentage` | `Percent` (int), `DisplayText` (string?, overrides "75%", e.g. keyboard digit buffer), `Minimum` (0), `Maximum` (100), `IsMuted` (dims), `IsEditing` (read-only) | `PercentCommitted` (`EventHandler<int>`), `CommitCommand` (ICommand, parameter int) |
| `EditablePriority` | `Number` (int, 1-based), `Maximum` (int), `IsEditing` (read-only) | `NumberCommitted` (`EventHandler<int>`), `CommitCommand` (ICommand, parameter int) |
| `MuteButton` | `IsMuted`, `Volume` (0..1 → speaker level glyph), `IsInput` (mic glyphs), `Command`, `CommandParameter` | `Click` |
| `BoostChevrons` | `Boost` (`BoostLevel`, TwoWay), `IsAvailable` (false → dimmed, tooltip DesignTokens.RequiresFullDspToolTip, still clickable), `Command`, `CommandParameter` | `BoostChanged` (`EventHandler<BoostLevel>`) — without a `Command` the control cycles `Boost` itself (1x→2x→3x→4x→1x) |
| `DeviceBadge` | `Glyph` (string), `IsDefault` (accent gradient), `BadgeSize` (28) | — |
| `SegmentedPill` | `Items` (`IList<SegmentedPillItem>`; XAML content property), `SelectedIndex` (int, TwoWay), `SegmentWidth` (double, NaN = stretch equally), `SegmentHeight` (26) | `SelectionChanged` (`EventHandler<int>`) |

`SegmentedPillItem` (plain class): `Glyph`, `Text`, `ToolTip`, `AutomationName`. Header use:
```xml
<c:SegmentedPill SelectedIndex="{x:Bind ViewModel.SelectedTabIndex, Mode=TwoWay}" SegmentWidth="26">
  <c:SegmentedPillItem Glyph="&#xE767;" ToolTip="Output" />
  <c:SegmentedPillItem Glyph="&#xE720;" ToolTip="Input" />
</c:SegmentedPill>
```
DevicePicker `Single` / `Multi`: `<c:SegmentedPillItem Text="Single" /> <c:SegmentedPillItem Text="Multi" />` with
`SegmentWidth="NaN"` and an explicit `Width`.

Typical row wiring (DeviceRow):
```xml
<c:LiquidGlassSlider Width="{StaticResource FineTuneRowSliderWidth}"
    Value="{x:Bind ViewModel.Volume, Mode=TwoWay}" IsMuted="{x:Bind ViewModel.IsMuted, Mode=OneWay}"
    DragStarted="{x:Bind ViewModel.BeginVolumeDrag}" DragCompleted="{x:Bind ViewModel.EndVolumeDrag}" />
<c:EditablePercentage Percent="{x:Bind ViewModel.VolumePercent, Mode=OneWay}"
    DisplayText="{x:Bind ViewModel.PercentText, Mode=OneWay}" PercentCommitted="OnPercentCommitted" />
<c:MuteButton IsMuted="{x:Bind ViewModel.IsMuted, Mode=OneWay}" Volume="{x:Bind ViewModel.Volume, Mode=OneWay}"
    IsInput="{x:Bind ViewModel.IsOutput, Converter={StaticResource FineTuneBoolNegation}, Mode=OneWay}"
    Command="{x:Bind ViewModel.ToggleMuteCommand}" />
<c:VUMeter Meter="{x:Bind ViewModel.Meter}" IsMuted="{x:Bind ViewModel.IsMuted, Mode=OneWay}" />
```
`EditablePercentage.DisplayText`: bind to the row's `PercentText` (already "75%" or "7%" from the digit buffer);
when null/empty the control shows `Percent + "%"`.

None of the primitives P/Invoke or reference the coordinator. Keyboard: the popup's `PopupKeyboardNavModel` owns ↑/↓/←/→,
digits, M, Enter/Space, Tab and Esc at window level, so `LiquidGlassSlider` is not a tab stop by default
(`IsTabStop="True"` opts into arrow-key handling); the two inline editors handle Enter / Esc themselves and mark them
handled so they do not reach the popup's layered Esc.
If the popup handles keys in a tunnelling `PreviewKeyDown`, it must skip its digit / arrow / Esc / M handling while
`FocusManager.GetFocusedElement(xamlRoot)` is a `TextBox` (inline editors, AutoEQ search box).

Also in `DesignSystem`: `ThemeBrushes.Get(element, key)` / `GetColor(element, key)` — code-behind `{ThemeResource}`
lookup honouring the element's `ActualTheme` (HighContrast aware), with `DesignTokens` fallbacks when the dictionary
is not merged.
