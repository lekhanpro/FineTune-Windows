// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Material;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace FineTune.Components;

/// <summary>
/// Menus of the per-app recorder:
/// <list type="bullet">
/// <item><see cref="Create"/> — the <see cref="RecorderChip"/> menu: one "Stop “name” (mm:ss)" entry per active
/// recording, the last error (with "Dismiss"), "Show last recording", "Open recordings folder".</item>
/// <item><see cref="AddAppItem"/> — the AppRow overflow-menu hook "Record this app" / "Stop recording"
/// (a <see cref="RecorderAppMenuItem"/>).</item>
/// </list>
/// </summary>
public static class RecorderMenu
{
    public static MenuFlyout Create(RecorderViewModel vm)
    {
        ArgumentNullException.ThrowIfNull(vm);
        var menu = M3Menu.Create(FlyoutPlacementMode.BottomEdgeAlignedLeft);

        foreach (var session in vm.ActiveRecordings.ToList())
        {
            string label = session.IsCountingIn
                ? $"Stop “{session.DisplayName}” (count-in)"
                : $"Stop “{session.DisplayName}” ({session.ElapsedLabel})";
            var captured = session;
            M3Menu.AddItem(menu, label, MaterialSymbols.Stop, () => vm.StopRecordingCommand.Execute(captured));
        }
        if (vm.RecordingCount > 1)
        {
            M3Menu.AddItem(menu, "Stop all recordings", MaterialSymbols.Stop, () => vm.StopCommand.Execute(null));
        }

        if (vm.HasError)
        {
            if (menu.Items.Count > 0) M3Menu.AddSeparator(menu);
            var error = M3Menu.AddItem(menu, vm.LastError!, MaterialSymbols.Error, () => vm.DismissErrorCommand.Execute(null));
            ToolTipService.SetToolTip(error, vm.LastError);
            M3Menu.AddItem(menu, "Dismiss", MaterialSymbols.Close, () => vm.DismissErrorCommand.Execute(null));
        }

        if (menu.Items.Count > 0) M3Menu.AddSeparator(menu);
        if (vm.LastFinished is { } last)
        {
            M3Menu.AddItem(menu, $"Show “{last.Title}”", MaterialSymbols.FolderOpen, () => vm.RevealLastRecordingCommand.Execute(null));
        }
        var open = M3Menu.AddItem(menu, "Open recordings folder", MaterialSymbols.Folder, () => vm.OpenFolderCommand.Execute(null));
        ToolTipService.SetToolTip(open, vm.OutputFolder);
        return menu;
    }

    /// <summary>
    /// Adds the "Record this app" / "Stop recording" item to an AppRow overflow menu.
    /// <paramref name="app"/>: the row's <see cref="AppRowViewModel"/> (or an AudioApp / app id).
    /// <paramref name="vm"/> null = <see cref="RecorderViewModel.Shared"/> (the item hides itself when there is none).
    /// </summary>
    public static RecorderAppMenuItem AddAppItem(MenuFlyout appMenu, object app, RecorderViewModel? vm = null)
    {
        ArgumentNullException.ThrowIfNull(appMenu);
        ArgumentNullException.ThrowIfNull(app);
        var item = new RecorderAppMenuItem { App = app, Recorder = vm };
        appMenu.Items.Add(item);
        appMenu.Opening += (_, _) => item.Refresh();
        item.Refresh();
        return item;
    }
}
