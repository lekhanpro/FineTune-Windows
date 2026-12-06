// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace FineTune.DesignSystem;

/// <summary>
/// Middle truncation for a <see cref="TextBlock"/> (XAML's <c>TextTrimming</c> can only cut at the end):
/// <c>&lt;TextBlock ds:MiddleEllipsis.Text="{x:Bind Name, Mode=OneWay}" MaxWidth="160" /&gt;</c> shows
/// "Speakers (Rea…k Audio)" when the full text does not fit. The available width is the element's finite
/// <c>MaxWidth</c> (set it from the layout, e.g. on the container's <c>SizeChanged</c>); without one the full text is
/// shown. Re-evaluated when the text, <c>MaxWidth</c>, font size or font changes. The full text is also exposed as the
/// automation name so Narrator never reads the ellipsis.
/// </summary>
public static class MiddleEllipsis
{
    private const string Ellipsis = "…";

    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(MiddleEllipsis), new PropertyMetadata(null, OnTextChanged));

    private static readonly DependencyProperty IsHookedProperty = DependencyProperty.RegisterAttached(
        "IsHooked", typeof(bool), typeof(MiddleEllipsis), new PropertyMetadata(false));

    [ThreadStatic]
    private static TextBlock? _probe;

    public static string? GetText(DependencyObject element) => (string?)element.GetValue(TextProperty);

    public static void SetText(DependencyObject element, string? value) => element.SetValue(TextProperty, value);

    /// <summary>Elides <paramref name="text"/> in the middle so it fits <paramref name="maxWidth"/> with <paramref name="measure"/>.</summary>
    public static string Fit(string text, double maxWidth, Func<string, double> measure)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(measure);
        if (text.Length <= 2 || maxWidth <= 0 || double.IsNaN(maxWidth) || double.IsInfinity(maxWidth)) return text;
        if (measure(text) <= maxWidth) return text;

        // Binary search the number of kept characters (split evenly, the extra one goes to the head).
        int lo = 0, hi = text.Length - 1, best = 0;
        while (lo <= hi)
        {
            int keep = (lo + hi) / 2;
            if (measure(Compose(text, keep)) <= maxWidth)
            {
                best = keep;
                lo = keep + 1;
            }
            else
            {
                hi = keep - 1;
            }
        }
        return Compose(text, best);
    }

    private static string Compose(string text, int keep)
    {
        if (keep <= 0) return Ellipsis;
        int head = (keep + 1) / 2;
        int tail = keep - head;
        return text[..head].TrimEnd() + Ellipsis + text[(text.Length - tail)..].TrimStart();
    }

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock block) return;
        if (!(bool)block.GetValue(IsHookedProperty))
        {
            block.SetValue(IsHookedProperty, true);
            block.TextTrimming = TextTrimming.None;
            block.TextWrapping = TextWrapping.NoWrap;
            block.SizeChanged += (s, _) => Update((TextBlock)s);
            block.RegisterPropertyChangedCallback(FrameworkElement.MaxWidthProperty, (s, _) => Update((TextBlock)s));
            block.RegisterPropertyChangedCallback(TextBlock.FontSizeProperty, (s, _) => Update((TextBlock)s));
            block.RegisterPropertyChangedCallback(TextBlock.FontFamilyProperty, (s, _) => Update((TextBlock)s));
            block.Loaded += (s, _) => Update((TextBlock)s);
        }
        Update(block);
    }

    private static void Update(TextBlock block)
    {
        string full = GetText(block) ?? string.Empty;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(block, full);
        // Only an explicit MaxWidth bounds the text: ActualWidth follows the (shortened) text in auto-sized slots and
        // would trigger an ever-shorter re-fit.
        double available = !double.IsInfinity(block.MaxWidth) && block.MaxWidth > 0 ? block.MaxWidth : 0;
        if (available <= 0)
        {
            if (block.Text != full) block.Text = full;
            return;
        }
        TextBlock probe = _probe ??= new TextBlock { TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.None };
        probe.FontFamily = block.FontFamily;
        probe.FontSize = block.FontSize;
        probe.FontWeight = block.FontWeight;
        probe.FontStyle = block.FontStyle;
        probe.FontStretch = block.FontStretch;
        probe.CharacterSpacing = block.CharacterSpacing;
        // 0.5 dip slack: measured widths are fractional and layout rounding may round up.
        string fitted = Fit(full, available - 0.5, s =>
        {
            probe.Text = s;
            probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return probe.DesiredSize.Width;
        });
        if (block.Text != fitted) block.Text = fitted;
    }
}
