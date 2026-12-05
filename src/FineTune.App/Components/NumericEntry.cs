// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Globalization;
using Microsoft.UI.Xaml.Controls;

namespace FineTune.Components;

/// <summary>Shared parsing / input filtering for the inline numeric editors (EditablePercentage, EditablePriority).</summary>
internal static class NumericEntry
{
    /// <summary>Rejects anything but ASCII digits (an optional trailing '%' is tolerated) and caps the length.</summary>
    public static void FilterDigits(TextBox sender, TextBoxBeforeTextChangingEventArgs args, int maxDigits)
    {
        string text = args.NewText ?? string.Empty;
        int digits = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is >= '0' and <= '9')
            {
                digits++;
                continue;
            }
            if (c == '%' && i == text.Length - 1) continue;
            args.Cancel = true;
            return;
        }
        if (digits > maxDigits) args.Cancel = true;
    }

    /// <summary>Parses "75", "75%", " 75 " → clamped integer; false for empty / invalid text.</summary>
    public static bool TryParse(string? text, int minimum, int maximum, out int value)
    {
        value = 0;
        string trimmed = (text ?? string.Empty).Trim().TrimEnd('%').Trim();
        if (trimmed.Length == 0) return false;
        if (!int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed))
        {
            // Overflow ("99999999999") → treat as maximum.
            if (trimmed.All(char.IsAsciiDigit))
            {
                value = maximum;
                return true;
            }
            return false;
        }
        value = Math.Clamp(parsed, Math.Min(minimum, maximum), Math.Max(minimum, maximum));
        return true;
    }

    public static string Format(int value) => value.ToString(CultureInfo.InvariantCulture);
}
