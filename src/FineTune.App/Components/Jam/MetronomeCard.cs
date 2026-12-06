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
using Microsoft.UI.Xaml.Media;

namespace FineTune.Components.Jam;

/// <summary>
/// Jam Room metronome card (Material 3 Expressive): on/off switch, beat dots that shape-morph on every beat
/// (<see cref="MetronomeBeatDots"/>, fast-spatial spring in, slow-spatial out), a display-size BPM readout between
/// −/+ tonal icon buttons (the readout itself takes Up/Down/PageUp/PageDown/Home/End and the wheel), tap tempo, a
/// connected segmented time-signature group (2/4 3/4 4/4 6/8), accent-first-beat switch, click level slider and
/// the recording count-in (Off / 1 bar / 2 bars).
/// <para>Parameterless for <c>JamTabView</c>: the card follows its inherited DataContext (the
/// <see cref="JamRoomViewModel"/>) and binds to the room's shared <see cref="MetronomeViewModel"/>; or set
/// <see cref="ViewModel"/> / <see cref="Room"/> explicitly.</para>
/// </summary>
public sealed partial class MetronomeCard : UserControl
{
    private readonly M3Card _card;
    private readonly MaterialIcon _headerIcon;
    private readonly TextBlock _title;
    private readonly TextBlock _status;
    private readonly M3Switch _enabled;
    private readonly MetronomeBeatDots _dots;
    private readonly M3IconButton _slower;
    private readonly M3IconButton _faster;
    private readonly JamValueReadout _bpmReadout;
    private readonly TextBlock _bpmValue;
    private readonly TextBlock _bpmUnit;
    private readonly ScaleTransform _bpmScale = new() { ScaleX = 1, ScaleY = 1 };
    private readonly M3SpringValue _bpmKick;
    private readonly M3Button _tap;
    private readonly TextBlock _signatureLabel;
    private readonly M3SegmentedButtonGroup _signature;
    private readonly TextBlock _accentLabel;
    private readonly M3Switch _accent;
    private readonly MaterialIcon _levelIcon;
    private readonly M3Slider _level;
    private readonly TextBlock _levelValue;
    private readonly TextBlock _countInLabel;
    private readonly M3SegmentedButtonGroup _countIn;
    private readonly List<TextBlock> _captions = new();

    private MetronomeViewModel? _vm;
    private MetronomeViewModel? _explicitVm;
    private bool _tempoShown;
    private bool _attached;
    private bool _syncing;

    public MetronomeCard()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch;
        IsTabStop = false;
        AutomationProperties.SetName(this, "Metronome");

        // ---- header: icon · title / status · switch
        _headerIcon = new MaterialIcon { Glyph = MaterialSymbols.Timer, Size = 24, VerticalAlignment = VerticalAlignment.Center };
        _title = M3Typography.Create(M3TypeRole.TitleMedium, "Metronome");
        _status = M3Typography.Create(M3TypeRole.LabelMedium, string.Empty, tabular: true);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) };
        titles.Children.Add(_title);
        titles.Children.Add(_status);
        _enabled = new M3Switch { VerticalAlignment = VerticalAlignment.Center, Header = "Metronome" };
        AutomationProperties.SetName(_enabled, "Metronome");
        _enabled.Toggled += (_, _) =>
        {
            if (!_syncing && _vm is not null) _vm.IsEnabled = _enabled.IsOn;
        };
        var header = Columns(_headerIcon, titles, _enabled, starColumn: 1);

        // ---- beat dots
        _dots = new MetronomeBeatDots { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };

        // ---- tempo: − · BPM readout · +
        _slower = new M3IconButton
        {
            Variant = M3IconButtonVariant.Tonal,
            Glyph = MaterialSymbols.Remove,
            Label = "Decrease tempo",
            ButtonSize = 48,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _faster = new M3IconButton
        {
            Variant = M3IconButtonVariant.Tonal,
            Glyph = MaterialSymbols.Add,
            Label = "Increase tempo",
            ButtonSize = 48,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _bpmValue = M3Typography.Create(M3TypeRole.DisplayLarge, "100", emphasized: true, tabular: true);
        _bpmValue.HorizontalAlignment = HorizontalAlignment.Center;
        _bpmValue.TextAlignment = TextAlignment.Center;
        _bpmValue.TextTrimming = TextTrimming.None;
        _bpmValue.RenderTransform = _bpmScale;
        _bpmValue.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
        _bpmUnit = M3Typography.Create(M3TypeRole.LabelLarge, "BPM");
        _bpmUnit.HorizontalAlignment = HorizontalAlignment.Center;
        var bpmStack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        bpmStack.Children.Add(_bpmValue);
        bpmStack.Children.Add(_bpmUnit);
        _bpmReadout = new JamValueReadout
        {
            Child = bpmStack,
            SmallChange = 1,
            LargeChange = MetronomeViewModel.LargeBpmStep,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(8, 0, 8, 0),
        };
        AutomationProperties.SetName(_bpmReadout, "Tempo");
        AutomationProperties.SetHelpText(_bpmReadout, "Up and Down change the tempo by 1 BPM, Page Up and Page Down by 10.");
        _bpmReadout.ValueRequested += (_, e) =>
        {
            if (_vm is not null) _vm.Bpm = (int)Math.Round(e.Value);
        };
        _bpmKick = new M3SpringValue(1, M3Motion.FastSpatial, v =>
        {
            _bpmScale.ScaleX = v;
            _bpmScale.ScaleY = v;
        });
        var tempo = Columns(_slower, _bpmReadout, _faster, starColumn: 1);

        // ---- tap tempo · time signature
        _tap = new M3Button
        {
            Variant = M3ButtonVariant.Tonal,
            Text = "Tap",
            Glyph = MaterialSymbols.MusicNote,
            Size = M3ButtonSize.Small,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        AutomationProperties.SetName(_tap, "Tap tempo");
        AutomationProperties.SetHelpText(_tap, "Tap in time at least twice to set the tempo.");
        M3Tooltip.Set(_tap, "Tap tempo");
        _tap.Click += (_, _) => OnTap();
        _signatureLabel = Caption("Time signature");
        _signature = new M3SegmentedButtonGroup { SegmentHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(_signature, "Time signature");
        _signature.SelectionChanged += (_, e) =>
        {
            if (_syncing || _vm is null) return;
            if (e.SelectedIndex >= 0) _vm.TimeSignatureIndex = e.SelectedIndex;
            else SyncSignature();
        };
        var signatureStack = new StackPanel { Spacing = 4, Margin = new Thickness(12, 0, 0, 0) };
        signatureStack.Children.Add(_signatureLabel);
        signatureStack.Children.Add(_signature);
        var tapRow = Columns(_tap, signatureStack, null, starColumn: 1);

        // ---- accent first beat
        _accentLabel = M3Typography.Create(M3TypeRole.BodyLarge, "Accent first beat");
        _accentLabel.VerticalAlignment = VerticalAlignment.Center;
        _accent = new M3Switch { VerticalAlignment = VerticalAlignment.Center, Header = "Accent first beat" };
        AutomationProperties.SetName(_accent, "Accent first beat");
        _accent.Toggled += (_, _) =>
        {
            if (!_syncing && _vm is not null) _vm.AccentFirstBeat = _accent.IsOn;
        };
        var accentRow = Columns(_accentLabel, null, _accent, starColumn: 0);

        // ---- click level
        _levelIcon = new MaterialIcon { Glyph = MaterialSymbols.VolumeUp, Size = 20, VerticalAlignment = VerticalAlignment.Center };
        _level = new M3Slider
        {
            Minimum = 0,
            Maximum = 100,
            StepFrequency = 1,
            SmallChange = 1,
            LargeChange = 10,
            ValueLabelFormat = "{0:0}%",
            Margin = new Thickness(12, 0, 12, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetName(_level, "Click level");
        _level.ValueChanged += (_, e) =>
        {
            if (!_syncing && _vm is not null) _vm.LevelPercent = e.NewValue;
        };
        _levelValue = M3Typography.Create(M3TypeRole.LabelLarge, "60%", tabular: true);
        _levelValue.MinWidth = 40;
        _levelValue.TextAlignment = TextAlignment.Right;
        _levelValue.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAccessibilityView(_levelValue, AccessibilityView.Raw);
        var levelRow = Columns(_levelIcon, _level, _levelValue, starColumn: 1);
        var levelStack = new StackPanel { Spacing = 0 };
        levelStack.Children.Add(Caption("Click level"));
        levelStack.Children.Add(levelRow);

        // ---- count-in
        _countInLabel = M3Typography.Create(M3TypeRole.BodyLarge, "Count-in");
        _countInLabel.VerticalAlignment = VerticalAlignment.Center;
        _countIn = new M3SegmentedButtonGroup { SegmentHeight = 32, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        AutomationProperties.SetName(_countIn, "Count-in before recording");
        _countIn.SelectionChanged += (_, e) =>
        {
            if (_syncing || _vm is null) return;
            if (e.SelectedIndex >= 0) _vm.CountInBars = e.SelectedIndex;
            else SyncCountIn();
        };
        var countInRow = Columns(_countInLabel, null, _countIn, starColumn: 0);

        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(header);
        body.Children.Add(_dots);
        body.Children.Add(tempo);
        body.Children.Add(tapRow);
        body.Children.Add(accentRow);
        body.Children.Add(levelStack);
        body.Children.Add(countInRow);

        _card = new M3Card { Variant = M3CardVariant.Filled, Child = body, HorizontalAlignment = HorizontalAlignment.Stretch, IsTabStop = false };
        AutomationProperties.SetName(_card, "Metronome");
        Content = _card;

        Loaded += (_, _) => Attach();
        // Reparenting (JamTabView switching one/two columns) can raise a late Unloaded after the new Loaded.
        Unloaded += (_, _) => { if (!IsLoaded) Detach(); };
        DataContextChanged += (_, _) => Resolve();
        ActualThemeChanged += (_, _) => ApplyBrushes();
        ApplyBrushes();
        SetControlsEnabled(false);
    }

    /// <summary>Card bound to <paramref name="viewModel"/>.</summary>
    public MetronomeCard(MetronomeViewModel viewModel) : this() => ViewModel = viewModel;

    /// <summary>Card bound to the shared metronome part of <paramref name="room"/>.</summary>
    public MetronomeCard(JamRoomViewModel room) : this() => Room = room;

    /// <summary>
    /// The metronome view model shown. While not set explicitly the card follows its (inherited)
    /// <see cref="FrameworkElement.DataContext"/>: a <see cref="JamRoomViewModel"/> resolves to its shared
    /// <see cref="MetronomeViewModel.For"/> part.
    /// </summary>
    public MetronomeViewModel? ViewModel
    {
        get => _vm;
        set
        {
            _explicitVm = value;
            Resolve();
        }
    }

    /// <summary>The room shown (setting it binds the card to the room's shared metronome part).</summary>
    public JamRoomViewModel? Room
    {
        get => _vm?.Room;
        set => ViewModel = value is null ? null : MetronomeViewModel.For(value);
    }

    private void Resolve()
    {
        MetronomeViewModel? target = _explicitVm;
        if (target is null && DataContext is JamRoomViewModel room)
        {
            try
            {
                target = MetronomeViewModel.For(room);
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
        else Sync();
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
        _vm.Beat += OnBeat;
        ThemeService.Current.ThemeChanged += OnThemeChanged;
        SetControlsEnabled(true);
        _slower.Command = _vm.DecreaseBpmCommand;
        _faster.Command = _vm.IncreaseBpmCommand;
        BuildSegments();
        Sync();
        ApplyBrushes();
    }

    private void Detach()
    {
        if (!_attached) return;
        _attached = false;
        _tempoShown = false;
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnViewModelPropertyChanged;
            _vm.Beat -= OnBeat;
        }
        ThemeService.Current.ThemeChanged -= OnThemeChanged;
        _slower.Command = null;
        _faster.Command = null;
        _dots.Clear();
    }

    private void BuildSegments()
    {
        if (_vm is null) return;
        _syncing = true;
        try
        {
            if (_signature.Items.Count != _vm.TimeSignatureLabels.Count)
            {
                _signature.SelectedIndex = -1;
                _signature.Items.Clear();
                foreach (string label in _vm.TimeSignatureLabels)
                {
                    _signature.Items.Add(new M3Segment(label) { Label = "Time signature " + label });
                }
            }
            if (_countIn.Items.Count != _vm.CountInLabels.Count)
            {
                _countIn.SelectedIndex = -1;
                _countIn.Items.Clear();
                for (int i = 0; i < _vm.CountInLabels.Count; i++)
                {
                    string label = _vm.CountInLabels[i];
                    _countIn.Items.Add(new M3Segment(label) { Label = i == 0 ? "No count-in" : "Count-in " + label });
                }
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
            case nameof(MetronomeViewModel.IsEnabled):
                SyncEnabled();
                break;
            case nameof(MetronomeViewModel.Bpm):
            case nameof(MetronomeViewModel.BpmText):
            case nameof(MetronomeViewModel.TempoMarking):
            case nameof(MetronomeViewModel.BpmAutomationText):
                SyncTempo();
                break;
            case nameof(MetronomeViewModel.TapCaption):
            case nameof(MetronomeViewModel.TapCount):
                _tap.Text = _vm.TapCaption;
                break;
            case nameof(MetronomeViewModel.TimeSignatureIndex):
                SyncSignature();
                break;
            case nameof(MetronomeViewModel.BeatsPerBar):
                _dots.BeatsPerBar = _vm.BeatsPerBar;
                break;
            case nameof(MetronomeViewModel.AccentFirstBeat):
                SyncAccent();
                break;
            case nameof(MetronomeViewModel.LevelPercent):
            case nameof(MetronomeViewModel.LevelText):
                SyncLevel();
                break;
            case nameof(MetronomeViewModel.CountInBars):
                SyncCountIn();
                break;
            case nameof(MetronomeViewModel.CurrentBeat):
                if (_vm.CurrentBeat < 0) _dots.Clear();
                break;
            case nameof(MetronomeViewModel.StatusText):
                _status.Text = _vm.StatusText;
                break;
            case nameof(MetronomeViewModel.IsLive):
                _dots.Opacity = DotsOpacity;
                break;
            case "":
            case null:
                Sync();
                break;
        }
    }

    private void OnBeat(object? sender, MetronomeBeatEventArgs e)
    {
        if (_vm is null || !_vm.IsEnabled) return;
        _dots.Pulse(e);
    }

    private void OnTap()
    {
        if (_vm is null) return;
        double? bpm = _vm.TapTempo();
        Kick(bpm is null ? 1.04 : 1.1);
    }

    private void Kick(double scale)
    {
        if (!M3Motion.AnimationsEnabled)
        {
            _bpmKick.Snap(1);
            return;
        }
        _bpmKick.Snap(scale);
        _bpmKick.Target = 1;
    }

    private void Sync()
    {
        if (_vm is null)
        {
            SetControlsEnabled(false);
            return;
        }
        SetControlsEnabled(true);
        SyncEnabled();
        SyncTempo();
        _tap.Text = _vm.TapCaption;
        _dots.BeatsPerBar = _vm.BeatsPerBar;
        SyncSignature();
        SyncAccent();
        SyncLevel();
        SyncCountIn();
        _status.Text = _vm.StatusText;
        if (_vm.CurrentBeat < 0) _dots.Clear();
    }

    private void SyncEnabled()
    {
        if (_vm is null) return;
        _syncing = true;
        try
        {
            _enabled.IsOn = _vm.IsEnabled;
        }
        finally
        {
            _syncing = false;
        }
        _dots.Opacity = DotsOpacity;
        if (!_vm.IsEnabled) _dots.Clear();
        _status.Text = _vm.StatusText;
    }

    private double DotsOpacity => _vm is { IsEnabled: true, IsLive: true } ? 1.0 : _vm is { IsEnabled: true } ? 0.72 : M3StateLayer.DisabledContent;

    private void SyncTempo()
    {
        if (_vm is null) return;
        bool changed = !string.Equals(_bpmValue.Text, _vm.BpmText, StringComparison.Ordinal);
        _bpmValue.Text = _vm.BpmText;
        _bpmUnit.Text = "BPM · " + _vm.TempoMarking;
        _bpmReadout.Minimum = _vm.MinBpm;
        _bpmReadout.Maximum = _vm.MaxBpm;
        _bpmReadout.ValueText = _vm.BpmAutomationText;
        _bpmReadout.Value = _vm.Bpm;
        // Spring "kick" on user-visible tempo changes (not on the initial sync of a freshly attached card).
        if (changed && _tempoShown) Kick(1.06);
        _tempoShown = _attached;
    }

    private void SyncSignature()
    {
        if (_vm is null) return;
        _syncing = true;
        try
        {
            int index = _vm.TimeSignatureIndex;
            _signature.SelectedIndex = index >= 0 && index < _signature.Items.Count ? index : -1;
        }
        finally
        {
            _syncing = false;
        }
        _dots.BeatsPerBar = _vm.BeatsPerBar;
    }

    private void SyncAccent()
    {
        if (_vm is null) return;
        _syncing = true;
        try
        {
            _accent.IsOn = _vm.AccentFirstBeat;
        }
        finally
        {
            _syncing = false;
        }
        _dots.AccentFirstBeat = _vm.AccentFirstBeat;
    }

    private void SyncLevel()
    {
        if (_vm is null) return;
        _syncing = true;
        try
        {
            if (!_level.IsDragging) _level.Value = _vm.LevelPercent;
        }
        finally
        {
            _syncing = false;
        }
        _levelValue.Text = _vm.LevelText;
    }

    private void SyncCountIn()
    {
        if (_vm is null) return;
        _syncing = true;
        try
        {
            int bars = _vm.CountInBars;
            _countIn.SelectedIndex = bars >= 0 && bars < _countIn.Items.Count ? bars : -1;
        }
        finally
        {
            _syncing = false;
        }
    }

    private void SetControlsEnabled(bool enabled)
    {
        _enabled.IsEnabled = enabled;
        _bpmReadout.IsEnabled = enabled;
        _tap.IsEnabled = enabled;
        _signature.IsEnabled = enabled;
        _accent.IsEnabled = enabled;
        _level.IsEnabled = enabled;
        _countIn.IsEnabled = enabled;
        // The ± buttons follow their commands' CanExecute while bound; M3ButtonBase never re-enables a button the
        // app disabled, so enable them before (re)binding and only touch them here while unbound.
        foreach (var button in new[] { _slower, _faster })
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

    private void OnThemeChanged(object? sender, ThemeChangedEventArgs e) => ApplyBrushes();

    private void ApplyBrushes()
    {
        var theme = ThemeService.Current;
        Brush onSurface = theme.GetBrush(MaterialColorRole.OnSurface, this);
        Brush variant = theme.GetBrush(MaterialColorRole.OnSurfaceVariant, this);
        _headerIcon.Foreground = theme.GetBrush(MaterialColorRole.Primary, this);
        _title.Foreground = onSurface;
        _status.Foreground = variant;
        _bpmValue.Foreground = onSurface;
        _bpmUnit.Foreground = variant;
        _signatureLabel.Foreground = variant;
        _accentLabel.Foreground = onSurface;
        _levelIcon.Foreground = variant;
        _levelValue.Foreground = variant;
        _countInLabel.Foreground = onSurface;
        foreach (var caption in _captions) caption.Foreground = variant;
    }

    private TextBlock Caption(string text)
    {
        var tb = M3Typography.Create(M3TypeRole.LabelMedium, text);
        AutomationProperties.SetAccessibilityView(tb, AccessibilityView.Raw);
        _captions.Add(tb);
        return tb;
    }

    /// <summary>Three-column row (Auto · * · Auto by default); <paramref name="starColumn"/> takes the remaining width.</summary>
    internal static Grid Columns(UIElement? a, UIElement? b, UIElement? c, int starColumn)
    {
        var grid = new Grid();
        for (int i = 0; i < 3; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = i == starColumn ? new GridLength(1, GridUnitType.Star) : GridLength.Auto,
            });
        }
        UIElement?[] parts = [a, b, c];
        for (int i = 0; i < 3; i++)
        {
            if (parts[i] is not { } part) continue;
            Grid.SetColumn((FrameworkElement)part, i);
            grid.Children.Add(part);
        }
        return grid;
    }
}
