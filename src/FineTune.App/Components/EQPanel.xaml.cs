// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using FineTune.DesignSystem;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace FineTune.Components;

/// <summary>
/// Expanded inline EQ panel of an app row (spec §6 <c>EQPanelView</c>): recessed card with the EQ enable switch,
/// a preset picker grouped by the 5 built-in categories + "User Presets" (inline Save <c>+</c> for custom curves,
/// Rename <c>pencil</c> and Delete per user preset) and 10 vertical band sliders (−12…+12 dB, 0 dB centre tick,
/// scroll-wheel stepping and double-click reset to 0 dB). Shows the Tier B callout while the engine is driverless.
/// </summary>
public sealed partial class EQPanel : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(EQPanelViewModel), typeof(EQPanel), new PropertyMetadata(null, OnViewModelChanged));

    private EQPanelViewModel? _subscribed;

    public EQPanel()
    {
        InitializeComponent();
        PresetFlyout.Opening += (_, _) => RebuildPresetList();
        NameEditor.KeyDown += OnNameEditorKeyDown;
        Loaded += (_, _) => Subscribe(ViewModel);
        Unloaded += (_, _) => Subscribe(null);
    }

    /// <summary>The app's EQ panel view model (<c>AppRowViewModel.EQ</c>).</summary>
    public EQPanelViewModel? ViewModel
    {
        get => (EQPanelViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    // x:Bind glyph helpers.
    public static string WarningGlyph => Glyphs.Warning;

    public static string AddGlyph => Glyphs.Add;

    public static string CloseGlyph => Glyphs.Close;

    private static void OnViewModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var panel = (EQPanel)d;
        if (panel.IsLoaded) panel.Subscribe(e.NewValue as EQPanelViewModel);
        if (panel.PresetFlyout.IsOpen) panel.PresetFlyout.Hide();
    }

    private void Subscribe(EQPanelViewModel? vm)
    {
        if (ReferenceEquals(_subscribed, vm)) return;
        if (_subscribed is not null) _subscribed.PropertyChanged -= OnViewModelPropertyChanged;
        _subscribed = vm;
        if (vm is not null) vm.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(EQPanelViewModel.IsNamingPreset) || sender is not EQPanelViewModel vm) return;
        if (vm.IsNamingPreset)
        {
            // Let the naming row become visible before focusing the editor.
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!ReferenceEquals(ViewModel, vm) || !vm.IsNamingPreset) return;
                NameEditor.Focus(FocusState.Programmatic);
                NameEditor.SelectAll();
            });
        }
    }

    private void OnNameEditorKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var vm = ViewModel;
        if (vm is null) return;
        switch (e.Key)
        {
            case VirtualKey.Enter:
                // The TwoWay binding updates on every keystroke, so the draft is current here.
                if (vm.CommitPresetNameCommand.CanExecute(null)) vm.CommitPresetNameCommand.Execute(null);
                e.Handled = true;
                break;
            case VirtualKey.Escape:
                vm.CancelPresetNameCommand.Execute(null);
                e.Handled = true; // never reaches the popup's layered Esc
                break;
        }
    }

    // ------------------------------------------------------------------ preset picker

    private void RebuildPresetList()
    {
        PresetList.Children.Clear();
        var vm = ViewModel;
        if (vm is null) return;

        bool first = true;
        foreach (var group in vm.PresetGroups)
        {
            if (group.IsUserGroup && group.Items.Count == 0)
            {
                AddHeader(group.Header, first);
                PresetList.Children.Add(new TextBlock
                {
                    Text = "Shape a custom curve, then use + to save it",
                    Style = (Style)Application.Current.Resources["FineTuneCaptionTextStyle"],
                    TextWrapping = TextWrapping.WrapWholeWords,
                    Margin = new Thickness(10, 2, 10, 6),
                });
                first = false;
                continue;
            }
            if (group.Items.Count == 0) continue;
            AddHeader(group.Header, first);
            first = false;
            foreach (var item in group.Items) PresetList.Children.Add(CreatePresetRow(vm, item));
        }
    }

    private void AddHeader(string text, bool first)
    {
        PresetList.Children.Add(new TextBlock
        {
            Text = text.ToUpperInvariant(),
            Style = (Style)Application.Current.Resources["FineTuneSectionHeaderTextStyle"],
            Margin = new Thickness(10, first ? 4 : 10, 10, 4),
        });
    }

    private FrameworkElement CreatePresetRow(EQPanelViewModel vm, EQPresetItem item)
    {
        var check = new TextBlock
        {
            Text = Glyphs.CheckMark,
            Style = (Style)Application.Current.Resources["FineTuneGlyphTextStyle"],
            FontSize = 11,
            Width = 16,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["FineTuneAccentBrush"],
            Opacity = item.IsSelected ? 1.0 : 0.0,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var name = new TextBlock
        {
            Text = item.DisplayName,
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = item.IsSelected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
        };
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        content.Children.Add(check);
        content.Children.Add(name);

        var apply = new Button
        {
            Content = content,
            Style = (Style)Application.Current.Resources["FineTuneTextButtonStyle"],
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(6, 4, 8, 4),
        };
        AutomationProperties.SetName(apply, item.DisplayName);
        apply.Click += (_, _) =>
        {
            PresetFlyout.Hide();
            vm.ApplyPresetCommand.Execute(item);
        };

        if (!item.IsUser) return apply;

        var grid = new Grid { ColumnSpacing = 2 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(apply);

        var rename = CreateIconButton(Glyphs.Rename, "Rename " + item.DisplayName, "Rename");
        rename.Click += (_, _) =>
        {
            PresetFlyout.Hide();
            vm.BeginRenamePresetCommand.Execute(item);
        };
        Grid.SetColumn(rename, 1);
        grid.Children.Add(rename);

        var delete = CreateIconButton(Glyphs.Delete, "Delete " + item.DisplayName, "Delete");
        delete.Click += (_, _) =>
        {
            vm.DeletePresetCommand.Execute(item);
            RebuildPresetList();
            if (PresetList.Children.Count == 0) PresetFlyout.Hide();
        };
        Grid.SetColumn(delete, 2);
        grid.Children.Add(delete);
        return grid;
    }

    private static Button CreateIconButton(string glyph, string automationName, string toolTip)
    {
        var button = new Button
        {
            Content = glyph,
            Style = (Style)Application.Current.Resources["FineTuneIconButtonStyle"],
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(button, automationName);
        ToolTipService.SetToolTip(button, toolTip);
        return button;
    }
}
