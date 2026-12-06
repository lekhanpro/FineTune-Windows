// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Globalization;

namespace FineTune.Models;

/// <summary>A selectable Material color seed swatch (Settings → Appearance → Color).</summary>
/// <param name="Hex">"#RRGGBB".</param>
/// <param name="Name">Accessible / tooltip name ("Violet").</param>
public sealed record SeedSwatch(string Hex, string Name)
{
    /// <summary>0xRRGGBB.</summary>
    public uint Rgb => Convert.ToUInt32(Hex[1..], 16);
}

/// <summary>
/// Immutable view of the v13 appearance settings (theme mode, Material seed color, translucent background).
/// Persisted fields live in <see cref="AppSettings"/> (<c>appearance</c>, <c>seedColor</c>, <c>translucentBackground</c>);
/// this record is what the theme engine consumes and what Settings → Appearance edits:
/// <code>
/// var a = AppearanceSettings.From(settings.Current.AppSettings);
/// settings.Update(d => a with { SeedColor = "#0B57D0" }.ApplyTo(d.AppSettings));
/// </code>
/// </summary>
public sealed record AppearanceSettings
{
    /// <summary>Swatches in picker order (same hex values as <see cref="AppSettings.SeedColorSwatches"/>).</summary>
    public static IReadOnlyList<SeedSwatch> Swatches { get; } = new[]
    {
        new SeedSwatch("#6750A4", "Violet"),
        new SeedSwatch("#0B57D0", "Blue"),
        new SeedSwatch("#146C2E", "Green"),
        new SeedSwatch("#B3261E", "Red"),
        new SeedSwatch("#8C5000", "Amber"),
        new SeedSwatch("#006A6A", "Teal"),
    };

    /// <summary>Seed used when the Windows accent cannot be read (M3 baseline primary).</summary>
    public const string FallbackSeedColor = "#6750A4";

    /// <summary>Defaults: follow system theme and Windows accent, solid background.</summary>
    public static AppearanceSettings Default { get; } = new();

    public AppearanceMode Mode { get; init; } = AppearanceMode.System;

    private readonly string? _seedColor;

    /// <summary>"#RRGGBB" (normalized on init), or null = follow the Windows accent color.</summary>
    public string? SeedColor
    {
        get => _seedColor;
        init => _seedColor = AppSettings.NormalizeSeedColor(value);
    }

    /// <summary>Mica-tinted popup background ("Translucent background"); off by default.</summary>
    public bool TranslucentBackground { get; init; }

    /// <summary>True when the seed follows the Windows accent.</summary>
    public bool UsesWindowsAccent => SeedColor is null;

    /// <summary>Seed as 0xRRGGBB, or null for the Windows accent.</summary>
    public uint? SeedColorRgb => SeedColor is null ? null : Convert.ToUInt32(SeedColor[1..], 16);

    /// <summary>The swatch matching <see cref="SeedColor"/>, or null (Windows accent or a custom color).</summary>
    public SeedSwatch? SelectedSwatch => SeedColor is null
        ? null
        : Swatches.FirstOrDefault(s => string.Equals(s.Hex, SeedColor, StringComparison.OrdinalIgnoreCase));

    /// <summary>The seed to build the scheme from: the user seed, else <paramref name="windowsAccentRgb"/>, else the fallback.</summary>
    public uint ResolveSeed(uint? windowsAccentRgb)
        => SeedColorRgb ?? windowsAccentRgb ?? Convert.ToUInt32(FallbackSeedColor[1..], 16);

    /// <summary>Resolves the light/dark choice: <see cref="AppearanceMode.System"/> uses <paramref name="systemIsDark"/>.</summary>
    public bool IsDark(bool systemIsDark) => Mode switch
    {
        AppearanceMode.Dark => true,
        AppearanceMode.Light => false,
        _ => systemIsDark,
    };

    public static AppearanceSettings From(AppSettings app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return new AppearanceSettings
        {
            Mode = Enum.IsDefined(app.Appearance) ? app.Appearance : AppearanceMode.System,
            SeedColor = app.SeedColor,
            TranslucentBackground = app.TranslucentBackground,
        };
    }

    /// <summary>Writes these values into <paramref name="app"/> (use inside SettingsManager.Update).</summary>
    public void ApplyTo(AppSettings app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.Appearance = Enum.IsDefined(Mode) ? Mode : AppearanceMode.System;
        app.SeedColor = SeedColor;
        app.TranslucentBackground = TranslucentBackground;
    }

    /// <summary>"#RRGGBB" for a 0xRRGGBB value.</summary>
    public static string ToHex(uint rgb) => "#" + (rgb & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture);
}
