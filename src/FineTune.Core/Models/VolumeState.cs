// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

namespace FineTune.Models;

/// <summary>
/// Immutable (volume, muted) pair with the stepping semantics shared by media keys,
/// global hotkeys and popup ←/→ navigation (spec §5):
///  * Volume Up while muted unmutes and applies the stepped level in one keystroke.
///  * Stepping down to &lt;= 0.001 auto-mutes (volume becomes 0).
///  * Steps snap to the step grid (e.g. 0.53 + 6.25 % → 0.5625, the next grid point).
/// </summary>
public readonly record struct VolumeState(double Volume, bool Muted)
{
    private const double GridEpsilon = 1e-6;

    /// <summary>Returns the state after one step. direction &gt; 0 = up, &lt; 0 = down.</summary>
    public VolumeState Stepped(int direction, double step)
    {
        if (direction == 0 || !(step > 0)) return this;
        double current = VolumeMapping.Clamp01(Volume);
        if (direction > 0)
        {
            double next = (Math.Floor(current / step + GridEpsilon) + 1.0) * step;
            return new VolumeState(Math.Min(1.0, RoundTiny(next)), false);
        }
        else
        {
            double next = (Math.Ceiling(current / step - GridEpsilon) - 1.0) * step;
            next = RoundTiny(next);
            if (next <= VolumeMapping.MuteThreshold) return new VolumeState(0.0, true);
            return new VolumeState(Math.Min(1.0, next), Muted);
        }
    }

    /// <summary>Linear (non-snapping) step clamped to [0,1]; mute state unchanged.</summary>
    public VolumeState SteppedLinear(int direction, double step)
    {
        if (direction == 0 || !(step > 0)) return this;
        double next = VolumeMapping.Clamp01(Volume) + Math.Sign(direction) * step;
        return new VolumeState(VolumeMapping.Clamp01(RoundTiny(next)), Muted);
    }

    public VolumeState WithMuteToggled() => this with { Muted = !Muted };

    public int Percent => VolumeMapping.ToPercent(Volume);

    private static double RoundTiny(double v) => Math.Round(v, 9);
}
