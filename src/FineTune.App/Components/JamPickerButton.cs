// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Material;
using FineTune.Material.ColorScience;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace FineTune.Components;

/// <summary>Raised when the user picks an entry of a <see cref="JamPickerButton"/> menu.</summary>
public sealed class JamChoiceSelectedEventArgs : EventArgs
{
    public JamChoiceSelectedEventArgs(JamChoice choice) => Choice = choice;

    public JamChoice Choice { get; }
}

/// <summary>
/// Material 3 "exposed dropdown" used by the Jam Room pickers (capture / monitor device, backing app): a 56 dp
/// rounded tonal field with leading icon, a small caption over the current value (trimmed) and a trailing chevron.
/// Activation (click, Enter, Space, Alt+Down, F4) opens an M3 menu of radio items built from
/// <see cref="ChoicesProvider"/>; picking one raises <see cref="ChoiceSelected"/>. Press morphs the corners 16 → 8.
/// </summary>
public sealed partial class JamPickerButton : M3ButtonBase
{
    public static readonly DependencyProperty CaptionProperty = DependencyProperty.Register(
        nameof(Caption), typeof(string), typeof(JamPickerButton), new PropertyMetadata(string.Empty, OnContentChanged));

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(JamPickerButton), new PropertyMetadata(string.Empty, OnContentChanged));

    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(JamPickerButton), new PropertyMetadata(string.Empty, OnContentChanged));

    private const double Height56 = 56;
    private const double RestRadius = 16;
    private const double PressedRadius = 8;

    private readonly Border _container;
    private readonly Border _stateLayer;
    private readonly MaterialIcon _icon;
    private readonly MaterialIcon _chevron;
    private readonly TextBlock _caption;
    private readonly TextBlock _value;
    private readonly M3SpringValue _radius;
    private readonly string _menuGroup = "jam-picker-" + Guid.NewGuid().ToString("N");
    private MenuFlyout? _menu;

    public JamPickerButton()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Center;
        MinWidth = 160;

        _icon = new MaterialIcon { Size = 24, VerticalAlignment = VerticalAlignment.Center };
        _chevron = new MaterialIcon { Size = 24, Glyph = MaterialSymbols.ExpandMore, VerticalAlignment = VerticalAlignment.Center };
        _caption = M3Typography.Create(M3TypeRole.LabelMedium);
        _caption.TextTrimming = TextTrimming.CharacterEllipsis;
        _caption.MaxLines = 1;
        _value = M3Typography.Create(M3TypeRole.BodyLarge);
        _value.TextTrimming = TextTrimming.CharacterEllipsis;
        _value.MaxLines = 1;

        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 0 };
        texts.Children.Add(_caption);
        texts.Children.Add(_value);

        var grid = new Grid { ColumnSpacing = 12, Padding = new Thickness(16, 0, 12, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(_icon);
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);
        Grid.SetColumn(_chevron, 2);
        grid.Children.Add(_chevron);

        _stateLayer = new Border { IsHitTestVisible = false };
        var layers = new Grid();
        layers.Children.Add(_stateLayer);
        layers.Children.Add(grid);
        _container = new Border { Child = layers, Height = Height56 };
        Root.Children.Add(_container);
        AddFocusRing();
        _radius = new M3SpringValue(RestRadius, M3Motion.FastSpatial, ApplyRadius);
        UpdateContent();
    }

    /// <summary>Small label over the value ("Input device").</summary>
    public string Caption
    {
        get => (string)GetValue(CaptionProperty);
        set => SetValue(CaptionProperty, value);
    }

    /// <summary>Current selection ("Microphone Array (Realtek)").</summary>
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>Leading icon (<see cref="MaterialSymbols"/>).</summary>
    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    /// <summary>Builds the menu entries each time the menu opens.</summary>
    public Func<IReadOnlyList<JamChoice>>? ChoicesProvider { get; set; }

    public event EventHandler<JamChoiceSelectedEventArgs>? ChoiceSelected;

    /// <summary>True while the menu is open.</summary>
    public bool IsMenuOpen => _menu?.IsOpen == true;

    protected override string? FallbackAutomationName => string.IsNullOrEmpty(Caption) ? Text : Caption + ": " + Text;

    protected override void OnActivated()
    {
        base.OnActivated();
        OpenMenu();
    }

    protected override void OnKeyDown(Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        bool altDown = (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu)
            & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;
        if (IsEnabled && !e.Handled && (e.Key == VirtualKey.F4 || (altDown && e.Key == VirtualKey.Down)))
        {
            OpenMenu();
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    /// <summary>Opens the choice menu under the field.</summary>
    public void OpenMenu()
    {
        var choices = ChoicesProvider?.Invoke();
        if (choices is null || choices.Count == 0) return;
        _menu?.Hide();
        var menu = M3Menu.Create(FlyoutPlacementMode.BottomEdgeAlignedLeft);
        foreach (var choice in choices)
        {
            string text = string.IsNullOrEmpty(choice.Detail) ? choice.Label : choice.Label + "  ·  " + choice.Detail;
            var captured = choice;
            var item = M3Menu.AddRadio(menu, text, _menuGroup, choice.IsSelected, () => ChoiceSelected?.Invoke(this, new JamChoiceSelectedEventArgs(captured)));
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, choice.Label);
            if (!string.IsNullOrEmpty(choice.Detail)) Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(item, choice.Detail);
            if (ActualWidth > 0) item.MinWidth = ActualWidth;
        }
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(_menu, menu)) _menu = null;
            Focus(FocusState.Programmatic);
        };
        _menu = menu;
        menu.ShowAt(this, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft });
    }

    private static void OnContentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((JamPickerButton)d).UpdateContent();

    private void UpdateContent()
    {
        if (_radius is null) return;
        _caption.Text = Caption ?? string.Empty;
        _caption.Visibility = string.IsNullOrEmpty(Caption) ? Visibility.Collapsed : Visibility.Visible;
        _value.Text = Text ?? string.Empty;
        _icon.Glyph = Glyph ?? string.Empty;
        _icon.Visibility = string.IsNullOrEmpty(Glyph) ? Visibility.Collapsed : Visibility.Visible;
        ToolTipService.SetToolTip(this, string.IsNullOrEmpty(Text) ? null : Text);
    }

    private void ApplyRadius(double r)
    {
        var radius = new CornerRadius(Math.Max(0, r));
        _container.CornerRadius = radius;
        _stateLayer.CornerRadius = radius;
        SetFocusRingShape(radius);
    }

    protected override void OnShapeStateChanged()
    {
        if (_radius is not null) _radius.Target = IsPressed ? PressedRadius : RestRadius;
    }

    protected override void RefreshVisuals()
    {
        if (_radius is null) return;
        _container.Background = BrushOf(MaterialColorRole.SurfaceContainerHighest);
        _caption.Foreground = BrushOf(MaterialColorRole.OnSurfaceVariant);
        _value.Foreground = BrushOf(MaterialColorRole.OnSurface);
        _icon.Foreground = BrushOf(MaterialColorRole.OnSurfaceVariant);
        _chevron.Foreground = BrushOf(MaterialColorRole.OnSurfaceVariant);
        _stateLayer.Background = StateLayerBrush(MaterialColorRole.OnSurface, StateLayerOpacity);
        RefreshFocusRingBrush();
    }
}
