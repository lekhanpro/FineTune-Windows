// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using FineTune.Material;
using FineTune.Material.ColorScience;
using FineTune.Models;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace FineTune.Components;

/// <summary>
/// "Save scene" M3 dialog: outlined name field (prefilled "Scene N", 40 chars), <see cref="SceneIconPicker"/> and an
/// overwrite hint. Saving captures the current mix through <see cref="SceneMenuViewModel.CommitSave"/>.
/// Keyboard: the name field is focused with its text selected; Tab → icon grid (arrows move, Enter/Space pick) →
/// Save / Cancel; Enter in the name field saves, Esc cancels.
/// </summary>
public static class SceneSaveDialog
{
    /// <summary>True while the dialog is showing.</summary>
    public static bool IsOpen { get; private set; }

    /// <summary>Shows the dialog in <paramref name="xamlRoot"/>; returns the saved scene or null (cancelled / busy).</summary>
    public static async Task<Scene?> ShowAsync(XamlRoot xamlRoot, SceneMenuViewModel vm)
    {
        ArgumentNullException.ThrowIfNull(xamlRoot);
        ArgumentNullException.ThrowIfNull(vm);
        if (IsOpen || M3Dialog.IsOpen(xamlRoot)) return null;
        vm.BeginSave();
        var themeSource = xamlRoot.Content as FrameworkElement;

        var name = new TextBox
        {
            Header = "Name",
            Text = vm.DraftName,
            MaxLength = SceneMenuViewModel.MaxNameLength,
            IsSpellCheckEnabled = false,
            PlaceholderText = "Scene name",
        };
        AutomationProperties.SetName(name, "Scene name");
        M3TextField.Apply(name, themeSource);

        var iconHeader = M3Typography.Create(M3TypeRole.LabelLarge, "Icon");
        var picker = new SceneIconPicker { SelectedIcon = vm.DraftIcon, Margin = new Thickness(-4, 0, 0, 0) };
        AutomationProperties.SetLabeledBy(picker, iconHeader);
        var hint = M3Typography.Create(M3TypeRole.BodySmall, vm.DraftHint);
        hint.TextWrapping = TextWrapping.WrapWholeWords;
        hint.TextTrimming = TextTrimming.None;
        hint.MaxWidth = 280;
        if (themeSource is not null)
        {
            iconHeader.Foreground = ThemeService.Current.GetBrush(MaterialColorRole.OnSurfaceVariant, themeSource);
            hint.Foreground = ThemeService.Current.GetBrush(MaterialColorRole.OnSurfaceVariant, themeSource);
        }
        AutomationProperties.SetLiveSetting(hint, AutomationLiveSetting.Polite);

        var content = new StackPanel { Spacing = 12, MinWidth = 260 };
        content.Children.Add(name);
        content.Children.Add(iconHeader);
        content.Children.Add(picker);
        content.Children.Add(hint);

        var dialog = M3Dialog.Create(xamlRoot, "Save scene", content, vm.SaveButtonText, "Cancel");
        dialog.IsPrimaryButtonEnabled = vm.CanSave;
        Scene? saved = null;

        void OnVmChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(SceneMenuViewModel.CanSave):
                    dialog.IsPrimaryButtonEnabled = vm.CanSave;
                    break;
                case nameof(SceneMenuViewModel.SaveButtonText):
                    dialog.PrimaryButtonText = vm.SaveButtonText;
                    break;
                case nameof(SceneMenuViewModel.DraftHint):
                    hint.Text = vm.DraftHint;
                    break;
            }
        }

        vm.PropertyChanged += OnVmChanged;
        name.TextChanged += (_, _) => vm.DraftName = name.Text;
        picker.SelectionChanged += (_, icon) => vm.DraftIcon = icon;
        name.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Enter) return;
            e.Handled = true;
            if (!vm.CanSave) return;
            saved ??= vm.CommitSave();
            dialog.Hide();
        };
        dialog.Opened += (_, _) =>
        {
            name.Focus(FocusState.Keyboard);
            name.SelectAll();
        };
        dialog.PrimaryButtonClick += (_, _) => saved ??= vm.CommitSave();

        IsOpen = true;
        try
        {
            await M3Dialog.ShowAsync(dialog);
        }
        finally
        {
            IsOpen = false;
            vm.PropertyChanged -= OnVmChanged;
        }
        return saved;
    }
}

/// <summary>
/// M3 outlined text field look for a stock <see cref="TextBox"/> (lightweight styling only): 4 dp corners, 1 dp
/// <c>Outline</c> border that turns 2 dp <c>Primary</c> on focus, transparent container, Roboto Flex body-large text,
/// <c>OnSurface</c> text / <c>OnSurfaceVariant</c> label + placeholder, <c>Primary</c> selection. Colours are resolved
/// for <paramref name="themeSource"/>'s light/dark theme; Windows contrast themes keep the system look.
/// </summary>
internal static class M3TextField
{
    public static void Apply(TextBox box, FrameworkElement? themeSource)
    {
        ArgumentNullException.ThrowIfNull(box);
        box.FontFamily = M3Typography.TextFont;
        box.FontSize = 16;
        box.CornerRadius = M3Shapes.ExtraSmall;
        box.BorderThickness = new Thickness(1);
        box.MinHeight = 48;
        box.Padding = new Thickness(14, 12, 8, 12);
        if (themeSource is null || ThemeService.Current.IsHighContrast) return;

        var theme = ThemeService.Current;
        var onSurface = theme.GetBrush(MaterialColorRole.OnSurface, themeSource);
        var onSurfaceVariant = theme.GetBrush(MaterialColorRole.OnSurfaceVariant, themeSource);
        var outline = theme.GetBrush(MaterialColorRole.Outline, themeSource);
        var primary = theme.GetBrush(MaterialColorRole.Primary, themeSource);
        var transparent = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);

        var r = box.Resources;
        r["TextControlForeground"] = onSurface;
        r["TextControlForegroundPointerOver"] = onSurface;
        r["TextControlForegroundFocused"] = onSurface;
        r["TextControlBackground"] = transparent;
        r["TextControlBackgroundPointerOver"] = transparent;
        r["TextControlBackgroundFocused"] = transparent;
        r["TextControlBorderBrush"] = outline;
        r["TextControlBorderBrushPointerOver"] = onSurface;
        r["TextControlBorderBrushFocused"] = primary;
        r["TextControlElevationBorderBrush"] = outline;
        r["TextControlElevationBorderFocusedBrush"] = primary;
        r["TextControlBorderThemeThicknessFocused"] = new Thickness(2);
        r["TextControlPlaceholderForeground"] = onSurfaceVariant;
        r["TextControlPlaceholderForegroundPointerOver"] = onSurfaceVariant;
        r["TextControlPlaceholderForegroundFocused"] = onSurfaceVariant;
        r["TextControlHeaderForeground"] = onSurfaceVariant;
        r["TextControlButtonForeground"] = onSurfaceVariant;
        r["TextControlButtonForegroundPointerOver"] = onSurface;
        box.SelectionHighlightColor = primary;
    }
}
