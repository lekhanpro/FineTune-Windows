// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;
using Windows.UI;

namespace FineTune.DesignSystem;

/// <summary>
/// Spec §6 design tokens (the single source of truth for C# code; <c>ThemeResources.xaml</c> mirrors the colours as
/// Light/Dark theme brushes). All sizes are DIPs (effective pixels).
/// </summary>
public static class DesignTokens
{
    // ------------------------------------------------------------------ popup sizes (MenuBarPopupSize)

    /// <summary>Compact: width 470, padding 12, max height 560.</summary>
    public static PopupSizeMetrics Compact => PopupSize.Compact.Metrics();

    /// <summary>Comfortable (default): width 510, padding 16, max height 660.</summary>
    public static PopupSizeMetrics Comfortable => PopupSize.Comfortable.Metrics();

    /// <summary>Spacious: width 560, padding 20, max height 760.</summary>
    public static PopupSizeMetrics Spacious => PopupSize.Spacious.Metrics();

    public static PopupSizeMetrics Metrics(PopupSize size) => size.Metrics();

    /// <summary>Gap between the popup and the taskbar / screen edge.</summary>
    public const double PopupScreenMargin = 12.0;

    // ------------------------------------------------------------------ radii

    /// <summary>Outer popup corner radius.</summary>
    public const double PopupCornerRadius = 12.0;

    /// <summary>Row (device / app / card) corner radius.</summary>
    public const double RowCornerRadius = 10.0;

    /// <summary>Button corner radius.</summary>
    public const double ButtonCornerRadius = 6.0;

    /// <summary>Segmented pill (26 px tall → fully rounded).</summary>
    public const double PillCornerRadius = 13.0;

    /// <summary>Capsule badges ("DEFAULT", multi-device count).</summary>
    public const double CapsuleCornerRadius = 8.0;

    /// <summary>DWM draws its own system radius for <c>DWMWCP_ROUND</c>; at or above this requested radius we ask for Round.</summary>
    public const double DwmRoundThreshold = 8.0;

    // ------------------------------------------------------------------ surface colours

    /// <summary>popupOverlay light: white 50 %.</summary>
    public static readonly Color PopupOverlayLight = Argb(0x80, 0xFF, 0xFF, 0xFF);

    /// <summary>popupOverlay dark: black 40 %.</summary>
    public static readonly Color PopupOverlayDark = Argb(0x66, 0x00, 0x00, 0x00);

    /// <summary>hoverSurface light: black 11.5 %.</summary>
    public static readonly Color HoverSurfaceLight = Argb(0x1D, 0x00, 0x00, 0x00);

    /// <summary>hoverSurface dark: white 7 %.</summary>
    public static readonly Color HoverSurfaceDark = Argb(0x12, 0xFF, 0xFF, 0xFF);

    /// <summary>popupOverlay for the given theme.</summary>
    public static Color PopupOverlay(bool dark) => dark ? PopupOverlayDark : PopupOverlayLight;

    /// <summary>hoverSurface for the given theme.</summary>
    public static Color HoverSurface(bool dark) => dark ? HoverSurfaceDark : HoverSurfaceLight;

    /// <summary>Pressed row / button surface (light: black 16 %).</summary>
    public static readonly Color PressedSurfaceLight = Argb(0x29, 0x00, 0x00, 0x00);

    /// <summary>Pressed row / button surface (dark: white 10 %).</summary>
    public static readonly Color PressedSurfaceDark = Argb(0x1A, 0xFF, 0xFF, 0xFF);

    /// <summary>Opaque popup surface used when acrylic is unavailable (light).</summary>
    public static readonly Color PopupFallbackLight = Argb(0xFF, 0xF3, 0xF3, 0xF3);

    /// <summary>Opaque popup surface used when acrylic is unavailable (dark).</summary>
    public static readonly Color PopupFallbackDark = Argb(0xFF, 0x20, 0x20, 0x20);

    /// <summary>Acrylic tint (light) applied under <see cref="PopupOverlayLight"/>.</summary>
    public static readonly Color AcrylicTintLight = Argb(0xFF, 0xF3, 0xF3, 0xF3);

    /// <summary>Acrylic tint (dark) applied under <see cref="PopupOverlayDark"/>.</summary>
    public static readonly Color AcrylicTintDark = Argb(0xFF, 0x2C, 0x2C, 0x2C);

    /// <summary>Hairline row border revealed on hover / keyboard focus (light: black 8 %).</summary>
    public static readonly Color HairlineLight = Argb(0x14, 0x00, 0x00, 0x00);

    /// <summary>Hairline row border revealed on hover / keyboard focus (dark: white 10 %).</summary>
    public static readonly Color HairlineDark = Argb(0x1A, 0xFF, 0xFF, 0xFF);

    /// <summary>Recessed card (expanded EQ panel / inspector) light: black 5 %.</summary>
    public static readonly Color RecessedLight = Argb(0x0D, 0x00, 0x00, 0x00);

    /// <summary>Recessed card dark: black 18 %.</summary>
    public static readonly Color RecessedDark = Argb(0x2E, 0x00, 0x00, 0x00);

    /// <summary>Resting rows are flat: clear fill and border.</summary>
    public static readonly Color Clear = Argb(0x00, 0x00, 0x00, 0x00);

    // ------------------------------------------------------------------ semantic colours

    /// <summary>Mute indicator opacity (System Red at 85 %).</summary>
    public const double MuteOpacity = 0.85;

    /// <summary>System Red (light) at 85 %.</summary>
    public static readonly Color MuteRedLight = Argb(0xD9, 0xFF, 0x3B, 0x30);

    /// <summary>System Red (dark) at 85 %.</summary>
    public static readonly Color MuteRedDark = Argb(0xD9, 0xFF, 0x45, 0x3A);

    /// <summary>Fallback accent when <c>UISettings</c> is unavailable (Windows default blue).</summary>
    public static readonly Color FallbackAccent = Argb(0xFF, 0x00, 0x78, 0xD4);

    // ------------------------------------------------------------------ VU meter (VUMeter)

    /// <summary>8 vertical segments.</summary>
    public const int VUSegmentCount = 8;

    /// <summary>Meter frame width (10 px).</summary>
    public const double VUMeterWidth = 10.0;

    /// <summary>Meter frame height (24 px).</summary>
    public const double VUMeterHeight = 24.0;

    /// <summary>Gap between segments.</summary>
    public const double VUSegmentGap = 1.0;

    /// <summary>Logarithmic dB thresholds per segment (bottom → top).</summary>
    public static IReadOnlyList<double> VUThresholdsDb { get; } = new[] { -40.0, -30.0, -20.0, -14.0, -10.0, -6.0, -3.0, 0.0 };

    /// <summary>Peak hold time (0.5 s).</summary>
    public static readonly TimeSpan VUPeakHold = TimeSpan.FromSeconds(0.5);

    /// <summary>Peak decay: ~24 dB over 2.8 s.</summary>
    public const double VUDecayDb = 24.0;

    /// <summary>Peak decay window for <see cref="VUDecayDb"/>.</summary>
    public const double VUDecaySeconds = 2.8;

    /// <summary>Decay rate in dB per second (24 / 2.8 ≈ 8.57 dB/s).</summary>
    public const double VUDecayDbPerSecond = VUDecayDb / VUDecaySeconds;

    /// <summary>VU polling rate (30 fps; paused while the popup is hidden).</summary>
    public const double VUFramesPerSecond = 30.0;

    /// <summary>VU polling interval (1 / 30 s).</summary>
    public static readonly TimeSpan VUPollInterval = TimeSpan.FromSeconds(1.0 / VUFramesPerSecond);

    /// <summary>Floor of the meter scale (below the first threshold nothing is lit).</summary>
    public const double VUFloorDb = -60.0;

    public static readonly Color VUGreenLight = Argb(0xFF, 0x34, 0xC7, 0x59);
    public static readonly Color VUGreenDark = Argb(0xFF, 0x30, 0xD1, 0x58);
    public static readonly Color VUYellowLight = Argb(0xFF, 0xFF, 0xCC, 0x00);
    public static readonly Color VUYellowDark = Argb(0xFF, 0xFF, 0xD6, 0x0A);
    public static readonly Color VUOrangeLight = Argb(0xFF, 0xFF, 0x95, 0x00);
    public static readonly Color VUOrangeDark = Argb(0xFF, 0xFF, 0x9F, 0x0A);
    public static readonly Color VURedLight = Argb(0xFF, 0xFF, 0x3B, 0x30);
    public static readonly Color VURedDark = Argb(0xFF, 0xFF, 0x45, 0x3A);
    public static readonly Color VUMutedLight = Argb(0xFF, 0x8E, 0x8E, 0x93);
    public static readonly Color VUMutedDark = Argb(0xFF, 0x8E, 0x8E, 0x93);
    public static readonly Color VUUnlitLight = Argb(0x1F, 0x00, 0x00, 0x00);
    public static readonly Color VUUnlitDark = Argb(0x24, 0xFF, 0xFF, 0xFF);

    /// <summary>Colour band of a segment: 0–3 green, 4–5 yellow, 6 orange, 7 red.</summary>
    public static VUSegmentColor VUSegmentBand(int segment) => segment switch
    {
        <= 3 => VUSegmentColor.Green,
        <= 5 => VUSegmentColor.Yellow,
        6 => VUSegmentColor.Orange,
        _ => VUSegmentColor.Red,
    };

    public static Color VUColor(VUSegmentColor band, bool dark, bool muted)
    {
        if (muted) return dark ? VUMutedDark : VUMutedLight;
        return band switch
        {
            VUSegmentColor.Green => dark ? VUGreenDark : VUGreenLight,
            VUSegmentColor.Yellow => dark ? VUYellowDark : VUYellowLight,
            VUSegmentColor.Orange => dark ? VUOrangeDark : VUOrangeLight,
            _ => dark ? VURedDark : VURedLight,
        };
    }

    // ------------------------------------------------------------------ header / rows / controls

    /// <summary>Output/Input segmented pill buttons (26 × 26).</summary>
    public const double SegmentButtonSize = 26.0;

    /// <summary>Header icon buttons (Edit, Settings).</summary>
    public const double HeaderButtonSize = 28.0;

    /// <summary>Minimum device / app row height.</summary>
    public const double RowMinHeight = 44.0;

    /// <summary>Row inner horizontal padding.</summary>
    public const double RowPadding = 8.0;

    /// <summary>Spacing between rows.</summary>
    public const double RowSpacing = 2.0;

    /// <summary>Spacing between sections (Devices / Apps).</summary>
    public const double SectionSpacing = 10.0;

    /// <summary>Device badge (glyph tile) size.</summary>
    public const double DeviceBadgeSize = 28.0;

    /// <summary>App icon size in rows.</summary>
    public const double AppIconSize = 22.0;

    /// <summary>Slider track thickness.</summary>
    public const double SliderTrackHeight = 4.0;

    /// <summary>Slider thumb diameter (visible on hover / drag).</summary>
    public const double SliderThumbSize = 14.0;

    /// <summary>Volume slider width inside rows.</summary>
    public const double RowSliderWidth = 120.0;

    /// <summary>Width reserved for the "100%" percentage label.</summary>
    public const double PercentageWidth = 40.0;

    /// <summary>Small icon buttons inside rows (mute, EQ, picker...).</summary>
    public const double RowButtonSize = 24.0;

    /// <summary>Glyph font size inside small buttons.</summary>
    public const double RowGlyphSize = 13.0;

    /// <summary>Inactive (pinned, not running) app row opacity.</summary>
    public const double InactiveOpacity = 0.55;

    // ------------------------------------------------------------------ EQ panel

    /// <summary>Vertical band slider height.</summary>
    public const double EQSliderHeight = 120.0;

    /// <summary>Vertical band slider hit width.</summary>
    public const double EQSliderWidth = 26.0;

    /// <summary>Number of graphic EQ bands.</summary>
    public const int EQBandCount = 10;

    /// <summary>EQ band minimum gain (dB).</summary>
    public const double EQMinGainDb = -12.0;

    /// <summary>EQ band maximum gain (dB).</summary>
    public const double EQMaxGainDb = 12.0;

    /// <summary>EQ double-click / reset value (0 dB center tick).</summary>
    public const double EQResetGainDb = 0.0;

    /// <summary>dB per mouse-wheel notch on an EQ band.</summary>
    public const double EQWheelStepDb = 0.5;

    /// <summary>Volume fraction per mouse-wheel notch on volume sliders (1 %).</summary>
    public const double VolumeWheelStep = 0.01;

    /// <summary>Wheel / arrow step multiplier while Shift is held.</summary>
    public const double LargeStepMultiplier = 2.0;

    /// <summary>Mouse-wheel delta of one notch.</summary>
    public const double WheelDeltaPerNotch = 120.0;

    /// <summary>Opacity of a control that needs the Full DSP Engine while the engine is driverless (Tier B).</summary>
    public const double UnavailableOpacity = 0.45;

    /// <summary>Tooltip of DSP-only controls in Tier B.</summary>
    public const string RequiresFullDspToolTip = "Requires the Full DSP Engine (Virtual Audio Sink)";

    // ------------------------------------------------------------------ motion

    /// <summary>Segmented pill indicator slide.</summary>
    public static readonly TimeSpan IndicatorSlideDuration = TimeSpan.FromMilliseconds(200);

    /// <summary>Hover reveal fade.</summary>
    public static readonly TimeSpan HoverFadeDuration = TimeSpan.FromMilliseconds(120);

    /// <summary>"Copied" confirmation in the Device Inspector.</summary>
    public static readonly TimeSpan CopiedFeedbackDuration = TimeSpan.FromSeconds(1.5);

    /// <summary>Tray click arriving this soon after a light-dismiss closes instead of reopening.</summary>
    public static readonly TimeSpan ReopenDebounce = TimeSpan.FromMilliseconds(300);

    // ------------------------------------------------------------------ links / text

    public const string DonateUrl = "https://ko-fi.com/ronitsingh10";

    public const string EditModeHint = "Drag or type a number to set priority";

    public const string TierBCalloutText = "Enable Full DSP Engine (Install Virtual Audio Sink)";

    public const string TierBCalloutDetail = "Boost, EQ, AutoEQ, Loudness and multi-device output need the FineTune Virtual Audio Sink.";

    public const string FollowsDefaultLabel = "System Audio (Follows Windows default)";

    public const string BluetoothOffHint = "Turn on Bluetooth to connect devices";

    private static Color Argb(byte a, byte r, byte g, byte b) => new() { A = a, R = r, G = g, B = b };
}

/// <summary>VU segment colour band.</summary>
public enum VUSegmentColor
{
    Green,
    Yellow,
    Orange,
    Red,
}
