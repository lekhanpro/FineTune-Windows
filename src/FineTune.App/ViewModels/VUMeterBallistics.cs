// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using CommunityToolkit.Mvvm.ComponentModel;
using FineTune.DesignSystem;

namespace FineTune.ViewModels;

/// <summary>
/// VU meter ballistics (spec §6): 8 segments on logarithmic thresholds [-40, -30, -20, -14, -10, -6, -3, 0] dBFS,
/// instant attack, 0.5 s peak hold, then ~24 dB / 2.8 s decay, fed at 30 fps while the popup is visible.
/// <see cref="LitSegments"/> is the number of lit segments from the bottom; <see cref="PeakSegment"/> is the
/// segment index of the held peak (-1 = none).
/// </summary>
public sealed class VUMeterBallistics : ObservableObject
{
    private double _displayDb = DesignTokens.VUFloorDb;
    private double _heldDb = DesignTokens.VUFloorDb;
    private TimeSpan _heldAt;
    private TimeSpan _lastUpdate;
    private bool _hasUpdate;
    private int _litSegments;
    private int _peakSegment = -1;

    /// <summary>Displayed level in dBFS (after hold / decay).</summary>
    public double DisplayDb => _displayDb;

    /// <summary>Held peak in dBFS.</summary>
    public double HeldDb => _heldDb;

    /// <summary>Number of lit segments (0..8).</summary>
    public int LitSegments
    {
        get => _litSegments;
        private set => SetProperty(ref _litSegments, value);
    }

    /// <summary>Index of the held-peak segment (-1 when nothing is held).</summary>
    public int PeakSegment
    {
        get => _peakSegment;
        private set => SetProperty(ref _peakSegment, value);
    }

    /// <summary>Linear peak (0..1) → dBFS, floored at <see cref="DesignTokens.VUFloorDb"/>.</summary>
    public static double ToDb(double linearPeak)
    {
        if (!(linearPeak > 0) || double.IsNaN(linearPeak)) return DesignTokens.VUFloorDb;
        double db = 20.0 * Math.Log10(Math.Min(linearPeak, 1.0));
        return Math.Max(DesignTokens.VUFloorDb, db);
    }

    /// <summary>Number of thresholds at or below <paramref name="db"/>.</summary>
    public static int SegmentsFor(double db)
    {
        var thresholds = DesignTokens.VUThresholdsDb;
        int lit = 0;
        for (int i = 0; i < thresholds.Count; i++)
        {
            if (db >= thresholds[i] - 1e-9) lit = i + 1;
            else break;
        }
        return lit;
    }

    /// <summary>Feeds one frame. <paramref name="now"/> is a monotonic timestamp.</summary>
    public void Update(double linearPeak, TimeSpan now)
    {
        double inputDb = ToDb(linearPeak);
        double elapsed = _hasUpdate ? Math.Max(0, (now - _lastUpdate).TotalSeconds) : 0;
        _lastUpdate = now;
        _hasUpdate = true;

        // Displayed bar: instant attack, decays at the spec rate.
        double decayed = _displayDb - DesignTokens.VUDecayDbPerSecond * elapsed;
        _displayDb = Math.Max(inputDb, Math.Max(DesignTokens.VUFloorDb, decayed));

        // Peak hold: hold 0.5 s, then decay at the same rate.
        if (inputDb >= _heldDb)
        {
            _heldDb = inputDb;
            _heldAt = now;
        }
        else if (now - _heldAt > DesignTokens.VUPeakHold)
        {
            _heldDb = Math.Max(inputDb, Math.Max(DesignTokens.VUFloorDb, _heldDb - DesignTokens.VUDecayDbPerSecond * elapsed));
        }

        LitSegments = SegmentsFor(_displayDb);
        int heldSegments = SegmentsFor(_heldDb);
        PeakSegment = heldSegments > 0 ? heldSegments - 1 : -1;
    }

    /// <summary>Clears the meter (popup hidden / app went silent).</summary>
    public void Reset()
    {
        _displayDb = DesignTokens.VUFloorDb;
        _heldDb = DesignTokens.VUFloorDb;
        _hasUpdate = false;
        LitSegments = 0;
        PeakSegment = -1;
    }
}
