// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Interop;
using FineTune.Material;
using FineTune.Material.ColorScience;
using FineTune.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace FineTune.Components;

/// <summary>
/// Global-shortcut recorder (Settings → Shortcuts → Hotkeys). Click (or Enter/Space) starts recording; the next
/// key pressed together with Ctrl / Alt / Shift / Win becomes the shortcut. F1–F24, Pause and media keys may be
/// used alone. Esc cancels, Backspace / Delete (without modifiers) clears, focus loss cancels.
/// The control never writes <see cref="Shortcut"/> itself: it raises <see cref="ShortcutRecorded"/> /
/// <see cref="ShortcutCleared"/> and the owner updates the bound value.
/// </summary>
public sealed partial class HotkeyRecorder : UserControl
{
    private const int VkBack = 0x08;
    private const int VkEscape = 0x1B;
    private const int VkDelete = 0x2E;
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkMenu = 0x12;
    private const int VkLWin = 0x5B;
    private const int VkRWin = 0x5C;

    public static readonly DependencyProperty ShortcutProperty = DependencyProperty.Register(
        nameof(Shortcut), typeof(KeyBinding), typeof(HotkeyRecorder), new PropertyMetadata(null, OnShortcutChanged));

    public static readonly DependencyProperty PlaceholderTextProperty = DependencyProperty.Register(
        nameof(PlaceholderText), typeof(string), typeof(HotkeyRecorder), new PropertyMetadata("Record Shortcut", OnShortcutChanged));

    public static readonly DependencyProperty AccessibleNameProperty = DependencyProperty.Register(
        nameof(AccessibleName), typeof(string), typeof(HotkeyRecorder), new PropertyMetadata(string.Empty, OnAccessibleNameChanged));

    private bool _isRecording;
    private HotkeyModifiers _liveModifiers;

    public HotkeyRecorder()
    {
        InitializeComponent();
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewKeyUp += OnPreviewKeyUp;
        Loaded += (_, _) => UpdateVisuals();
        Unloaded += (_, _) => StopRecording();
        ActualThemeChanged += (_, _) => UpdateVisuals();
    }

    /// <summary>The current binding (null = not set). Bind OneWay from the view model.</summary>
    public KeyBinding? Shortcut
    {
        get => (KeyBinding?)GetValue(ShortcutProperty);
        set => SetValue(ShortcutProperty, value);
    }

    /// <summary>Text shown when no shortcut is set.</summary>
    public string PlaceholderText
    {
        get => (string)GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    /// <summary>Name read by screen readers ("Toggle FineTune Popup shortcut").</summary>
    public string AccessibleName
    {
        get => (string)GetValue(AccessibleNameProperty);
        set => SetValue(AccessibleNameProperty, value);
    }

    public bool IsRecording => _isRecording;

    /// <summary>A valid key combination was pressed while recording.</summary>
    public event EventHandler<KeyBinding>? ShortcutRecorded;

    /// <summary>The clear button (or Backspace/Delete while recording) was used.</summary>
    public event EventHandler? ShortcutCleared;

    /// <summary>Recording started: the owner should suspend global hotkeys so keys reach this control.</summary>
    public event EventHandler? RecordingStarted;

    /// <summary>Recording ended (recorded, cancelled, focus lost or unloaded).</summary>
    public event EventHandler? RecordingStopped;

    /// <summary>Starts capturing keys and focuses the recorder.</summary>
    public void StartRecording()
    {
        if (_isRecording) return;
        _isRecording = true;
        _liveModifiers = HotkeyModifiers.None;
        HideHint();
        UpdateVisuals();
        RecordButton.Focus(FocusState.Programmatic);
        RecordingStarted?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Stops capturing keys without changing the shortcut.</summary>
    public void StopRecording()
    {
        if (!_isRecording) return;
        _isRecording = false;
        _liveModifiers = HotkeyModifiers.None;
        UpdateVisuals();
        RecordingStopped?.Invoke(this, EventArgs.Empty);
    }

    private static void OnShortcutChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((HotkeyRecorder)d).UpdateVisuals();

    private static void OnAccessibleNameChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var self = (HotkeyRecorder)d;
        string name = e.NewValue as string ?? string.Empty;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(self.RecordButton, string.IsNullOrEmpty(name) ? "Record shortcut" : name);
        // M3IconButton: Label is both the automation name and the M3 tooltip.
        self.ClearButton.Label = string.IsNullOrEmpty(name) ? "Clear shortcut" : "Clear " + name;
    }

    private void OnRecordClick(object sender, RoutedEventArgs e)
    {
        if (_isRecording) StopRecording();
        else StartRecording();
    }

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        StopRecording();
        HideHint();
        ShortcutCleared?.Invoke(this, EventArgs.Empty);
    }

    private void OnRecordButtonLostFocus(object sender, RoutedEventArgs e) => StopRecording();

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!_isRecording) return;
        e.Handled = true;

        int vk = (int)e.Key;
        if (vk == (int)VirtualKey.None) return;
        var modifiers = CurrentModifiers();

        if (KeyBinding.IsModifierKey(vk) || vk is VkLWin or VkRWin)
        {
            _liveModifiers = modifiers | ModifierForKey(vk);
            UpdateVisuals();
            return;
        }

        if (modifiers == HotkeyModifiers.None)
        {
            if (vk == VkEscape)
            {
                StopRecording();
                return;
            }
            if (vk is VkBack or VkDelete)
            {
                StopRecording();
                ShortcutCleared?.Invoke(this, EventArgs.Empty);
                return;
            }
        }

        var binding = new KeyBinding(modifiers, vk);
        if (!binding.IsValid)
        {
            ShowHint("Add Ctrl, Alt, Shift or Win — only F-keys, Pause and media keys work alone.");
            _liveModifiers = HotkeyModifiers.None;
            UpdateVisuals();
            return;
        }

        HideHint();
        StopRecording();
        ShortcutRecorded?.Invoke(this, binding);
    }

    private void OnPreviewKeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (!_isRecording) return;
        // Swallow key-ups so Space / Enter do not click the button while recording.
        e.Handled = true;
        int vk = (int)e.Key;
        if (KeyBinding.IsModifierKey(vk) || vk is VkLWin or VkRWin)
        {
            _liveModifiers = CurrentModifiers() & ~ModifierForKey(vk);
            UpdateVisuals();
        }
    }

    private static HotkeyModifiers CurrentModifiers()
    {
        var m = HotkeyModifiers.None;
        if (Win32.IsKeyDown(VkControl)) m |= HotkeyModifiers.Control;
        if (Win32.IsKeyDown(VkMenu)) m |= HotkeyModifiers.Alt;
        if (Win32.IsKeyDown(VkShift)) m |= HotkeyModifiers.Shift;
        if (Win32.IsKeyDown(VkLWin) || Win32.IsKeyDown(VkRWin)) m |= HotkeyModifiers.Windows;
        return m;
    }

    private static HotkeyModifiers ModifierForKey(int vk) => vk switch
    {
        VkControl or 0xA2 or 0xA3 => HotkeyModifiers.Control,
        VkMenu or 0xA4 or 0xA5 => HotkeyModifiers.Alt,
        VkShift or 0xA0 or 0xA1 => HotkeyModifiers.Shift,
        VkLWin or VkRWin => HotkeyModifiers.Windows,
        _ => HotkeyModifiers.None,
    };

    private void ShowHint(string text)
    {
        HintLabel.Text = text;
        VisualStateManager.GoToState(this, "HintVisible", true);
    }

    private void HideHint() => VisualStateManager.GoToState(this, "HintHidden", true);

    private void UpdateVisuals()
    {
        if (RecordButton is null) return;
        KeyCapsPanel.Children.Clear();
        IReadOnlyList<string> caps;
        string placeholder;

        if (_isRecording)
        {
            caps = ModifierCaps(_liveModifiers);
            placeholder = caps.Count == 0 ? "Press a shortcut…  (Esc to cancel)" : string.Empty;
        }
        else if (Shortcut is { } binding)
        {
            caps = binding.KeyCaps;
            placeholder = string.Empty;
        }
        else
        {
            caps = Array.Empty<string>();
            placeholder = string.IsNullOrEmpty(PlaceholderText) ? "Record Shortcut" : PlaceholderText;
        }

        foreach (var cap in caps) KeyCapsPanel.Children.Add(CreateKeyCap(cap));
        PlaceholderLabel.Text = placeholder;
        PlaceholderLabel.Visibility = string.IsNullOrEmpty(placeholder) ? Visibility.Collapsed : Visibility.Visible;
        ClearButton.IsEnabled = Shortcut is not null;
        ToolTipService.SetToolTip(RecordButton, _isRecording ? "Press the new shortcut, Esc to cancel" : Shortcut is null ? "Click to record a shortcut" : "Click to record a different shortcut");
        // Narrator: the button name is the row ("Toggle FineTune Popup shortcut"); the help text carries the value.
        AutomationProperties.SetHelpText(RecordButton, _isRecording
            ? "Recording. Press the new key combination, or Escape to cancel."
            : Shortcut is { } current
                ? "Current shortcut " + string.Join(" + ", current.KeyCaps) + ". Press Enter to record a different shortcut."
                : "No shortcut set. Press Enter to record one.");
        VisualStateManager.GoToState(this, _isRecording ? "Recording" : "Idle", true);
    }

    private static IReadOnlyList<string> ModifierCaps(HotkeyModifiers m)
    {
        var caps = new List<string>(4);
        if (m.HasFlag(HotkeyModifiers.Control)) caps.Add("Ctrl");
        if (m.HasFlag(HotkeyModifiers.Alt)) caps.Add("Alt");
        if (m.HasFlag(HotkeyModifiers.Shift)) caps.Add("Shift");
        if (m.HasFlag(HotkeyModifiers.Windows)) caps.Add("Win");
        return caps;
    }

    private Border CreateKeyCap(string text)
    {
        var label = new TextBlock
        {
            Text = text,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (Application.Current?.Resources.TryGetValue("M3LabelLarge", out var textStyle) == true && textStyle is Style labelStyle)
            label.Style = labelStyle;
        label.Foreground = ThemeService.Current.GetBrush(MaterialColorRole.OnSecondaryContainer, this);
        var cap = new Border { Child = label };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(cap, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        if (Resources.TryGetValue("KeyCapBorderStyle", out var style) && style is Style capStyle) cap.Style = capStyle;
        return cap;
    }
}
