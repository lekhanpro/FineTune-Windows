// SPDX-License-Identifier: GPL-3.0-or-later AND Apache-2.0
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// Portions ported from material-color-utilities (dynamiccolor/dynamic_color, contrast_curve, tone_delta_pair),
// Copyright 2022-2023 Google LLC, licensed under the Apache License, Version 2.0
// (https://github.com/material-foundation/material-color-utilities). Modifications: C# port (2021 spec rules).

namespace FineTune.Material.ColorScience;

/// <summary>Minimum contrast ratio per contrast level (−1 low, 0 normal, 0.5 medium, 1 high).</summary>
public sealed class ContrastCurve
{
    public ContrastCurve(double low, double normal, double medium, double high)
    {
        Low = low; Normal = normal; Medium = medium; High = high;
    }

    public double Low { get; }
    public double Normal { get; }
    public double Medium { get; }
    public double High { get; }

    public double Get(double contrastLevel)
    {
        if (contrastLevel <= -1.0) return Low;
        if (contrastLevel < 0.0) return MathUtils.Lerp(Low, Normal, contrastLevel + 1);
        if (contrastLevel < 0.5) return MathUtils.Lerp(Normal, Medium, contrastLevel / 0.5);
        if (contrastLevel < 1.0) return MathUtils.Lerp(Medium, High, (contrastLevel - 0.5) / 0.5);
        return High;
    }
}

/// <summary>Which role of a <see cref="ToneDeltaPair"/> stays nearer to / lighter / darker than the other.</summary>
public enum TonePolarity
{
    Darker,
    Lighter,
    Nearer,
    Farther,
}

/// <summary>Constraint that two roles keep at least <see cref="Delta"/> tone apart (e.g. primary vs primaryContainer).</summary>
public sealed class ToneDeltaPair
{
    public ToneDeltaPair(DynamicColor roleA, DynamicColor roleB, double delta, TonePolarity polarity, bool stayTogether)
    {
        RoleA = roleA; RoleB = roleB; Delta = delta; Polarity = polarity; StayTogether = stayTogether;
    }

    public DynamicColor RoleA { get; }
    public DynamicColor RoleB { get; }
    public double Delta { get; }
    public TonePolarity Polarity { get; }
    public bool StayTogether { get; }
}

/// <summary>
/// A colour role whose tone depends on the scheme (light/dark, contrast level) and on the contrast it must keep
/// against its background(s).
/// </summary>
public sealed class DynamicColor
{
    public DynamicColor(
        string name,
        Func<DynamicScheme, TonalPalette> palette,
        Func<DynamicScheme, double> tone,
        bool isBackground,
        Func<DynamicScheme, DynamicColor?>? background = null,
        Func<DynamicScheme, DynamicColor?>? secondBackground = null,
        ContrastCurve? contrastCurve = null,
        Func<DynamicScheme, ToneDeltaPair?>? toneDeltaPair = null)
    {
        Name = name;
        Palette = palette;
        Tone = tone;
        IsBackground = isBackground;
        Background = background;
        SecondBackground = secondBackground;
        ContrastCurve = contrastCurve;
        ToneDeltaPair = toneDeltaPair;
    }

    public string Name { get; }
    public Func<DynamicScheme, TonalPalette> Palette { get; }
    public Func<DynamicScheme, double> Tone { get; }
    public bool IsBackground { get; }
    public Func<DynamicScheme, DynamicColor?>? Background { get; }
    public Func<DynamicScheme, DynamicColor?>? SecondBackground { get; }
    public ContrastCurve? ContrastCurve { get; }
    public Func<DynamicScheme, ToneDeltaPair?>? ToneDeltaPair { get; }

    /// <summary>Palette-only colour (no contrast constraints).</summary>
    public static DynamicColor FromPalette(string name, Func<DynamicScheme, TonalPalette> palette, Func<DynamicScheme, double> tone)
        => new(name, palette, tone, isBackground: false);

    public uint GetArgb(DynamicScheme scheme) => Palette(scheme).Tone(GetTone(scheme));

    public Hct GetHct(DynamicScheme scheme) => Hct.FromInt(GetArgb(scheme));

    public double GetTone(DynamicScheme scheme)
    {
        bool decreasingContrast = scheme.ContrastLevel < 0;
        ToneDeltaPair? pair = ToneDeltaPair?.Invoke(scheme);

        if (pair is not null)
        {
            DynamicColor roleA = pair.RoleA;
            DynamicColor roleB = pair.RoleB;
            double delta = pair.Delta;
            TonePolarity polarity = pair.Polarity;
            bool stayTogether = pair.StayTogether;

            DynamicColor bg = Background!(scheme)!;
            double bgTone = bg.GetTone(scheme);

            bool aIsNearer = polarity == TonePolarity.Nearer
                || (polarity == TonePolarity.Lighter && !scheme.IsDark)
                || (polarity == TonePolarity.Darker && scheme.IsDark);
            DynamicColor nearer = aIsNearer ? roleA : roleB;
            DynamicColor farther = aIsNearer ? roleB : roleA;
            bool amNearer = Name == nearer.Name;
            double expansionDir = scheme.IsDark ? 1 : -1;

            double nContrast = nearer.ContrastCurve!.Get(scheme.ContrastLevel);
            double fContrast = farther.ContrastCurve!.Get(scheme.ContrastLevel);

            double nInitialTone = nearer.Tone(scheme);
            double nTone = Contrast.RatioOfTones(bgTone, nInitialTone) >= nContrast ? nInitialTone : ForegroundTone(bgTone, nContrast);
            double fInitialTone = farther.Tone(scheme);
            double fTone = Contrast.RatioOfTones(bgTone, fInitialTone) >= fContrast ? fInitialTone : ForegroundTone(bgTone, fContrast);

            if (decreasingContrast)
            {
                nTone = ForegroundTone(bgTone, nContrast);
                fTone = ForegroundTone(bgTone, fContrast);
            }

            if ((fTone - nTone) * expansionDir < delta)
            {
                fTone = MathUtils.ClampDouble(0, 100, nTone + delta * expansionDir);
                if ((fTone - nTone) * expansionDir < delta)
                {
                    nTone = MathUtils.ClampDouble(0, 100, fTone - delta * expansionDir);
                }
            }

            // Avoid the 50–59 band, which has poor contrast against both black and white.
            if (nTone >= 50 && nTone < 60)
            {
                if (expansionDir > 0)
                {
                    nTone = 60;
                    fTone = Math.Max(fTone, nTone + delta * expansionDir);
                }
                else
                {
                    nTone = 49;
                    fTone = Math.Min(fTone, nTone + delta * expansionDir);
                }
            }
            else if (fTone >= 50 && fTone < 60)
            {
                if (stayTogether)
                {
                    if (expansionDir > 0)
                    {
                        nTone = 60;
                        fTone = Math.Max(fTone, nTone + delta * expansionDir);
                    }
                    else
                    {
                        nTone = 49;
                        fTone = Math.Min(fTone, nTone + delta * expansionDir);
                    }
                }
                else
                {
                    fTone = expansionDir > 0 ? 60 : 49;
                }
            }

            return amNearer ? nTone : fTone;
        }

        double answer = Tone(scheme);
        DynamicColor? background = Background?.Invoke(scheme);
        if (background is null || ContrastCurve is null) return answer;

        double bgToneSingle = background.GetTone(scheme);
        double desiredRatio = ContrastCurve.Get(scheme.ContrastLevel);
        if (Contrast.RatioOfTones(bgToneSingle, answer) < desiredRatio)
        {
            answer = ForegroundTone(bgToneSingle, desiredRatio);
        }
        if (decreasingContrast)
        {
            answer = ForegroundTone(bgToneSingle, desiredRatio);
        }
        if (IsBackground && answer >= 50 && answer < 60)
        {
            answer = Contrast.RatioOfTones(49, bgToneSingle) >= desiredRatio ? 49 : 60;
        }

        DynamicColor? second = SecondBackground?.Invoke(scheme);
        if (second is not null)
        {
            double bgTone1 = background.GetTone(scheme);
            double bgTone2 = second.GetTone(scheme);
            double upper = Math.Max(bgTone1, bgTone2);
            double lower = Math.Min(bgTone1, bgTone2);
            if (Contrast.RatioOfTones(upper, answer) >= desiredRatio && Contrast.RatioOfTones(lower, answer) >= desiredRatio)
            {
                return answer;
            }
            double lightOption = Contrast.Lighter(upper, desiredRatio);
            double darkOption = Contrast.Darker(lower, desiredRatio);
            var availables = new List<double>(2);
            if (lightOption != -1) availables.Add(lightOption);
            if (darkOption != -1) availables.Add(darkOption);
            bool prefersLight = TonePrefersLightForeground(bgTone1) || TonePrefersLightForeground(bgTone2);
            if (prefersLight) return lightOption < 0 ? 100 : lightOption;
            if (availables.Count == 1) return availables[0];
            return darkOption < 0 ? 0 : darkOption;
        }
        return answer;
    }

    /// <summary>Tone with at least <paramref name="ratio"/> contrast against <paramref name="bgTone"/>, preferring the natural side.</summary>
    public static double ForegroundTone(double bgTone, double ratio)
    {
        double lighterTone = Contrast.LighterUnsafe(bgTone, ratio);
        double darkerTone = Contrast.DarkerUnsafe(bgTone, ratio);
        double lighterRatio = Contrast.RatioOfTones(lighterTone, bgTone);
        double darkerRatio = Contrast.RatioOfTones(darkerTone, bgTone);
        bool preferLighter = TonePrefersLightForeground(bgTone);
        if (preferLighter)
        {
            bool negligibleDifference = Math.Abs(lighterRatio - darkerRatio) < 0.1 && lighterRatio < ratio && darkerRatio < ratio;
            return lighterRatio >= ratio || lighterRatio >= darkerRatio || negligibleDifference ? lighterTone : darkerTone;
        }
        return darkerRatio >= ratio || darkerRatio >= lighterRatio ? darkerTone : lighterTone;
    }

    /// <summary>Tones below 60 read better with light foregrounds (the 50–59 band is treated as dark).</summary>
    public static bool TonePrefersLightForeground(double tone) => Math.Round(tone, MidpointRounding.AwayFromZero) < 60.0;

    public static bool ToneAllowsLightForeground(double tone) => Math.Round(tone, MidpointRounding.AwayFromZero) <= 49.0;

    public static double EnableLightForeground(double tone)
        => TonePrefersLightForeground(tone) && !ToneAllowsLightForeground(tone) ? 49.0 : tone;

    public override string ToString() => Name;
}
