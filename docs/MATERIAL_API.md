<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh. -->
# Material 3 Expressive design system — API for screen agents

Spec: `docs/superpowers/specs/2026-12-06-material-expressive-jam-room-design.md` § "Material 3 Expressive design system".
Owner: design-system agent. Files:

| Area | Path | Namespace |
|---|---|---|
| Colour science (pure, unit-tested, Apache-2.0 port of material-color-utilities) | `src/FineTune.Core/Material/` | `FineTune.Material.ColorScience` |
| Theme service, tokens, controls (WinUI 3) | `src/FineTune.App/Material/` | `FineTune.Material` |
| Resources (merged by `App.xaml`) | `src/FineTune.App/Material/MaterialResources.xaml` | — |
| Gallery | `src/FineTune.App/Views/GalleryPage.xaml`, `Views/GalleryWindow.xaml` | `FineTune.Views` |
| Fonts | `assets/fonts/` → output `Assets/Fonts/` | — |

XAML prefix used everywhere below: `xmlns:m3="using:FineTune.Material"`.
All controls are code-built `UserControl`s (no control templates to override): set properties, handle events.
Every interactive control is keyboard accessible (Tab focus, Enter/Space, arrows where meaningful), draws an
M3 focus ring (3 px `M3Secondary`, 2 px outside the shape) on keyboard focus, has an `AutomationPeer`
with the right pattern, and dims to 38 % when `IsEnabled=false`. **Always give icon-only controls a `Label`
(or `AutomationProperties.Name`).**

---

## 1. Start-up (composition root — Shell agent)

`App.xaml` merges, after `XamlControlsResources` and the legacy `ThemeResources.xaml`:

```xml
<ResourceDictionary Source="ms-appx:///Material/MaterialResources.xaml" />
```

In `App.OnLaunched` (UI thread, before creating windows):

```csharp
FineTune.Material.ThemeService.Current.Start(Resources, DispatcherQueue.GetForCurrentThread());
FineTune.Material.ThemeService.Current.ApplySettings(settings.AppSettings); // seedColor + appearance
// whenever settings change:
ThemeService.Current.ApplySettings(settings.AppSettings);
// every top-level window root:
ThemeService.Current.Attach((FrameworkElement)window.Content);   // applies Light/Dark/System RequestedTheme
```

`ThemeService` (singleton `ThemeService.Current`):

| Member | Meaning |
|---|---|
| `Start(ResourceDictionary appResources, DispatcherQueue q)` / `Stop()` | adopts the M3 colour dictionaries from `MaterialResources.xaml` (or creates them), listens to `UISettings.ColorValuesChanged` (accent) and `AnimationsEnabledChanged` |
| `ApplySettings(AppSettings s)` | `s.SeedColorRgb` (null = Windows accent) + `s.Appearance` |
| `SetCustomSeed(uint? rgbOrArgb)` | null = follow Windows accent |
| `SetVariant(SchemeVariant v)` | `TonalSpot` (default), `Expressive`, `Vibrant`, `Neutral` |
| `SetMode(AppearanceMode m)` | System / Light / Dark → `RequestedTheme` of attached roots |
| `SetContrast(double level)` | −1 … 1 (0 = standard) |
| `Attach(FrameworkElement root)` / `Detach(root)` | roots that follow `Mode` (weakly held) |
| `SeedArgb`, `WindowsAccentArgb`, `CustomSeedArgb`, `Variant`, `Mode`, `ContrastLevel` | current state |
| `LightScheme`, `DarkScheme` (`MaterialScheme`) | resolved role → ARGB snapshots |
| `LightSemantic`, `DarkSemantic` (`SemanticColors`) | VU / success / warning colours harmonized to the seed |
| `AnimationsEnabled` | `UISettings.AnimationsEnabled` ("Animation effects") — all motion helpers obey it |
| `IsHighContrast` | Windows contrast theme active (controls then use the `HighContrast` dictionary = system colours) |
| `GetColor(MaterialColorRole r, bool dark)` → `Windows.UI.Color` | |
| `GetBrush(MaterialColorRole r, FrameworkElement forElement)` → live `SolidColorBrush` for that element's `ActualTheme` (mutated in place on seed change) | |
| `GetBrush(string key, FrameworkElement forElement)` | same, for semantic keys (`"M3VuGreen"` …) |
| `event EventHandler<ThemeChangedEventArgs> ThemeChanged` | raised on the UI thread after seed/variant/contrast/mode/accent/animation change (`args.Reason`) |
| `static IReadOnlyList<SeedSwatch> Swatches` | `AppSettings.SeedColorSwatches` as `{ Name, Rgb, Color }` for the Settings "Color" picker |

## 2. Colour resource keys (`{ThemeResource …}`)

Brush key = `M3` + role name; Color key = `M3` + role + `Color`. Light / Dark dictionaries are recomputed from
the seed at runtime; HighContrast maps to system colours.

Roles (`MaterialColorRole` enum, same names):
`Primary OnPrimary PrimaryContainer OnPrimaryContainer InversePrimary PrimaryFixed PrimaryFixedDim OnPrimaryFixed OnPrimaryFixedVariant`
`Secondary OnSecondary SecondaryContainer OnSecondaryContainer SecondaryFixed SecondaryFixedDim OnSecondaryFixed OnSecondaryFixedVariant`
`Tertiary OnTertiary TertiaryContainer OnTertiaryContainer TertiaryFixed TertiaryFixedDim OnTertiaryFixed OnTertiaryFixedVariant`
`Error OnError ErrorContainer OnErrorContainer`
`Background OnBackground Surface OnSurface SurfaceVariant OnSurfaceVariant SurfaceDim SurfaceBright`
`SurfaceContainerLowest SurfaceContainerLow SurfaceContainer SurfaceContainerHigh SurfaceContainerHighest`
`SurfaceTint InverseSurface InverseOnSurface Outline OutlineVariant Shadow Scrim`

e.g. `{ThemeResource M3SurfaceContainer}`, `{ThemeResource M3OnSurfaceVariant}`, `{ThemeResource M3PrimaryColor}`.

Semantic (harmonized to seed, `SemanticColors`): `M3VuGreen M3VuYellow M3VuOrange M3VuRed M3VuUnlit`,
`M3Success M3OnSuccess M3SuccessContainer M3OnSuccessContainer`, `M3Warning M3OnWarning M3WarningContainer M3OnWarningContainer`.

State-layer opacities (`M3StateLayer` constants, also `x:Double` resources): hover `0.08`, focus `0.10`,
pressed `0.10`, dragged `0.16`, disabled content `0.38`, disabled container `0.12`.

Surface mapping (spec): popup = `M3SurfaceContainer`; row hover/focus = `M3SurfaceContainerHigh`;
selected device row = `M3SecondaryContainer` / `M3OnSecondaryContainer`; mute = `M3Error`.

## 3. Shape (`M3Shapes`, resources `M3Shape*`)

| Token | dp | `CornerRadius` key | `x:Double` key |
|---|---|---|---|
| ExtraSmall | 4 | `M3ShapeExtraSmall` | `M3ShapeExtraSmallValue` |
| Small | 8 | `M3ShapeSmall` | … |
| Medium | 12 | `M3ShapeMedium` | |
| Large | 16 | `M3ShapeLarge` | |
| LargeIncreased | 20 | `M3ShapeLargeIncreased` | |
| ExtraLarge | 28 | `M3ShapeExtraLarge` | |
| ExtraLargeIncreased | 32 | `M3ShapeExtraLargeIncreased` | |
| ExtraExtraLarge | 48 | `M3ShapeExtraExtraLarge` | |
| Full (pill) | 9999 | `M3ShapeFull` | |

Aliases: `M3ShapePopup` (28), `M3ShapeRow` / `M3ShapeCard` (20), `M3ShapeButton` (Full).
Code: `M3Shapes.Medium`, `M3Shapes.Corner(M3Shape.Large)`, `M3Shapes.Top(28)`, `M3Shapes.Pill(height)`.

## 4. Typography (`M3Typography`, Roboto Flex)

TextBlock styles: `M3DisplayLarge M3DisplayMedium M3DisplaySmall M3HeadlineLarge M3HeadlineMedium M3HeadlineSmall
M3TitleLarge M3TitleMedium M3TitleSmall M3BodyLarge M3BodyMedium M3BodySmall M3LabelLarge M3LabelMedium M3LabelSmall`
and the Expressive emphasized variants with suffix `Emphasized` (e.g. `M3TitleMediumEmphasized`).
Styles set font, size, line height, weight, tracking; they do **not** set Foreground (inherit, or set an `M3On*` brush).

Tabular figures (percentages, dB, timers): add `Typography.NumeralAlignment="Tabular"` on the TextBlock, or in code
`M3Typography.Apply(textBlock, M3TypeRole.LabelLarge, emphasized: false, tabular: true)`.
Font resources: `M3FontFamily` (Roboto Flex), `M3SymbolsFontFamily` (Material Symbols Rounded, outlined),
`M3SymbolsFilledFontFamily` (filled glyphs; see Icons).

## 5. Icons (`MaterialSymbols`, `MaterialIcon`)

`MaterialSymbols` = glyph string constants (`MaterialSymbols.VolumeUp`, `.Mic`, `.Piano`, `.MusicNote`, `.Tune`,
`.GraphicEq`, `.Settings`, `.Close`, `.Check`, `.MoreVert`, `.Timer`, `.Bedtime` (nights_stay), `.FiberManualRecord`, `.Stop`, …
see `Material/Icons.cs`; all 116 code points verified present in both icon fonts). Add new constants only
for code points present in both fonts, otherwise `Fill=true` shows nothing.

```xml
<!-- XAML: use the code point as a character reference (constants list the code points) -->
<m3:MaterialIcon Glyph="&#xE050;" Size="24" Fill="True" Foreground="{ThemeResource M3OnSurface}" />
// code: new MaterialIcon { Glyph = MaterialSymbols.VolumeUp, Fill = true }
```

`MaterialIcon`: `Glyph` (string), `Size` (double, default 24), `Fill` (bool — selected/active state),
`Foreground`. Decorative by default (`AccessibilityView=Raw`); set `AutomationProperties.Name` to expose it.
Fill=false uses Material Symbols Rounded (variable font, default instance FILL 0 / wght 400 / opsz 24).
Fill=true uses the filled Rounded glyph set (`MaterialIconsRound-Regular.otf`, identical code points for every
constant in `MaterialSymbols`). XAML can also use `FontIcon FontFamily="{StaticResource M3SymbolsFontFamily}"`.

## 6. Motion (`M3Motion`)

Spring tokens (`SpringSpec(DampingRatio, Stiffness)`): `M3Motion.FastSpatial` (0.9, 1400), `DefaultSpatial` (0.9, 700),
`SlowSpatial` (0.9, 300), `FastEffects` (1.0, 3800), `DefaultEffects` (1.0, 1600), `SlowEffects` (1.0, 800).
`spec.Period` = Composition `NaturalMotion` period (2π/√stiffness).

Composition helpers (UIElement facades; instant when animations are off):
`M3Motion.AnimateScale(el, Vector3 to, spec)`, `AnimateTranslation(el, Vector3 to, spec)`,
`AnimateOpacity(el, float to, spec)`, `AnimateRotation(el, float degrees, spec)`,
`CreateScalarSpring(Compositor, spec)`, `CreateVector3Spring(Compositor, spec)`.
Value springs (any double property, e.g. corner radius, widths) driven by `CompositionTarget.Rendering`:
`var s = new M3SpringValue(initial, spec, v => border.CornerRadius = new CornerRadius(v)); s.Target = 12;`
(`Snap(value)`, `IsAnimating`, `Spec`, `Completed` event). `M3Motion.AnimationsEnabled` mirrors `ThemeService`.

## 7. Controls (`FineTune.Material`)

Common: `IsEnabled`, `AutomationProperties.Name`, `ToolTipService.ToolTip` work as usual.

| Control | Key properties | Events / commands | Notes |
|---|---|---|---|
| `M3Slider` | `Minimum` `Maximum` `Value` (TwoWay) `StepFrequency` (0 = continuous) `SmallChange` (1) `LargeChange` (10) `OriginValue` (NaN = fill from Minimum; e.g. 0 for EQ ±dB) `ShowStops` `ShowValueLabel` `ValueLabelFormat` ("{0:0}%") `ValueLabelConverter` (`Func<double,string>`, overrides the format) `TrackThickness` (16) `ActiveRole`/`InactiveRole` (`MaterialColorRole`, e.g. `Error` when muted) `IsDragging` `IsVertical` (read-only), `FormatValue(v)`, `Coerce(v)`; consts `HandleThickness` 4, `HandlePressedThickness` 2, `HandleGap` 6, `HandleLength` 44 | `ValueChanged` (`M3ValueChangedEventArgs {OldValue,NewValue}`; every user or programmatic change), `DragStarted`, `DragCompleted` | 44 dp tall (handle 44 dp, track centred); 4 dp handle springs to 2 on press; 6 dp gap around the handle; 4 dp stop dots (end stop; every step when ≤ 50 steps; origin dot on centred sliders); value bubble (inverseSurface pill above the handle) while dragging and for 1.5 s after a key press; wheel = one step per notch (`max(StepFrequency, SmallChange)`); Left/Right (mirrored in RTL) / Up/Down / PageUp/PageDown / Home/End; press jumps to the point then drags; automation = Slider control type + RangeValue pattern (same surface as `RangeBaseAutomationPeer`), formatted value as ItemStatus, RangeValue.Value change events |
| `M3VerticalSlider` | same as `M3Slider` (value grows upwards) | same | EQ bands; default `TrackThickness` 12, width 44; bubble left of the handle; Up/Right increase |
| `M3Switch` | `IsOn` (TwoWay) `ShowIcons` (default true: check / close in a 24 dp thumb; false: 16 → 24 dp thumb) `Header` (automation name when `AutomationProperties.Name` is unset) | `Toggled` (also on programmatic change) | 52×32; spring thumb (position DefaultSpatial, size FastSpatial, 28 dp while pressed); Space/Enter toggle; Toggle automation ("toggle switch") |
| `M3Button` | `Variant` (`Filled` `Tonal` `Outlined` `Text` `Elevated`) `Text` `Glyph` (leading icon) `Size` (`ExtraSmall` 32, `Small` 40, `Medium` 56) `Command` `CommandParameter` (CanExecute drives IsEnabled) `IsToggleButton` `IsChecked` (TwoWay), `PerformClick()` | `Click`, `Checked`/`Unchecked` | press = FastSpatial spring shape-morph Full → 8 dp (12 dp for Medium) corners; checked toggle = 12/16 dp square; Enter (key down) / Space (key up) activate; automation name falls back to `Text`; Invoke pattern (Toggle when `IsToggleButton`). Base class `M3ButtonBase` (also used by `M3Fab`, `JamPickerButton`) |
| `M3IconButton` | `Variant` (`Standard` `Filled` `Tonal` `Outlined`) `Glyph` `CheckedGlyph` `Label` (automation name + M3 tooltip) `IconSize` (24) `ButtonSize` (40) `IsToggleButton` `IsChecked` (TwoWay) `Command` `CommandParameter` `IsDestructive` (error colours, e.g. mute engaged), `PerformClick()` | `Click`, `Checked`/`Unchecked` | spring morph round ↔ square (checked radius 30 %, pressed 20 % of size); checked icon filled; keyboard + automation as `M3Button` |
| `M3SegmentedButtonGroup` | `Items` (`ObservableCollection<M3Segment>` — `Text`, `Glyph`, `Tag`, `IsSelected`, `IsEnabled`, `Label` (automation name + tooltip for icon-only)) `SelectionMode` (`Single` `Multiple`) `SelectedIndex` (TwoWay; −1 = none; segments pre-marked `IsSelected` are adopted) `ShowCheckmark` `SegmentHeight` (40; 32 compact), `SelectedItem`, `SelectedIndices` | `SelectionChanged` (`M3SegmentSelectionChangedEventArgs {SelectedIndex, Segment}`; multiple mode = toggled index) | connected Expressive group: 2 dp gaps, outer corners full, inner corners 8 dp (4 dp pressed) → full pill when selected (FastSpatial spring), selected = `Primary`/`OnPrimary`, others `SurfaceContainerHighest`; single Tab stop; Left/Right/Up/Down/Home/End move (and select in single mode), Space/Enter toggle; Selection automation (RadioButton items in single mode, CheckBox/Toggle in multiple) |
| `M3Card` | `Variant` (`Filled` `Elevated` `Outlined`) `Child` (XAML content) `Padding` (inherited Control.Padding, default 16) `CornerRadius` (inherited, default 20) `IsClickable` | `Click` (when clickable) | `[ContentProperty(Child)]`: `<m3:M3Card><StackPanel/></m3:M3Card>`; Filled = `SurfaceContainerHighest`, Elevated = `SurfaceContainerLow` + level 1 shadow (level 2 on hover when clickable), Outlined = `Surface` + 1 dp `OutlineVariant`; clickable cards get state layer, focus ring, Enter/Space, Invoke automation (Button), otherwise Group |
| `M3Chip` | `Kind` (`Assist` `Filter` `Input`) `Text` `Glyph` `IsSelected` (TwoWay, Filter/Input) `IsElevated` | `Click`, `RemoveRequested` (Input: trailing ✕, Delete or Backspace) | 32 dp, 8 dp corners; outlined (`OutlineVariant`) or `SecondaryContainer` when selected; Filter shows a check instead of the glyph when selected and toggles on click (Toggle automation, CheckBox type); Assist icon in `Primary` |
| `M3Fab` | `Size` (`Small` 40/12 dp, `Regular` 56/16 dp, `Large` 96/28 dp corners) `Glyph` `Text` (non-empty = extended FAB) `ColorStyle` (`PrimaryContainer` `SecondaryContainer` `TertiaryContainer` `Primary` `Secondary` `Tertiary` `Surface`) `Label` (automation name + tooltip) `Command` `CommandParameter` | `Click` | derives from `M3ButtonBase`; level 3 shadow (4 on hover); corners spring to 60 % on press |
| `M3LoadingIndicator` | `IsActive` (default true; false = collapsed) `IsContained` (`PrimaryContainer` disc, shape `OnPrimaryContainer`) `IndicatorSize` (48; shape = 38/48 of it) | — | Expressive morph through 7 polar shapes (soft burst, 9-cookie, pentagon, pill, sunny, 4-cookie, oval): 300 ms hold + 420 ms spring-overshoot morph each, continuous rotation + quarter-turn kick per morph; static shape when animation effects are off (restarts when they come back on); ProgressBar automation (name "Loading" unless set) |
| `M3WavyProgress` | `Value` `Maximum` (1) `IsIndeterminate` `IsWavy` (true) `Thickness` (4) `Amplitude` (3) `Wavelength` (40) `ActiveRole` (`Primary`; e.g. `Tertiary`, `Error`), `Fraction` | — | wavy active indicator whose phase travels (1.2 wavelengths/s) while visible, amplitude flattens near 0 %/100 %; 4 dp gap, flat `SecondaryContainer` track, 4 dp stop dot at the end (determinate); indeterminate = eased head/tail sweep (1.8 s); frozen when animation effects are off; ProgressBar + read-only RangeValue automation |
| `M3NavigationRail` | `Items` (`ObservableCollection<M3NavigationRailItem>` — `Label`, `Glyph`, `Tag`, `Badge` ("" none, " " dot, text = large badge)) `SelectedIndex` (TwoWay) `Header` (UIElement, e.g. M3Fab) `SelectedItem`, `FocusSelected()` | `SelectionChanged` (`M3NavigationSelectionChangedEventArgs {OldIndex, NewIndex, Item}`) | 80 dp wide; active indicator pill 56×32 (`SecondaryContainer`, DefaultSpatial spring width), filled icon + emphasized label when selected; one Tab stop, Up/Down/Home/End move focus, Enter/Space select; Tab/TabItem + Selection automation |
| `MaterialIcon` | `Glyph` `Size` `Fill` `Foreground` | — | see §5 |

### Input controls: sources and styles (`Material/Controls/`)

Sources: `src/FineTune.App/Material/Controls/{M3Slider,M3VerticalSlider,M3Switch,M3Button,M3IconButton}.cs`
(`M3Slider.cs` also holds `M3SliderBase` + `M3ValueChangedEventArgs`; `M3Button.cs` holds `M3ButtonBase`, `M3ButtonVariant`,
`M3ButtonSize`; `M3IconButton.cs` holds `M3IconButtonVariant`). Styles: `Material/Controls/InputControls.xaml`, merged by
`MaterialResources.xaml`. Styles only preset public properties (local values win). Keyed presets:
`M3VolumeSliderStyle` (0–100, "{0:0}%"), `M3CompactSliderStyle` (volume, 8 dp track, no bubble), `M3GainSliderStyle`
(±12 dB, origin 0, "{0:+0.0;-0.0;0} dB"), `M3EqBandSliderStyle` (`M3VerticalSlider`, ±12 dB, origin 0, 0.5 dB steps),
`M3PlainSwitchStyle` (no thumb icons), `M3FilledButtonStyle` `M3TonalButtonStyle` `M3OutlinedButtonStyle` `M3TextButtonStyle`
`M3ElevatedButtonStyle` `M3ToggleButtonStyle` (tonal toggle), `M3StandardIconButtonStyle` `M3FilledIconButtonStyle`
`M3TonalIconButtonStyle` `M3OutlinedIconButtonStyle` `M3CompactIconButtonStyle` (32 dp / 20 dp glyph) `M3ToggleIconButtonStyle`.
Dimension tokens (`x:Double`): `M3SliderHeight` 44, `M3SliderTrackThickness` 16, `M3SliderTrackThicknessCompact` 8,
`M3VerticalSliderWidth` 44, `M3VerticalSliderTrackThickness` 12, `M3SliderHandleWidth` 4, `M3SliderHandlePressedWidth` 2,
`M3SliderHandleGap` 6, `M3SliderStopSize` 4, `M3SwitchWidth` 52, `M3SwitchHeight` 32, `M3ButtonHeightExtraSmall|Small|Medium`
32/40/56, `M3IconButtonSizeCompact` 32, `M3IconButtonSize` 40, `M3IconButtonSizeLarge` 48, `M3IconButtonSizeHero` 56.

```xml
<m3:M3Slider Style="{StaticResource M3VolumeSliderStyle}" Value="{x:Bind Vm.Volume, Mode=TwoWay}" AutomationProperties.Name="Volume" />
<m3:M3VerticalSlider Style="{StaticResource M3EqBandSliderStyle}" Height="160" AutomationProperties.Name="1 kHz" />
<m3:M3IconButton Style="{StaticResource M3ToggleIconButtonStyle}" Glyph="&#xE050;" CheckedGlyph="&#xE04F;"
                 IsDestructive="{x:Bind Vm.IsMuted, Mode=OneWay}" IsChecked="{x:Bind Vm.IsMuted, Mode=TwoWay}" Label="Mute" />
```

### Display controls: sources and styles (`Material/Controls/`)

Sources: `src/FineTune.App/Material/Controls/{M3SegmentedButtonGroup,M3Card,M3Chip,M3Fab,M3LoadingIndicator,M3WavyProgress,M3NavigationRail,M3Menu,M3Dialog}.cs`
(`M3SegmentedButtonGroup.cs` also holds `M3Segment`, `M3SelectionMode`, `M3SegmentSelectionChangedEventArgs`; `M3Card.cs`
`M3CardVariant`; `M3Chip.cs` `M3ChipKind`; `M3Fab.cs` `M3FabSize`, `M3FabColor`; `M3NavigationRail.cs` `M3NavigationRailItem`,
`M3NavigationSelectionChangedEventArgs`). `M3Tooltip` and the internal `M3Resources.FindStyle` (searches nested merged
dictionaries) stay in `Material/M3Popups.cs`. Styles: `Material/Controls/DisplayControls.xaml`, merged by `MaterialResources.xaml`.
Keyed presets (public properties only; local values win): `M3FilledCardStyle` `M3ElevatedCardStyle` `M3OutlinedCardStyle`,
`M3AssistChipStyle` `M3FilterChipStyle` `M3InputChipStyle`, `M3CompactSegmentedButtonGroupStyle` (32 dp), `M3ExtendedFabStyle`,
`M3ContainedLoadingIndicatorStyle`. Tokens: `x:Double` `M3SegmentHeightValue` 40, `M3SegmentHeightCompactValue` 32,
`M3ChipHeightValue` 32, `M3FabSmallValue|RegularValue|LargeValue` 40/56/96, `M3LoadingIndicatorSizeValue` 48,
`M3WavyProgressThicknessValue` 4, `M3NavigationRailWidthValue` 80, `M3MenuItemHeightValue` 44; `CornerRadius`
`M3ChipCornerRadius` 8, `M3MenuCornerRadius` 16, `M3MenuItemCornerRadius` 12, `M3DialogCornerRadius` 28; `Thickness` `M3CardPadding` 16.

```xml
<m3:M3SegmentedButtonGroup SelectedIndex="{x:Bind Vm.ModeIndex, Mode=TwoWay}" AutomationProperties.Name="Mode">
    <m3:M3Segment Text="Apps" Glyph="&#xE5C3;" />
    <m3:M3Segment Text="Devices" />
</m3:M3SegmentedButtonGroup>
<m3:M3Card Style="{StaticResource M3OutlinedCardStyle}" IsClickable="True" AutomationProperties.Name="Scene"><StackPanel /></m3:M3Card>
<m3:M3WavyProgress Value="{x:Bind Vm.Elapsed, Mode=OneWay}" Maximum="{x:Bind Vm.Duration, Mode=OneWay}" ActiveRole="Error" AutomationProperties.Name="Recording" />
```

### Menus, dialogs, tooltips (`M3Menu`, `M3Dialog`, `M3Tooltip`)

```csharp
var menu = M3Menu.Create();                                   // MenuFlyout styled M3 (16 dp corners, surfaceContainer)
// (or M3Menu.Style(existingMenuFlyout) / M3Menu.Style(subItem) for menus declared in XAML or built by hand)
M3Menu.AddItem(menu, "Rename", MaterialSymbols.Edit, () => …);                     // optional accelerator text
M3Menu.AddItem(menu, "Delete", MaterialSymbols.Delete, () => …, destructive: true); // error-coloured label + icon
M3Menu.AddInfo(menu, "No scenes yet", MaterialSymbols.Info);                        // disabled status row
M3Menu.AddToggle(menu, "Show meters", isChecked: true, v => …);
M3Menu.AddRadio(menu, "30 min", groupName: "sleep", isChecked: false, () => …);
M3Menu.AddSeparator(menu);
var sub = M3Menu.AddSubMenu(menu, "Scenes", MaterialSymbols.LibraryMusic);         // every Add* also takes a MenuFlyoutSubItem
M3Menu.MarkDestructive(existingItem);  M3Menu.Icon(glyph, filled: true);            // helpers for hand-built items
menu.ShowAt(anchor);

var dialog = M3Dialog.Create(xamlRoot, "Delete scene?", "This cannot be undone.", primaryText: "Delete", closeText: "Cancel",
                             secondaryText: null, destructive: true);
var result = await M3Dialog.ShowAsync(dialog);                // = dialog.ShowAsync(), but returns None instead of throwing
                                                              //   when a dialog is already open in that window
bool ok = await M3Dialog.ConfirmAsync(xamlRoot, "Reset EQ?", "All bands go back to 0 dB.", "Reset");
M3Dialog.Apply(contentDialogFromXaml);                        // re-skin a dialog declared elsewhere
M3Tooltip.Set(element, "Mute");                               // plain M3 tooltip (inverseSurface)
```

Menus: 44 dp rows with 12 dp corners, Roboto Flex 14 medium, 20 dp Material Symbols icons; the helpers never replace a
Style the caller set. Dialogs: 28 dp corners, `SurfaceContainerHigh`, headline-small title (`OnSurface`), body-medium text
(`OnSurfaceVariant`, max 512 dp wide); confirm action = filled pill (`Primary`/`OnPrimary`, or `Error`/`OnError` when
`destructive`, which also makes Enter default to dismiss), other actions = text pills in `Primary`; colours are resolved
for the opening window's light/dark theme through per-dialog lightweight styling; Windows contrast themes keep system colours.
The dialog's automation name is its title.

XAML styles (`DisplayControls.xaml`): `M3MenuFlyoutPresenterStyle`, `M3MenuFlyoutItemStyle`, `M3ToggleMenuFlyoutItemStyle`,
`M3RadioMenuFlyoutItemStyle`, `M3MenuFlyoutSubItemStyle`, `M3MenuFlyoutSeparatorStyle`, `M3DialogStyle` (ContentDialog, 28 dp
corners, `M3SurfaceContainerHigh`), `M3DialogFilledButtonStyle` (based on `AccentButtonStyle`), `M3DialogTextButtonStyle`
(based on `DefaultButtonStyle`); `M3ToolTipStyle` lives in `MaterialResources.xaml`.

## 8. Colour science (Core, `FineTune.Material.ColorScience`)

```csharp
Hct hct = Hct.FromInt(0xFF6750A4);            // Hue, Chroma, Tone; Hct.From(h, c, t).ToInt()
var palette = TonalPalette.FromInt(argb);    // palette.Tone(40)
DynamicScheme s = DynamicScheme.Create(seedArgb, SchemeVariant.TonalSpot, isDark: false, contrastLevel: 0);
uint primary = MaterialDynamicColors.Primary.GetArgb(s);
MaterialScheme roles = MaterialScheme.From(s); roles[MaterialColorRole.SurfaceContainer];
uint harmonized = Blend.Harmonize(0xFF34A853, seedArgb);
SemanticColors vu = SemanticColors.Create(seedArgb, isDark);   // VuGreen … VuRed, Success*, Warning*
double ratio = Contrast.RatioOfArgb(a, b);
```

Also: `Cam16`, `ViewingConditions`, `ColorUtils` (`ArgbFromRgb`, `LstarFromArgb`, `ToHex`, `TryParseHex`), `MathUtils`,
`SchemeTonalSpot`, `SchemeExpressive`, `SchemeVibrant`, `SchemeNeutral` (subclasses of `DynamicScheme`).

## 9. Gallery

`FineTune.Views.GalleryWindow` shows `GalleryPage` twice (Light | Dark): every control in §7 (sliders, vertical EQ sliders,
switches, buttons, icon buttons, FABs, segmented groups, chips, cards, loading indicators, wavy progress, navigation rail,
plus buttons that open an `M3Menu` and an `M3Dialog`). Its toolbar has seed swatches (selected swatch ringed + checked,
`M3Tooltip` names), a scheme-variant `M3SegmentedButtonGroup` and a high-contrast `M3Switch`; all three stay in sync with
`ThemeService.ThemeChanged`. Menus and dialogs are popups, so screenshots of the page show only their launch buttons.
`GalleryPage` (UserControl) can be rendered off-screen by the screenshot mode. Launch with `--gallery` is wired by the
Shell agent (`new GalleryWindow()` then `Activate()`). Screenshot mode: `var w = new GalleryWindow(); w.MoveOffscreen();
w.AppWindow.Show(false);` (never activated), wait ~2 s, then `RenderTargetBitmap.RenderAsync(w.LightGallery | w.DarkGallery | w.RootElement)`.
This exact flow was verified with a throwaway self-contained renderer (1 render per theme, 770×2734 px each).
The constructor calls `ThemeService.Current.Attach(root)`; the seed swatches / variant / contrast pickers drive `ThemeService`.

## 10. Known limits

- `ThemeShadow` elevation (Elevated button/card, FAB) renders no visible shadow in plain windows without shadow
  receivers; elevation is still conveyed by the tonal container colour.
- The Fill=1 glyphs come from Material Icons Round (static font) because XAML cannot set the FILL axis of the variable
  Material Symbols font; shapes differ marginally from Symbols FILL=1.
- Brushes update live on seed changes; `M3*Color` (Color) resources update after the theme re-resolution that
  `ThemeService` forces on attached roots.
