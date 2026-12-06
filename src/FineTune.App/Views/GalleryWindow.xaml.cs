// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Material;
using FineTune.Material.ColorScience;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace FineTune.Views;

/// <summary>
/// Debug window (<c>--gallery</c>) showing <see cref="GalleryPage"/> — every Material control — in light and dark
/// side by side, with seed swatches, scheme variant and contrast pickers that drive <see cref="ThemeService"/>.
/// Not activated by the constructor: callers either <see cref="Window.Activate"/> it or, for screenshots, call
/// <see cref="MoveOffscreen"/> first so nothing appears on the desktop.
/// </summary>
public sealed partial class GalleryWindow : Window
{
    public const int DefaultWidth = 1640;
    public const int DefaultHeight = 1040;

    private const double SwatchSize = 32;

    private readonly List<(Button Button, uint? Rgb, MaterialIcon Check)> _swatches = new();
    private bool _syncingPickers;

    public GalleryWindow()
    {
        InitializeComponent();
        ThemeService.Current.Attach(WindowRoot);
        BuildSwatchBar();
        SyncPickers();
        VariantGroup.SelectionChanged += (_, e) =>
        {
            if (_syncingPickers || e.SelectedIndex < 0) return;
            ThemeService.Current.SetVariant((SchemeVariant)e.SelectedIndex);
        };
        ContrastSwitch.Toggled += (_, _) =>
        {
            if (_syncingPickers) return;
            ThemeService.Current.SetContrast(ContrastSwitch.IsOn ? 1.0 : 0.0);
        };
        ThemeService.Current.ThemeChanged += OnThemeChanged;
        try
        {
            AppWindow.Resize(new SizeInt32(DefaultWidth, DefaultHeight));
        }
        catch (Exception)
        {
            // AppWindow unavailable (design time): keep the default size.
        }
        Closed += (_, _) =>
        {
            ThemeService.Current.ThemeChanged -= OnThemeChanged;
            ThemeService.Current.Detach(WindowRoot);
        };
    }

    /// <summary>Light-theme page (screenshot target).</summary>
    public GalleryPage LightGallery => LightPage;

    /// <summary>Dark-theme page (screenshot target).</summary>
    public GalleryPage DarkGallery => DarkPage;

    /// <summary>The whole window content (screenshot target).</summary>
    public FrameworkElement RootElement => WindowRoot;

    /// <summary>Parks the window at x = −32000 (for off-screen rendering; never shown on the desktop).</summary>
    public void MoveOffscreen()
    {
        try
        {
            AppWindow.Move(new PointInt32(-32000, -32000));
            if (AppWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.IsAlwaysOnTop = false;
            }
            AppWindow.IsShownInSwitchers = false;
        }
        catch (Exception)
        {
            // Best effort: AppWindow not available.
        }
    }

    private void OnThemeChanged(object? sender, ThemeChangedEventArgs e) => SyncPickers();

    /// <summary>Reflects the current ThemeService state in the toolbar (seed ring + check, variant, contrast).</summary>
    private void SyncPickers()
    {
        ThemeService theme = ThemeService.Current;
        _syncingPickers = true;
        try
        {
            int variant = (int)theme.Variant;
            if (variant >= 0 && variant < VariantGroup.Items.Count && VariantGroup.SelectedIndex != variant) VariantGroup.SelectedIndex = variant;
            bool high = theme.ContrastLevel > 0.5;
            if (ContrastSwitch.IsOn != high) ContrastSwitch.IsOn = high;
        }
        finally
        {
            _syncingPickers = false;
        }

        uint? custom = theme.CustomSeedArgb;
        foreach ((Button button, uint? rgb, MaterialIcon check) in _swatches)
        {
            bool selected = rgb is null ? custom is null : custom is uint c && (c & 0xFFFFFF) == (rgb.Value & 0xFFFFFF);
            button.BorderThickness = new Thickness(selected ? 3 : 1);
            button.BorderBrush = theme.GetBrush(selected ? MaterialColorRole.OnSurface : MaterialColorRole.OutlineVariant, WindowRoot);
            check.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetItemStatus(button, selected ? "Selected" : string.Empty);
            if (rgb is null)
            {
                Windows.UI.Color accent = ThemeService.ToColor(theme.WindowsAccentArgb);
                button.Background = new SolidColorBrush(accent);
                check.Foreground = new SolidColorBrush(ReadableOn(accent));
            }
        }
    }

    private void BuildSwatchBar()
    {
        AddSwatch("Windows accent", null, ThemeService.ToColor(ThemeService.Current.WindowsAccentArgb));
        foreach (SeedSwatch swatch in ThemeService.Swatches)
        {
            AddSwatch(swatch.Name, swatch.Rgb, swatch.Color);
        }
    }

    private void AddSwatch(string name, uint? rgb, Windows.UI.Color color)
    {
        var check = new MaterialIcon
        {
            Glyph = MaterialSymbols.Check,
            Size = 18,
            Fill = true,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(ReadableOn(color)),
            Visibility = Visibility.Collapsed,
        };
        var button = new Button
        {
            Width = SwatchSize,
            Height = SwatchSize,
            Padding = new Thickness(0),
            CornerRadius = M3Shapes.Pill(SwatchSize),
            Background = new SolidColorBrush(color),
            BorderThickness = new Thickness(1),
            Content = check,
        };
        AutomationProperties.SetName(button, name);
        M3Tooltip.Set(button, rgb is null ? name + " (follows Windows)" : name);
        button.Click += (_, _) => ThemeService.Current.SetCustomSeed(rgb);
        SwatchBar.Children.Add(button);
        _swatches.Add((button, rgb, check));
    }

    private static Windows.UI.Color ReadableOn(Windows.UI.Color background)
    {
        uint argb = ThemeService.ToArgb(background);
        return Contrast.RatioOfArgb(argb, 0xFFFFFFFF) >= Contrast.RatioOfArgb(argb, 0xFF000000)
            ? Microsoft.UI.Colors.White
            : Microsoft.UI.Colors.Black;
    }
}
