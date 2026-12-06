// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Globalization;
using FineTune.Material;
using FineTune.Material.ColorScience;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FineTune.Views;

/// <summary>
/// Material gallery content: colour roles, VU colours, type scale and every control in its states. Lists that
/// depend on the scheme (swatches, VU pills) are rebuilt on theme changes.
/// </summary>
public sealed partial class GalleryPage : UserControl
{
    private static readonly MaterialColorRole[] SwatchRoles =
    {
        MaterialColorRole.Primary, MaterialColorRole.OnPrimary, MaterialColorRole.PrimaryContainer, MaterialColorRole.OnPrimaryContainer,
        MaterialColorRole.Secondary, MaterialColorRole.SecondaryContainer, MaterialColorRole.Tertiary, MaterialColorRole.TertiaryContainer,
        MaterialColorRole.Error, MaterialColorRole.ErrorContainer, MaterialColorRole.Surface, MaterialColorRole.SurfaceContainerLowest,
        MaterialColorRole.SurfaceContainerLow, MaterialColorRole.SurfaceContainer, MaterialColorRole.SurfaceContainerHigh,
        MaterialColorRole.SurfaceContainerHighest, MaterialColorRole.OnSurface, MaterialColorRole.OnSurfaceVariant,
        MaterialColorRole.Outline, MaterialColorRole.OutlineVariant, MaterialColorRole.InverseSurface, MaterialColorRole.InversePrimary,
        MaterialColorRole.PrimaryFixed, MaterialColorRole.TertiaryFixedDim,
    };

    private static readonly string[] EqLabels = { "32", "64", "125", "250", "500", "1k", "2k", "4k", "8k", "16k" };
    private static readonly double[] EqGains = { 3, 2, 0, -1, -2, 0, 1.5, 3, 4, 2 };

    private readonly List<TextBlock> _onSurfaceTexts = new();
    private readonly List<TextBlock> _variantTexts = new();

    public GalleryPage()
    {
        InitializeComponent();
        BuildTypePanel();
        BuildEqRow();
        MenuButton.Click += (_, _) => ShowMenu();
        DialogButton.Click += async (_, _) => await ShowDialogAsync();
        Rail.SelectionChanged += (_, e) => StatusText.Text = "Rail: " + (e.Item?.Label ?? "none");
        Loaded += (_, _) =>
        {
            ThemeService.Current.ThemeChanged += OnThemeChanged;
            Rebuild();
        };
        Unloaded += (_, _) => ThemeService.Current.ThemeChanged -= OnThemeChanged;
        ActualThemeChanged += (_, _) => Rebuild();
    }

    private void OnThemeChanged(object? sender, ThemeChangedEventArgs e) => Rebuild();

    private void Rebuild()
    {
        bool dark = ActualTheme == ElementTheme.Dark;
        ThemeService theme = ThemeService.Current;
        ThemeTitle.Text = "Material 3 Expressive · " + (dark ? "Dark" : "Light");
        SeedText.Text = string.Format(CultureInfo.InvariantCulture, "Seed {0} · {1}{2}",
            ColorUtils.ToHex(theme.SeedArgb), theme.Variant, theme.CustomSeedArgb is null ? " · Windows accent" : string.Empty);
        BuildSwatches();
        BuildVuRow(dark);
        foreach (TextBlock tb in _onSurfaceTexts) tb.Foreground = theme.GetBrush(MaterialColorRole.OnSurface, this);
        foreach (TextBlock tb in _variantTexts) tb.Foreground = theme.GetBrush(MaterialColorRole.OnSurfaceVariant, this);
    }

    private void BuildSwatches()
    {
        SwatchGrid.Children.Clear();
        foreach (MaterialColorRole role in SwatchRoles)
        {
            SolidColorBrush fill = ThemeService.Current.GetBrush(role, this);
            var label = M3Typography.Create(M3TypeRole.LabelSmall,
                System.Text.RegularExpressions.Regex.Replace(role.ToString(), "(?<=[a-z])(?=[A-Z])", " "));
            label.Foreground = new SolidColorBrush(ReadableOn(fill.Color));
            label.TextWrapping = TextWrapping.Wrap;
            label.MaxLines = 2;
            var swatch = new Border
            {
                Background = fill,
                CornerRadius = M3Shapes.Medium,
                Margin = new Thickness(0, 0, 6, 6),
                Padding = new Thickness(8, 6, 8, 6),
                BorderBrush = ThemeService.Current.GetBrush(MaterialColorRole.OutlineVariant, this),
                BorderThickness = new Thickness(1),
                Child = label,
            };
            SwatchGrid.Children.Add(swatch);
        }
    }

    private void BuildVuRow(bool dark)
    {
        VuRow.Children.Clear();
        string[] keys = { "M3VuGreen", "M3VuGreen", "M3VuGreen", "M3VuGreen", "M3VuYellow", "M3VuYellow", "M3VuOrange", "M3VuRed" };
        for (int i = 0; i < keys.Length; i++)
        {
            VuRow.Children.Add(new Border
            {
                Width = 28,
                Height = 10,
                CornerRadius = new CornerRadius(5),
                Background = ThemeService.Current.GetBrush(i < 6 ? keys[i] : "M3VuUnlit", this),
            });
        }
        foreach (string key in new[] { "M3VuGreen", "M3VuYellow", "M3VuOrange", "M3VuRed" })
        {
            VuRow.Children.Add(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = ThemeService.Current.GetBrush(key, this), Margin = new Thickness(6, 0, 0, 0) });
        }
        ToolTipService.SetToolTip(VuRow, dark ? "VU colours (dark)" : "VU colours (light)");
    }

    private void BuildTypePanel()
    {
        foreach (M3TypeRole role in Enum.GetValues<M3TypeRole>())
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            TextBlock sample = M3Typography.Create(role, role.ToString());
            TextBlock emphasized = M3Typography.Create(role, "Emphasized 42%", emphasized: true, tabular: true);
            _onSurfaceTexts.Add(sample);
            _onSurfaceTexts.Add(emphasized);
            row.Children.Add(sample);
            row.Children.Add(emphasized);
            TypePanel.Children.Add(row);
        }
    }

    private void BuildEqRow()
    {
        for (int i = 0; i < EqLabels.Length; i++)
        {
            var column = new Grid { RowSpacing = 4 };
            column.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            column.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var slider = new M3VerticalSlider
            {
                Minimum = -12,
                Maximum = 12,
                OriginValue = 0,
                StepFrequency = 0.5,
                SmallChange = 0.5,
                LargeChange = 3,
                ShowStops = false,
                Value = EqGains[i],
                ValueLabelFormat = "{0:+0.0;-0.0;0} dB",
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(slider, EqLabels[i] + " Hz");
            TextBlock label = M3Typography.Create(M3TypeRole.LabelSmall, EqLabels[i], tabular: true);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetRow(label, 1);
            column.Children.Add(slider);
            column.Children.Add(label);
            _variantTexts.Add(label);
            EqRow.Children.Add(column);
        }
    }

    private void ShowMenu()
    {
        MenuFlyout menu = M3Menu.Create();
        M3Menu.AddItem(menu, "Rename", MaterialSymbols.Edit, () => StatusText.Text = "Menu: Rename");
        M3Menu.AddItem(menu, "Duplicate", MaterialSymbols.ContentCopy, () => StatusText.Text = "Menu: Duplicate", "Ctrl+D");
        M3Menu.AddToggle(menu, "Show meters", true, v => StatusText.Text = "Meters " + (v ? "on" : "off"), MaterialSymbols.GraphicEq);
        M3Menu.AddSeparator(menu);
        MenuFlyoutSubItem sleep = M3Menu.AddSubMenu(menu, "Sleep timer", MaterialSymbols.Bedtime);
        foreach (int minutes in new[] { 15, 30, 45, 60, 90 })
        {
            int m = minutes;
            M3Menu.AddRadio(sleep, m + " min", "sleep", m == 30, () => StatusText.Text = "Sleep " + m + " min");
        }
        M3Menu.AddSeparator(menu);
        M3Menu.AddItem(menu, "Delete", MaterialSymbols.Delete, () => StatusText.Text = "Menu: Delete");
        menu.ShowAt(MenuButton);
    }

    private async Task ShowDialogAsync()
    {
        if (XamlRoot is null) return;
        ContentDialog dialog = M3Dialog.Create(XamlRoot, "Delete scene?", "“Evening” will be removed. This can’t be undone.", "Delete", "Cancel", destructive: true);
        ContentDialogResult result = await dialog.ShowAsync();
        StatusText.Text = "Dialog: " + result;
    }

    private static Windows.UI.Color ReadableOn(Windows.UI.Color background)
    {
        uint argb = ThemeService.ToArgb(background);
        return Contrast.RatioOfArgb(argb, 0xFFFFFFFF) >= Contrast.RatioOfArgb(argb, 0xFF000000)
            ? Microsoft.UI.Colors.White
            : Microsoft.UI.Colors.Black;
    }
}
