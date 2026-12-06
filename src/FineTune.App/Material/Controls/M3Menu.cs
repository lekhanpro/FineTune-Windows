// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Material.ColorScience;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace FineTune.Material;

/// <summary>
/// Material 3 menus on top of <see cref="MenuFlyout"/>: 16 dp corners, surfaceContainer, 44 dp items with 12 dp
/// corners, Roboto Flex labels and Material Symbols icons. Styles come from <c>Controls/DisplayControls.xaml</c>
/// (merged by <c>MaterialResources.xaml</c>); when they are missing the menu still works with the stock look.
/// Keyboard, access keys and automation are the stock <see cref="MenuFlyout"/> behaviour.
/// </summary>
public static class M3Menu
{
    public const string PresenterStyleKey = "M3MenuFlyoutPresenterStyle";
    public const string ItemStyleKey = "M3MenuFlyoutItemStyle";
    public const string ToggleItemStyleKey = "M3ToggleMenuFlyoutItemStyle";
    public const string RadioItemStyleKey = "M3RadioMenuFlyoutItemStyle";
    public const string SubItemStyleKey = "M3MenuFlyoutSubItemStyle";
    public const string SeparatorStyleKey = "M3MenuFlyoutSeparatorStyle";

    /// <summary>Icon size used in menu rows.</summary>
    public const double IconSize = 20;

    /// <summary>New styled menu.</summary>
    public static MenuFlyout Create(FlyoutPlacementMode placement = FlyoutPlacementMode.Bottom)
    {
        var menu = new MenuFlyout { Placement = placement };
        Style(menu);
        return menu;
    }

    /// <summary>
    /// Applies the M3 presenter style to an existing <see cref="MenuFlyout"/> (e.g. declared in XAML) and the item
    /// styles to every item already in it (recursively). Items added later through the <c>Add*</c> helpers are styled
    /// automatically; call this again after adding items by hand.
    /// </summary>
    public static void Style(MenuFlyout menu)
    {
        ArgumentNullException.ThrowIfNull(menu);
        if (M3Resources.FindStyle(PresenterStyleKey) is { } style) menu.MenuFlyoutPresenterStyle = style;
        foreach (MenuFlyoutItemBase item in menu.Items) StyleItem(item);
    }

    /// <summary>Applies the M3 item styles to <paramref name="sub"/> and its children.</summary>
    public static void Style(MenuFlyoutSubItem sub)
    {
        ArgumentNullException.ThrowIfNull(sub);
        StyleItem(sub);
    }

    /// <summary>Plain command item. <paramref name="destructive"/> paints label and icon with the error role.</summary>
    public static MenuFlyoutItem AddItem(MenuFlyout menu, string text, string? glyph, Action onClick, string? keyboardAcceleratorText = null, bool destructive = false)
    {
        ArgumentNullException.ThrowIfNull(menu);
        return AddItem(menu.Items, text, glyph, onClick, keyboardAcceleratorText, destructive);
    }

    /// <inheritdoc cref="AddItem(MenuFlyout, string, string?, Action, string?, bool)"/>
    public static MenuFlyoutItem AddItem(MenuFlyoutSubItem parent, string text, string? glyph, Action onClick, string? keyboardAcceleratorText = null, bool destructive = false)
    {
        ArgumentNullException.ThrowIfNull(parent);
        return AddItem(parent.Items, text, glyph, onClick, keyboardAcceleratorText, destructive);
    }

    /// <summary>Non-interactive informational row (disabled item, e.g. "No scenes yet" or a status line).</summary>
    public static MenuFlyoutItem AddInfo(MenuFlyout menu, string text, string? glyph = null)
    {
        ArgumentNullException.ThrowIfNull(menu);
        return AddInfo(menu.Items, text, glyph);
    }

    /// <inheritdoc cref="AddInfo(MenuFlyout, string, string?)"/>
    public static MenuFlyoutItem AddInfo(MenuFlyoutSubItem parent, string text, string? glyph = null)
    {
        ArgumentNullException.ThrowIfNull(parent);
        return AddInfo(parent.Items, text, glyph);
    }

    /// <summary>Check item; <paramref name="onToggled"/> receives the new state.</summary>
    public static ToggleMenuFlyoutItem AddToggle(MenuFlyout menu, string text, bool isChecked, Action<bool> onToggled, string? glyph = null)
    {
        ArgumentNullException.ThrowIfNull(menu);
        return AddToggle(menu.Items, text, isChecked, onToggled, glyph);
    }

    /// <inheritdoc cref="AddToggle(MenuFlyout, string, bool, Action{bool}, string?)"/>
    public static ToggleMenuFlyoutItem AddToggle(MenuFlyoutSubItem parent, string text, bool isChecked, Action<bool> onToggled, string? glyph = null)
    {
        ArgumentNullException.ThrowIfNull(parent);
        return AddToggle(parent.Items, text, isChecked, onToggled, glyph);
    }

    /// <summary>Radio item; items sharing <paramref name="groupName"/> are mutually exclusive.</summary>
    public static RadioMenuFlyoutItem AddRadio(MenuFlyout menu, string text, string groupName, bool isChecked, Action onSelected)
    {
        ArgumentNullException.ThrowIfNull(menu);
        return AddRadio(menu.Items, text, groupName, isChecked, onSelected);
    }

    /// <inheritdoc cref="AddRadio(MenuFlyout, string, string, bool, Action)"/>
    public static RadioMenuFlyoutItem AddRadio(MenuFlyoutSubItem parent, string text, string groupName, bool isChecked, Action onSelected)
    {
        ArgumentNullException.ThrowIfNull(parent);
        return AddRadio(parent.Items, text, groupName, isChecked, onSelected);
    }

    public static MenuFlyoutSeparator AddSeparator(MenuFlyout menu)
    {
        ArgumentNullException.ThrowIfNull(menu);
        return AddSeparator(menu.Items);
    }

    public static MenuFlyoutSeparator AddSeparator(MenuFlyoutSubItem parent)
    {
        ArgumentNullException.ThrowIfNull(parent);
        return AddSeparator(parent.Items);
    }

    public static MenuFlyoutSubItem AddSubMenu(MenuFlyout menu, string text, string? glyph = null)
    {
        ArgumentNullException.ThrowIfNull(menu);
        return AddSubMenu(menu.Items, text, glyph);
    }

    public static MenuFlyoutSubItem AddSubMenu(MenuFlyoutSubItem parent, string text, string? glyph = null)
    {
        ArgumentNullException.ThrowIfNull(parent);
        return AddSubMenu(parent.Items, text, glyph);
    }

    /// <summary>A Material Symbols <see cref="FontIcon"/> for menu items and command bars.</summary>
    public static FontIcon Icon(string glyph, bool filled = false) => new()
    {
        Glyph = glyph,
        FontFamily = filled ? M3Typography.SymbolsFilledFont : M3Typography.SymbolsFont,
        FontSize = IconSize,
    };

    /// <summary>Paints an existing item with the error role (label + icon), following the menu's theme.</summary>
    public static void MarkDestructive(MenuFlyoutItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        item.Loaded -= OnDestructiveItemLoaded;
        item.Loaded += OnDestructiveItemLoaded;
        if (item.IsLoaded) ApplyDestructive(item);
    }

    private static MenuFlyoutItem AddItem(IList<MenuFlyoutItemBase> items, string text, string? glyph, Action onClick, string? accelerator, bool destructive)
    {
        ArgumentNullException.ThrowIfNull(onClick);
        var item = new MenuFlyoutItem { Text = text ?? string.Empty };
        if (!string.IsNullOrEmpty(glyph)) item.Icon = Icon(glyph);
        if (!string.IsNullOrEmpty(accelerator)) item.KeyboardAcceleratorTextOverride = accelerator;
        item.Click += (_, _) => onClick();
        StyleItem(item);
        if (destructive) MarkDestructive(item);
        items.Add(item);
        return item;
    }

    private static MenuFlyoutItem AddInfo(IList<MenuFlyoutItemBase> items, string text, string? glyph)
    {
        var item = new MenuFlyoutItem { Text = text ?? string.Empty, IsEnabled = false };
        if (!string.IsNullOrEmpty(glyph)) item.Icon = Icon(glyph);
        StyleItem(item);
        items.Add(item);
        return item;
    }

    private static ToggleMenuFlyoutItem AddToggle(IList<MenuFlyoutItemBase> items, string text, bool isChecked, Action<bool> onToggled, string? glyph)
    {
        ArgumentNullException.ThrowIfNull(onToggled);
        var item = new ToggleMenuFlyoutItem { Text = text ?? string.Empty, IsChecked = isChecked };
        if (!string.IsNullOrEmpty(glyph)) item.Icon = Icon(glyph);
        item.Click += (_, _) => onToggled(item.IsChecked);
        StyleItem(item);
        items.Add(item);
        return item;
    }

    private static RadioMenuFlyoutItem AddRadio(IList<MenuFlyoutItemBase> items, string text, string groupName, bool isChecked, Action onSelected)
    {
        ArgumentNullException.ThrowIfNull(onSelected);
        var item = new RadioMenuFlyoutItem { Text = text ?? string.Empty, GroupName = groupName ?? string.Empty, IsChecked = isChecked };
        item.Click += (_, _) => onSelected();
        StyleItem(item);
        items.Add(item);
        return item;
    }

    private static MenuFlyoutSeparator AddSeparator(IList<MenuFlyoutItemBase> items)
    {
        var separator = new MenuFlyoutSeparator();
        StyleItem(separator);
        items.Add(separator);
        return separator;
    }

    private static MenuFlyoutSubItem AddSubMenu(IList<MenuFlyoutItemBase> items, string text, string? glyph)
    {
        var sub = new MenuFlyoutSubItem { Text = text ?? string.Empty };
        if (!string.IsNullOrEmpty(glyph)) sub.Icon = Icon(glyph);
        StyleItem(sub);
        items.Add(sub);
        return sub;
    }

    private static void StyleItem(MenuFlyoutItemBase item)
    {
        // Never replace a style the caller set explicitly (ReadLocalValue = unset → apply ours).
        bool hasLocalStyle = item.ReadLocalValue(FrameworkElement.StyleProperty) != DependencyProperty.UnsetValue;
        switch (item)
        {
            case RadioMenuFlyoutItem radio:
                if (!hasLocalStyle && M3Resources.FindStyle(RadioItemStyleKey) is { } radioStyle) radio.Style = radioStyle;
                break;
            case ToggleMenuFlyoutItem toggle:
                if (!hasLocalStyle && M3Resources.FindStyle(ToggleItemStyleKey) is { } toggleStyle) toggle.Style = toggleStyle;
                break;
            case MenuFlyoutItem plain:
                if (!hasLocalStyle && M3Resources.FindStyle(ItemStyleKey) is { } itemStyle) plain.Style = itemStyle;
                break;
            case MenuFlyoutSubItem sub:
                if (!hasLocalStyle && M3Resources.FindStyle(SubItemStyleKey) is { } subStyle) sub.Style = subStyle;
                foreach (MenuFlyoutItemBase child in sub.Items) StyleItem(child);
                break;
            case MenuFlyoutSeparator separator:
                if (!hasLocalStyle && M3Resources.FindStyle(SeparatorStyleKey) is { } separatorStyle) separator.Style = separatorStyle;
                break;
        }
    }

    private static void OnDestructiveItemLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem item) ApplyDestructive(item);
    }

    private static void ApplyDestructive(MenuFlyoutItem item)
    {
        ThemeService theme = ThemeService.Current;
        if (theme.IsHighContrast) return; // keep system colours
        var brush = theme.GetBrush(MaterialColorRole.Error, item);
        item.Foreground = brush;
        if (item.Icon is IconElement icon) icon.Foreground = brush;
    }
}
