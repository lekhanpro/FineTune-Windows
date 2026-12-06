// SPDX-License-Identifier: GPL-3.0-or-later AND Apache-2.0
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// Portions ported from material-color-utilities (utils/color_utils, utils/math_utils),
// Copyright 2021 Google LLC, licensed under the Apache License, Version 2.0
// (https://github.com/material-foundation/material-color-utilities). Modifications: C# port.

using System.Globalization;

namespace FineTune.Material.ColorScience;

/// <summary>Colour-space conversions (sRGB, linear RGB, XYZ, L*a*b*). Colours are 0xAARRGGBB.</summary>
public static class ColorUtils
{
    internal static readonly double[][] SrgbToXyz =
    {
        new[] { 0.41233895, 0.35762064, 0.18051042 },
        new[] { 0.2126, 0.7152, 0.0722 },
        new[] { 0.01932141, 0.11916382, 0.95034478 },
    };

    internal static readonly double[][] XyzToSrgb =
    {
        new[] { 3.2413774792388685, -1.5376652402851851, -0.49885366846268053 },
        new[] { -0.9691452513005321, 1.8758853451067872, 0.04156585616912061 },
        new[] { 0.05562093689691305, -0.20395524564742123, 1.0571799111220335 },
    };

    /// <summary>D65 standard illuminant white point (Y = 100).</summary>
    public static readonly double[] WhitePointD65 = { 95.047, 100.0, 108.883 };

    public static uint ArgbFromRgb(int red, int green, int blue)
        => 0xFF000000u | ((uint)(red & 255) << 16) | ((uint)(green & 255) << 8) | (uint)(blue & 255);

    public static uint ArgbFromLinrgb(double[] linrgb)
        => ArgbFromRgb(Delinearized(linrgb[0]), Delinearized(linrgb[1]), Delinearized(linrgb[2]));

    public static int AlphaFromArgb(uint argb) => (int)((argb >> 24) & 255);

    public static int RedFromArgb(uint argb) => (int)((argb >> 16) & 255);

    public static int GreenFromArgb(uint argb) => (int)((argb >> 8) & 255);

    public static int BlueFromArgb(uint argb) => (int)(argb & 255);

    public static bool IsOpaque(uint argb) => AlphaFromArgb(argb) >= 255;

    public static uint ArgbFromXyz(double x, double y, double z)
    {
        double[][] m = XyzToSrgb;
        double linearR = m[0][0] * x + m[0][1] * y + m[0][2] * z;
        double linearG = m[1][0] * x + m[1][1] * y + m[1][2] * z;
        double linearB = m[2][0] * x + m[2][1] * y + m[2][2] * z;
        return ArgbFromRgb(Delinearized(linearR), Delinearized(linearG), Delinearized(linearB));
    }

    public static double[] XyzFromArgb(uint argb)
    {
        double r = Linearized(RedFromArgb(argb));
        double g = Linearized(GreenFromArgb(argb));
        double b = Linearized(BlueFromArgb(argb));
        return MathUtils.MatrixMultiply(new[] { r, g, b }, SrgbToXyz);
    }

    public static uint ArgbFromLab(double l, double a, double b)
    {
        double[] wp = WhitePointD65;
        double fy = (l + 16.0) / 116.0;
        double fx = a / 500.0 + fy;
        double fz = fy - b / 200.0;
        return ArgbFromXyz(LabInvf(fx) * wp[0], LabInvf(fy) * wp[1], LabInvf(fz) * wp[2]);
    }

    public static double[] LabFromArgb(uint argb)
    {
        double[] xyz = XyzFromArgb(argb);
        double[] wp = WhitePointD65;
        double fx = LabF(xyz[0] / wp[0]);
        double fy = LabF(xyz[1] / wp[1]);
        double fz = LabF(xyz[2] / wp[2]);
        return new[] { 116.0 * fy - 16, 500.0 * (fx - fy), 200.0 * (fy - fz) };
    }

    /// <summary>Grey ARGB with the given L* (0–100).</summary>
    public static uint ArgbFromLstar(double lstar)
    {
        double y = YFromLstar(lstar);
        int component = Delinearized(y);
        return ArgbFromRgb(component, component, component);
    }

    /// <summary>L* (perceptual lightness, 0–100) of an ARGB colour.</summary>
    public static double LstarFromArgb(uint argb)
    {
        double y = XyzFromArgb(argb)[1];
        return 116.0 * LabF(y / 100.0) - 16.0;
    }

    /// <summary>Relative luminance Y (0–100) from L*.</summary>
    public static double YFromLstar(double lstar) => 100.0 * LabInvf((lstar + 16.0) / 116.0);

    /// <summary>L* from relative luminance Y (0–100).</summary>
    public static double LstarFromY(double y) => LabF(y / 100.0) * 116.0 - 16.0;

    /// <summary>sRGB component 0–255 → linear RGB 0–100.</summary>
    public static double Linearized(int rgbComponent)
    {
        double normalized = rgbComponent / 255.0;
        return normalized <= 0.040449936
            ? normalized / 12.92 * 100.0
            : Math.Pow((normalized + 0.055) / 1.055, 2.4) * 100.0;
    }

    /// <summary>Linear RGB 0–100 → sRGB component 0–255 (rounded, clamped).</summary>
    public static int Delinearized(double rgbComponent)
    {
        double normalized = rgbComponent / 100.0;
        double delinearized = normalized <= 0.0031308
            ? normalized * 12.92
            : 1.055 * Math.Pow(normalized, 1.0 / 2.4) - 0.055;
        return MathUtils.ClampInt(0, 255, (int)Math.Round(delinearized * 255.0, MidpointRounding.AwayFromZero));
    }

    internal static double LabF(double t)
    {
        const double e = 216.0 / 24389.0;
        const double kappa = 24389.0 / 27.0;
        return t > e ? Math.Cbrt(t) : (kappa * t + 16) / 116;
    }

    internal static double LabInvf(double ft)
    {
        const double e = 216.0 / 24389.0;
        const double kappa = 24389.0 / 27.0;
        double ft3 = ft * ft * ft;
        return ft3 > e ? ft3 : (116 * ft - 16) / kappa;
    }

    /// <summary>"#RRGGBB" (alpha omitted when opaque) or "#AARRGGBB".</summary>
    public static string ToHex(uint argb)
        => IsOpaque(argb)
            ? "#" + (argb & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture)
            : "#" + argb.ToString("X8", CultureInfo.InvariantCulture);

    /// <summary>Parses "#RGB", "#RRGGBB", "#AARRGGBB" (leading '#' optional). RGB forms get alpha 0xFF.</summary>
    public static bool TryParseHex(string? text, out uint argb)
    {
        argb = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string v = text.Trim();
        if (v.StartsWith('#')) v = v[1..];
        if (v.Length == 3) v = string.Concat(v.Select(c => new string(c, 2)));
        if ((v.Length != 6 && v.Length != 8) || !uint.TryParse(v, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint parsed)) return false;
        argb = v.Length == 6 ? 0xFF000000u | parsed : parsed;
        return true;
    }

    /// <summary>Forces alpha to 0xFF (accepts 0xRRGGBB or 0xAARRGGBB).</summary>
    public static uint Opaque(uint rgbOrArgb) => 0xFF000000u | (rgbOrArgb & 0xFFFFFF);
}

/// <summary>Numeric helpers.</summary>
public static class MathUtils
{
    public static int Signum(double num) => num < 0 ? -1 : num == 0 ? 0 : 1;

    public static double Lerp(double start, double stop, double amount) => (1.0 - amount) * start + amount * stop;

    public static int ClampInt(int min, int max, int input) => input < min ? min : input > max ? max : input;

    public static double ClampDouble(double min, double max, double input) => input < min ? min : input > max ? max : input;

    public static int SanitizeDegreesInt(int degrees)
    {
        degrees %= 360;
        if (degrees < 0) degrees += 360;
        return degrees;
    }

    public static double SanitizeDegreesDouble(double degrees)
    {
        degrees %= 360.0;
        if (degrees < 0) degrees += 360.0;
        return degrees;
    }

    /// <summary>+1 when the shortest rotation from <paramref name="from"/> to <paramref name="to"/> is increasing, else −1.</summary>
    public static double RotationDirection(double from, double to)
    {
        double increasingDifference = SanitizeDegreesDouble(to - from);
        return increasingDifference <= 180.0 ? 1.0 : -1.0;
    }

    /// <summary>Shortest angular distance (0–180).</summary>
    public static double DifferenceDegrees(double a, double b) => 180.0 - Math.Abs(Math.Abs(a - b) - 180.0);

    public static double[] MatrixMultiply(double[] row, double[][] matrix)
    {
        double a = row[0] * matrix[0][0] + row[1] * matrix[0][1] + row[2] * matrix[0][2];
        double b = row[0] * matrix[1][0] + row[1] * matrix[1][1] + row[2] * matrix[1][2];
        double c = row[0] * matrix[2][0] + row[1] * matrix[2][1] + row[2] * matrix[2][2];
        return new[] { a, b, c };
    }
}
