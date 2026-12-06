// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Material;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace FineTune.Components;

/// <summary>
/// Scene icon picker: a grid of toggle <see cref="M3IconButton"/>s (one checked) over
/// <see cref="SceneIconCatalog.Options"/>. One Tab stop; arrow keys move between icons (XY focus), Enter / Space selects.
/// </summary>
public sealed partial class SceneIconPicker : UserControl
{
    public static readonly DependencyProperty SelectedIconProperty = DependencyProperty.Register(
        nameof(SelectedIcon), typeof(string), typeof(SceneIconPicker), new PropertyMetadata(Models.Scene.DefaultIcon, (d, _) => ((SceneIconPicker)d).SyncChecks()));

    public static readonly DependencyProperty ColumnsProperty = DependencyProperty.Register(
        nameof(Columns), typeof(int), typeof(SceneIconPicker), new PropertyMetadata(5, (d, _) => ((SceneIconPicker)d).Build()));

    private readonly Grid _grid = new() { ColumnSpacing = 4, RowSpacing = 4 };
    private readonly List<(SceneIconOption Option, M3IconButton Button)> _buttons = new();
    private bool _syncing;

    public SceneIconPicker()
    {
        IsTabStop = false;
        _grid.XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Enabled;
        _grid.TabFocusNavigation = KeyboardNavigationMode.Once;
        AutomationProperties.SetName(_grid, "Scene icon");
        Content = _grid;
        Build();
    }

    /// <summary>Selected Material Symbols name (e.g. "headphones").</summary>
    public string SelectedIcon
    {
        get => (string)GetValue(SelectedIconProperty);
        set => SetValue(SelectedIconProperty, SceneIconCatalog.Normalize(value));
    }

    public int Columns
    {
        get => (int)GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, value);
    }

    /// <summary>The user picked an icon (argument = icon name).</summary>
    public event EventHandler<string>? SelectionChanged;

    private void Build()
    {
        _grid.Children.Clear();
        _grid.ColumnDefinitions.Clear();
        _grid.RowDefinitions.Clear();
        _buttons.Clear();
        int columns = Math.Max(1, Columns);
        var options = SceneIconCatalog.Options;
        int rows = (options.Count + columns - 1) / columns;
        for (int c = 0; c < columns; c++) _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int r = 0; r < rows; r++) _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (int i = 0; i < options.Count; i++)
        {
            var option = options[i];
            var button = new M3IconButton
            {
                Glyph = option.Glyph,
                Label = option.Label,
                IsToggleButton = true,
                ButtonSize = 40,
                IconSize = 22,
                Variant = M3IconButtonVariant.Standard,
            };
            AutomationProperties.SetPositionInSet(button, i + 1);
            AutomationProperties.SetSizeOfSet(button, options.Count);
            button.Checked += (_, _) => OnPicked(option, button);
            button.Unchecked += (_, _) =>
            {
                // Radio semantics: the selected icon cannot be unchecked by clicking it again.
                if (!_syncing && string.Equals(SelectedIcon, option.Name, StringComparison.OrdinalIgnoreCase)) SyncChecks();
            };
            Grid.SetColumn(button, i % columns);
            Grid.SetRow(button, i / columns);
            _grid.Children.Add(button);
            _buttons.Add((option, button));
        }
        SyncChecks();
    }

    private void OnPicked(SceneIconOption option, M3IconButton button)
    {
        if (_syncing) return;
        SelectedIcon = option.Name;
        SelectionChanged?.Invoke(this, option.Name);
    }

    private void SyncChecks()
    {
        if (_buttons.Count == 0) return;
        _syncing = true;
        try
        {
            string selected = SceneIconCatalog.Normalize(SelectedIcon);
            foreach (var (option, button) in _buttons)
            {
                bool on = string.Equals(option.Name, selected, StringComparison.OrdinalIgnoreCase);
                button.IsChecked = on;
                button.Variant = on ? M3IconButtonVariant.Tonal : M3IconButtonVariant.Standard;
            }
        }
        finally
        {
            _syncing = false;
        }
    }
}
