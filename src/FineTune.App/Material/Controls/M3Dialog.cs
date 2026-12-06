// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Runtime.CompilerServices;
using FineTune.Material.ColorScience;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace FineTune.Material;

/// <summary>
/// Material 3 basic dialogs on top of <see cref="ContentDialog"/>: 28 dp corners, surfaceContainerHigh, headline-small
/// title, body-medium supporting text, pill-shaped actions (confirm = filled primary, or filled error when
/// destructive; dismiss / secondary = text buttons). Colours are resolved for the theme of the window the dialog
/// opens in. In Windows contrast themes the stock system colours are kept.
/// </summary>
public static class M3Dialog
{
    public const string StyleKey = "M3DialogStyle";
    public const string FilledButtonStyleKey = "M3DialogFilledButtonStyle";
    public const string TextButtonStyleKey = "M3DialogTextButtonStyle";

    // Only one ContentDialog may be open per XamlRoot; ShowAsync throws otherwise.
    private static readonly ConditionalWeakTable<XamlRoot, ContentDialog> OpenDialogs = new();

    /// <summary>
    /// Creates a styled dialog for <paramref name="xamlRoot"/> (theme follows the window's content). Show it with
    /// <c>await dialog.ShowAsync()</c> or <see cref="ShowAsync(ContentDialog)"/> (which refuses a second dialog
    /// instead of throwing). <paramref name="content"/> may be a string (body text) or any UIElement.
    /// With <paramref name="destructive"/> the confirm button turns error-coloured and Enter defaults to dismiss.
    /// </summary>
    public static ContentDialog Create(XamlRoot xamlRoot, string title, object? content, string primaryText, string closeText, string? secondaryText = null, bool destructive = false)
    {
        ArgumentNullException.ThrowIfNull(xamlRoot);
        bool dark = xamlRoot.Content is FrameworkElement root && root.ActualTheme == ElementTheme.Dark;
        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = string.IsNullOrEmpty(title) ? null : CreateTitle(title, dark),
            Content = content is string text ? CreateBody(text, dark) : content,
            PrimaryButtonText = primaryText ?? string.Empty,
            CloseButtonText = closeText ?? string.Empty,
            SecondaryButtonText = secondaryText ?? string.Empty,
            DefaultButton = destructive ? ContentDialogButton.Close : ContentDialogButton.Primary,
            RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light,
        };
        if (!string.IsNullOrEmpty(title)) Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(dialog, title);
        Apply(dialog, destructive, dark);
        return dialog;
    }

    /// <summary>
    /// Shows a confirmation dialog and returns true when the confirm (primary) action was chosen. Returns false when
    /// dismissed or when another dialog is already open in that window.
    /// </summary>
    public static async Task<bool> ConfirmAsync(XamlRoot xamlRoot, string title, string body, string confirmText, string cancelText = "Cancel", bool destructive = false)
    {
        ContentDialog dialog = Create(xamlRoot, title, body, confirmText, cancelText, null, destructive);
        return await ShowAsync(dialog) == ContentDialogResult.Primary;
    }

    /// <summary>
    /// Shows <paramref name="dialog"/> unless another dialog opened through this helper is still showing in the same
    /// window (then returns <see cref="ContentDialogResult.None"/> immediately instead of throwing).
    /// </summary>
    public static async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        XamlRoot? key = dialog.XamlRoot;
        if (key is not null)
        {
            if (OpenDialogs.TryGetValue(key, out _)) return ContentDialogResult.None;
            OpenDialogs.AddOrUpdate(key, dialog);
        }
        try
        {
            return await dialog.ShowAsync();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // Another ContentDialog (not opened through this helper) is showing in the window.
            return ContentDialogResult.None;
        }
        finally
        {
            if (key is not null) OpenDialogs.Remove(key);
        }
    }

    /// <summary>True while a dialog opened through <see cref="ShowAsync(ContentDialog)"/> is showing in that window.</summary>
    public static bool IsOpen(XamlRoot xamlRoot) => xamlRoot is not null && OpenDialogs.TryGetValue(xamlRoot, out _);

    /// <summary>Applies <c>M3DialogStyle</c> and M3 action colours to a dialog created elsewhere (e.g. in XAML).</summary>
    public static void Apply(ContentDialog dialog)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        bool? dark = dialog.XamlRoot?.Content is FrameworkElement root ? root.ActualTheme == ElementTheme.Dark : null;
        Apply(dialog, destructive: false, dark);
    }

    /// <summary>Applies the M3 look; <paramref name="dark"/> null = resolve from the dialog's XamlRoot / theme when shown.</summary>
    public static void Apply(ContentDialog dialog, bool destructive, bool? dark)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        if (M3Resources.FindStyle(StyleKey) is { } style)
        {
            dialog.Style = style;
        }
        else
        {
            dialog.CornerRadius = M3Shapes.ExtraLarge;
            dialog.FontFamily = M3Typography.TextFont;
        }
        if (M3Resources.FindStyle(FilledButtonStyleKey) is { } filled) dialog.PrimaryButtonStyle = filled;
        if (M3Resources.FindStyle(TextButtonStyleKey) is { } textStyle)
        {
            dialog.SecondaryButtonStyle = textStyle;
            dialog.CloseButtonStyle = textStyle;
        }

        if (dark is bool isDark)
        {
            ApplyColors(dialog, destructive, isDark);
        }
        else
        {
            dialog.Opened += (_, _) => ApplyColors(dialog, destructive, dialog.ActualTheme == ElementTheme.Dark);
        }
    }

    private static void ApplyColors(ContentDialog dialog, bool destructive, bool dark)
    {
        ThemeService theme = ThemeService.Current;
        if (theme.IsHighContrast) return;

        Color Role(MaterialColorRole r) => theme.GetColor(r, dark);
        Color container = Role(MaterialColorRole.SurfaceContainerHigh);
        Color supporting = Role(MaterialColorRole.OnSurfaceVariant);
        Color accent = Role(destructive ? MaterialColorRole.Error : MaterialColorRole.Primary);
        Color onAccent = Role(destructive ? MaterialColorRole.OnError : MaterialColorRole.OnPrimary);
        Color textAction = Role(MaterialColorRole.Primary);
        Color onSurface = Role(MaterialColorRole.OnSurface);
        var transparent = Color.FromArgb(0, 0, 0, 0);

        dialog.Background = new SolidColorBrush(container);
        dialog.Foreground = new SolidColorBrush(supporting);
        dialog.BorderBrush = new SolidColorBrush(transparent);

        ResourceDictionary r = dialog.Resources;
        // Lightweight styling of the template parts (ContentDialog → its action buttons).
        Set(r, "ContentDialogBackground", container);
        Set(r, "ContentDialogForeground", supporting);
        Set(r, "ContentDialogBorderBrush", transparent);
        Set(r, "ContentDialogTopOverlay", container);
        Set(r, "ContentDialogSeparatorBorderBrush", transparent);

        // Confirm action (AccentButtonStyle-based filled pill): state layers = onAccent at 8 % / 10 %.
        Set(r, "AccentButtonBackground", accent);
        Set(r, "AccentButtonBackgroundPointerOver", Overlay(accent, onAccent, M3StateLayer.Hover));
        Set(r, "AccentButtonBackgroundPressed", Overlay(accent, onAccent, M3StateLayer.Pressed));
        Set(r, "AccentButtonBackgroundDisabled", WithAlpha(onSurface, M3StateLayer.DisabledContainer));
        Set(r, "AccentButtonForeground", onAccent);
        Set(r, "AccentButtonForegroundPointerOver", onAccent);
        Set(r, "AccentButtonForegroundPressed", onAccent);
        Set(r, "AccentButtonForegroundDisabled", WithAlpha(onSurface, M3StateLayer.DisabledContent));
        Set(r, "AccentButtonBorderBrush", transparent);
        Set(r, "AccentButtonBorderBrushPointerOver", transparent);
        Set(r, "AccentButtonBorderBrushPressed", transparent);
        Set(r, "AccentButtonBorderBrushDisabled", transparent);

        // Dismiss / secondary actions (text buttons): primary label, primary state layer.
        Set(r, "ButtonBackground", transparent);
        Set(r, "ButtonBackgroundPointerOver", WithAlpha(textAction, M3StateLayer.Hover));
        Set(r, "ButtonBackgroundPressed", WithAlpha(textAction, M3StateLayer.Pressed));
        Set(r, "ButtonBackgroundDisabled", transparent);
        Set(r, "ButtonForeground", textAction);
        Set(r, "ButtonForegroundPointerOver", textAction);
        Set(r, "ButtonForegroundPressed", textAction);
        Set(r, "ButtonForegroundDisabled", WithAlpha(onSurface, M3StateLayer.DisabledContent));
        Set(r, "ButtonBorderBrush", transparent);
        Set(r, "ButtonBorderBrushPointerOver", transparent);
        Set(r, "ButtonBorderBrushPressed", transparent);
        Set(r, "ButtonBorderBrushDisabled", transparent);

        if (dialog.Title is TextBlock title) title.Foreground = new SolidColorBrush(onSurface);
        if (dialog.Content is TextBlock body && body.Tag is string tag && tag == BodyTag) body.Foreground = new SolidColorBrush(supporting);
    }

    private const string BodyTag = "M3DialogBody";

    private static void Set(ResourceDictionary resources, string key, Color color) => resources[key] = new SolidColorBrush(color);

    private static Color WithAlpha(Color c, double opacity)
        => Color.FromArgb((byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255), c.R, c.G, c.B);

    /// <summary><paramref name="layer"/> at <paramref name="opacity"/> composited over opaque <paramref name="baseColor"/>.</summary>
    private static Color Overlay(Color baseColor, Color layer, double opacity)
    {
        double a = Math.Clamp(opacity, 0, 1);
        byte Mix(byte b, byte l) => (byte)Math.Round(b + (l - b) * a);
        return Color.FromArgb(baseColor.A, Mix(baseColor.R, layer.R), Mix(baseColor.G, layer.G), Mix(baseColor.B, layer.B));
    }

    private static TextBlock CreateTitle(string text, bool dark)
    {
        TextBlock title = M3Typography.Create(M3TypeRole.HeadlineSmall, text);
        title.TextWrapping = TextWrapping.Wrap;
        title.TextTrimming = TextTrimming.None;
        if (!ThemeService.Current.IsHighContrast) title.Foreground = new SolidColorBrush(ThemeService.Current.GetColor(MaterialColorRole.OnSurface, dark));
        return title;
    }

    private static TextBlock CreateBody(string text, bool dark)
    {
        TextBlock body = M3Typography.Create(M3TypeRole.BodyMedium, text);
        body.TextWrapping = TextWrapping.Wrap;
        body.TextTrimming = TextTrimming.None;
        body.MaxWidth = 512;
        body.Tag = BodyTag;
        if (!ThemeService.Current.IsHighContrast) body.Foreground = new SolidColorBrush(ThemeService.Current.GetColor(MaterialColorRole.OnSurfaceVariant, dark));
        return body;
    }
}
