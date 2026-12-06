// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using FineTune.DesignSystem;
using FineTune.Material;
using FineTune.Material.ColorScience;
using FineTune.Models;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace FineTune.Components;

/// <summary>
/// Edit Mode device icon picker (upstream <c>DeviceIconPicker</c> + <c>DeviceIconCatalog</c>), Material 3: the
/// device icon as a tonal M3 icon button (filled when the device is the default) with a pencil badge on hover /
/// keyboard focus ("Change icon"). The popover has an M3 search bar ("Search icons"), and in a 300 dp scroll area
/// either "Suggested" (automatic guess first) plus the 5 <see cref="DeviceIconCatalog"/> sections, or the search
/// matches, or "No matching icons" — each a 6-column grid of M3 toggle icon buttons where the current icon (override,
/// else the automatic icon) is checked (every twin of a key lights up). A pick applies immediately and the popover
/// stays open; "Restore Default" (disabled without an override) clears the override. Arrow keys move between tiles
/// (XY focus), Tab moves between the search bar, the grid and the button. Persisted through
/// <see cref="DeviceRowViewModel.SetIconOverride"/> (<c>deviceIconOverrides</c>).
/// </summary>
public sealed partial class DeviceIconPicker : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(DeviceRowViewModel), typeof(DeviceIconPicker), new PropertyMetadata(null, OnViewModelChanged));

    public static readonly DependencyProperty BadgeSizeProperty = DependencyProperty.Register(
        nameof(BadgeSize), typeof(double), typeof(DeviceIconPicker), new PropertyMetadata(DesignTokens.DeviceBadgeSize, (d, _) => ((DeviceIconPicker)d).ApplyBadgeSize()));

    /// <summary>Tiles per row (upstream 6-column grid).</summary>
    public const int Columns = 6;

    private const double TileSize = 40;
    private const double TileSpacing = 4;

    private readonly List<(string Key, M3IconButton Tile)> _tiles = new();
    private DeviceRowViewModel? _subscribed;
    private bool _pointerOver;

    public DeviceIconPicker()
    {
        InitializeComponent();
        SearchIcon.Glyph = M3Glyphs.Search;
        PencilIcon.Glyph = M3Glyphs.Edit;
        PanelChrome.StyleTextField(SearchBox, pill: true);
        SearchBox.Padding = new Thickness(44, 9, 12, 8);

        BadgeButton.Click += (_, _) => Open();
        GalleryFlyout.Opening += (_, _) =>
        {
            SearchBox.Text = string.Empty;
            RebuildGallery();
        };
        GalleryFlyout.Opened += (_, _) => FocusCurrentTile();
        SearchBox.TextChanged += (_, _) => RebuildGallery();
        SearchBox.KeyDown += OnSearchBoxKeyDown;
        RestoreButton.Click += (_, _) =>
        {
            ViewModel?.SetIconOverride(null);
            SyncHighlight();
        };

        TriggerHost.PointerEntered += (_, _) =>
        {
            _pointerOver = true;
            UpdatePencil();
        };
        TriggerHost.PointerExited += (_, _) =>
        {
            _pointerOver = false;
            UpdatePencil();
        };
        BadgeButton.GotFocus += (_, _) => UpdatePencil();
        BadgeButton.LostFocus += (_, _) => UpdatePencil();

        Loaded += (_, _) => Subscribe(ViewModel);
        Unloaded += (_, _) => Subscribe(null);
        ApplyBadgeSize();
        SyncTrigger();
    }

    /// <summary>The device row (uses <c>Device</c>, <c>IsDefault</c>, <c>IconOverride</c>, <c>SetIconOverride</c>).</summary>
    public DeviceRowViewModel? ViewModel
    {
        get => (DeviceRowViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    /// <summary>Icon button edge length in DIPs (default <see cref="DesignTokens.DeviceBadgeSize"/>).</summary>
    public double BadgeSize
    {
        get => (double)GetValue(BadgeSizeProperty);
        set => SetValue(BadgeSizeProperty, value);
    }

    /// <summary>Opens the icon popover.</summary>
    public void Open()
    {
        if (ViewModel is null) return;
        GalleryFlyout.ShowAt(BadgeButton);
    }

    /// <summary>Catalog key that is highlighted for <paramref name="device"/>: the override, else the automatic icon.</summary>
    public static string HighlightKey(AudioDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        return DeviceIconCatalog.Find(device.IconOverride)?.Key ?? DeviceIconCatalog.AutomaticKey(device);
    }

    private static void OnViewModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var picker = (DeviceIconPicker)d;
        if (picker.GalleryFlyout.IsOpen) picker.GalleryFlyout.Hide();
        if (picker.IsLoaded) picker.Subscribe(e.NewValue as DeviceRowViewModel);
        picker.SyncTrigger();
    }

    private void Subscribe(DeviceRowViewModel? vm)
    {
        if (ReferenceEquals(_subscribed, vm)) return;
        if (_subscribed is not null) _subscribed.PropertyChanged -= OnViewModelPropertyChanged;
        _subscribed = vm;
        if (vm is not null) vm.PropertyChanged += OnViewModelPropertyChanged;
        SyncTrigger();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(DeviceRowViewModel.Glyph):
            case nameof(DeviceRowViewModel.IconOverride):
            case nameof(DeviceRowViewModel.IsDefault):
            case nameof(DeviceRowViewModel.Name):
                SyncTrigger();
                if (GalleryFlyout.IsOpen) SyncHighlight();
                break;
        }
    }

    private void ApplyBadgeSize()
    {
        double size = BadgeSize > 0 ? BadgeSize : DesignTokens.DeviceBadgeSize;
        BadgeButton.ButtonSize = size;
        BadgeButton.IconSize = Math.Max(14, Math.Round(size * 0.6));
    }

    private void SyncTrigger()
    {
        var vm = ViewModel;
        BadgeButton.IsEnabled = vm is not null;
        if (vm is null) return;
        BadgeButton.Glyph = M3Glyphs.ForDevice(vm.Device);
        BadgeButton.Variant = vm.IsDefault ? M3IconButtonVariant.Filled : M3IconButtonVariant.Tonal;
        AutomationProperties.SetName(BadgeButton, "Change icon for " + vm.Name);
    }

    private void UpdatePencil()
    {
        bool show = BadgeButton.IsEnabled && (_pointerOver || BadgeButton.FocusState == FocusState.Keyboard);
        M3Motion.AnimateOpacity(PencilBadge, show ? 1f : 0f, M3Motion.FastEffects);
    }

    // ------------------------------------------------------------------ gallery

    private void RebuildGallery()
    {
        Sections.Children.Clear();
        _tiles.Clear();
        var vm = ViewModel;
        if (vm is null) return;

        string query = SearchBox.Text?.Trim() ?? string.Empty;
        if (query.Length > 0)
        {
            var matches = DeviceIconCatalog.Search(query);
            if (matches.Count == 0)
            {
                var none = M3Typography.Create(M3TypeRole.BodyMedium, "No matching icons");
                none.HorizontalAlignment = HorizontalAlignment.Center;
                none.Margin = new Thickness(0, 120, 0, 0);
                none.Foreground = ThemeService.Current.GetBrush(MaterialColorRole.OnSurfaceVariant, none);
                AutomationProperties.SetLiveSetting(none, AutomationLiveSetting.Polite);
                Sections.Children.Add(none);
            }
            else
            {
                AddSection(null, matches, first: true);
            }
        }
        else
        {
            AddSection("Suggested", DeviceIconCatalog.Suggestions(vm.Device), first: true);
            foreach (string category in DeviceIconCatalog.Categories)
            {
                AddSection(category, DeviceIconCatalog.InCategory(category), first: false);
            }
        }
        SyncHighlight();
    }

    private void AddSection(string? title, IReadOnlyList<DeviceIconCatalogEntry> entries, bool first)
    {
        if (entries.Count == 0) return;
        if (title is not null)
        {
            var header = PanelChrome.CreateSectionHeader(title, first);
            header.Margin = new Thickness(2, first ? 0 : 8, 2, 4);
            Sections.Children.Add(header);
        }
        var grid = new VariableSizedWrapGrid
        {
            Orientation = Orientation.Horizontal,
            MaximumRowsOrColumns = Columns,
            ItemWidth = TileSize + TileSpacing,
            ItemHeight = TileSize + TileSpacing,
        };
        if (title is not null) AutomationProperties.SetName(grid, title);
        foreach (var entry in entries) grid.Children.Add(CreateTile(entry));
        Sections.Children.Add(grid);
    }

    private M3IconButton CreateTile(DeviceIconCatalogEntry entry)
    {
        var tile = new M3IconButton
        {
            Variant = M3IconButtonVariant.Tonal,
            Glyph = entry.Glyph,
            CheckedGlyph = entry.Glyph,
            IsToggleButton = true,
            ButtonSize = TileSize,
            IconSize = 22,
            Label = entry.Label,
        };
        AutomationProperties.SetName(tile, entry.Label);
        tile.Click += (_, _) =>
        {
            // Apply at once; the popover stays open for more browsing (upstream).
            ViewModel?.SetIconOverride(entry.Key);
            SyncHighlight();
        };
        _tiles.Add((entry.Key, tile));
        return tile;
    }

    private void SyncHighlight()
    {
        var vm = ViewModel;
        string? key = vm is null ? null : HighlightKey(vm.Device);
        foreach (var (tileKey, tile) in _tiles)
        {
            tile.IsChecked = key is not null && string.Equals(tileKey, key, StringComparison.OrdinalIgnoreCase);
        }
        RestoreButton.IsEnabled = vm is not null && !string.IsNullOrEmpty(vm.IconOverride);
    }

    private void FocusCurrentTile()
    {
        var current = _tiles.FirstOrDefault(t => t.Tile.IsChecked).Tile;
        if (current is not null)
        {
            current.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.5, AnimationDesired = false });
        }
        SearchBox.Focus(FocusState.Programmatic);
    }

    private void OnSearchBoxKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Down && _tiles.Count > 0)
        {
            // Down from the search bar enters the grid at the current (or first) icon.
            var target = _tiles.FirstOrDefault(t => t.Tile.IsChecked).Tile ?? _tiles[0].Tile;
            target.Focus(FocusState.Keyboard);
            e.Handled = true;
        }
        else if (e.Key == Windows.System.VirtualKey.Escape && !string.IsNullOrEmpty(SearchBox.Text))
        {
            SearchBox.Text = string.Empty;
            e.Handled = true;
        }
    }
}
