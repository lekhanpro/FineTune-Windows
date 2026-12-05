// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Windows.Input;
using FineTune.DesignSystem;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace FineTune.Components;

/// <summary>
/// Edit Mode 1-based device priority index (spec §6 <c>EditablePriority</c>): a small capsule showing
/// <see cref="Number"/>; click to type a new position (1..<see cref="Maximum"/>), Enter / focus loss commits,
/// Esc cancels. Commits raise <see cref="NumberCommitted"/> and execute <see cref="CommitCommand"/> (parameter: int).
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

    private const int MaxDigits = 2;
    private bool _ending;

    public EditablePriority()
    {
        InitializeComponent();
        LabelHost.Tapped += OnLabelTapped;
        LabelHost.PointerEntered += (_, _) => LabelHost.Background = ThemeBrushes.Get(this, "FineTuneHoverSurfaceBrush");
        LabelHost.PointerExited += (_, _) => LabelHost.Background = ThemeBrushes.Get(this, "FineTuneBadgeBrush");
        ActualThemeChanged += (_, _) => LabelHost.Background = ThemeBrushes.Get(this, "FineTuneBadgeBrush");
        Editor.BeforeTextChanging += (s, a) => NumericEntry.FilterDigits(s, a, MaxDigits);
        Editor.KeyDown += OnEditorKeyDown;
        Editor.LostFocus += (_, _) => EndEdit(commit: true);
        UpdateLabel();
    }

    /// <summary>Raised with the committed 1-based priority (clamped to 1..Maximum).</summary>
    public event EventHandler<int>? NumberCommitted;

    /// <summary>1-based priority shown in the capsule.</summary>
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

    public void BeginEdit()
    {
        if (IsEditing || !IsEnabled) return;
        IsEditing = true;
        Editor.Text = NumericEntry.Format(Number);
        LabelHost.Visibility = Visibility.Collapsed;
        Editor.Visibility = Visibility.Visible;
        Editor.Focus(FocusState.Programmatic);
        Editor.SelectAll();
    }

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
            if (commit && NumericEntry.TryParse(text, 1, Math.Max(1, Maximum), out int value) && value != Number)
            {
                NumberCommitted?.Invoke(this, value);
                var command = CommitCommand;
                if (command?.CanExecute(value) == true) command.Execute(value);
            }
        }
        finally
        {
            _ending = false;
        }
    }

    private static void OnNumberChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((EditablePriority)d).UpdateLabel();

    private void UpdateLabel()
    {
        Label.Text = NumericEntry.Format(Number);
        AutomationProperties.SetName(LabelHost, "Priority " + Label.Text);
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
                e.Handled = true;
                break;
            case VirtualKey.Tab:
                e.Handled = true;
                EndEdit(commit: true);
                break;
        }
    }
}
