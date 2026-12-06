// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Material;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FineTune.Components;

/// <summary>
/// AppRow overflow-menu entry "Record this app" ↔ "Stop recording" (feature hook for the popup's AppRow).
/// Executes <see cref="RecorderViewModel.ToggleAppRecordingCommand"/> with <see cref="App"/> as parameter and keeps its
/// text / icon in sync while the menu is open. Hidden when no recorder is available.
/// </summary>
/// <example>
/// <code>
/// &lt;MenuFlyout&gt;
///   &lt;c:RecorderAppMenuItem App="{x:Bind ViewModel, Mode=OneWay}" /&gt;
/// &lt;/MenuFlyout&gt;
/// </code>
/// </example>
public sealed partial class RecorderAppMenuItem : MenuFlyoutItem
{
    public static readonly DependencyProperty AppProperty = DependencyProperty.Register(
        nameof(App), typeof(object), typeof(RecorderAppMenuItem), new PropertyMetadata(null, (d, _) => ((RecorderAppMenuItem)d).Refresh()));

    public static readonly DependencyProperty RecorderProperty = DependencyProperty.Register(
        nameof(Recorder), typeof(RecorderViewModel), typeof(RecorderAppMenuItem), new PropertyMetadata(null, (d, _) => ((RecorderAppMenuItem)d).OnRecorderChanged()));

    private RecorderViewModel? _subscribed;

    public RecorderAppMenuItem()
    {
        if (M3Resources.FindStyle(M3Menu.ItemStyleKey) is { } style) Style = style;
        Loaded += (_, _) =>
        {
            Subscribe();
            Refresh();
        };
        Unloaded += (_, _) => Unsubscribe();
        Refresh();
    }

    /// <summary>The row's <see cref="AppRowViewModel"/>, an <c>AudioApp</c>, or an app id string.</summary>
    public object? App
    {
        get => GetValue(AppProperty);
        set => SetValue(AppProperty, value);
    }

    /// <summary>Recorder (null = <see cref="RecorderViewModel.Shared"/>).</summary>
    public RecorderViewModel? Recorder
    {
        get => (RecorderViewModel?)GetValue(RecorderProperty);
        set => SetValue(RecorderProperty, value);
    }

    private RecorderViewModel? EffectiveRecorder => Recorder ?? RecorderViewModel.Shared;

    /// <summary>Re-reads the recording state (called on load and when the owning menu opens).</summary>
    public void Refresh()
    {
        var vm = EffectiveRecorder;
        bool resolved = RecorderViewModel.TryResolveApp(App, out string appId, out string? name);
        Visibility = vm is null || !resolved ? Visibility.Collapsed : Visibility.Visible;
        if (vm is null || !resolved)
        {
            Command = null;
            return;
        }
        bool recording = vm.IsRecordingApp(appId);
        Text = vm.MenuTextFor(appId);
        Icon = M3Menu.Icon(vm.MenuGlyphFor(appId), filled: true);
        // Parameter first: CanExecute is evaluated when Command is assigned.
        CommandParameter = App;
        Command = vm.ToggleAppRecordingCommand;
        AutomationProperties.SetName(this, recording
            ? $"Stop recording {name ?? appId}"
            : $"Record {name ?? appId}");
        ToolTipService.SetToolTip(this, recording ? null : $"Saves a WAV file to {vm.OutputFolder}");
    }

    private void OnRecorderChanged()
    {
        if (IsLoaded)
        {
            Unsubscribe();
            Subscribe();
        }
        Refresh();
    }

    private void Subscribe()
    {
        var vm = EffectiveRecorder;
        if (vm is null || ReferenceEquals(vm, _subscribed)) return;
        Unsubscribe();
        _subscribed = vm;
        _subscribed.AppRecordingChanged += OnAppRecordingChanged;
    }

    private void Unsubscribe()
    {
        if (_subscribed is not null) _subscribed.AppRecordingChanged -= OnAppRecordingChanged;
        _subscribed = null;
    }

    private void OnAppRecordingChanged(object? sender, string appId) => Refresh();
}
