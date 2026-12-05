<!-- SPDX-License-Identifier: GPL-3.0-or-later -->
<!-- Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh. -->
# Popup panel components API (for ui-window: `DeviceRow`, `AppRow`, `InactiveAppRow`, `TrayPopupWindow`)

Owner: UI-Popup ("ui-panels" part). Files: `src/FineTune.App/Components/{EQPanel,AutoEQSearchPanel,DevicePicker,
DeviceDetailPanel,DeviceIconPicker,PairedDeviceRow}.xaml(.cs)`. Spec: `docs/MASTER_PROMPT.md` §6. View models:
`docs/UI_POPUP_API.md` §5. Design system: `docs/UI_COMPONENTS_API.md`.

Every component is a `UserControl` in `FineTune.Components` (`xmlns:c="using:FineTune.Components"`) with a
`ViewModel` dependency property (nullable; the control renders nothing meaningful and ignores input while null).
Bind it with `x:Bind … Mode=OneWay`. None of them P/Invoke (the only Win32 contact is
`AutoEQSearchPanel` obtaining its owner HWND through `XamlRoot.ContentIslandEnvironment.AppWindowId` →
`Microsoft.UI.Win32Interop.GetWindowFromWindowId` for `WinRT.Interop.InitializeWithWindow`).

| Component | `ViewModel` type | Where it goes |
|---|---|---|
| `EQPanel` | `EQPanelViewModel` | `AppRow`: below the row while `AppRowViewModel.IsEQExpanded` (`ViewModel="{x:Bind ViewModel.EQ, Mode=OneWay}"`, `x:Load`/`Visibility` bound to `IsEQExpanded` so the lazy `EQ` is only created when expanded). |
| `DevicePicker` | `DevicePickerViewModel` | `AppRow` / `InactiveAppRow` row controls. It **is the 24 × 24 picker button** (routed-device glyph + Multi count badge) and owns its popover (`Flyout`). |
| `AutoEQSearchPanel` | `AutoEQPickerViewModel` | **Content** of the `AutoEQPicker` popover that `DeviceRow` opens from its wand button (see §2). |
| `DeviceDetailPanel` | `DeviceInspectorViewModel` | `DeviceRow` (Edit Mode): below the row while `DeviceRowViewModel.IsInspectorExpanded`. |
| `DeviceIconPicker` | `DeviceRowViewModel` | `DeviceRow` (Edit Mode): **is the clickable device icon** (`DeviceBadge` + gallery flyout). |
| `PairedDeviceRow` | `PairedDeviceRowViewModel` | `TrayPopupWindow` "PAIRED" section, one per `TrayPopupViewModel.PairedDevices` item. |

## 1. `EQPanel`

```xml
<c:EQPanel ViewModel="{x:Bind ViewModel.EQ, Mode=OneWay}"
           Visibility="{x:Bind ds:XamlHelpers.Visible(ViewModel.IsEQExpanded), Mode=OneWay}" />
```
Recessed card (`FineTuneRecessedCardStyle`): Tier B callout (`ShowTierBCallout`), header row with "EQ" `ToggleSwitch`
(`IsEnabled`, TwoWay), preset `DropDownButton` (text = `CurrentPresetName`; `MenuFlyout` rebuilt on open: 5 built-in
category sub-menus + "User Presets" sub-menu with per-preset Apply / Rename / Delete; the selected preset is checked),
inline Save `+` (visible while `CanSaveUserPreset`), inline naming row (`IsNamingPreset`: TextBox bound to
`PresetNameDraft`, Enter = `CommitPresetNameCommand`, Esc = `CancelPresetNameCommand` — Esc is marked handled so it
does not reach the popup's layered Esc), Reset button (`ResetBandsCommand`), then 10 vertical `LiquidGlassSlider`s
(−12…+12 dB, `FillOrigin` 0, centre tick, wheel step 0.5 dB / Shift ×2, double-click → 0 dB) with gain and band labels.
Public members besides `ViewModel`: none.

## 2. `AutoEQSearchPanel` (hosted by `DeviceRow`)

```xml
<Button x:Name="AutoEQButton" Style="{StaticResource FineTuneIconButtonStyle}" Content="{x:Bind ds:Glyphs.AutoEQ}"
        Visibility="{x:Bind ds:XamlHelpers.Visible(ViewModel.ShowAutoEQButton), Mode=OneWay}"
        ToolTipService.ToolTip="AutoEQ">
  <Button.Flyout>
    <Flyout x:Name="AutoEQFlyout" Placement="BottomEdgeAlignedRight">
      <c:AutoEQSearchPanel ViewModel="{x:Bind ViewModel.AutoEQPicker, Mode=OneTime}"
                           HostFlyout="{x:Bind AutoEQFlyout}" FlyoutAnchor="{x:Bind AutoEQButton}" />
    </Flyout>
  </Button.Flyout>
</Button>
```
Bind `ViewModel` `OneTime` (or load the flyout lazily) — `DeviceRowViewModel.AutoEQPicker` is created on first access.
The panel (300 px wide, max 420 px high) shows: search box (`SearchText`, focused when the flyout opens), status /
error lines, "Correction" and "Preamp" toggles, "No correction" entry, "Favorites" list (when the search box is empty),
search results with `measuredBy` subtitle and a favourite star, "Import ParametricEQ.txt..." button and the Tier B
callout. Selecting an entry runs `SelectCommand` and keeps the popover open (the row subtitle updates live).

Members:

| Member | Meaning |
|---|---|
| `AutoEQPickerViewModel? ViewModel` | DP. |
| `FlyoutBase? HostFlyout`, `FrameworkElement? FlyoutAnchor` | DPs (optional). When both are set the panel re-opens `HostFlyout` at `FlyoutAnchor` after the OS file dialog closed (the dialog deactivates the popup window, which light-dismisses the flyout). |
| `event EventHandler? ImportDialogClosed` | Raised after the file dialog returned (picked, cancelled or failed) and the import finished — use it instead of `HostFlyout`/`FlyoutAnchor` if you host the panel differently. |
| `Task ImportAsync()` | Runs the import flow programmatically (same as the button). |
| `void FocusSearchBox()` | Puts keyboard focus into the search box (called automatically whenever the panel is loaded, i.e. each time the popover opens). |
| `IntPtr OwnerWindowHandle` | Optional CLR property: explicit file-picker owner HWND (otherwise resolved from the panel's `XamlRoot`). |

If `DeviceRow` creates the panel in code (`AutoEQFlyout.Content = new AutoEQSearchPanel { ViewModel = vm.AutoEQPicker }`),
also set `HostFlyout = AutoEQFlyout, FlyoutAnchor = AutoEQButton` there; otherwise the popover stays closed after the
file dialog (the import itself still works and the row subtitle updates).

Import flow: `ViewModel.BeginImportDialog()` (popup suppresses light dismiss: `TrayPopupViewModel.IsExternalDialogOpen`)
→ `FileOpenPicker` (`.txt`, `InitializeWithWindow` with the popup HWND) → `ViewModel.EndImportDialog()` (popup re-shows
and re-anchors itself on `ExternalDialogClosed`) → `ViewModel.ImportFileAsync(path)` → reopen flyout.

## 3. `DevicePicker`

```xml
<c:DevicePicker ViewModel="{x:Bind ViewModel.DevicePicker, Mode=OneWay}" />
```
24 × 24 icon button (`ButtonGlyph`, tooltip `ButtonToolTip`, accent count badge while `ShowCountBadge`). Clicking opens
a `Flyout` (calls `ViewModel.Refresh()` on open) with a `SegmentedPill` (`Single` / `Multi`, `SelectedModeIndex`),
Single: radio-style list (`SingleOptions`; first entry "System Audio (Follows Windows default)" with the current default
as subtitle; a click runs `SelectCommand` and closes the popover), Multi: check boxes (`MultiOptions`, `IsChecked`
TwoWay, disabled at 8) + Tier B callout while driverless. Members besides `ViewModel`: `bool IsOpen` (read-only DP),
`void Open()`, `void Close()`.

## 4. `DeviceDetailPanel`

```xml
<c:DeviceDetailPanel ViewModel="{x:Bind ViewModel.Inspector, Mode=OneWay}"
                     Visibility="{x:Bind ds:XamlHelpers.Visible(ViewModel.IsInspectorExpanded), Mode=OneWay}" />
```
Bind with `x:Load` / visibility tied to `IsInspectorExpanded` so the lazy `Inspector` is only created when expanded.
Recessed card: exclusive-mode warning banner (`ExclusiveInUse`), Transport, Sample rate `ComboBox`
(`SampleRates` / `SelectedSampleRate` TwoWay; disabled while `ExclusiveInUse`; "Unknown" when no rate is known), Format, Device ID (selectable, ellipsised,
one-click Copy → `DataPackage` clipboard + `NotifyCopied()` → "Copied"), volume tier badge (`VolumeTierBadge`) +
"Use FineTune's software volume" `ToggleSwitch` (`UseSoftwareVolume`), inline `ErrorMessage`. Calls
`ViewModel.Refresh()` whenever it becomes visible / gets a new view model.

## 5. `DeviceIconPicker`

```xml
<c:DeviceIconPicker ViewModel="{x:Bind ViewModel}" />
```
A `DeviceBadge` (`Glyph`, `IsDefault`) as a button; click opens a gallery flyout: "Automatic" (clears the override →
`SetIconOverride(null)`) + `Glyphs.DeviceIconGallery` tiles (4 columns; the current `IconOverride` is highlighted).
Picking a tile calls `ViewModel.SetIconOverride(choice.Key)` and closes the flyout. Members besides `ViewModel`:
`double BadgeSize` (DP, default `DesignTokens.DeviceBadgeSize`).

## 6. `PairedDeviceRow`

```xml
<ItemsControl ItemsSource="{x:Bind ViewModel.PairedDevices}">
  <ItemsControl.ItemTemplate>
    <DataTemplate x:DataType="vm:PairedDeviceRowViewModel">
      <c:PairedDeviceRow ViewModel="{x:Bind}" />
    </DataTemplate>
  </ItemsControl.ItemTemplate>
</ItemsControl>
```
Flat row (`FineTuneRowBorderStyle` + `RowHover`): Bluetooth/headphone badge, name, inline error (red caption) and a
`Connect` text button (`ConnectCommand`) that turns into a `ProgressRing` while `IsConnecting`.

## Contract changes

None (C-ABI unchanged; no view-model API changes).
