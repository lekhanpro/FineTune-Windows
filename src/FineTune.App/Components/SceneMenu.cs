// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Material;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace FineTune.Components;

/// <summary>
/// Scene menu (M3 <see cref="MenuFlyout"/>): one radio entry per scene (icon + name, checked = active; click applies),
/// "Save current mix as scene…" (<see cref="SceneSaveDialog"/>: name + icon picker), "Update “X” with current mix"
/// when a scene is active, "Manage scenes…" (raises <see cref="SceneMenuViewModel.ManageRequested"/> → Settings).
/// Entries are rebuilt every time the menu opens, so they always reflect the current scenes.
/// </summary>
public static class SceneMenu
{
    public const string RadioGroup = "FineTuneScenes";
    public const string SubMenuText = "Scenes";

    /// <summary>Creates the menu for the header chip (<paramref name="dialogHost"/> supplies the XamlRoot for the save dialog).</summary>
    public static MenuFlyout Create(SceneMenuViewModel vm, FrameworkElement dialogHost)
    {
        ArgumentNullException.ThrowIfNull(vm);
        ArgumentNullException.ThrowIfNull(dialogHost);
        var menu = M3Menu.Create(FlyoutPlacementMode.BottomEdgeAlignedLeft);
        Populate(menu.Items, vm, dialogHost);
        M3Menu.Style(menu);
        return menu;
    }

    /// <summary>
    /// Adds a "Scenes" submenu to an existing menu (e.g. the popup header overflow menu). The submenu is rebuilt each
    /// time <paramref name="parent"/> opens. <paramref name="vm"/> null = <see cref="SceneMenuViewModel.Shared"/>
    /// (the submenu hides itself when there is none).
    /// </summary>
    public static MenuFlyoutSubItem AddTo(MenuFlyout parent, FrameworkElement dialogHost, SceneMenuViewModel? vm = null)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(dialogHost);
        var sub = M3Menu.AddSubMenu(parent, SubMenuText, MaterialSymbols.Tune);
        parent.Opening += (_, _) => Refresh(sub, dialogHost, vm);
        Refresh(sub, dialogHost, vm);
        return sub;
    }

    /// <summary>
    /// Adds a self-refreshing "Scenes" submenu to an item list (e.g. the popup's <c>OverflowMenuItems</c>). Its entries
    /// are rebuilt whenever the submenu row is loaded, i.e. every time the owning menu opens.
    /// </summary>
    public static MenuFlyoutSubItem AddTo(IList<MenuFlyoutItemBase> items, FrameworkElement dialogHost, SceneMenuViewModel? vm = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        var sub = CreateSubItem(dialogHost, vm);
        items.Add(sub);
        return sub;
    }

    /// <summary>Stand-alone self-refreshing "Scenes" submenu (rebuilt on every <c>Loaded</c>).</summary>
    public static MenuFlyoutSubItem CreateSubItem(FrameworkElement dialogHost, SceneMenuViewModel? vm = null)
    {
        ArgumentNullException.ThrowIfNull(dialogHost);
        var sub = new MenuFlyoutSubItem { Text = SubMenuText, Icon = M3Menu.Icon(MaterialSymbols.Tune) };
        sub.Loaded += (_, _) => Refresh(sub, dialogHost, vm);
        Refresh(sub, dialogHost, vm);
        return sub;
    }

    private static void Refresh(MenuFlyoutSubItem sub, FrameworkElement dialogHost, SceneMenuViewModel? vm)
    {
        var effective = vm ?? SceneMenuViewModel.Shared;
        sub.Visibility = effective is null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(sub, effective?.ChipAutomationName ?? SubMenuText);
        sub.Items.Clear();
        if (effective is not null) Populate(sub.Items, effective, dialogHost);
        M3Menu.Style(sub);
    }

    private static void Populate(IList<MenuFlyoutItemBase> items, SceneMenuViewModel vm, FrameworkElement dialogHost)
    {
        if (vm.HasScenes)
        {
            int count = vm.Items.Count, position = 0;
            foreach (var scene in vm.Items)
            {
                var item = new RadioMenuFlyoutItem
                {
                    Text = scene.Name,
                    GroupName = RadioGroup,
                    IsChecked = scene.IsActive,
                    Icon = M3Menu.Icon(scene.Glyph, filled: scene.IsActive),
                };
                AutomationProperties.SetName(item, scene.AutomationName);
                AutomationProperties.SetPositionInSet(item, ++position);
                AutomationProperties.SetSizeOfSet(item, count);
                string id = scene.Id;
                item.Click += (_, _) => vm.ApplyScene(id);
                items.Add(item);
            }
        }
        else
        {
            items.Add(new MenuFlyoutItem { Text = "No scenes yet", IsEnabled = false, Icon = M3Menu.Icon(MaterialSymbols.Info) });
        }

        items.Add(new MenuFlyoutSeparator());

        var save = new MenuFlyoutItem { Text = "Save current mix as scene…", Icon = M3Menu.Icon(MaterialSymbols.Add) };
        save.Click += async (_, _) =>
        {
            if (dialogHost.XamlRoot is { } root) await SceneSaveDialog.ShowAsync(root, vm);
        };
        items.Add(save);

        if (vm.HasActiveScene)
        {
            var update = new MenuFlyoutItem { Text = vm.UpdateActiveText, Icon = M3Menu.Icon(MaterialSymbols.Sync) };
            update.Click += (_, _) => vm.UpdateActiveCommand.Execute(null);
            items.Add(update);
        }

        if (vm.CanManage)
        {
            var manage = new MenuFlyoutItem { Text = "Manage scenes…", Icon = M3Menu.Icon(MaterialSymbols.Settings) };
            manage.Click += (_, _) => vm.ManageCommand.Execute(null);
            items.Add(manage);
        }
    }
}
