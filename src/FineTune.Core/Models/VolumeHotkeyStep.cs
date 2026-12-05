// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

namespace FineTune.Models;

/// <summary>Volume step for media keys, global hotkeys and popup ←/→. JSON: "coarse"|"normal"|"fine"|"extraFine".</summary>
public enum VolumeHotkeyStep
{
    Coarse,
    Normal,
    Fine,
    ExtraFine,
}

public static class VolumeHotkeyStepExtensions
{
    public static IReadOnlyList<VolumeHotkeyStep> All { get; } = new[] { VolumeHotkeyStep.Coarse, VolumeHotkeyStep.Normal, VolumeHotkeyStep.Fine, VolumeHotkeyStep.ExtraFine };

    /// <summary>Exact step fraction: 12.5 %, 6.25 %, 3.125 %, 1.5625 %.</summary>
    public static double Fraction(this VolumeHotkeyStep step) => step switch
    {
        VolumeHotkeyStep.Coarse => 0.125,
        VolumeHotkeyStep.Fine => 0.03125,
        VolumeHotkeyStep.ExtraFine => 0.015625,
        _ => 0.0625,
    };

    /// <summary>"Coarse (12.5%)", "Normal (6.25%)", "Fine (3.13%)", "Extra-Fine (1.56%)".</summary>
    public static string DisplayName(this VolumeHotkeyStep step) => step switch
    {
        VolumeHotkeyStep.Coarse => "Coarse (12.5%)",
        VolumeHotkeyStep.Fine => "Fine (3.13%)",
        VolumeHotkeyStep.ExtraFine => "Extra-Fine (1.56%)",
        _ => "Normal (6.25%)",
    };

    /// <summary>Nearest step for a legacy numeric value (percent like 6.25 or fraction like 0.0625).</summary>
    public static VolumeHotkeyStep FromNumber(double value)
    {
        if (double.IsNaN(value) || value <= 0) return VolumeHotkeyStep.Normal;
        double fraction = value > 1.0 ? value / 100.0 : value;
        return All.OrderBy(s => Math.Abs(Math.Log(s.Fraction()) - Math.Log(fraction))).First();
    }
}
