// SPDX-License-Identifier: GPL-3.0-or-later AND Apache-2.0
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// Portions ported from material-color-utilities (hct/hct, contrast/contrast, blend/blend),
// Copyright 2021-2022 Google LLC, licensed under the Apache License, Version 2.0
// (https://github.com/material-foundation/material-color-utilities). Modifications: C# port.

namespace FineTune.Material.ColorScience;

/// <summary>
/// HCT colour: CAM16 hue and chroma + CIE L* tone. Tone differences map directly to contrast ratios, which is
/// what makes accessible tonal palettes possible.
/// </summary>
public sealed class Hct
{
    private readonly uint _argb;

    private Hct(uint argb)
    {
        _argb = argb;
        Cam16 cam = Cam16.FromInt(argb);
        Hue = cam.Hue;
        Chroma = cam.Chroma;
        Tone = ColorUtils.LstarFromArgb(argb);
    }

    /// <summary>0 ≤ hue &lt; 360.</summary>
    public double Hue { get; }

    /// <summary>0 ≤ chroma (maximum depends on hue and tone).</summary>
    public double Chroma { get; }

    /// <summary>0 ≤ tone (L*) ≤ 100.</summary>
    public double Tone { get; }

    /// <summary>Closest in-gamut colour for the requested hue / chroma / tone.</summary>
    public static Hct From(double hue, double chroma, double tone) => new(HctSolver.SolveToInt(hue, chroma, tone));

    public static Hct FromInt(uint argb) => new(argb);

    public uint ToInt() => _argb;

    public Hct WithHue(double hue) => From(hue, Chroma, Tone);

    public Hct WithChroma(double chroma) => From(Hue, chroma, Tone);

    public Hct WithTone(double tone) => From(Hue, Chroma, tone);

    /// <summary>The same colour as seen in other viewing conditions (e.g. a different background L*).</summary>
    public Hct InViewingConditions(ViewingConditions vc)
    {
        Cam16 cam = Cam16.FromInt(_argb);
        double[] viewedInVc = cam.XyzInViewingConditions(vc);
        Cam16 recastInVc = Cam16.FromXyzInViewingConditions(viewedInVc[0], viewedInVc[1], viewedInVc[2], ViewingConditions.Default);
        return From(recastInVc.Hue, recastInVc.Chroma, ColorUtils.LstarFromY(viewedInVc[1]));
    }

    /// <summary>Hues that read as yellow (where tone 99 needs special handling).</summary>
    public static bool IsYellow(double hue) => hue >= 105.0 && hue < 125.0;

    public override string ToString() => FormattableString.Invariant($"HCT({Hue:0.###}, {Chroma:0.###}, {Tone:0.###}) {ColorUtils.ToHex(_argb)}");
}

/// <summary>WCAG contrast helpers operating on tones (L*).</summary>
public static class Contrast
{
    public const double RatioMin = 1.0;
    public const double RatioMax = 21.0;
    public const double Ratio30 = 3.0;
    public const double Ratio45 = 4.5;
    public const double Ratio70 = 7.0;

    private const double ContrastRatioEpsilon = 0.04;
    private const double LuminanceGamutMapTolerance = 0.4;

    /// <summary>Contrast ratio of two relative luminances (0–100).</summary>
    public static double RatioOfYs(double y1, double y2)
    {
        double lighter = Math.Max(y1, y2);
        double darker = lighter == y2 ? y1 : y2;
        return (lighter + 5.0) / (darker + 5.0);
    }

    public static double RatioOfTones(double t1, double t2)
        => RatioOfYs(ColorUtils.YFromLstar(MathUtils.ClampDouble(0, 100, t1)), ColorUtils.YFromLstar(MathUtils.ClampDouble(0, 100, t2)));

    /// <summary>WCAG contrast ratio between two ARGB colours.</summary>
    public static double RatioOfArgb(uint a, uint b) => RatioOfTones(ColorUtils.LstarFromArgb(a), ColorUtils.LstarFromArgb(b));

    /// <summary>Tone ≥ <paramref name="tone"/> with at least <paramref name="ratio"/> contrast, or −1.</summary>
    public static double Lighter(double tone, double ratio)
    {
        if (tone < 0.0 || tone > 100.0) return -1.0;
        double darkY = ColorUtils.YFromLstar(tone);
        double lightY = ratio * (darkY + 5.0) - 5.0;
        if (lightY < 0.0 || lightY > 100.0) return -1.0;
        double realContrast = RatioOfYs(lightY, darkY);
        double delta = Math.Abs(realContrast - ratio);
        if (realContrast < ratio && delta > ContrastRatioEpsilon) return -1.0;
        double returnValue = ColorUtils.LstarFromY(lightY) + LuminanceGamutMapTolerance;
        if (returnValue < 0 || returnValue > 100) return -1.0;
        return returnValue;
    }

    public static double LighterUnsafe(double tone, double ratio)
    {
        double lighterSafe = Lighter(tone, ratio);
        return lighterSafe < 0.0 ? 100.0 : lighterSafe;
    }

    /// <summary>Tone ≤ <paramref name="tone"/> with at least <paramref name="ratio"/> contrast, or −1.</summary>
    public static double Darker(double tone, double ratio)
    {
        if (tone < 0.0 || tone > 100.0) return -1.0;
        double lightY = ColorUtils.YFromLstar(tone);
        double darkY = (lightY + 5.0) / ratio - 5.0;
        if (darkY < 0.0 || darkY > 100.0) return -1.0;
        double realContrast = RatioOfYs(lightY, darkY);
        double delta = Math.Abs(realContrast - ratio);
        if (realContrast < ratio && delta > ContrastRatioEpsilon) return -1.0;
        double returnValue = ColorUtils.LstarFromY(darkY) - LuminanceGamutMapTolerance;
        if (returnValue < 0 || returnValue > 100) return -1.0;
        return returnValue;
    }

    public static double DarkerUnsafe(double tone, double ratio)
    {
        double darkerSafe = Darker(tone, ratio);
        return Math.Max(0.0, darkerSafe);
    }
}

/// <summary>Colour blending.</summary>
public static class Blend
{
    /// <summary>
    /// Shifts <paramref name="designColor"/>'s hue towards <paramref name="sourceColor"/> (by half the distance, at most 15°),
    /// keeping its chroma and tone — semantic colours then feel native to the theme.
    /// </summary>
    public static uint Harmonize(uint designColor, uint sourceColor)
    {
        Hct fromHct = Hct.FromInt(designColor);
        Hct toHct = Hct.FromInt(sourceColor);
        double differenceDegrees = MathUtils.DifferenceDegrees(fromHct.Hue, toHct.Hue);
        double rotationDegrees = Math.Min(differenceDegrees * 0.5, 15.0);
        double outputHue = MathUtils.SanitizeDegreesDouble(fromHct.Hue + rotationDegrees * MathUtils.RotationDirection(fromHct.Hue, toHct.Hue));
        return Hct.From(outputHue, fromHct.Chroma, fromHct.Tone).ToInt();
    }

    /// <summary>Blends hue from <paramref name="from"/> towards <paramref name="to"/> in HCT (chroma/tone of <paramref name="from"/>).</summary>
    public static uint HctHue(uint from, uint to, double amount)
    {
        uint ucs = Cam16Ucs(from, to, amount);
        Cam16 ucsCam = Cam16.FromInt(ucs);
        Cam16 fromCam = Cam16.FromInt(from);
        return Hct.From(ucsCam.Hue, fromCam.Chroma, ColorUtils.LstarFromArgb(from)).ToInt();
    }

    /// <summary>Linear blend in CAM16-UCS.</summary>
    public static uint Cam16Ucs(uint from, uint to, double amount)
    {
        Cam16 fromCam = Cam16.FromInt(from);
        Cam16 toCam = Cam16.FromInt(to);
        double jstar = fromCam.Jstar + (toCam.Jstar - fromCam.Jstar) * amount;
        double astar = fromCam.Astar + (toCam.Astar - fromCam.Astar) * amount;
        double bstar = fromCam.Bstar + (toCam.Bstar - fromCam.Bstar) * amount;
        return Cam16.FromUcs(jstar, astar, bstar).ToInt();
    }
}
