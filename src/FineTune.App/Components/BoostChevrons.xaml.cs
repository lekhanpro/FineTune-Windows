// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Windows.Input;
using FineTune.DesignSystem;
using FineTune.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FineTune.Components;

/// <summary>
/// Per-app boost cycler (spec §6 <c>BoostChevrons</c>): 1x → 2x → 3x → 4x → 1x. Shows 0–3 stacked up-chevrons plus
/// the "Nx" label, accent coloured while boosted. With a <see cref="Command"/> (e.g. the row's <c>CycleBoostCommand</c>)
/// the command performs the change and <see cref="Boost"/> follows the binding; without one the control cycles
/// <see cref="Boost"/> itself (TwoWay) and raises <see cref="BoostChanged"/>. When <see cref="IsAvailable"/> is false
/// (driverless Tier B) the control is dimmed and explains that the Full DSP Engine is required, but stays clickable so
/// the stored boost can still be configured before the driver is installed.
/// </summary>
public sealed partial class BoostChevrons : UserControl
{
    public static readonly DependencyProperty BoostProperty = DependencyProperty.Register(
        nameof(Boost), typeof(BoostLevel), typeof(BoostChevrons), new PropertyMetadata(BoostLevel.X1, OnVisualChanged));

    public static readonly DependencyProperty IsAvailableProperty = DependencyProperty.Register(
        nameof(IsAvailable), typeof(bool), typeof(BoostChevrons), new PropertyMetadata(true, OnVisualChanged));

    public static readonly DependencyProperty CommandProperty = DependencyProperty.Register(
        nameof(Command), typeof(ICommand), typeof(BoostChevrons), new PropertyMetadata(null));

    public static readonly DependencyProperty CommandParameterProperty = DependencyProperty.Register(
        nameof(CommandParameter), typeof(object), typeof(BoostChevrons), new PropertyMetadata(null));

    public BoostChevrons()
    {
        InitializeComponent();
        PART_Button.Click += OnClick;
        ActualThemeChanged += (_, _) => UpdateVisual();
        UpdateVisual();
    }

    /// <summary>Raised after the control cycled <see cref="Boost"/> itself (no <see cref="Command"/> bound).</summary>
    public event EventHandler<BoostLevel>? BoostChanged;

    public BoostLevel Boost
    {
        get => (BoostLevel)GetValue(BoostProperty);
        set => SetValue(BoostProperty, value);
    }

    /// <summary>False in Tier B (boost needs the DSP engine): dimmed + explanatory tooltip.</summary>
    public bool IsAvailable
    {
        get => (bool)GetValue(IsAvailableProperty);
        set => SetValue(IsAvailableProperty, value);
    }

    public ICommand? Command
    {
        get => (ICommand?)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    public object? CommandParameter
    {
        get => GetValue(CommandParameterProperty);
        set => SetValue(CommandParameterProperty, value);
    }

    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((BoostChevrons)d).UpdateVisual();

    private void OnClick(object sender, RoutedEventArgs e)
    {
        var command = Command;
        object? parameter = CommandParameter;
        if (command is not null)
        {
            if (command.CanExecute(parameter)) command.Execute(parameter);
            return;
        }
        BoostLevel next = Boost.Next();
        Boost = next;
        BoostChanged?.Invoke(this, next);
    }

    private void UpdateVisual()
    {
        BoostLevel level = Boost.Normalize();
        int chevrons = (int)level - 1;
        bool boosted = level.IsBoosted();
        Brush brush = boosted
            ? ThemeBrushes.Get(this, "FineTuneAccentBrush")
            : ThemeBrushes.Get(this, "FineTuneTextSecondaryBrush");

        Chevron1.Visibility = chevrons >= 1 ? Visibility.Visible : Visibility.Collapsed;
        Chevron2.Visibility = chevrons >= 2 ? Visibility.Visible : Visibility.Collapsed;
        Chevron3.Visibility = chevrons >= 3 ? Visibility.Visible : Visibility.Collapsed;
        Chevron1.Foreground = brush;
        Chevron2.Foreground = brush;
        Chevron3.Foreground = brush;
        ChevronStack.Visibility = chevrons > 0 ? Visibility.Visible : Visibility.Collapsed;
        Label.Text = level.Label();
        Label.Foreground = brush;

        PART_Button.Opacity = IsAvailable ? 1.0 : DesignTokens.UnavailableOpacity;
        string next = level.Next().Label();
        string tip = IsAvailable
            ? $"Boost {level.Label()} (click for {next})"
            : $"Boost {level.Label()} — {DesignTokens.RequiresFullDspToolTip}";
        ToolTipService.SetToolTip(PART_Button, tip);
        AutomationProperties.SetName(PART_Button, "Boost " + level.Label());
    }
}
