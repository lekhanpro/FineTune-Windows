// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace FineTune.DesignSystem;

/// <summary>Static functions for <c>x:Bind</c> function bindings (<c>{x:Bind ds:XamlHelpers.Visible(ViewModel.X), Mode=OneWay}</c>).</summary>
public static class XamlHelpers
{
    public static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility Collapsed(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    public static bool Not(bool value) => !value;

    public static Visibility VisibleIfText(string? text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

    public static Visibility VisibleIfNotNull(object? value) => value is null ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>1.0, or <see cref="DesignTokens.InactiveOpacity"/> when dimmed.</summary>
    public static double Opacity(bool dimmed) => dimmed ? DesignTokens.InactiveOpacity : 1.0;

    /// <summary>1.0, or <see cref="DesignTokens.UnavailableOpacity"/> when the feature is unavailable.</summary>
    public static double AvailableOpacity(bool available) => available ? 1.0 : DesignTokens.UnavailableOpacity;

    public static string Percent(int percent) => percent.ToString(CultureInfo.InvariantCulture) + "%";
}

/// <summary>bool → Visible/Collapsed.</summary>
public sealed partial class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
        => value is true ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => value is Visibility.Visible;
}

/// <summary>bool → Collapsed/Visible.</summary>
public sealed partial class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
        => value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => value is not Visibility.Visible;
}

/// <summary>null / empty string → Collapsed, otherwise Visible.</summary>
public sealed partial class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
        => value is null || (value is string s && s.Length == 0) ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}

/// <summary>bool → !bool.</summary>
public sealed partial class BoolNegationConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) => value is not true;

    public object ConvertBack(object value, Type targetType, object parameter, string language) => value is not true;
}
