// SPDX-License-Identifier: GPL-3.0-or-later AND Apache-2.0
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// Portions ported from material-color-utilities (hct/hct_solver), Copyright 2022 Google LLC,
// licensed under the Apache License, Version 2.0 (https://github.com/material-foundation/material-color-utilities).
// Modifications: C# port; the constant matrices and critical planes are derived at start-up from the default
// viewing conditions instead of being hard-coded (same values to ~1e-9).

namespace FineTune.Material.ColorScience;

/// <summary>Solves HCT (hue, chroma, L*) → sRGB, finding the closest in-gamut colour when chroma is unreachable.</summary>
public static class HctSolver
{
    private static readonly double[][] ScaledDiscountFromLinrgb;
    private static readonly double[][] LinrgbFromScaledDiscount;
    private static readonly double[] YFromLinrgb = { 0.2126, 0.7152, 0.0722 };
    private static readonly double[] CriticalPlanes;

    static HctSolver()
    {
        ViewingConditions vc = ViewingConditions.Default;
        // scaledDiscount = diag(rgbD · FL / 100) · M_cam16rgb · M_srgb→xyz
        var m = new double[3][];
        for (int row = 0; row < 3; row++)
        {
            m[row] = new double[3];
            for (int col = 0; col < 3; col++)
            {
                double sum = 0;
                for (int k = 0; k < 3; k++) sum += Cam16.XyzToCam16Rgb[row][k] * ColorUtils.SrgbToXyz[k][col];
                m[row][col] = sum * vc.RgbD[row] * vc.Fl / 100.0;
            }
        }
        ScaledDiscountFromLinrgb = m;
        LinrgbFromScaledDiscount = Invert3(m);

        CriticalPlanes = new double[255];
        for (int i = 0; i < 255; i++)
        {
            // Linear-RGB value (0..100) whose delinearized 8-bit value is exactly i + 0.5.
            double normalized = (i + 0.5) / 255.0;
            CriticalPlanes[i] = (normalized <= 0.040449936
                ? normalized / 12.92
                : Math.Pow((normalized + 0.055) / 1.055, 2.4)) * 100.0;
        }
    }

    private static double[][] Invert3(double[][] a)
    {
        double det = a[0][0] * (a[1][1] * a[2][2] - a[1][2] * a[2][1])
                   - a[0][1] * (a[1][0] * a[2][2] - a[1][2] * a[2][0])
                   + a[0][2] * (a[1][0] * a[2][1] - a[1][1] * a[2][0]);
        double inv = 1.0 / det;
        return new[]
        {
            new[]
            {
                (a[1][1] * a[2][2] - a[1][2] * a[2][1]) * inv,
                (a[0][2] * a[2][1] - a[0][1] * a[2][2]) * inv,
                (a[0][1] * a[1][2] - a[0][2] * a[1][1]) * inv,
            },
            new[]
            {
                (a[1][2] * a[2][0] - a[1][0] * a[2][2]) * inv,
                (a[0][0] * a[2][2] - a[0][2] * a[2][0]) * inv,
                (a[0][2] * a[1][0] - a[0][0] * a[1][2]) * inv,
            },
            new[]
            {
                (a[1][0] * a[2][1] - a[1][1] * a[2][0]) * inv,
                (a[0][1] * a[2][0] - a[0][0] * a[2][1]) * inv,
                (a[0][0] * a[1][1] - a[0][1] * a[1][0]) * inv,
            },
        };
    }

    private static double SanitizeRadians(double angle) => (angle + Math.PI * 8) % (Math.PI * 2);

    private static double TrueDelinearized(double rgbComponent)
    {
        double normalized = rgbComponent / 100.0;
        double delinearized = normalized <= 0.0031308
            ? normalized * 12.92
            : 1.055 * Math.Pow(normalized, 1.0 / 2.4) - 0.055;
        return delinearized * 255.0;
    }

    private static double ChromaticAdaptation(double component)
    {
        double af = Math.Pow(Math.Abs(component), 0.42);
        return MathUtils.Signum(component) * 400.0 * af / (af + 27.13);
    }

    private static double HueOf(double[] linrgb)
    {
        double[] scaledDiscount = MathUtils.MatrixMultiply(linrgb, ScaledDiscountFromLinrgb);
        double rA = ChromaticAdaptation(scaledDiscount[0]);
        double gA = ChromaticAdaptation(scaledDiscount[1]);
        double bA = ChromaticAdaptation(scaledDiscount[2]);
        double a = (11.0 * rA + -12.0 * gA + bA) / 11.0;
        double b = (rA + gA - 2.0 * bA) / 9.0;
        return Math.Atan2(b, a);
    }

    private static bool AreInCyclicOrder(double a, double b, double c)
    {
        double deltaAB = SanitizeRadians(b - a);
        double deltaAC = SanitizeRadians(c - a);
        return deltaAB < deltaAC;
    }

    private static double Intercept(double source, double mid, double target) => (mid - source) / (target - source);

    private static double[] LerpPoint(double[] source, double t, double[] target) => new[]
    {
        source[0] + (target[0] - source[0]) * t,
        source[1] + (target[1] - source[1]) * t,
        source[2] + (target[2] - source[2]) * t,
    };

    private static double[] SetCoordinate(double[] source, double coordinate, double[] target, int axis)
    {
        double t = Intercept(source[axis], coordinate, target[axis]);
        return LerpPoint(source, t, target);
    }

    private static bool IsBounded(double x) => x >= 0.0 && x <= 100.0;

    private static double[] NthVertex(double y, int n)
    {
        double kR = YFromLinrgb[0];
        double kG = YFromLinrgb[1];
        double kB = YFromLinrgb[2];
        double coordA = n % 4 <= 1 ? 0.0 : 100.0;
        double coordB = n % 2 == 0 ? 0.0 : 100.0;
        if (n < 4)
        {
            double g = coordA, b = coordB;
            double r = (y - g * kG - b * kB) / kR;
            return IsBounded(r) ? new[] { r, g, b } : new[] { -1.0, -1.0, -1.0 };
        }
        if (n < 8)
        {
            double b = coordA, r = coordB;
            double g = (y - r * kR - b * kB) / kG;
            return IsBounded(g) ? new[] { r, g, b } : new[] { -1.0, -1.0, -1.0 };
        }
        {
            double r = coordA, g = coordB;
            double b = (y - r * kR - g * kG) / kB;
            return IsBounded(b) ? new[] { r, g, b } : new[] { -1.0, -1.0, -1.0 };
        }
    }

    private static double[][] BisectToSegment(double y, double targetHue)
    {
        double[] left = { -1.0, -1.0, -1.0 };
        double[] right = left;
        double leftHue = 0.0;
        double rightHue = 0.0;
        bool initialized = false;
        bool uncut = true;
        for (int n = 0; n < 12; n++)
        {
            double[] mid = NthVertex(y, n);
            if (mid[0] < 0) continue;
            double midHue = HueOf(mid);
            if (!initialized)
            {
                left = mid; right = mid; leftHue = midHue; rightHue = midHue;
                initialized = true;
                continue;
            }
            if (uncut || AreInCyclicOrder(leftHue, midHue, rightHue))
            {
                uncut = false;
                if (AreInCyclicOrder(leftHue, targetHue, midHue))
                {
                    right = mid; rightHue = midHue;
                }
                else
                {
                    left = mid; leftHue = midHue;
                }
            }
        }
        return new[] { left, right };
    }

    private static double[] Midpoint(double[] a, double[] b) => new[] { (a[0] + b[0]) / 2, (a[1] + b[1]) / 2, (a[2] + b[2]) / 2 };

    private static int CriticalPlaneBelow(double x) => (int)Math.Floor(x - 0.5);

    private static int CriticalPlaneAbove(double x) => (int)Math.Ceiling(x - 0.5);

    private static double[] BisectToLimit(double y, double targetHue)
    {
        double[][] segment = BisectToSegment(y, targetHue);
        double[] left = segment[0];
        double leftHue = HueOf(left);
        double[] right = segment[1];
        for (int axis = 0; axis < 3; axis++)
        {
            if (left[axis] == right[axis]) continue;
            int lPlane, rPlane;
            if (left[axis] < right[axis])
            {
                lPlane = CriticalPlaneBelow(TrueDelinearized(left[axis]));
                rPlane = CriticalPlaneAbove(TrueDelinearized(right[axis]));
            }
            else
            {
                lPlane = CriticalPlaneAbove(TrueDelinearized(left[axis]));
                rPlane = CriticalPlaneBelow(TrueDelinearized(right[axis]));
            }
            for (int i = 0; i < 8; i++)
            {
                if (Math.Abs(rPlane - lPlane) <= 1) break;
                int mPlane = (int)Math.Floor((lPlane + rPlane) / 2.0);
                double midPlaneCoordinate = CriticalPlanes[MathUtils.ClampInt(0, 254, mPlane)];
                double[] mid = SetCoordinate(left, midPlaneCoordinate, right, axis);
                double midHue = HueOf(mid);
                if (AreInCyclicOrder(leftHue, targetHue, midHue))
                {
                    right = mid; rPlane = mPlane;
                }
                else
                {
                    left = mid; leftHue = midHue; lPlane = mPlane;
                }
            }
        }
        return Midpoint(left, right);
    }

    private static double InverseChromaticAdaptation(double adapted)
    {
        double adaptedAbs = Math.Abs(adapted);
        double b = Math.Max(0, 27.13 * adaptedAbs / (400.0 - adaptedAbs));
        return MathUtils.Signum(adapted) * Math.Pow(b, 1.0 / 0.42);
    }

    private static uint FindResultByJ(double hueRadians, double chroma, double y)
    {
        double j = Math.Sqrt(y) * 11.0;
        ViewingConditions vc = ViewingConditions.Default;
        double tInnerCoeff = 1 / Math.Pow(1.64 - Math.Pow(0.29, vc.N), 0.73);
        double eHue = 0.25 * (Math.Cos(hueRadians + 2.0) + 3.8);
        double p1 = eHue * (50000.0 / 13.0) * vc.Nc * vc.Ncb;
        double hSin = Math.Sin(hueRadians);
        double hCos = Math.Cos(hueRadians);
        for (int iterationRound = 0; iterationRound < 5; iterationRound++)
        {
            double jNormalized = j / 100.0;
            double alpha = chroma == 0.0 || j == 0.0 ? 0.0 : chroma / Math.Sqrt(jNormalized);
            double t = Math.Pow(alpha * tInnerCoeff, 1.0 / 0.9);
            double ac = vc.Aw * Math.Pow(jNormalized, 1.0 / vc.C / vc.Z);
            double p2 = ac / vc.Nbb;
            double gamma = 23.0 * (p2 + 0.305) * t / (23.0 * p1 + 11 * t * hCos + 108.0 * t * hSin);
            double a = gamma * hCos;
            double b = gamma * hSin;
            double rA = (460.0 * p2 + 451.0 * a + 288.0 * b) / 1403.0;
            double gA = (460.0 * p2 - 891.0 * a - 261.0 * b) / 1403.0;
            double bA = (460.0 * p2 - 220.0 * a - 6300.0 * b) / 1403.0;
            double rCScaled = InverseChromaticAdaptation(rA);
            double gCScaled = InverseChromaticAdaptation(gA);
            double bCScaled = InverseChromaticAdaptation(bA);
            double[] linrgb = MathUtils.MatrixMultiply(new[] { rCScaled, gCScaled, bCScaled }, LinrgbFromScaledDiscount);
            if (linrgb[0] < 0 || linrgb[1] < 0 || linrgb[2] < 0) return 0;
            double fnj = YFromLinrgb[0] * linrgb[0] + YFromLinrgb[1] * linrgb[1] + YFromLinrgb[2] * linrgb[2];
            if (fnj <= 0) return 0;
            if (iterationRound == 4 || Math.Abs(fnj - y) < 0.002)
            {
                if (linrgb[0] > 100.01 || linrgb[1] > 100.01 || linrgb[2] > 100.01) return 0;
                return ColorUtils.ArgbFromLinrgb(linrgb);
            }
            // Newton step on J (2·J·dJ = dY·… approximation used upstream).
            j -= (fnj - y) * j / (2 * fnj);
        }
        return 0;
    }

    /// <summary>Closest sRGB colour to the requested hue (degrees), chroma and L*; reduces chroma when out of gamut.</summary>
    public static uint SolveToInt(double hueDegrees, double chroma, double lstar)
    {
        if (chroma < 0.0001 || lstar < 0.0001 || lstar > 99.9999) return ColorUtils.ArgbFromLstar(lstar);
        hueDegrees = MathUtils.SanitizeDegreesDouble(hueDegrees);
        double hueRadians = hueDegrees / 180 * Math.PI;
        double y = ColorUtils.YFromLstar(lstar);
        uint exactAnswer = FindResultByJ(hueRadians, chroma, y);
        if (exactAnswer != 0) return exactAnswer;
        double[] linrgb = BisectToLimit(y, hueRadians);
        return ColorUtils.ArgbFromLinrgb(linrgb);
    }

    public static Cam16 SolveToCam(double hueDegrees, double chroma, double lstar) => Cam16.FromInt(SolveToInt(hueDegrees, chroma, lstar));
}
