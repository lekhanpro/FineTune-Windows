// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Numerics;
using System.Windows.Input;
using FineTune.DesignSystem;
using FineTune.Material;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FineTune.Components;

/// <summary>
/// Row mute toggle (upstream <c>MuteButton</c> / <c>InputMuteButton</c>) on a compact <see cref="M3IconButton"/>.
/// Output glyphs follow the level (Material <c>volume_mute</c> &lt; 1 %, <c>volume_down</c> &lt; 67 %, <c>volume_up</c>)
/// and <c>volume_off</c> while muted; inputs use <c>mic</c> / <c>mic_off</c>. Muted = M3 <c>error</c> colour
/// (<see cref="M3IconButton.IsDestructive"/>). Every mute change pulses the icon (scale 1.1, fast-spatial spring).
/// Tooltip and Narrator name: "Mute" / "Unmute", or "Mute microphone" / "Unmute microphone" for inputs.
/// Rows bind <see cref="IsMuted"/> to their <c>IsSilent</c> (muted or 0 %), as upstream does.
/// Executes <see cref="Command"/> and raises <see cref="Click"/>.
/// </summary>
public sealed partial class MuteButton : UserControl
{
    public static readonly DependencyProperty IsMutedProperty = DependencyProperty.Register(
        nameof(IsMuted), typeof(bool), typeof(MuteButton), new PropertyMetadata(false, OnIsMutedChanged));

    public static readonly DependencyProperty VolumeProperty = DependencyProperty.Register(
        nameof(Volume), typeof(double), typeof(MuteButton), new PropertyMetadata(1.0, OnVisualChanged));

    public static readonly DependencyProperty IsInputProperty = DependencyProperty.Register(
        nameof(IsInput), typeof(bool), typeof(MuteButton), new PropertyMetadata(false, OnVisualChanged));

    public static readonly DependencyProperty CommandProperty = DependencyProperty.Register(
        nameof(Command), typeof(ICommand), typeof(MuteButton), new PropertyMetadata(null, OnCommandChanged));

    public static readonly DependencyProperty CommandParameterProperty = DependencyProperty.Register(
        nameof(CommandParameter), typeof(object), typeof(MuteButton), new PropertyMetadata(null, OnCommandChanged));

    /// <summary>Pulse scale on every mute change (upstream: 1.1 for 0.25 s).</summary>
    private const float PulseScale = 1.1f;

    private DispatcherTimer? _pulseTimer;

    public MuteButton()
    {
        InitializeComponent();
        PART_Button.Click += (_, _) => Click?.Invoke(this, new RoutedEventArgs());
        Unloaded += (_, _) => _pulseTimer?.Stop();
        UpdateVisual();
    }

    /// <summary>Raised on click (before the command executes).</summary>
    public event RoutedEventHandler? Click;

    /// <summary>Shows the muted glyph in the error colour. Rows bind <c>IsSilent</c> (muted or 0 %).</summary>
    public bool IsMuted
    {
        get => (bool)GetValue(IsMutedProperty);
        set => SetValue(IsMutedProperty, value);
    }

    /// <summary>Volume 0..1 (slider position) selecting the speaker level glyph.</summary>
    public double Volume
    {
        get => (double)GetValue(VolumeProperty);
        set => SetValue(VolumeProperty, value);
    }

    /// <summary>Microphone glyphs and texts instead of speaker ones.</summary>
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

    /// <summary>Tooltip / Narrator name for a state (exposed for tests and hosts that build their own buttons).</summary>
    public static string LabelFor(bool muted, bool isInput)
        => isInput ? (muted ? "Unmute microphone" : "Mute microphone") : (muted ? "Unmute" : "Mute");

    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((MuteButton)d).UpdateVisual();

    private static void OnIsMutedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var button = (MuteButton)d;
        button.UpdateVisual();
        button.Pulse();
    }

    private static void OnCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var button = (MuteButton)d;
        button.PART_Button.Command = button.Command;
        button.PART_Button.CommandParameter = button.CommandParameter;
    }

    private void UpdateVisual()
    {
        bool muted = IsMuted;
        bool input = IsInput;
        PART_Button.Glyph = input ? M3Glyphs.MicrophoneFor(muted) : M3Glyphs.SpeakerForVolume(Volume, muted);
        PART_Button.IsDestructive = muted;
        PART_Button.Label = LabelFor(muted, input);
    }

    /// <summary>Scale pulse on mute changes (skipped while not in the tree or with animation effects off).</summary>
    private void Pulse()
    {
        if (!IsLoaded || !M3Motion.AnimationsEnabled) return;
        M3Motion.AnimateScale(PART_Button, new Vector3(PulseScale, PulseScale, 1f), M3Motion.FastSpatial);
        if (_pulseTimer is null)
        {
            _pulseTimer = new DispatcherTimer { Interval = DesignTokens.MutePulseDuration };
            _pulseTimer.Tick += (_, _) =>
            {
                _pulseTimer.Stop();
                M3Motion.AnimateScale(PART_Button, Vector3.One, M3Motion.FastSpatial);
            };
        }
        _pulseTimer.Stop();
        _pulseTimer.Start();
    }
}
