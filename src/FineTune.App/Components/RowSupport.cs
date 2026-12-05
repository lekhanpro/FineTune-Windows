// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.DesignSystem;
using FineTune.Services;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace FineTune.Components;

/// <summary>
/// Shared plumbing of the popup rows (<see cref="DeviceRow"/>, <see cref="AppRow"/>, <see cref="InactiveAppRow"/>):
/// app icon loading, "is this tap on an inner control?" hit testing and the Tier B (driverless) callout flyout.
/// No P/Invoke; the icon service is injected once by <c>TrayPopupWindow</c>.
/// </summary>
public static class RowSupport
{
    /// <summary>App icon cache used by app rows. Set by <c>TrayPopupWindow</c> before any row is created.</summary>
    public static AppIconService? Icons { get; set; }

    /// <summary>
    /// True when <paramref name="originalSource"/> lies inside an interactive child control of <paramref name="row"/>
    /// (buttons, sliders, inline editors, pickers...). Taps on those must not trigger the row action
    /// ("click row = set default device"). Purely decorative user controls (<see cref="DeviceBadge"/>,
    /// <see cref="VUMeter"/>) do not count as interactive.
    /// </summary>
    public static bool IsFromInteractiveChild(object? originalSource, DependencyObject row)
    {
        DependencyObject? node = originalSource as DependencyObject;
        while (node is not null && !ReferenceEquals(node, row))
        {
            if (node is Control control && control is not DeviceBadge && control is not VUMeter && control.IsHitTestVisible)
            {
                return true;
            }
            node = SafeParent(node);
        }
        return false;
    }

    /// <summary>Loads the app icon into <paramref name="image"/> (fallback glyph visible while missing).</summary>
    /// <param name="isCurrent">Returns false when the row was re-bound while the icon was loading.</param>
    public static async void LoadAppIcon(AppRowViewModel? viewModel, Image image, TextBlock fallbackGlyph, Func<AppRowViewModel, bool> isCurrent)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(fallbackGlyph);
        ArgumentNullException.ThrowIfNull(isCurrent);

        fallbackGlyph.Text = Glyphs.Music;
        if (viewModel is null)
        {
            image.Source = null;
            image.Visibility = Visibility.Collapsed;
            fallbackGlyph.Visibility = Visibility.Visible;
            return;
        }

        ImageSource? source = null;
        var icons = Icons;
        if (icons is not null)
        {
            try
            {
                source = await icons.GetIconAsync(viewModel.App).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.IO.IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
            {
                source = null;
            }
        }

        if (!isCurrent(viewModel)) return;
        image.Source = source;
        image.Visibility = source is null ? Visibility.Collapsed : Visibility.Visible;
        fallbackGlyph.Visibility = source is null ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Flyout explaining that the control needs the Full DSP Engine, with the
    /// "Enable Full DSP Engine (Install Virtual Audio Sink)" action (Tier B / driverless).
    /// </summary>
    public static Flyout CreateTierBCalloutFlyout(TrayPopupViewModel owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var detail = new TextBlock
        {
            Text = owner.TierBCalloutDetail,
            TextWrapping = TextWrapping.WrapWholeWords,
            MaxWidth = 260,
        };
        if (Application.Current.Resources.TryGetValue("FineTuneCaptionTextStyle", out object? captionStyle) && captionStyle is Style caption)
        {
            detail.Style = caption;
        }

        var flyout = new Flyout
        {
            Placement = FlyoutPlacementMode.Bottom,
            ShouldConstrainToRootBounds = false,
        };

        var action = new Button
        {
            Content = owner.TierBCalloutText,
            Command = owner.InstallFullDspCommand,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        if (Application.Current.Resources.TryGetValue("FineTuneAccentTextButtonStyle", out object? accentStyle) && accentStyle is Style accent)
        {
            action.Style = accent;
        }
        action.Click += (_, _) => flyout.Hide();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(action, owner.TierBCalloutText);

        var title = new TextBlock
        {
            Text = DesignTokens.RequiresFullDspToolTip,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.WrapWholeWords,
            MaxWidth = 260,
        };

        flyout.Content = new StackPanel
        {
            Spacing = 8,
            MaxWidth = 280,
            Children = { title, detail, action },
        };
        return flyout;
    }

    private static DependencyObject? SafeParent(DependencyObject node)
    {
        try
        {
            return VisualTreeHelper.GetParent(node);
        }
        catch (ArgumentException)
        {
            // Text elements (Run, Hyperlink) are not visual-tree nodes.
            return null;
        }
    }
}
