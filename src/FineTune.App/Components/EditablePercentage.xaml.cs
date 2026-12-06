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
/// Click-to-type percentage label (upstream <c>EditablePercentage</c>, 0–100 %), Material 3 styled.
/// Shows <see cref="DisplayText"/> (e.g. the keyboard digit buffer "7%") or "<see cref="Percent"/>%" in tabular
/// figures. Hover: <c>primary</c> 8 % fill, <c>onSurface</c> text and a hand cursor. Clicking, or Enter / Space / F2
/// while focused, swaps in an inline editor (pre-filled, all selected) in the editing style (<c>primary</c> text,
/// 12 % fill, 40 % border). <b>Enter</b> (and Tab) commit only a value inside <see cref="Minimum"/>..<see cref="Maximum"/>;
/// out-of-range input is rejected (value unchanged), "%" is ignored. <b>Esc or a click outside cancels.</b> After a
/// keyboard-ended edit the label keeps keyboard focus. <see cref="IsKeyboardEntry"/> (rows bind <c>HasDigitBuffer</c>)
/// shows the editing style for the popup-owned digit buffer. Commits raise <see cref="PercentCommitted"/> and execute
/// <see cref="CommitCommand"/> (parameter: int). Narrator: Button "Edit volume percentage" with the value as status.
/// </summary>
public sealed partial class EditablePercentage : UserControl
{
    public static readonly DependencyProperty PercentProperty = DependencyProperty.Register(
        nameof(Percent), typeof(int), typeof(EditablePercentage), new PropertyMetadata(0, OnDisplayChanged));

    public static readonly DependencyProperty DisplayTextProperty = DependencyProperty.Register(
        nameof(DisplayText), typeof(string), typeof(EditablePercentage), new PropertyMetadata(null, OnDisplayChanged));

    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum), typeof(int), typeof(EditablePercentage), new PropertyMetadata(0));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(int), typeof(EditablePercentage), new PropertyMetadata(100));

    public static readonly DependencyProperty IsMutedProperty = DependencyProperty.Register(
        nameof(IsMuted), typeof(bool), typeof(EditablePercentage), new PropertyMetadata(false, OnDisplayChanged));

    public static readonly DependencyProperty IsKeyboardEntryProperty = DependencyProperty.Register(
        nameof(IsKeyboardEntry), typeof(bool), typeof(EditablePercentage), new PropertyMetadata(false, OnDisplayChanged));

    public static readonly DependencyProperty IsEditingProperty = DependencyProperty.Register(
        nameof(IsEditing), typeof(bool), typeof(EditablePercentage), new PropertyMetadata(false));

    public static readonly DependencyProperty CommitCommandProperty = DependencyProperty.Register(
        nameof(CommitCommand), typeof(ICommand), typeof(EditablePercentage), new PropertyMetadata(null));

    /// <summary>Default automation name / tooltip (upstream accessibility label).</summary>
    public const string EditLabel = "Edit volume percentage";

    /// <summary>Control width (fits "100%" in label-medium tabular figures plus the pill padding).</summary>
    public const double ControlWidth = 44;

    /// <summary>Upstream accepts up to 4 typed digits (values above the maximum are rejected at commit).</summary>
    private const int MaxDigits = 4;

    /// <summary>Opacity of the label while the row is silent (muted or 0 %).</summary>
    private const double MutedLabelOpacity = 0.6;

    private bool _ending;
    private bool _pointerOver;
    private bool _themeSubscribed;

    public EditablePercentage()
    {
        InitializeComponent();
        Width = ControlWidth;
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
        M3Tooltip.Set(LabelHost, EditLabel);

        LabelHost.Tapped += OnLabelTapped;
        PointerEntered += (_, _) => { _pointerOver = true; UpdateLabel(); };
        PointerExited += (_, _) => { _pointerOver = false; UpdateLabel(); };
        GotFocus += (_, _) => UpdateLabel();
        LostFocus += (_, _) => UpdateLabel();
        Editor.BeforeTextChanging += (s, a) => NumericEntry.FilterDigits(s, a, MaxDigits);
        Editor.KeyDown += OnEditorKeyDown;
        Editor.LostFocus += OnEditorLostFocus;
        ActualThemeChanged += (_, _) => UpdateLabel();
        Loaded += (_, _) =>
        {
            if (!_themeSubscribed)
            {
                ThemeService.Current.ThemeChanged += OnThemeChanged;
                _themeSubscribed = true;
            }
            UpdateLabel();
        };
        Unloaded += (_, _) =>
        {
            if (_themeSubscribed)
            {
                ThemeService.Current.ThemeChanged -= OnThemeChanged;
                _themeSubscribed = false;
            }
            if (IsEditing) EndEdit(commit: false);
        };
        UpdateLabel();
    }

    /// <summary>Raised with the committed percentage (always inside Minimum..Maximum).</summary>
    public event EventHandler<int>? PercentCommitted;

    public int Percent
    {
        get => (int)GetValue(PercentProperty);
        set => SetValue(PercentProperty, value);
    }

    /// <summary>Overrides the label text (row <c>PercentText</c>: "75%" or the digit buffer). Null/empty → "Percent%".</summary>
    public string? DisplayText
    {
        get => (string?)GetValue(DisplayTextProperty);
        set => SetValue(DisplayTextProperty, value);
    }

    public int Minimum
    {
        get => (int)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public int Maximum
    {
        get => (int)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    /// <summary>Dims the label (rows bind <c>IsSilent</c>: muted or 0 %).</summary>
    public bool IsMuted
    {
        get => (bool)GetValue(IsMutedProperty);
        set => SetValue(IsMutedProperty, value);
    }

    /// <summary>The popup's keyboard digit buffer is active for this row: draw the label in the editing style.</summary>
    public bool IsKeyboardEntry
    {
        get => (bool)GetValue(IsKeyboardEntryProperty);
        set => SetValue(IsKeyboardEntryProperty, value);
    }

    /// <summary>True while the text box is shown (set by the control).</summary>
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

    /// <summary>Text currently shown by the label ("75%").</summary>
    public string LabelText => Label.Text;

    /// <summary>
    /// Strict parse of typed text: digits with an optional trailing "%"; null when empty, malformed or outside
    /// <paramref name="minimum"/>..<paramref name="maximum"/> (upstream rejects instead of clamping).
    /// </summary>
    public static int? ParseStrict(string? text, int minimum, int maximum)
    {
        string trimmed = (text ?? string.Empty).Trim();
        if (trimmed.EndsWith('%')) trimmed = trimmed[..^1].TrimEnd();
        if (trimmed.Length == 0 || !trimmed.All(char.IsAsciiDigit)) return null;
        if (!int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out int value)) return null;
        int lo = Math.Min(minimum, maximum);
        int hi = Math.Max(minimum, maximum);
        return value < lo || value > hi ? null : value;
    }

    /// <summary>Opens the editor programmatically (e.g. from a context action).</summary>
    public void BeginEdit()
    {
        if (IsEditing || !IsEnabled) return;
        IsEditing = true;
        ApplyEditorColors();
        Editor.Text = Math.Clamp(Percent, Math.Min(Minimum, Maximum), Math.Max(Minimum, Maximum)).ToString(CultureInfo.InvariantCulture);
        LabelHost.Visibility = Visibility.Collapsed;
        Editor.Visibility = Visibility.Visible;
        Editor.Focus(FocusState.Programmatic);
        Editor.SelectAll();
    }

    /// <summary>
    /// Closes the editor; commits the typed value when <paramref name="commit"/> is true and it is in range.
    /// <paramref name="keepFocus"/> moves keyboard focus back onto the label (keyboard-ended edits).
    /// </summary>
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
            if (commit && ParseStrict(text, Minimum, Maximum) is int value)
            {
                PercentCommitted?.Invoke(this, value);
                var command = CommitCommand;
                if (command?.CanExecute(value) == true) command.Execute(value);
            }
        }
        finally
        {
            _ending = false;
            UpdateLabel();
        }
    }

    private static void OnDisplayChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((EditablePercentage)d).UpdateLabel();

    private void OnThemeChanged(object? sender, ThemeChangedEventArgs e) => UpdateLabel();

    private void UpdateLabel()
    {
        if (Label is null) return;
        string? display = DisplayText;
        string text = string.IsNullOrEmpty(display) ? Percent.ToString(CultureInfo.InvariantCulture) + "%" : display;
        bool changed = Label.Text != text;
        Label.Text = text;

        var theme = ThemeService.Current;
        bool editingStyle = IsKeyboardEntry;
        bool keyboardFocus = FocusState == FocusState.Keyboard && !IsEditing;
        if (editingStyle)
        {
            LabelHost.Background = Tint(MaterialColorRole.Primary, 0.12);
            LabelHost.BorderBrush = Tint(MaterialColorRole.Primary, 0.40);
            Label.Foreground = theme.GetBrush(MaterialColorRole.Primary, this);
        }
        else
        {
            LabelHost.Background = _pointerOver ? Tint(MaterialColorRole.Primary, M3StateLayer.Hover) : Transparent;
            LabelHost.BorderBrush = keyboardFocus ? theme.GetBrush(MaterialColorRole.Secondary, this) : Transparent;
            Label.Foreground = theme.GetBrush(_pointerOver ? MaterialColorRole.OnSurface : MaterialColorRole.OnSurfaceVariant, this);
        }
        LabelHost.BorderThickness = new Thickness(keyboardFocus && !editingStyle ? 2 : 1);
        Label.Opacity = IsMuted && !editingStyle ? MutedLabelOpacity : 1.0;

        if (changed && AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged) &&
            FrameworkElementAutomationPeer.FromElement(this) is { } peer)
        {
            peer.RaisePropertyChangedEvent(AutomationElementIdentifiers.ItemStatusProperty, string.Empty, text);
        }
    }

    private static SolidColorBrush Transparent { get; } = new(Microsoft.UI.Colors.Transparent);

    /// <summary><paramref name="role"/> at <paramref name="opacity"/> (system colour in contrast themes).</summary>
    private Brush Tint(MaterialColorRole role, double opacity)
    {
        var theme = ThemeService.Current;
        if (theme.IsHighContrast) return theme.GetBrush(role, this);
        Color c = theme.GetColor(role, ActualTheme == ElementTheme.Dark);
        return new SolidColorBrush(Color.FromArgb((byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255), c.R, c.G, c.B));
    }

    /// <summary>M3 editing style for the inline TextBox, also through its lightweight-styling resources.</summary>
    private void ApplyEditorColors()
    {
        var theme = ThemeService.Current;
        Brush fill = Tint(MaterialColorRole.Primary, 0.12);
        Brush border = Tint(MaterialColorRole.Primary, 0.40);
        Brush text = theme.GetBrush(MaterialColorRole.Primary, this);
        Brush caret = theme.GetBrush(MaterialColorRole.Primary, this);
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
        Editor.Resources["TextControlButtonForeground"] = caret;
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
                // Keep popup navigation keys inside the editor while typing.
                e.Handled = true;
                break;
        }
    }

    /// <summary>Click outside / focus moved away: cancel (upstream ClickOutsideCoordinator), never commit.</summary>
    private void OnEditorLostFocus(object sender, RoutedEventArgs e) => EndEdit(commit: false);

    protected override AutomationPeer OnCreateAutomationPeer() => new EditablePercentageAutomationPeer(this);

    /// <summary>Button + Invoke ("Edit volume percentage"); the shown value is the item status.</summary>
    private sealed partial class EditablePercentageAutomationPeer : FrameworkElementAutomationPeer, IInvokeProvider
    {
        public EditablePercentageAutomationPeer(EditablePercentage owner) : base(owner) { }

        private EditablePercentage Control => (EditablePercentage)Owner;

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;

        protected override string GetClassNameCore() => nameof(EditablePercentage);

        protected override string GetNameCore()
        {
            string name = base.GetNameCore();
            return string.IsNullOrEmpty(name) ? EditLabel : name;
        }

        protected override string GetItemStatusCore() => Control.LabelText;

        protected override string GetHelpTextCore()
        {
            string help = base.GetHelpTextCore();
            return string.IsNullOrEmpty(help) ? Control.LabelText : help;
        }

        protected override object GetPatternCore(PatternInterface patternInterface)
            => patternInterface == PatternInterface.Invoke ? this : base.GetPatternCore(patternInterface);

        public void Invoke()
        {
            if (Control.IsEnabled) Control.BeginEdit();
        }
    }
}
