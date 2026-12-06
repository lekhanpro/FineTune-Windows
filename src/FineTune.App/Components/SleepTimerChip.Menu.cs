// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Globalization;
using FineTune.Material;
using FineTune.Material.ColorScience;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace FineTune.Components;

/// <summary>
/// Sleep-timer menu (M3 <see cref="MenuFlyout"/>): status line + "+15 minutes" + "Turn off timer" while running, radio
/// presets 15 / 30 / 45 / 60 / 90 min, "Custom…" (minutes dialog, 1–720, remembered). Use <see cref="Create"/> for the
/// header chip and <see cref="AddTo(MenuFlyout, FrameworkElement, SleepTimerViewModel?)"/> /
/// <see cref="AddTo(IList{MenuFlyoutItemBase}, FrameworkElement, SleepTimerViewModel?)"/> for the popup header overflow
/// menu ("Sleep timer" submenu, the entry point while the timer is off).
/// </summary>
public static class SleepTimerMenu
{
    public const string RadioGroup = "FineTuneSleepTimer";
    public const string SubMenuText = "Sleep timer";

    private static bool _dialogOpen;

    public static MenuFlyout Create(SleepTimerViewModel vm, FrameworkElement dialogHost)
    {
        ArgumentNullException.ThrowIfNull(vm);
        ArgumentNullException.ThrowIfNull(dialogHost);
        var menu = M3Menu.Create(FlyoutPlacementMode.BottomEdgeAlignedLeft);
        Populate(menu.Items, vm, dialogHost);
        M3Menu.Style(menu);
        return menu;
    }

    /// <summary>
    /// Adds a "Sleep timer" submenu to <paramref name="parent"/> (e.g. the popup header overflow menu), rebuilt every
    /// time the parent opens. <paramref name="vm"/> null = <see cref="SleepTimerViewModel.Shared"/> (hidden when none).
    /// </summary>
    public static MenuFlyoutSubItem AddTo(MenuFlyout parent, FrameworkElement dialogHost, SleepTimerViewModel? vm = null)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(dialogHost);
        var sub = M3Menu.AddSubMenu(parent, SubMenuText, MaterialSymbols.Bedtime);
        parent.Opening += (_, _) => Refresh(sub, dialogHost, vm);
        Refresh(sub, dialogHost, vm);
        return sub;
    }

    /// <summary>
    /// Adds a self-refreshing "Sleep timer" submenu to an item list (e.g. the popup's <c>OverflowMenuItems</c>); its
    /// entries are rebuilt whenever the submenu row is loaded, i.e. every time the owning menu opens.
    /// </summary>
    public static MenuFlyoutSubItem AddTo(IList<MenuFlyoutItemBase> items, FrameworkElement dialogHost, SleepTimerViewModel? vm = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        var sub = CreateSubItem(dialogHost, vm);
        items.Add(sub);
        return sub;
    }

    /// <summary>Stand-alone self-refreshing "Sleep timer" submenu (rebuilt on every <c>Loaded</c>).</summary>
    public static MenuFlyoutSubItem CreateSubItem(FrameworkElement dialogHost, SleepTimerViewModel? vm = null)
    {
        ArgumentNullException.ThrowIfNull(dialogHost);
        var sub = new MenuFlyoutSubItem { Text = SubMenuText, Icon = M3Menu.Icon(MaterialSymbols.Bedtime) };
        sub.Loaded += (_, _) => Refresh(sub, dialogHost, vm);
        Refresh(sub, dialogHost, vm);
        return sub;
    }

    private static void Refresh(MenuFlyoutSubItem sub, FrameworkElement dialogHost, SleepTimerViewModel? vm)
    {
        var effective = vm ?? SleepTimerViewModel.Shared;
        sub.Visibility = effective is null ? Visibility.Collapsed : Visibility.Visible;
        sub.Text = effective is { IsActive: true } ? $"{SubMenuText} ({effective.RemainingLabel})" : SubMenuText;
        sub.Icon = M3Menu.Icon(MaterialSymbols.Bedtime, filled: effective?.IsActive ?? false);
        AutomationProperties.SetName(sub, effective?.ChipAutomationName ?? SubMenuText);
        sub.Items.Clear();
        if (effective is not null) Populate(sub.Items, effective, dialogHost);
        M3Menu.Style(sub);
    }

    private static void Populate(IList<MenuFlyoutItemBase> items, SleepTimerViewModel vm, FrameworkElement dialogHost)
    {
        if (vm.IsActive)
        {
            string status = vm.IsFading
                ? $"Fading out — {vm.RemainingLabel} left"
                : $"Ends at {vm.EndsAtLocal.ToString("t", CultureInfo.CurrentCulture)} ({vm.RemainingLabel} left)";
            items.Add(new MenuFlyoutItem { Text = status, IsEnabled = false, Icon = M3Menu.Icon(MaterialSymbols.Bedtime, filled: true) });

            var extend = new MenuFlyoutItem { Text = vm.ExtendText, Icon = M3Menu.Icon(MaterialSymbols.Add) };
            AutomationProperties.SetName(extend, $"Add {SleepTimerViewModel.ExtendMinutes} minutes to the sleep timer");
            extend.Click += (_, _) => vm.ExtendCommand.Execute(null);
            items.Add(extend);

            var off = new MenuFlyoutItem { Text = "Turn off timer", Icon = M3Menu.Icon(MaterialSymbols.TimerOff) };
            AutomationProperties.SetName(off, "Turn off sleep timer");
            off.Click += (_, _) => vm.CancelCommand.Execute(null);
            items.Add(off);

            items.Add(new MenuFlyoutSeparator());
        }

        int? checkedPreset = vm.ActivePresetMinutes;
        var presets = vm.Presets;
        for (int i = 0; i < presets.Count; i++)
        {
            var preset = presets[i];
            var radio = new RadioMenuFlyoutItem
            {
                Text = preset.Label,
                GroupName = RadioGroup,
                IsChecked = checkedPreset == preset.Minutes,
            };
            AutomationProperties.SetName(radio, $"Sleep in {preset.Label}");
            AutomationProperties.SetPositionInSet(radio, i + 1);
            AutomationProperties.SetSizeOfSet(radio, presets.Count);
            int minutes = preset.Minutes;
            radio.Click += (_, _) => vm.StartPresetCommand.Execute(minutes);
            items.Add(radio);
        }

        var custom = new MenuFlyoutItem { Text = "Custom…", Icon = M3Menu.Icon(MaterialSymbols.Timer) };
        AutomationProperties.SetName(custom, "Custom sleep timer…");
        custom.Click += async (_, _) =>
        {
            if (dialogHost.XamlRoot is { } root) await ShowCustomDialogAsync(root, vm);
        };
        items.Add(custom);
    }

    /// <summary>
    /// "Custom sleep timer" dialog: outlined minutes field (digits only, 1–720, Up/Down ±1, PageUp/PageDown ±15) with
    /// −5 / +5 icon buttons and an "ends at" preview; Start begins the timer (and remembers the value).
    /// Returns true when the timer was started.
    /// </summary>
    public static async Task<bool> ShowCustomDialogAsync(XamlRoot xamlRoot, SleepTimerViewModel vm)
    {
        ArgumentNullException.ThrowIfNull(xamlRoot);
        ArgumentNullException.ThrowIfNull(vm);
        if (_dialogOpen || M3Dialog.IsOpen(xamlRoot)) return false;
        var themeSource = xamlRoot.Content as FrameworkElement;
        int min = SleepTimerViewModel.MinMinutes, max = SleepTimerViewModel.MaxMinutes;
        int digits = max.ToString(CultureInfo.InvariantCulture).Length;

        var box = new TextBox
        {
            Header = "Minutes",
            Text = NumericEntry.Format(vm.CustomMinutes),
            InputScope = new InputScope { Names = { new InputScopeName(InputScopeNameValue.Number) } },
            IsSpellCheckEnabled = false,
            MinWidth = 120,
            PlaceholderText = $"{min}–{max}",
        };
        AutomationProperties.SetName(box, $"Sleep timer minutes, {min} to {max}");
        M3TextField.Apply(box, themeSource);
        box.BeforeTextChanging += (s, e) => NumericEntry.FilterDigits(s, e, digits);

        var minus = new M3IconButton { Glyph = MaterialSymbols.Remove, Label = "5 minutes less", Variant = M3IconButtonVariant.Tonal, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4) };
        var plus = new M3IconButton { Glyph = MaterialSymbols.Add, Label = "5 minutes more", Variant = M3IconButtonVariant.Tonal, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4) };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(box);
        row.Children.Add(minus);
        row.Children.Add(plus);

        var preview = M3Typography.Create(M3TypeRole.BodySmall, Preview(vm.CustomMinutes));
        preview.TextWrapping = TextWrapping.WrapWholeWords;
        preview.TextTrimming = TextTrimming.None;
        preview.MaxWidth = 300;
        if (themeSource is not null) preview.Foreground = ThemeService.Current.GetBrush(MaterialColorRole.OnSurfaceVariant, themeSource);
        AutomationProperties.SetLiveSetting(preview, AutomationLiveSetting.Polite);

        var content = new StackPanel { Spacing = 12, MinWidth = 260 };
        content.Children.Add(row);
        content.Children.Add(preview);

        var dialog = M3Dialog.Create(xamlRoot, "Custom sleep timer", content, "Start", "Cancel");
        bool started = false;

        bool TryValue(out int minutes) => NumericEntry.TryParse(box.Text, min, max, out minutes);

        void SetValue(int minutes)
        {
            box.Text = NumericEntry.Format(Math.Clamp(minutes, min, max));
            box.SelectionStart = box.Text.Length;
        }

        void Step(int delta)
        {
            int current = TryValue(out int v) ? v : vm.CustomMinutes;
            SetValue(current + delta);
        }

        box.TextChanged += (_, _) =>
        {
            bool ok = TryValue(out int v);
            dialog.IsPrimaryButtonEnabled = ok;
            preview.Text = ok ? Preview(v) : $"Enter {min}–{max} minutes.";
        };
        minus.Click += (_, _) => Step(-5);
        plus.Click += (_, _) => Step(5);

        void Commit()
        {
            if (started || !TryValue(out int v)) return;
            vm.CustomMinutes = v;
            vm.StartCustomCommand.Execute(null);
            started = true;
        }

        box.KeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case VirtualKey.Enter:
                    e.Handled = true;
                    if (!TryValue(out int ignored)) return;
                    Commit();
                    dialog.Hide();
                    break;
                case VirtualKey.Up:
                    e.Handled = true;
                    Step(1);
                    break;
                case VirtualKey.Down:
                    e.Handled = true;
                    Step(-1);
                    break;
                case VirtualKey.PageUp:
                    e.Handled = true;
                    Step(15);
                    break;
                case VirtualKey.PageDown:
                    e.Handled = true;
                    Step(-15);
                    break;
            }
        };
        dialog.Opened += (_, _) =>
        {
            box.Focus(FocusState.Keyboard);
            box.SelectAll();
        };
        dialog.PrimaryButtonClick += (_, _) => Commit();

        _dialogOpen = true;
        try
        {
            await M3Dialog.ShowAsync(dialog);
        }
        finally
        {
            _dialogOpen = false;
        }
        return started;
    }

    private static string Preview(int minutes)
    {
        int m = Math.Clamp(minutes, SleepTimerViewModel.MinMinutes, SleepTimerViewModel.MaxMinutes);
        var end = DateTime.Now.AddMinutes(m);
        return $"{SleepTimerViewModel.FormatMinutes(m)} — audio fades out and stops at {end.ToString("t", CultureInfo.CurrentCulture)}.";
    }
}
