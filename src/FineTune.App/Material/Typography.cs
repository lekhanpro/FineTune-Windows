// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.UI.Text;

namespace FineTune.Material;

/// <summary>Material 3 type roles.</summary>
public enum M3TypeRole
{
    DisplayLarge,
    DisplayMedium,
    DisplaySmall,
    HeadlineLarge,
    HeadlineMedium,
    HeadlineSmall,
    TitleLarge,
    TitleMedium,
    TitleSmall,
    BodyLarge,
    BodyMedium,
    BodySmall,
    LabelLarge,
    LabelMedium,
    LabelSmall,
}

/// <summary>One type-scale entry (sizes in DIP, tracking in DIP as in the M3 spec).</summary>
public readonly record struct M3TypeStyle(double Size, double LineHeight, ushort Weight, double Tracking, ushort EmphasizedWeight)
{
    /// <summary>XAML <c>CharacterSpacing</c> (1/1000 em).</summary>
    public int CharacterSpacing => (int)Math.Round(Tracking / Size * 1000.0);
}

/// <summary>
/// Material 3 (Expressive) type scale on Roboto Flex. XAML twins: <c>M3DisplayLarge</c> … <c>M3LabelSmall</c>
/// and <c>…Emphasized</c> styles in <c>MaterialResources.xaml</c>.
/// </summary>
public static class M3Typography
{
    public const string FontFamilyUri = "ms-appx:///Assets/Fonts/RobotoFlex.ttf#Roboto Flex";
    public const string SymbolsFontFamilyUri = "ms-appx:///Assets/Fonts/MaterialSymbolsRounded.ttf#Material Symbols Rounded";
    public const string SymbolsFilledFontFamilyUri = "ms-appx:///Assets/Fonts/MaterialIconsRound-Regular.otf#Material Icons Round";

    private static FontFamily? _text;
    private static FontFamily? _symbols;
    private static FontFamily? _symbolsFilled;

    /// <summary>Roboto Flex (falls back to Segoe UI Variable if the font file is missing).</summary>
    public static FontFamily TextFont => _text ??= new FontFamily(FontFamilyUri + ", Segoe UI Variable Text, Segoe UI");

    /// <summary>Material Symbols Rounded (outlined, FILL 0).</summary>
    public static FontFamily SymbolsFont => _symbols ??= new FontFamily(SymbolsFontFamilyUri);

    /// <summary>Filled rounded glyphs (same code points as <see cref="MaterialSymbols"/>).</summary>
    public static FontFamily SymbolsFilledFont => _symbolsFilled ??= new FontFamily(SymbolsFilledFontFamilyUri);

    public static M3TypeStyle Get(M3TypeRole role) => role switch
    {
        M3TypeRole.DisplayLarge => new(57, 64, 400, -0.25, 500),
        M3TypeRole.DisplayMedium => new(45, 52, 400, 0, 500),
        M3TypeRole.DisplaySmall => new(36, 44, 400, 0, 500),
        M3TypeRole.HeadlineLarge => new(32, 40, 400, 0, 500),
        M3TypeRole.HeadlineMedium => new(28, 36, 400, 0, 500),
        M3TypeRole.HeadlineSmall => new(24, 32, 400, 0, 500),
        M3TypeRole.TitleLarge => new(22, 28, 400, 0, 500),
        M3TypeRole.TitleMedium => new(16, 24, 500, 0.15, 700),
        M3TypeRole.TitleSmall => new(14, 20, 500, 0.1, 700),
        M3TypeRole.BodyLarge => new(16, 24, 400, 0.5, 500),
        M3TypeRole.BodyMedium => new(14, 20, 400, 0.25, 500),
        M3TypeRole.BodySmall => new(12, 16, 400, 0.4, 500),
        M3TypeRole.LabelLarge => new(14, 20, 500, 0.1, 700),
        M3TypeRole.LabelMedium => new(12, 16, 500, 0.5, 700),
        M3TypeRole.LabelSmall => new(11, 16, 500, 0.5, 700),
        _ => new(14, 20, 400, 0.25, 500),
    };

    /// <summary>Resource key of the XAML style, e.g. "M3TitleMediumEmphasized".</summary>
    public static string StyleKey(M3TypeRole role, bool emphasized = false) => "M3" + role + (emphasized ? "Emphasized" : string.Empty);

    /// <summary>Applies font, size, line height, weight and tracking (and optionally tabular figures).</summary>
    public static void Apply(TextBlock text, M3TypeRole role, bool emphasized = false, bool tabular = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        M3TypeStyle s = Get(role);
        text.FontFamily = TextFont;
        text.FontSize = s.Size;
        text.LineHeight = s.LineHeight;
        text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        text.FontWeight = new FontWeight(emphasized ? s.EmphasizedWeight : s.Weight);
        text.CharacterSpacing = s.CharacterSpacing;
        text.TextLineBounds = TextLineBounds.Full;
        if (tabular) SetTabular(text, true);
    }

    /// <summary>New TextBlock in the given role.</summary>
    public static TextBlock Create(M3TypeRole role, string? text = null, bool emphasized = false, bool tabular = false)
    {
        var tb = new TextBlock { Text = text ?? string.Empty, TextTrimming = TextTrimming.CharacterEllipsis };
        Apply(tb, role, emphasized, tabular);
        return tb;
    }

    /// <summary>Tabular (fixed-width) figures for percentages, dB, timers.</summary>
    public static void SetTabular(DependencyObject text, bool tabular)
        => Typography.SetNumeralAlignment(text, tabular ? FontNumeralAlignment.Tabular : FontNumeralAlignment.Normal);
}
