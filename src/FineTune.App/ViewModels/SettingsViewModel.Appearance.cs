// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;

namespace FineTune.ViewModels;

/// <summary>One choice of Settings → General → Appearance → Color ("Windows accent" first, then the seed swatches).</summary>
/// <param name="Name">Accessible / tooltip name ("Windows accent", "Violet", …).</param>
/// <param name="Hex">"#RRGGBB", or null for the Windows accent (the view draws the live accent colour).</param>
public sealed record SeedColorOption(string Name, string? Hex)
{
    public bool IsWindowsAccent => Hex is null;

    /// <summary>0xRRGGBB, or null for the Windows accent.</summary>
    public uint? Rgb => Hex is null ? null : Convert.ToUInt32(Hex[1..], 16);
}

public sealed partial class SettingsViewModel
{
    /// <summary>Colour picker options: index 0 = Windows accent, 1… = <see cref="AppearanceSettings.Swatches"/>.</summary>
    public static IReadOnlyList<SeedColorOption> SeedColorOptions { get; } = BuildSeedColorOptions();

    private static IReadOnlyList<SeedColorOption> BuildSeedColorOptions()
    {
        var list = new List<SeedColorOption> { new("Windows accent", null) };
        list.AddRange(AppearanceSettings.Swatches.Select(s => new SeedColorOption(s.Name, s.Hex)));
        return list;
    }

    private AppearanceSettings CurrentAppearance => AppearanceSettings.From(_settings.AppSettings);

    private void UpdateAppearance(Func<AppearanceSettings, AppearanceSettings> change)
    {
        var updated = change(CurrentAppearance);
        if (updated == CurrentAppearance) return;
        _settings.Update(d => updated.ApplyTo(d.AppSettings));
        RaiseAppearance();
    }

    public AppearanceMode Appearance
    {
        get => _settings.AppSettings.Appearance;
        set
        {
            if (value == _settings.AppSettings.Appearance) return;
            UpdateAppearance(a => a with { Mode = value });
        }
    }

    public IReadOnlyList<AppearanceMode> AppearanceModes => AppearanceModeExtensions.All;

    /// <summary>Index into <see cref="AppearanceModes"/> for the System / Light / Dark tile picker.</summary>
    public int AppearanceIndex
    {
        get => IndexOf(AppearanceModeExtensions.All, Appearance);
        set
        {
            if (value >= 0 && value < AppearanceModeExtensions.All.Count) Appearance = AppearanceModeExtensions.All[value];
            else RestoreSelection(nameof(AppearanceIndex));
        }
    }

    /// <summary>Persisted seed "#RRGGBB", or null = follow the Windows accent colour.</summary>
    public string? SeedColor
    {
        get => _settings.AppSettings.SeedColor;
        set
        {
            string? normalized = AppSettings.NormalizeSeedColor(value);
            if (string.Equals(normalized, _settings.AppSettings.SeedColor, StringComparison.OrdinalIgnoreCase)) return;
            UpdateAppearance(a => a with { SeedColor = normalized });
        }
    }

    /// <summary>
    /// Index into <see cref="SeedColorOptions"/>: 0 = Windows accent, 1… = swatch; −1 when settings.json holds a custom
    /// colour that is not one of the swatches (setting −1 keeps the current value).
    /// </summary>
    public int SeedColorIndex
    {
        get
        {
            string? seed = _settings.AppSettings.SeedColor;
            if (seed is null) return 0;
            for (int i = 1; i < SeedColorOptions.Count; i++)
            {
                if (string.Equals(SeedColorOptions[i].Hex, seed, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }
        set
        {
            if (value < 0 || value >= SeedColorOptions.Count) { RestoreSelection(nameof(SeedColorIndex)); return; }
            SeedColor = SeedColorOptions[value].Hex;
        }
    }

    /// <summary>"Windows accent" / swatch name / "Custom (#RRGGBB)" — shown next to the Color row title.</summary>
    public string SeedColorName
    {
        get
        {
            int i = SeedColorIndex;
            if (i >= 0) return SeedColorOptions[i].Name;
            return $"Custom ({_settings.AppSettings.SeedColor})";
        }
    }

    public bool UsesWindowsAccent => _settings.AppSettings.SeedColor is null;

    /// <summary>"Translucent background": Mica tint behind the popup (off by default, spec Surfaces).</summary>
    public bool TranslucentBackground
    {
        get => _settings.AppSettings.TranslucentBackground;
        set
        {
            if (value == _settings.AppSettings.TranslucentBackground) return;
            UpdateAppearance(a => a with { TranslucentBackground = value });
        }
    }

    public IReadOnlyList<PopupSize> PopupSizes => PopupSizeExtensions.All;

    public PopupSize PopupSize
    {
        get => _settings.AppSettings.PopupSize;
        set
        {
            if (value == _settings.AppSettings.PopupSize) return;
            _settings.Update(s => s.AppSettings.PopupSize = value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(PopupSizeIndex));
        }
    }

    /// <summary>Index into <see cref="PopupSizes"/> for the Compact / Comfortable / Spacious tiles.</summary>
    public int PopupSizeIndex
    {
        get => IndexOf(PopupSizeExtensions.All, PopupSize);
        set
        {
            if (value >= 0 && value < PopupSizeExtensions.All.Count) PopupSize = PopupSizeExtensions.All[value];
            else RestoreSelection(nameof(PopupSizeIndex));
        }
    }

    private void RaiseAppearance()
    {
        OnPropertyChanged(nameof(Appearance));
        OnPropertyChanged(nameof(AppearanceIndex));
        OnPropertyChanged(nameof(SeedColor));
        OnPropertyChanged(nameof(SeedColorIndex));
        OnPropertyChanged(nameof(SeedColorName));
        OnPropertyChanged(nameof(UsesWindowsAccent));
        OnPropertyChanged(nameof(TranslucentBackground));
        OnPropertyChanged(nameof(PopupSize));
        OnPropertyChanged(nameof(PopupSizeIndex));
    }
}
