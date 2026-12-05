// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Windows.Input;
using FineTune.DesignSystem;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FineTune.Components;

/// <summary>
/// Row mute toggle (spec §6 <c>MuteButton</c>): speaker glyph tracking the volume level (0 / 1–33 / 34–66 / 67–100)
/// or a microphone for input devices; muted shows the slashed glyph in System Red at 85 %.
/// Executes <see cref="Command"/> (e.g. the row's <c>ToggleMuteCommand</c>) and raises <see cref="Click"/>.
/// </summary>
public sealed partial class MuteButton : UserControl
{
    public static readonly DependencyProperty IsMutedProperty = DependencyProperty.Register(
        nameof(IsMuted), typeof(bool), typeof(MuteButton), new PropertyMetadata(false, OnVisualChanged));

    public static readonly DependencyProperty VolumeProperty = DependencyProperty.Register(
        nameof(Volume), typeof(double), typeof(MuteButton), new PropertyMetadata(1.0, OnVisualChanged));

    public static readonly DependencyProperty IsInputProperty = DependencyProperty.Register(
        nameof(IsInput), typeof(bool), typeof(MuteButton), new PropertyMetadata(false, OnVisualChanged));

    public static readonly DependencyProperty CommandProperty = DependencyProperty.Register(
        nameof(Command), typeof(ICommand), typeof(MuteButton), new PropertyMetadata(null, OnCommandChanged));

    public static readonly DependencyProperty CommandParameterProperty = DependencyProperty.Register(
        nameof(CommandParameter), typeof(object), typeof(MuteButton), new PropertyMetadata(null, OnCommandChanged));

    public MuteButton()
    {
        InitializeComponent();
        PART_Button.Click += (_, e) => Click?.Invoke(this, e);
        ActualThemeChanged += (_, _) => UpdateVisual();
        UpdateVisual();
    }

    /// <summary>Raised on click (after the command executes).</summary>
    public event RoutedEventHandler? Click;

    public bool IsMuted
    {
        get => (bool)GetValue(IsMutedProperty);
        set => SetValue(IsMutedProperty, value);
    }

    /// <summary>Volume 0..1 selecting the speaker level glyph.</summary>
    public double Volume
    {
        get => (double)GetValue(VolumeProperty);
        set => SetValue(VolumeProperty, value);
    }

    /// <summary>Microphone glyphs instead of speaker glyphs.</summary>
    public bool IsInput
    {
        get => (bool)GetValue(IsInputProperty);
        set => SetValue(IsInputProperty, value);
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
        => ((MuteButton)d).UpdateVisual();

    private static void OnCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var button = (MuteButton)d;
        button.PART_Button.Command = button.Command;
        button.PART_Button.CommandParameter = button.CommandParameter;
    }

    private void UpdateVisual()
    {
        bool muted = IsMuted;
        PART_Button.Content = IsInput ? Glyphs.MicrophoneFor(muted) : Glyphs.SpeakerForVolume(Volume, muted);
        if (muted)
        {
            PART_Button.Foreground = ThemeBrushes.Get(this, "FineTuneMuteRedBrush");
        }
        else
        {
            PART_Button.ClearValue(Control.ForegroundProperty);
        }
        string label = muted ? "Unmute" : "Mute";
        ToolTipService.SetToolTip(PART_Button, label);
        AutomationProperties.SetName(PART_Button, label);
    }
}
