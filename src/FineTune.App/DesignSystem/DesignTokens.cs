// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Material;
using FineTune.Models;
using Windows.UI;

namespace FineTune.DesignSystem;

/// <summary>
/// Popup design tokens (sizes, behaviour constants, texts). Since the Material 3 Expressive redesign every colour comes
/// from the M3 colour roles of <see cref="ThemeService"/> (<c>{ThemeResource M3…}</c> / <c>ThemeService.GetBrush</c>);
/// shapes mirror <see cref="M3Shapes"/>. The Fluent / acrylic colour tokens were retired. All sizes are DIPs.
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

    // ------------------------------------------------------------------ shapes (M3 shape scale)

    /// <summary>Outer popup corner radius (M3 extra-large, 28).</summary>
    public const double PopupCornerRadius = M3Shapes.PopupValue;

    /// <summary>Row / card corner radius (M3 large-increased, 20).</summary>
    public const double RowCornerRadius = M3Shapes.RowValue;

    /// <summary>Inner recessed cards (EQ panel, inspector) inside a row card (M3 large, 16).</summary>
    public const double InnerCardCornerRadius = M3Shapes.LargeValue;

    /// <summary>Buttons are fully rounded (M3 full); value used for 40 dp buttons.</summary>
    public const double ButtonCornerRadius = 20.0;

    /// <summary>Header connected button group segments (40 dp tall → fully rounded outer corners).</summary>
    public const double PillCornerRadius = 20.0;

    /// <summary>Capsule badges ("DEFAULT", multi-device count) — M3 full.</summary>
    public const double CapsuleCornerRadius = 8.0;

    /// <summary>DWM draws its own system radius for <c>DWMWCP_ROUND</c>; at or above this requested radius we ask for Round.</summary>
    public const double DwmRoundThreshold = 8.0;

    /// <summary>Resting surfaces are flat (transparent).</summary>
    public static readonly Color Clear = Argb(0x00, 0x00, 0x00, 0x00);

    /// <summary>Fallback seed / accent when <c>UISettings</c> is unavailable (Windows default blue).</summary>
    public static readonly Color FallbackAccent = Argb(0xFF, 0x00, 0x78, 0xD4);

    /// <summary>Opacity of the popup surface when "Translucent background" is on (acrylic shows through).</summary>
    public const double TranslucentSurfaceOpacity = 0.78;

    // ------------------------------------------------------------------ VU meter (VUMeter)

    /// <summary>8 rounded pills.</summary>
    public const int VUSegmentCount = 8;

    /// <summary>Meter frame width.</summary>
    public const double VUMeterWidth = 8.0;

    /// <summary>Meter frame height.</summary>
    public const double VUMeterHeight = 28.0;

    /// <summary>Gap between pills.</summary>
    public const double VUSegmentGap = 1.5;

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

    /// <summary>Colour band of a segment: 0–3 green, 4–5 yellow, 6 orange, 7 red (M3 semantic VU colours).</summary>
    public static VUSegmentColor VUSegmentBand(int segment) => segment switch
    {
        <= 3 => VUSegmentColor.Green,
        <= 5 => VUSegmentColor.Yellow,
        6 => VUSegmentColor.Orange,
        _ => VUSegmentColor.Red,
    };

    /// <summary>Semantic resource key (<c>M3VuGreen</c> …) of a VU band.</summary>
    public static string VUBrushKey(VUSegmentColor band) => band switch
    {
        VUSegmentColor.Green => "M3VuGreen",
        VUSegmentColor.Yellow => "M3VuYellow",
        VUSegmentColor.Orange => "M3VuOrange",
        _ => "M3VuRed",
    };

    // ------------------------------------------------------------------ header / rows / controls

    /// <summary>Output / Input / Jam connected button group height.</summary>
    public const double SegmentButtonSize = 40.0;

    /// <summary>Header icon buttons (Edit, Settings, overflow).</summary>
    public const double HeaderButtonSize = 40.0;

    /// <summary>Minimum device / app row height.</summary>
    public const double RowMinHeight = 48.0;

    /// <summary>Row inner horizontal padding.</summary>
    public const double RowPadding = 10.0;

    /// <summary>Spacing between rows.</summary>
    public const double RowSpacing = 4.0;

    /// <summary>Spacing between sections (Devices / Apps).</summary>
    public const double SectionSpacing = 12.0;

    /// <summary>Device badge (glyph tile) size.</summary>
    public const double DeviceBadgeSize = 32.0;

    /// <summary>App icon size in rows.</summary>
    public const double AppIconSize = 24.0;

    /// <summary>M3 slider track thickness inside rows.</summary>
    public const double SliderTrackHeight = 12.0;

    /// <summary>Slider height inside rows (the M3 slider's own hit area).</summary>
    public const double SliderThumbSize = 32.0;

    /// <summary>Volume slider width inside rows (upstream 140).</summary>
    public const double RowSliderWidth = 132.0;

    /// <summary>Width reserved for the "100%" percentage label.</summary>
    public const double PercentageWidth = 40.0;

    /// <summary>Small icon buttons inside rows (mute, EQ, picker...).</summary>
    public const double RowButtonSize = 32.0;

    /// <summary>Glyph size inside small row buttons.</summary>
    public const double RowGlyphSize = 20.0;

    /// <summary>Pinned-but-not-running app header opacity (upstream 0.6).</summary>
    public const double InactiveOpacity = 0.6;

    /// <summary>Hidden device header opacity in Edit Mode (upstream 0.5).</summary>
    public const double HiddenDeviceOpacity = 0.5;

    /// <summary>Ignored app icon opacity in the Edit Mode grid (upstream 0.4).</summary>
    public const double IgnoredIconOpacity = 0.4;

    /// <summary>Slider opacity while muted or at 0 % (upstream 0.5).</summary>
    public const double MutedSliderOpacity = 0.5;

    /// <summary>EQ bands opacity while the EQ is off (upstream 0.3, not interactive).</summary>
    public const double EQDisabledOpacity = 0.3;

    // ------------------------------------------------------------------ EQ panel

    /// <summary>Vertical band slider height.</summary>
    public const double EQSliderHeight = 120.0;

    /// <summary>Vertical band slider hit width.</summary>
    public const double EQSliderWidth = 32.0;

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

    /// <summary>Volume fraction per mouse-wheel notch on volume sliders (upstream: a notch = 5 %).</summary>
    public const double VolumeWheelStep = 0.05;

    /// <summary>Wheel / arrow step multiplier while Shift is held.</summary>
    public const double LargeStepMultiplier = 2.0;

    /// <summary>Mouse-wheel delta of one notch.</summary>
    public const double WheelDeltaPerNotch = 120.0;

    /// <summary>Opacity of a control that needs the Full DSP Engine while the engine is driverless (Tier B).</summary>
    public const double UnavailableOpacity = 0.45;

    /// <summary>Tooltip of DSP-only controls in Tier B.</summary>
    public const string RequiresFullDspToolTip = "Requires the Full DSP Engine (Virtual Audio Sink)";

    // ------------------------------------------------------------------ motion

    /// <summary>Connected button group selection change.</summary>
    public static readonly TimeSpan IndicatorSlideDuration = TimeSpan.FromMilliseconds(200);

    /// <summary>Hover reveal fade.</summary>
    public static readonly TimeSpan HoverFadeDuration = TimeSpan.FromMilliseconds(120);

    /// <summary>"Copied" confirmation in the Device Inspector.</summary>
    public static readonly TimeSpan CopiedFeedbackDuration = TimeSpan.FromSeconds(1.5);

    /// <summary>Tray click arriving this soon after a light-dismiss closes instead of reopening.</summary>
    public static readonly TimeSpan ReopenDebounce = TimeSpan.FromMilliseconds(300);

    /// <summary>EQ toggles are ignored for this long after a toggle (upstream animation guard).</summary>
    public static readonly TimeSpan EQToggleDebounce = TimeSpan.FromMilliseconds(400);

    /// <summary>Mute pulse (scale 1.1) duration on every mute change.</summary>
    public static readonly TimeSpan MutePulseDuration = TimeSpan.FromMilliseconds(250);

    // ------------------------------------------------------------------ links / text

    public const string DonateUrl = "https://ko-fi.com/ronitsingh10";

    public const string EditModeHint = "Drag or type a number to set priority";

    public const string TierBCalloutText = "Enable Full DSP Engine (Install Virtual Audio Sink)";

    public const string TierBCalloutDetail = "Boost, EQ, AutoEQ, Loudness and multi-device output need the FineTune Virtual Audio Sink.";

    public const string FollowsDefaultLabel = "System Audio (Follows Windows default)";

    public const string SystemAudioTitle = "System Audio";

    public const string FollowsDefaultSubtitle = "Follows Windows default";

    public const string NotInMultiModeSubtitle = "Not available in multi mode";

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
