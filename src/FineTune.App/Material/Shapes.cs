// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using Microsoft.UI.Xaml;

namespace FineTune.Material;

/// <summary>Material 3 Expressive corner-radius scale.</summary>
public enum M3Shape
{
    None,
    ExtraSmall,
    Small,
    Medium,
    Large,
    LargeIncreased,
    ExtraLarge,
    ExtraLargeIncreased,
    ExtraExtraLarge,
    Full,
}

/// <summary>Shape tokens (dp = DIP). Resource twins live in <c>MaterialResources.xaml</c> (<c>M3Shape*</c>).</summary>
public static class M3Shapes
{
    public const double NoneValue = 0;
    public const double ExtraSmallValue = 4;
    public const double SmallValue = 8;
    public const double MediumValue = 12;
    public const double LargeValue = 16;
    public const double LargeIncreasedValue = 20;
    public const double ExtraLargeValue = 28;
    public const double ExtraLargeIncreasedValue = 32;
    public const double ExtraExtraLargeValue = 48;

    /// <summary>Pill: WinUI scales radii larger than half the side down proportionally.</summary>
    public const double FullValue = 9999;

    /// <summary>Popup window corners.</summary>
    public const double PopupValue = ExtraLargeValue;

    /// <summary>Rows and cards.</summary>
    public const double RowValue = LargeIncreasedValue;

    public static CornerRadius None => new(NoneValue);
    public static CornerRadius ExtraSmall => new(ExtraSmallValue);
    public static CornerRadius Small => new(SmallValue);
    public static CornerRadius Medium => new(MediumValue);
    public static CornerRadius Large => new(LargeValue);
    public static CornerRadius LargeIncreased => new(LargeIncreasedValue);
    public static CornerRadius ExtraLarge => new(ExtraLargeValue);
    public static CornerRadius ExtraLargeIncreased => new(ExtraLargeIncreasedValue);
    public static CornerRadius ExtraExtraLarge => new(ExtraExtraLargeValue);
    public static CornerRadius Full => new(FullValue);

    public static double Value(M3Shape shape) => shape switch
    {
        M3Shape.ExtraSmall => ExtraSmallValue,
        M3Shape.Small => SmallValue,
        M3Shape.Medium => MediumValue,
        M3Shape.Large => LargeValue,
        M3Shape.LargeIncreased => LargeIncreasedValue,
        M3Shape.ExtraLarge => ExtraLargeValue,
        M3Shape.ExtraLargeIncreased => ExtraLargeIncreasedValue,
        M3Shape.ExtraExtraLarge => ExtraExtraLargeValue,
        M3Shape.Full => FullValue,
        _ => NoneValue,
    };

    public static CornerRadius Corner(M3Shape shape) => new(Value(shape));

    /// <summary>Exact pill radius for a known height (useful when animating from pill to another shape).</summary>
    public static CornerRadius Pill(double height) => new(Math.Max(0, height / 2));

    /// <summary>Only the top corners rounded (sheets, popup headers).</summary>
    public static CornerRadius Top(double radius) => new(radius, radius, 0, 0);

    /// <summary>Only the bottom corners rounded.</summary>
    public static CornerRadius Bottom(double radius) => new(0, 0, radius, radius);

    /// <summary>Leading (left) corners <paramref name="outer"/>, trailing corners <paramref name="inner"/> — connected groups, slider tracks.</summary>
    public static CornerRadius Leading(double outer, double inner) => new(outer, inner, inner, outer);

    /// <summary>Trailing (right) corners <paramref name="outer"/>, leading corners <paramref name="inner"/>.</summary>
    public static CornerRadius Trailing(double outer, double inner) => new(inner, outer, outer, inner);

    /// <summary>Top corners <paramref name="outer"/>, bottom <paramref name="inner"/> (vertical groups / tracks).</summary>
    public static CornerRadius TopBottom(double top, double bottom) => new(top, top, bottom, bottom);

    /// <summary>Clamps every corner to half the shorter side (what a pill looks like at this size).</summary>
    public static CornerRadius Clamp(CornerRadius radius, double width, double height)
    {
        double max = Math.Max(0, Math.Min(width, height) / 2);
        return new CornerRadius(
            Math.Min(radius.TopLeft, max), Math.Min(radius.TopRight, max),
            Math.Min(radius.BottomRight, max), Math.Min(radius.BottomLeft, max));
    }
}

/// <summary>State-layer opacities (M3 interaction states).</summary>
public static class M3StateLayer
{
    public const double Hover = 0.08;
    public const double Focus = 0.10;
    public const double Pressed = 0.10;
    public const double Dragged = 0.16;
    public const double DisabledContent = 0.38;
    public const double DisabledContainer = 0.12;
}

/// <summary>Elevation levels → shadow depth (Z translation for <see cref="Microsoft.UI.Xaml.Media.ThemeShadow"/>).</summary>
public static class M3Elevation
{
    public const float Level0 = 0f;
    public const float Level1 = 2f;
    public const float Level2 = 6f;
    public const float Level3 = 12f;
    public const float Level4 = 16f;
    public const float Level5 = 24f;
}
