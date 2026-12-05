// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Windows.Input;
using FineTune.DesignSystem;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace FineTune.Components;

/// <summary>
/// Click-to-type percentage label (spec §6 <c>EditablePercentage</c>, 0–100 %). Shows <see cref="DisplayText"/>
/// (e.g. the keyboard digit buffer) or "<see cref="Percent"/>%". Clicking swaps in a text box: Enter or focus loss
/// commits (clamped to <see cref="Minimum"/>..<see cref="Maximum"/>), Esc cancels. Commits raise
/// <see cref="PercentCommitted"/> and execute <see cref="CommitCommand"/> (parameter: int).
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

    public static readonly DependencyProperty IsEditingProperty = DependencyProperty.Register(
        nameof(IsEditing), typeof(bool), typeof(EditablePercentage), new PropertyMetadata(false));

    public static readonly DependencyProperty CommitCommandProperty = DependencyProperty.Register(
        nameof(CommitCommand), typeof(ICommand), typeof(EditablePercentage), new PropertyMetadata(null));

    private const int MaxDigits = 3;
    private bool _ending;

    public EditablePercentage()
    {
        InitializeComponent();
        LabelHost.Tapped += OnLabelTapped;
        LabelHost.PointerEntered += (_, _) => LabelHost.Background = ThemeBrushes.Get(this, "FineTuneHoverSurfaceBrush");
        LabelHost.PointerExited += (_, _) => LabelHost.Background = ThemeBrushes.Get(this, "FineTuneClearBrush");
        Editor.BeforeTextChanging += (s, a) => NumericEntry.FilterDigits(s, a, MaxDigits);
        Editor.KeyDown += OnEditorKeyDown;
        Editor.LostFocus += OnEditorLostFocus;
        UpdateLabel();
    }

    /// <summary>Raised with the committed (clamped) percentage.</summary>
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

    /// <summary>Dims the label (muted row).</summary>
    public bool IsMuted
    {
        get => (bool)GetValue(IsMutedProperty);
        set => SetValue(IsMutedProperty, value);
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

    /// <summary>Opens the editor programmatically (e.g. from a context action).</summary>
    public void BeginEdit()
    {
        if (IsEditing || !IsEnabled) return;
        IsEditing = true;
        Editor.Text = NumericEntry.Format(Math.Clamp(Percent, Minimum, Maximum));
        LabelHost.Visibility = Visibility.Collapsed;
        Editor.Visibility = Visibility.Visible;
        Editor.Focus(FocusState.Programmatic);
        Editor.SelectAll();
    }

    /// <summary>Closes the editor; commits the typed value when <paramref name="commit"/> is true.</summary>
    public void EndEdit(bool commit)
    {
        if (!IsEditing || _ending) return;
        _ending = true;
        try
        {
            string text = Editor.Text;
            IsEditing = false;
            Editor.Visibility = Visibility.Collapsed;
            LabelHost.Visibility = Visibility.Visible;
            if (commit && NumericEntry.TryParse(text, Minimum, Maximum, out int value))
            {
                PercentCommitted?.Invoke(this, value);
                var command = CommitCommand;
                if (command?.CanExecute(value) == true) command.Execute(value);
            }
        }
        finally
        {
            _ending = false;
        }
    }

    private static void OnDisplayChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((EditablePercentage)d).UpdateLabel();

    private void UpdateLabel()
    {
        string? display = DisplayText;
        Label.Text = string.IsNullOrEmpty(display) ? XamlHelpers.Percent(Percent) : display;
        Label.Opacity = IsMuted ? DesignTokens.InactiveOpacity : 1.0;
    }

    private void OnLabelTapped(object sender, TappedRoutedEventArgs e)
    {
        e.Handled = true;
        BeginEdit();
    }

    private void OnEditorKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Enter:
                e.Handled = true;
                EndEdit(commit: true);
                break;
            case VirtualKey.Escape:
                e.Handled = true;
                EndEdit(commit: false);
                break;
            case VirtualKey.Up:
            case VirtualKey.Down:
            case VirtualKey.Tab:
                // Keep popup navigation keys inside the editor while typing.
                e.Handled = true;
                if (e.Key == VirtualKey.Tab) EndEdit(commit: true);
                break;
        }
    }

    private void OnEditorLostFocus(object sender, RoutedEventArgs e) => EndEdit(commit: true);
}
