// SPDX-License-Identifier: GPL-3.0-or-later AND Apache-2.0
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// Portions ported from material-color-utilities (palettes/tonal_palette), Copyright 2021 Google LLC,
// licensed under the Apache License, Version 2.0 (https://github.com/material-foundation/material-color-utilities).
// Modifications: C# port.

using System.Collections.Concurrent;

namespace FineTune.Material.ColorScience;

/// <summary>All tones (0–100) of one hue/chroma pair. Thread-safe; tones are cached.</summary>
public sealed class TonalPalette
{
    private readonly ConcurrentDictionary<int, uint> _cache = new();

    private TonalPalette(double hue, double chroma, Hct keyColor)
    {
        Hue = hue;
        Chroma = chroma;
        KeyColor = keyColor;
    }

    public double Hue { get; }

    public double Chroma { get; }

    /// <summary>The palette's key colour: requested hue/chroma at the tone closest to 50 that reaches that chroma.</summary>
    public Hct KeyColor { get; }

    public static TonalPalette FromInt(uint argb) => FromHct(Hct.FromInt(argb));

    public static TonalPalette FromHct(Hct hct) => new(hct.Hue, hct.Chroma, hct);

    public static TonalPalette FromHueAndChroma(double hue, double chroma)
        => new(hue, chroma, new KeyColorFinder(hue, chroma).Create());

    /// <summary>ARGB of <paramref name="tone"/> (0–100).</summary>
    public uint Tone(int tone) => _cache.GetOrAdd(tone, t =>
    {
        if (t == 99 && Hct.IsYellow(Hue))
        {
            return AverageArgb(Hct.From(Hue, Chroma, 98).ToInt(), Hct.From(Hue, Chroma, 100).ToInt());
        }
        return Hct.From(Hue, Chroma, t).ToInt();
    });

    /// <summary>ARGB of a fractional tone (not cached).</summary>
    public uint Tone(double tone)
    {
        double rounded = Math.Round(tone);
        return Math.Abs(rounded - tone) < 1e-9 ? Tone((int)rounded) : Hct.From(Hue, Chroma, tone).ToInt();
    }

    public Hct GetHct(double tone) => Hct.From(Hue, Chroma, tone);

    private static uint AverageArgb(uint a, uint b)
    {
        int r = (ColorUtils.RedFromArgb(a) + ColorUtils.RedFromArgb(b)) / 2;
        int g = (ColorUtils.GreenFromArgb(a) + ColorUtils.GreenFromArgb(b)) / 2;
        int bl = (ColorUtils.BlueFromArgb(a) + ColorUtils.BlueFromArgb(b)) / 2;
        return ColorUtils.ArgbFromRgb(r, g, bl);
    }

    /// <summary>Binary search for the key colour (max chroma closest to tone 50).</summary>
    private sealed class KeyColorFinder
    {
        private const double MaxChromaValue = 200.0;
        private readonly double _hue;
        private readonly double _requestedChroma;
        private readonly Dictionary<int, double> _chromaCache = new();

        public KeyColorFinder(double hue, double requestedChroma)
        {
            _hue = hue;
            _requestedChroma = requestedChroma;
        }

        public Hct Create()
        {
            const int pivotTone = 50;
            const int toneStepSize = 1;
            const double epsilon = 0.01;
            int lowerTone = 0;
            int upperTone = 100;
            while (lowerTone < upperTone)
            {
                int midTone = (lowerTone + upperTone) / 2;
                bool isAscending = MaxChroma(midTone) < MaxChroma(midTone + toneStepSize);
                bool sufficientChroma = MaxChroma(midTone) >= _requestedChroma - epsilon;
                if (sufficientChroma)
                {
                    if (Math.Abs(lowerTone - pivotTone) < Math.Abs(upperTone - pivotTone))
                    {
                        upperTone = midTone;
                    }
                    else
                    {
                        if (lowerTone == midTone) return Hct.From(_hue, _requestedChroma, lowerTone);
                        lowerTone = midTone;
                    }
                }
                else
                {
                    if (isAscending) lowerTone = midTone + toneStepSize;
                    else upperTone = midTone;
                }
            }
            return Hct.From(_hue, _requestedChroma, lowerTone);
        }

        private double MaxChroma(int tone)
        {
            if (!_chromaCache.TryGetValue(tone, out double chroma))
            {
                chroma = Hct.From(_hue, MaxChromaValue, tone).Chroma;
                _chromaCache[tone] = chroma;
            }
            return chroma;
        }
    }
}
