// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

namespace FineTune.Models;

/// <summary>
/// Square-law perceptual volume curve (spec §3 Stage 1).
/// appGain = min(s, 1)^2 ; inverse s = sqrt(min(g, 1)).
/// Never apply this to hardware / DDC endpoint scalars (spec §4 invariant).
/// </summary>
public static class VolumeMapping
{
    /// <summary>Stepping a volume to or below this value auto-mutes (spec §5).</summary>
    public const double MuteThreshold = 0.001;

    /// <summary>Slider step used by finetune://step-volume (5 %).</summary>
    public const double UrlStep = 0.05;

    /// <summary>Slider position [0,1] → linear PCM gain [0,1].</summary>
    public static double SliderToGain(double slider)
    {
        if (!(slider > 0)) return 0.0; // also handles NaN
        double s = Math.Min(slider, 1.0);
        return s * s;
    }

    /// <summary>Linear gain → slider position [0,1].</summary>
    public static double GainToSlider(double gain)
    {
        if (!(gain > 0)) return 0.0;
        return Math.Sqrt(Math.Min(gain, 1.0));
    }

    /// <summary>Effective tap gain: sliderToGain(s) × boost multiplier.</summary>
    public static double EffectiveGain(double slider, BoostLevel boost) => SliderToGain(slider) * boost.Multiplier();

    public static double Clamp01(double value) => double.IsNaN(value) ? 0.0 : Math.Clamp(value, 0.0, 1.0);

    /// <summary>Slider → integer percentage 0..100 (rounded half away from zero).</summary>
    public static int ToPercent(double slider) => (int)Math.Round(Clamp01(slider) * 100.0, MidpointRounding.AwayFromZero);

    /// <summary>Percentage (0..100, may be fractional) → slider 0..1.</summary>
    public static double FromPercent(double percent) => Clamp01(percent / 100.0);

    public static double GainToDecibels(double gain) => gain > 0 ? 20.0 * Math.Log10(gain) : double.NegativeInfinity;

    public static double DecibelsToGain(double db) => Math.Pow(10.0, db / 20.0);
}
