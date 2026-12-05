// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

namespace FineTune.Models;

/// <summary>Volume HUD style. JSON: "tahoe" | "classic".</summary>
public enum HudStyle
{
    Tahoe,
    Classic,
}

/// <summary>HUD window metrics in DIPs.</summary>
public readonly record struct HudMetrics(double Width, double Height, double CornerRadius, bool ClickThrough);

public static class HudStyleExtensions
{
    /// <summary>Auto-hide delay for both HUD styles (paused while hovered).</summary>
    public static readonly TimeSpan AutoHideDelay = TimeSpan.FromMilliseconds(1100);

    /// <summary>Classic HUD segment bar: 16 tiles of 7.5 × 7.5 with 2 pt spacing.</summary>
    public const int ClassicSegmentCount = 16;
    public const double ClassicSegmentSize = 7.5;
    public const double ClassicSegmentSpacing = 2.0;
    public const double ClassicGlyphSize = 80.0;

    /// <summary>Tahoe 300×72 r22 (interactive), Classic 200×200 r16 (click-through).</summary>
    public static HudMetrics Metrics(this HudStyle style) => style switch
    {
        HudStyle.Classic => new HudMetrics(200, 200, 16, true),
        _ => new HudMetrics(300, 72, 22, false),
    };

    public static string DisplayName(this HudStyle style) => style == HudStyle.Classic ? "Classic" : "Tahoe";

    /// <summary>Speaker glyph bucket: 0 = muted/zero, 1 = 1..33, 2 = 34..66, 3 = 67..100.</summary>
    public static int SpeakerLevel(double volume01, bool muted)
    {
        if (muted) return 0;
        int pct = VolumeMapping.ToPercent(volume01);
        if (pct <= 0) return 0;
        if (pct <= 33) return 1;
        if (pct <= 66) return 2;
        return 3;
    }
}
