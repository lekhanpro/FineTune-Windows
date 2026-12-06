// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Globalization;
using System.Windows.Input;
using FineTune.Material;
using FineTune.Material.ColorScience;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI;

namespace FineTune.Components;

/// <summary>
/// Edit Mode 1-based device priority (upstream <c>EditablePriority</c> in <c>DeviceEditRow.swift</c>), Material 3:
/// a tabular number on a <c>surfaceContainerHighest</c> pill; hover = <c>primary</c> text + 8 % fill and a hand cursor.
/// Click, or Enter / Space / F2 while focused, opens an inline editor in the editing style. Enter / Tab commit only
/// when 1 ≤ value ≤ <see cref="Maximum"/> and the value differs from <see cref="Number"/> (out of range: nothing
/// happens); Esc and a click outside cancel. Commits raise <see cref="NumberCommitted"/> and execute
/// <see cref="CommitCommand"/> (parameter: int). Narrator: Button "Edit priority position", status "Priority N".
/// </summary>
public sealed partial class EditablePriority : UserControl
{
    public static readonly DependencyProperty NumberProperty = DependencyProperty.Register(
        nameof(Number), typeof(int), typeof(EditablePriority), new PropertyMetadata(1, OnNumberChanged));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(int), typeof(EditablePriority), new PropertyMetadata(99));

    public static readonly DependencyProperty IsEditingProperty = DependencyProperty.Register(
        nameof(IsEditing), typeof(bool), typeof(EditablePriority), new PropertyMetadata(false));

    public static readonly DependencyProperty CommitCommandProperty = DependencyProperty.Register(
        nameof(CommitCommand), typeof(ICommand), typeof(EditablePriority), new PropertyMetadata(null));

    /// <summary>Automation name / tooltip (upstream "Edit priority position").</summary>
    public const string EditLabel = "Edit priority position";

    private const int MaxDigits = 3;
    private bool _ending;
    private bool _pointerOver;

    public EditablePriority()
    {
        InitializeComponent();
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
        M3Tooltip.Set(LabelHost, EditLabel);
        LabelHost.Tapped += OnLabelTapped;
        PointerEntered += (_, _) => { _pointerOver = true; UpdateVisual(); };
        PointerExited += (_, _) => { _pointerOver = false; UpdateVisual(); };
        GotFocus += (_, _) => UpdateVisual();
        LostFocus += (_, _) => UpdateVisual();
        ActualThemeChanged += (_, _) => UpdateVisual();
        Editor.BeforeTextChanging += (s, a) => NumericEntry.FilterDigits(s, a, MaxDigits);
        Editor.KeyDown += OnEditorKeyDown;
        Editor.LostFocus += (_, _) => EndEdit(commit: false);
        Unloaded += (_, _) =>
        {
            if (IsEditing) EndEdit(commit: false);
        };
        UpdateLabel();
    }

    /// <summary>Raised with the committed 1-based priority (always 1..Maximum and different from Number).</summary>
    public event EventHandler<int>? NumberCommitted;

    /// <summary>1-based priority shown in the pill.</summary>
    public int Number
    {
        get => (int)GetValue(NumberProperty);
        set => SetValue(NumberProperty, value);
    }

    /// <summary>Largest accepted number (device count).</summary>
    public int Maximum
    {
        get => (int)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public bool IsEditing
    {
        get => (bool)GetValue(IsEditingProperty);
        private set => SetValue(IsEditingProperty, value);
    }

    public ICommand? CommitCommand
    {
        get => (ICommand?)GetValue(CommitCommandProperty);
        set => SetValue(CommitCommandProperty, value);
    }

    /// <summary>Strict parse: digits only, 1..<paramref name="maximum"/>; null otherwise (no clamping).</summary>
    public static int? ParseStrict(string? text, int maximum)
    {
        string trimmed = (text ?? string.Empty).Trim();
        if (trimmed.Length == 0 || !trimmed.All(char.IsAsciiDigit)) return null;
        if (!int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out int value)) return null;
        return value >= 1 && value <= Math.Max(1, maximum) ? value : null;
    }

    public void BeginEdit()
    {
        if (IsEditing || !IsEnabled) return;
        IsEditing = true;
        ApplyEditorColors();
        Editor.Text = Number.ToString(CultureInfo.InvariantCulture);
        LabelHost.Visibility = Visibility.Collapsed;
        Editor.Visibility = Visibility.Visible;
        Editor.Focus(FocusState.Programmatic);
        Editor.SelectAll();
    }

    public void EndEdit(bool commit, bool keepFocus = false)
    {
        if (!IsEditing || _ending) return;
        _ending = true;
        try
        {
            string text = Editor.Text;
            if (keepFocus) Focus(FocusState.Keyboard);
            IsEditing = false;
            Editor.Visibility = Visibility.Collapsed;
            LabelHost.Visibility = Visibility.Visible;
            if (commit && ParseStrict(text, Maximum) is int value && value != Number)
            {
                NumberCommitted?.Invoke(this, value);
                var command = CommitCommand;
                if (command?.CanExecute(value) == true) command.Execute(value);
            }
        }
        finally
        {
            _ending = false;
            UpdateVisual();
        }
    }

    private static void OnNumberChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((EditablePriority)d).UpdateLabel();

    private void UpdateLabel()
    {
        string old = Label.Text;
        Label.Text = Number.ToString(CultureInfo.InvariantCulture);
        UpdateVisual();
        if (old != Label.Text && AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged) &&
            FrameworkElementAutomationPeer.FromElement(this) is { } peer)
        {
            peer.RaisePropertyChangedEvent(AutomationElementIdentifiers.ItemStatusProperty, "Priority " + old, StatusText);
        }
    }

    private string StatusText => "Priority " + Label.Text;

    private void UpdateVisual()
    {
        if (Label is null) return;
        var theme = ThemeService.Current;
        bool keyboardFocus = FocusState == FocusState.Keyboard && !IsEditing;
        LabelHost.Background = _pointerOver
            ? Tint(MaterialColorRole.Primary, M3StateLayer.Hover, over: MaterialColorRole.SurfaceContainerHighest)
            : theme.GetBrush(MaterialColorRole.SurfaceContainerHighest, this);
        LabelHost.BorderBrush = keyboardFocus ? theme.GetBrush(MaterialColorRole.Secondary, this) : null;
        LabelHost.BorderThickness = new Thickness(keyboardFocus ? 2 : 0);
        Label.Foreground = theme.GetBrush(_pointerOver ? MaterialColorRole.Primary : MaterialColorRole.OnSurfaceVariant, this);
    }

    /// <summary>
    /// <paramref name="role"/> at <paramref name="opacity"/>, composited over <paramref name="over"/> when given (opaque
    /// state layer), or translucent otherwise. Contrast themes get the plain system colour.
    /// </summary>
    private Brush Tint(MaterialColorRole role, double opacity, MaterialColorRole? over = null)
    {
        var theme = ThemeService.Current;
        if (theme.IsHighContrast) return theme.GetBrush(over ?? role, this);
        bool dark = ActualTheme == ElementTheme.Dark;
        Color c = theme.GetColor(role, dark);
        double a = Math.Clamp(opacity, 0, 1);
        if (over is { } baseRole)
        {
            Color b = theme.GetColor(baseRole, dark);
            byte Mix(byte top, byte bottom) => (byte)Math.Round(top * a + bottom * (1 - a));
            return new SolidColorBrush(Color.FromArgb(255, Mix(c.R, b.R), Mix(c.G, b.G), Mix(c.B, b.B)));
        }
        return new SolidColorBrush(Color.FromArgb((byte)Math.Round(a * 255), c.R, c.G, c.B));
    }

    private void ApplyEditorColors()
    {
        var theme = ThemeService.Current;
        Brush fill = Tint(MaterialColorRole.Primary, 0.12);
        Brush border = Tint(MaterialColorRole.Primary, 0.40);
        Brush text = theme.GetBrush(MaterialColorRole.Primary, this);
        Editor.Background = fill;
        Editor.BorderBrush = border;
        Editor.Foreground = text;
        Editor.SelectionHighlightColor = theme.GetBrush(MaterialColorRole.Primary, this);
        foreach (string key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused" })
        {
            Editor.Resources[key] = fill;
        }
        foreach (string key in new[] { "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused" })
        {
            Editor.Resources[key] = border;
        }
        foreach (string key in new[] { "TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused" })
        {
            Editor.Resources[key] = text;
        }
        Editor.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(1);
    }

    private void OnLabelTapped(object sender, TappedRoutedEventArgs e)
    {
        e.Handled = true;
        BeginEdit();
    }

    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        if (!IsEditing && IsEnabled && ReferenceEquals(e.OriginalSource, this) &&
            e.Key is VirtualKey.Enter or VirtualKey.Space or VirtualKey.F2)
        {
            e.Handled = true;
            BeginEdit();
            return;
        }
        base.OnKeyDown(e);
    }

    private void OnEditorKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Enter:
            case VirtualKey.Tab:
                e.Handled = true;
                EndEdit(commit: true, keepFocus: true);
                break;
            case VirtualKey.Escape:
                e.Handled = true;
                EndEdit(commit: false, keepFocus: true);
                break;
            case VirtualKey.Up:
            case VirtualKey.Down:
                e.Handled = true;
                break;
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new EditablePriorityAutomationPeer(this);

    private sealed partial class EditablePriorityAutomationPeer : FrameworkElementAutomationPeer, IInvokeProvider
    {
        public EditablePriorityAutomationPeer(EditablePriority owner) : base(owner) { }

        private EditablePriority Control => (EditablePriority)Owner;

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;

        protected override string GetClassNameCore() => nameof(EditablePriority);

        protected override string GetNameCore()
        {
            string name = base.GetNameCore();
            return string.IsNullOrEmpty(name) ? EditLabel : name;
        }

        protected override string GetItemStatusCore() => Control.StatusText;

        protected override object GetPatternCore(PatternInterface patternInterface)
            => patternInterface == PatternInterface.Invoke ? this : base.GetPatternCore(patternInterface);

        public void Invoke()
        {
            if (Control.IsEnabled) Control.BeginEdit();
        }
    }
}
