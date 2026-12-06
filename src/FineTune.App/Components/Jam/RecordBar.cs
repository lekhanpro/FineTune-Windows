// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using FineTune.Material;
using FineTune.Material.ColorScience;
using FineTune.ViewModels.JamRoom;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace FineTune.Components.Jam;

/// <summary>
/// Jam Room record bar (Material 3 Expressive): an <see cref="M3Fab"/> whose record dot shape-morphs into a stop
/// square while recording (default-spatial spring; the count-in beats replace it while counting in), status line,
/// elapsed time in tabular figures, an <see cref="M3WavyProgress"/> that waves while a file is written, the record
/// source selector (Input / Backing / Mix, connected segmented group) and "Open folder" / "Open last recording".
/// Wide (≥ <see cref="WideLayoutMinWidth"/>): one row; narrow (popup): the source selector moves to a second row.
/// <para>Parameterless for <c>JamTabView</c>: the bar follows its inherited DataContext (the
/// <see cref="JamRoomViewModel"/>) and binds to the room's shared <see cref="RecordBarViewModel"/>; or set
/// <see cref="ViewModel"/> / <see cref="Room"/> explicitly.</para>
/// </summary>
public sealed partial class RecordBar : UserControl
{
    /// <summary>Width from which the bar lays out in a single row.</summary>
    public const double WideLayoutMinWidth = 560;

    private const double DotSize = 22;
    private const double StopSize = 20;
    private const double StopRadius = 4;

    private readonly M3Card _card;
    private readonly Grid _layout;
    private readonly M3Fab _fab;
    private readonly Border _dot;
    private readonly TextBlock _countIn;
    private readonly M3SpringValue _morph;
    private readonly TextBlock _statusText;
    private readonly TextBlock _elapsed;
    private readonly M3WavyProgress _progress;
    private readonly StackPanel _sourcePanel;
    private readonly TextBlock _sourceLabel;
    private readonly M3SegmentedButtonGroup _source;
    private readonly M3IconButton _openLast;
    private readonly M3IconButton _openFolder;
    private readonly StackPanel _actions;

    private RecordBarViewModel? _vm;
    private RecordBarViewModel? _explicitVm;
    private bool _attached;
    private bool _syncing;
    private bool? _wide;

    public RecordBar()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch;
        IsTabStop = false;
        AutomationProperties.SetName(this, "Recording");

        // ---- record / stop FAB with the morphing dot
        _fab = new M3Fab
        {
            Size = M3FabSize.Regular,
            ColorStyle = M3FabColor.Surface,
            Label = "Record",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetHelpText(_fab, "Records a WAV file into the recordings folder. Ctrl+R in the Jam Room window.");
        _dot = new Border
        {
            Width = DotSize,
            Height = DotSize,
            CornerRadius = new CornerRadius(DotSize / 2),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        _countIn = M3Typography.Create(M3TypeRole.TitleLarge, string.Empty, emphasized: true, tabular: true);
        _countIn.HorizontalAlignment = HorizontalAlignment.Center;
        _countIn.VerticalAlignment = VerticalAlignment.Center;
        _countIn.TextTrimming = TextTrimming.None;
        _countIn.IsHitTestVisible = false;
        _countIn.Visibility = Visibility.Collapsed;
        AutomationProperties.SetAccessibilityView(_dot, AccessibilityView.Raw);
        AutomationProperties.SetAccessibilityView(_countIn, AccessibilityView.Raw);
        var fabHost = new Grid { VerticalAlignment = VerticalAlignment.Center };
        fabHost.Children.Add(_fab);
        fabHost.Children.Add(_dot);
        fabHost.Children.Add(_countIn);
        // 0 = record dot (circle), 1 = stop square.
        _morph = new M3SpringValue(0, M3Motion.DefaultSpatial, ApplyMorph);
        _fab.Click += (_, _) => _vm?.ToggleRecord();

        // ---- status · elapsed · wavy progress
        _statusText = M3Typography.Create(M3TypeRole.LabelLarge, string.Empty);
        _elapsed = M3Typography.Create(M3TypeRole.TitleLarge, "00:00", emphasized: true, tabular: true);
        _elapsed.TextTrimming = TextTrimming.None;
        _elapsed.HorizontalAlignment = HorizontalAlignment.Right;
        AutomationProperties.SetName(_elapsed, "Elapsed 00:00");
        var textRow = MetronomeCard.Columns(_statusText, null, _elapsed, starColumn: 0);
        _statusText.VerticalAlignment = VerticalAlignment.Center;
        _statusText.Margin = new Thickness(0, 0, 8, 0);
        _progress = new M3WavyProgress
        {
            Maximum = 1,
            Value = 0,
            IsWavy = false,
            ActiveRole = MaterialColorRole.Error,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 6, 0, 0),
        };
        AutomationProperties.SetName(_progress, "Recording progress within the current minute");
        var centre = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 8, 0) };
        centre.Children.Add(textRow);
        centre.Children.Add(_progress);

        // ---- source selector
        _sourceLabel = M3Typography.Create(M3TypeRole.LabelMedium, "Record");
        AutomationProperties.SetAccessibilityView(_sourceLabel, AccessibilityView.Raw);
        _source = new M3SegmentedButtonGroup { SegmentHeight = 32, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(_source, "Record source");
        _source.SelectionChanged += (_, e) =>
        {
            if (_syncing || _vm is null) return;
            if (e.SelectedIndex >= 0) _vm.SourceIndex = e.SelectedIndex;
            else SyncSource();
        };
        _sourcePanel = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        _sourcePanel.Children.Add(_sourceLabel);
        _sourcePanel.Children.Add(_source);

        // ---- files
        _openLast = new M3IconButton
        {
            Variant = M3IconButtonVariant.Standard,
            Glyph = MaterialSymbols.PlayArrow,
            Label = "Play last recording",
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
        };
        _openFolder = new M3IconButton
        {
            Variant = M3IconButtonVariant.Tonal,
            Glyph = MaterialSymbols.FolderOpen,
            Label = "Open recordings folder",
            VerticalAlignment = VerticalAlignment.Center,
        };
        _actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        _actions.Children.Add(_openLast);
        _actions.Children.Add(_openFolder);

        _layout = new Grid { ColumnSpacing = 0, RowSpacing = 12 };
        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                       // FAB
        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // status/progress
        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                       // source (wide)
        _layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                       // actions
        _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(fabHost, 0);
        Grid.SetColumn(centre, 1);
        Grid.SetColumn(_actions, 3);
        _layout.Children.Add(fabHost);
        _layout.Children.Add(centre);
        _layout.Children.Add(_sourcePanel);
        _layout.Children.Add(_actions);

        _card = new M3Card
        {
            Variant = M3CardVariant.Filled,
            Child = _layout,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsTabStop = false,
            Padding = new Thickness(12, 12, 16, 12),
        };
        AutomationProperties.SetName(_card, "Recording");
        Content = _card;

        ApplyLayout(wide: false);
        SizeChanged += (_, e) => ApplyLayout(e.NewSize.Width >= WideLayoutMinWidth);
        Loaded += (_, _) => Attach();
        // Reparenting (JamTabView switching one/two columns) can raise a late Unloaded after the new Loaded.
        Unloaded += (_, _) => { if (!IsLoaded) Detach(); };
        DataContextChanged += (_, _) => Resolve();
        ActualThemeChanged += (_, _) => ApplyBrushes();
        ApplyBrushes();
        SetControlsEnabled(false);
    }

    /// <summary>Bar bound to <paramref name="viewModel"/>.</summary>
    public RecordBar(RecordBarViewModel viewModel) : this() => ViewModel = viewModel;

    /// <summary>Bar bound to the shared record-bar part of <paramref name="room"/>.</summary>
    public RecordBar(JamRoomViewModel room) : this() => Room = room;

    /// <summary>
    /// The record bar view model shown. While not set explicitly the bar follows its (inherited)
    /// <see cref="FrameworkElement.DataContext"/>: a <see cref="JamRoomViewModel"/> resolves to its shared
    /// <see cref="RecordBarViewModel.For"/> part.
    /// </summary>
    public RecordBarViewModel? ViewModel
    {
        get => _vm;
        set
        {
            _explicitVm = value;
            Resolve();
        }
    }

    /// <summary>The room shown (setting it binds the bar to the room's shared record-bar part).</summary>
    public JamRoomViewModel? Room
    {
        get => _vm?.Room;
        set => ViewModel = value is null ? null : RecordBarViewModel.For(value);
    }

    /// <summary>Starts / stops a recording (same as pressing the record button).</summary>
    public void ToggleRecord() => _vm?.ToggleRecord();

    private void Resolve()
    {
        RecordBarViewModel? target = _explicitVm;
        if (target is null && DataContext is JamRoomViewModel room)
        {
            try
            {
                target = RecordBarViewModel.For(room);
            }
            catch (ObjectDisposedException)
            {
                target = null;
            }
        }
        if (ReferenceEquals(target, _vm)) return;
        bool wasAttached = _attached;
        Detach();
        _vm = target;
        if (wasAttached || IsLoaded) Attach();
        else Sync(animate: false);
    }

    private void Attach()
    {
        if (_attached) return;
        if (_vm is null)
        {
            SetControlsEnabled(false);
            return;
        }
        _attached = true;
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        ThemeService.Current.ThemeChanged += OnThemeChanged;
        SetControlsEnabled(true);
        _openFolder.Command = _vm.OpenFolderCommand;
        _openLast.Command = _vm.OpenLastRecordingCommand;
        BuildSegments();
        Sync(animate: false);
        ApplyBrushes();
    }

    private void Detach()
    {
        if (!_attached) return;
        _attached = false;
        if (_vm is not null) _vm.PropertyChanged -= OnViewModelPropertyChanged;
        ThemeService.Current.ThemeChanged -= OnThemeChanged;
        _openFolder.Command = null;
        _openLast.Command = null;
    }

    private void BuildSegments()
    {
        if (_vm is null || _source.Items.Count == _vm.SourceLabels.Count) return;
        string[] glyphs = [MaterialSymbols.Mic, MaterialSymbols.LibraryMusic, MaterialSymbols.GraphicEq];
        _syncing = true;
        try
        {
            _source.SelectedIndex = -1;
            _source.Items.Clear();
            for (int i = 0; i < _vm.SourceLabels.Count; i++)
            {
                string label = _vm.SourceLabels[i];
                _source.Items.Add(new M3Segment(label, i < glyphs.Length ? glyphs[i] : null) { Label = "Record " + label.ToLowerInvariant() });
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null) return;
        switch (e.PropertyName)
        {
            case nameof(RecordBarViewModel.IsRecording):
            case nameof(RecordBarViewModel.IsCountingIn):
            case nameof(RecordBarViewModel.CountInBadgeText):
            case nameof(RecordBarViewModel.RecordButtonLabel):
            case nameof(RecordBarViewModel.CanToggleRecord):
            case nameof(RecordBarViewModel.CanRecord):
            case nameof(RecordBarViewModel.IsLive):
            case nameof(RecordBarViewModel.IsProgressWavy):
                SyncRecordState(animate: true);
                break;
            case nameof(RecordBarViewModel.ElapsedText):
            case nameof(RecordBarViewModel.ElapsedAutomationText):
                SyncElapsed();
                break;
            case nameof(RecordBarViewModel.Progress):
                _progress.Value = _vm.Progress;
                break;
            case nameof(RecordBarViewModel.StatusText):
            case nameof(RecordBarViewModel.OpenError):
                SyncStatus();
                break;
            case nameof(RecordBarViewModel.SourceIndex):
            case nameof(RecordBarViewModel.CanChangeSource):
                SyncSource();
                break;
            case nameof(RecordBarViewModel.HasLastRecording):
            case nameof(RecordBarViewModel.LastRecordingName):
                SyncLastRecording();
                break;
            case "":
            case null:
                Sync(animate: true);
                break;
        }
    }

    private void Sync(bool animate)
    {
        if (_vm is null)
        {
            SetControlsEnabled(false);
            return;
        }
        SetControlsEnabled(true);
        SyncRecordState(animate);
        SyncElapsed();
        SyncStatus();
        SyncSource();
        SyncLastRecording();
    }

    private void SyncRecordState(bool animate)
    {
        if (_vm is null) return;
        bool recording = _vm.IsRecording;
        bool countingIn = _vm.IsCountingIn;
        double target = recording ? 1 : 0;
        if (animate && _attached && M3Motion.AnimationsEnabled) _morph.Target = target;
        else _morph.Snap(target);

        _fab.Label = _vm.RecordButtonLabel;
        AutomationProperties.SetName(_fab, _vm.RecordButtonLabel);
        _fab.ColorStyle = recording ? M3FabColor.PrimaryContainer : M3FabColor.Surface;
        _fab.IsEnabled = _vm.CanToggleRecord;
        double contentOpacity = _vm.CanToggleRecord ? 1 : M3StateLayer.DisabledContent;
        _dot.Opacity = contentOpacity;
        _countIn.Opacity = contentOpacity;

        _countIn.Foreground = ThemeService.Current.GetBrush(recording ? MaterialColorRole.OnPrimaryContainer : MaterialColorRole.Primary, this);
        _countIn.Text = _vm.CountInBadgeText;
        _countIn.Visibility = countingIn ? Visibility.Visible : Visibility.Collapsed;
        _dot.Visibility = countingIn ? Visibility.Collapsed : Visibility.Visible;

        _progress.IsIndeterminate = countingIn;
        _progress.IsWavy = _vm.IsProgressWavy || countingIn;
        _progress.ActiveRole = recording ? MaterialColorRole.Error : MaterialColorRole.Primary;
        _progress.Value = _vm.Progress;
        _progress.Opacity = recording ? 1 : 0.6;
        SyncStatus();
        SyncElapsed();
    }

    private void SyncElapsed()
    {
        if (_vm is null) return;
        _elapsed.Text = _vm.ElapsedText;
        AutomationProperties.SetName(_elapsed, _vm.ElapsedAutomationText);
        _elapsed.Opacity = _vm.IsRecording ? 1 : 0.72;
    }

    private void SyncStatus()
    {
        if (_vm is null) return;
        _statusText.Text = _vm.OpenError ?? _vm.StatusText;
        ApplyStatusBrush();
    }

    private void SyncSource()
    {
        if (_vm is null) return;
        _syncing = true;
        try
        {
            int index = _vm.SourceIndex;
            _source.SelectedIndex = index >= 0 && index < _source.Items.Count ? index : -1;
        }
        finally
        {
            _syncing = false;
        }
        _source.IsEnabled = _vm.CanChangeSource;
        ToolTipService.SetToolTip(_source, _vm.CanChangeSource ? null : "The source can't change while recording");
    }

    private void SyncLastRecording()
    {
        if (_vm is null) return;
        bool has = _vm.HasLastRecording;
        _openLast.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        _openLast.Label = has ? "Play last recording, " + _vm.LastRecordingName : "Play last recording";
    }

    private void SetControlsEnabled(bool enabled)
    {
        _source.IsEnabled = enabled && (_vm?.CanChangeSource ?? false);
        if (!enabled) _fab.IsEnabled = false;
        foreach (var button in new[] { _openFolder, _openLast })
        {
            if (!enabled)
            {
                button.Command = null;
                button.IsEnabled = false;
            }
            else if (button.Command is null)
            {
                button.IsEnabled = true;
            }
        }
    }

    private void ApplyLayout(bool wide)
    {
        if (_wide == wide) return;
        _wide = wide;
        if (wide)
        {
            Grid.SetRow(_sourcePanel, 0);
            Grid.SetColumn(_sourcePanel, 2);
            Grid.SetColumnSpan(_sourcePanel, 1);
            _sourcePanel.Margin = new Thickness(8, 0, 12, 0);
            _sourceLabel.Visibility = Visibility.Visible;
            _source.HorizontalAlignment = HorizontalAlignment.Left;
        }
        else
        {
            Grid.SetRow(_sourcePanel, 1);
            Grid.SetColumn(_sourcePanel, 0);
            Grid.SetColumnSpan(_sourcePanel, 4);
            _sourcePanel.Margin = new Thickness(0);
            _sourceLabel.Visibility = Visibility.Collapsed;
            _source.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
    }

    private void ApplyMorph(double p)
    {
        double t = Math.Clamp(p, 0, 1);
        double over = Math.Clamp(p, -0.15, 1.15);
        double size = DotSize + (StopSize - DotSize) * over;
        double radius = size / 2 + (StopRadius - size / 2) * t;
        _dot.Width = Math.Max(4, size);
        _dot.Height = Math.Max(4, size);
        _dot.CornerRadius = new CornerRadius(Math.Max(0, radius));
    }

    private void OnThemeChanged(object? sender, ThemeChangedEventArgs e) => ApplyBrushes();

    private void ApplyBrushes()
    {
        var theme = ThemeService.Current;
        _dot.Background = theme.GetBrush(MaterialColorRole.Error, this);
        _countIn.Foreground = theme.GetBrush(_vm?.IsRecording == true ? MaterialColorRole.OnPrimaryContainer : MaterialColorRole.Primary, this);
        _elapsed.Foreground = theme.GetBrush(MaterialColorRole.OnSurface, this);
        _sourceLabel.Foreground = theme.GetBrush(MaterialColorRole.OnSurfaceVariant, this);
        ApplyStatusBrush();
    }

    private void ApplyStatusBrush()
    {
        var theme = ThemeService.Current;
        MaterialColorRole role = _vm?.OpenError is not null ? MaterialColorRole.Error
            : _vm?.IsRecording == true ? MaterialColorRole.Error
            : MaterialColorRole.OnSurfaceVariant;
        _statusText.Foreground = theme.GetBrush(role, this);
    }
}
