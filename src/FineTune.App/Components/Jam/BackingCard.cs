// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Material;
using FineTune.Material.ColorScience;
using FineTune.ViewModels.JamRoom;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace FineTune.Components.Jam;

/// <summary>
/// Jam Room backing-track card (Material 3 filled card): picker of the app to play along with (playing apps first),
/// live status line ("Playing", "Waiting for audio", "Ducking −4.5 dB" …), backing VU, level slider with a
/// mute toggle icon button (error colours while muted), and "Duck backing while I play" with its depth (0…−18 dB)
/// plus a small bar showing the current gain reduction. Controls are disabled until an app is picked.
/// Fully keyboard operable; every control has a Narrator name.
/// </summary>
public sealed partial class BackingCard : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(BackingCardViewModel), typeof(BackingCard), new PropertyMetadata(null, (d, _) => ((BackingCard)d).Rebind()));

    private readonly M3Card _card;
    private readonly MaterialIcon _headerIcon;
    private readonly TextBlock _title;
    private readonly TextBlock _statusText;
    private readonly MaterialIcon _statusDot;
    private readonly JamPickerButton _appPicker;

    private readonly JamLevelMeter _meter;
    private readonly TextBlock _meterText;
    private readonly TextBlock _meterLabel;

    private readonly M3IconButton _mute;
    private readonly M3Slider _level;
    private readonly TextBlock _levelLabel;
    private readonly TextBlock _levelValue;

    private readonly M3Switch _duck;
    private readonly TextBlock _duckLabel;
    private readonly TextBlock _duckSupport;
    private readonly M3Slider _duckAmount;
    private readonly TextBlock _duckAmountLabel;
    private readonly TextBlock _duckAmountValue;
    private readonly M3WavyProgress _duckBar;
    private readonly List<Border> _dividers = new();

    private readonly JamBindings _bindings = new();
    private BackingCardViewModel? _bound;
    private bool _syncingMute;
    private bool _themeHooked;

    public BackingCard()
    {
        IsTabStop = false;
        HorizontalAlignment = HorizontalAlignment.Stretch;

        // ---- header
        var header = JamUi.CardHeader(MaterialSymbols.QueueMusic, "Backing track", out _headerIcon, out _title);

        _statusDot = new MaterialIcon { Glyph = MaterialSymbols.FiberManualRecord, Size = 12, Fill = true, VerticalAlignment = VerticalAlignment.Center };
        _statusText = M3Typography.Create(M3TypeRole.BodyMedium, BackingStatusFallback, tabular: true);
        _statusText.VerticalAlignment = VerticalAlignment.Center;
        _statusText.TextTrimming = TextTrimming.CharacterEllipsis;
        var statusRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(4, 0, 0, 0) };
        statusRow.Children.Add(_statusDot);
        statusRow.Children.Add(_statusText);
        AutomationProperties.SetLiveSetting(_statusText, AutomationLiveSetting.Polite);

        // ---- app picker
        _appPicker = new JamPickerButton { Caption = "Playing app", Glyph = MaterialSymbols.MusicNote };
        _appPicker.ChoiceSelected += (_, e) => _bound?.SelectBackingApp(e.Choice.Id);

        // ---- meter
        _meterLabel = M3Typography.Create(M3TypeRole.LabelMedium, "Level");
        _meterLabel.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAccessibilityView(_meterLabel, AccessibilityView.Raw);
        _meter = new JamLevelMeter { SegmentHeight = 10, VerticalAlignment = VerticalAlignment.Center };
        _meterText = M3Typography.Create(M3TypeRole.LabelMedium, "−∞ dB", tabular: true);
        _meterText.VerticalAlignment = VerticalAlignment.Center;
        _meterText.MinWidth = 48;
        _meterText.TextAlignment = TextAlignment.Right;
        AutomationProperties.SetAccessibilityView(_meterText, AccessibilityView.Raw);
        var meterRow = new Grid { ColumnSpacing = 12, MinHeight = 24 };
        meterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        meterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        meterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        meterRow.Children.Add(_meterLabel);
        Grid.SetColumn(_meter, 1);
        meterRow.Children.Add(_meter);
        Grid.SetColumn(_meterText, 2);
        meterRow.Children.Add(_meterText);

        // ---- level + mute
        var levelLabelRow = JamUi.LabelRow("Level in the room", out _levelLabel, out _levelValue);
        _mute = new M3IconButton
        {
            Variant = M3IconButtonVariant.Standard,
            Glyph = MaterialSymbols.VolumeUp,
            CheckedGlyph = MaterialSymbols.VolumeOff,
            IsToggleButton = true,
            Label = "Mute backing track",
            VerticalAlignment = VerticalAlignment.Center,
        };
        _mute.Click += (_, _) =>
        {
            if (_syncingMute || _bound is null) return;
            _bound.BackingMuted = _mute.IsChecked;
            SyncMute();
        };
        _level = new M3Slider
        {
            Minimum = 0,
            Maximum = 100,
            StepFrequency = 1,
            SmallChange = 1,
            LargeChange = 10,
            ShowValueLabel = true,
            ShowStops = false,
            ValueLabelFormat = "{0:0}%",
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(_level, "Backing level");
        var levelRow = new Grid { ColumnSpacing = 8 };
        levelRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        levelRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        levelRow.Children.Add(_mute);
        Grid.SetColumn(_level, 1);
        levelRow.Children.Add(_level);
        var levelSection = new StackPanel();
        levelSection.Children.Add(levelLabelRow);
        levelSection.Children.Add(levelRow);

        // ---- ducking
        _duck = new M3Switch();
        var duckRow = JamUi.SwitchRow(_duck, "Duck backing while I play", out _duckLabel, out _duckSupport);
        AutomationProperties.SetName(_duck, "Duck backing while I play");
        _duckSupport.Text = "Lowers the backing track while your input is loud";
        _duckSupport.Visibility = Visibility.Visible;
        AutomationProperties.SetHelpText(_duck, _duckSupport.Text);

        var duckAmountLabelRow = JamUi.LabelRow("Duck amount", out _duckAmountLabel, out _duckAmountValue);
        _duckAmount = new M3Slider
        {
            Minimum = 0,
            Maximum = 18,
            StepFrequency = BackingCardViewModel.DuckStep,
            SmallChange = BackingCardViewModel.DuckStep,
            LargeChange = 3,
            ShowValueLabel = true,
            ShowStops = true,
            ValueLabelConverter = BackingCardViewModel.FormatDuck,
        };
        AutomationProperties.SetName(_duckAmount, "Duck amount");
        _duckBar = new M3WavyProgress
        {
            Maximum = 1,
            Height = 12,
            Thickness = 4,
            Amplitude = 2,
            Wavelength = 16,
            ActiveRole = MaterialColorRole.Tertiary,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 4, 0, 0),
        };
        AutomationProperties.SetName(_duckBar, "Current ducking");
        var duckSection = new StackPanel();
        duckSection.Children.Add(duckAmountLabelRow);
        duckSection.Children.Add(_duckAmount);
        duckSection.Children.Add(_duckBar);

        // ---- assemble
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(header);
        stack.Children.Add(_appPicker);
        stack.Children.Add(statusRow);
        stack.Children.Add(meterRow);
        stack.Children.Add(levelSection);
        stack.Children.Add(Divider());
        stack.Children.Add(duckRow);
        stack.Children.Add(duckSection);

        _card = new M3Card { Variant = M3CardVariant.Filled, Child = stack, Padding = new Thickness(16) };
        AutomationProperties.SetName(_card, "Backing track");
        Content = _card;

        BuildBindings();

        Loaded += (_, _) =>
        {
            if (!_themeHooked)
            {
                ThemeService.Current.ThemeChanged += OnThemeChanged;
                _themeHooked = true;
            }
            Rebind();
            ApplyBrushes();
        };
        Unloaded += (_, _) =>
        {
            // Reparenting can raise a late Unloaded after the new Loaded: stay attached while still in the tree.
            if (IsLoaded) return;
            if (_themeHooked)
            {
                ThemeService.Current.ThemeChanged -= OnThemeChanged;
                _themeHooked = false;
            }
            _bindings.Attach(null);
            _bound = null;
        };
        ActualThemeChanged += (_, _) => ApplyBrushes();
    }

    private const string BackingStatusFallback = "Pick an app that is playing";

    public BackingCardViewModel? ViewModel
    {
        get => (BackingCardViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    // ------------------------------------------------------------------ binding

    private void BuildBindings()
    {
        var syncLevel = JamUi.BindSlider(_level, () => _bound?.BackingLevelPercent ?? 70, v => { if (_bound is not null) _bound.BackingLevelPercent = v; });
        var syncDuckAmount = JamUi.BindSlider(_duckAmount, () => _bound?.DuckAmountDb ?? 6, v => { if (_bound is not null) _bound.DuckAmountDb = v; });
        var syncDuck = JamUi.BindSwitch(_duck, () => _bound?.DuckEnabled ?? false, v => { if (_bound is not null) _bound.DuckEnabled = v; });

        _bindings.On(SyncApp, nameof(BackingCardViewModel.BackingLabel), nameof(BackingCardViewModel.HasBackingApp),
            nameof(BackingCardViewModel.IsBackingAppRunning), nameof(BackingCardViewModel.AreControlsEnabled));

        _bindings.On(SyncStatus, nameof(BackingCardViewModel.BackingStatusText), nameof(BackingCardViewModel.IsBackingPlaying),
            nameof(BackingCardViewModel.IsDucking));

        _bindings.On(() =>
        {
            syncLevel();
            _levelValue.Text = _bound?.BackingLevelText ?? string.Empty;
        }, nameof(BackingCardViewModel.BackingLevelPercent), nameof(BackingCardViewModel.BackingLevelText));

        _bindings.On(SyncMute, nameof(BackingCardViewModel.BackingMuted), nameof(BackingCardViewModel.MuteLabel), nameof(BackingCardViewModel.MuteGlyph));

        _bindings.On(() =>
        {
            syncDuck();
            syncDuckAmount();
            _duckAmountValue.Text = _bound?.DuckAmountText ?? string.Empty;
            SyncEnabled();
        }, nameof(BackingCardViewModel.DuckEnabled), nameof(BackingCardViewModel.DuckAmountDb), nameof(BackingCardViewModel.DuckAmountText));

        _bindings.On(SyncDuckBar, nameof(BackingCardViewModel.DuckFraction), nameof(BackingCardViewModel.IsDucking));

        _bindings.On(SyncMeter, nameof(BackingCardViewModel.BackingMeterText), nameof(BackingCardViewModel.BackingMeterAutomationText));
    }

    private void Rebind()
    {
        var vm = IsLoaded ? ViewModel : null;
        if (!ReferenceEquals(_bound, vm))
        {
            _bindings.Attach(vm);
            _bound = vm;
        }
        _meter.Meter = vm?.BackingMeter;
        _card.IsEnabled = vm is not null;
        _bindings.RunAll();
    }

    private void SyncApp()
    {
        var vm = _bound;
        _appPicker.Text = vm?.BackingLabel ?? BackingCardViewModel.NoBackingLabel;
        _appPicker.ChoicesProvider = vm is null ? null : vm.GetBackingAppChoices;
        _appPicker.Caption = vm?.HasBackingApp == true && !vm.IsBackingAppRunning ? "Playing app · not running" : "Playing app";
        SyncEnabled();
        SyncStatus();
    }

    private void SyncEnabled()
    {
        bool has = _bound?.AreControlsEnabled == true;
        bool duckOn = _bound?.DuckEnabled == true;
        _mute.IsEnabled = has;
        _level.IsEnabled = has;
        _duck.IsEnabled = has;
        _duckAmount.IsEnabled = has && duckOn;
        double labelOpacity = has ? 1 : M3StateLayer.DisabledContent;
        _levelLabel.Opacity = labelOpacity;
        _levelValue.Opacity = labelOpacity;
        _duckLabel.Opacity = labelOpacity;
        _duckSupport.Opacity = labelOpacity;
        double amountOpacity = has && duckOn ? 1 : M3StateLayer.DisabledContent;
        _duckAmountLabel.Opacity = amountOpacity;
        _duckAmountValue.Opacity = amountOpacity;
    }

    private void SyncStatus()
    {
        var vm = _bound;
        string text = vm?.BackingStatusText ?? BackingStatusFallback;
        bool changed = !string.Equals(_statusText.Text, text, StringComparison.Ordinal);
        _statusText.Text = text;
        AutomationProperties.SetName(_statusText, "Backing track: " + JamFormat.Spoken(text));
        ApplyStatusBrushes();
        if (changed && vm?.IsDucking != true) JamUi.RaiseLiveRegion(_statusText);
    }

    private void SyncMute()
    {
        var vm = _bound;
        bool muted = vm?.BackingMuted == true;
        _syncingMute = true;
        try
        {
            if (_mute.IsChecked != muted) _mute.IsChecked = muted;
        }
        finally
        {
            _syncingMute = false;
        }
        _mute.IsDestructive = muted;
        _mute.Label = vm?.MuteLabel ?? "Mute backing track";
        _level.ActiveRole = muted ? MaterialColorRole.Outline : MaterialColorRole.Primary;
        _meter.IsMuted = muted;
        SyncStatus();
    }

    private void SyncDuckBar()
    {
        var vm = _bound;
        bool ducking = vm?.IsDucking == true;
        JamUi.SetVisible(_duckBar, ducking);
        _duckBar.Value = ducking ? vm!.DuckFraction : 0;
    }

    private void SyncMeter()
    {
        var vm = _bound;
        _meterText.Text = vm?.BackingMeterText ?? "−∞ dB";
        AutomationProperties.SetName(_meter, vm?.BackingMeterAutomationText ?? "Backing level");
    }

    // ------------------------------------------------------------------ visuals

    private Border Divider()
    {
        var d = new Border { Height = 1, Margin = new Thickness(0, 4, 0, 4) };
        AutomationProperties.SetAccessibilityView(d, AccessibilityView.Raw);
        _dividers.Add(d);
        return d;
    }

    private void OnThemeChanged(object? sender, ThemeChangedEventArgs e) => ApplyBrushes();

    private void ApplyBrushes()
    {
        var onSurface = JamUi.Brush(MaterialColorRole.OnSurface, this);
        var onSurfaceVariant = JamUi.Brush(MaterialColorRole.OnSurfaceVariant, this);
        _headerIcon.Foreground = JamUi.Brush(MaterialColorRole.Primary, this);
        _title.Foreground = onSurface;
        foreach (var t in new[] { _levelLabel, _duckLabel, _duckAmountLabel }) t.Foreground = onSurface;
        foreach (var t in new[] { _levelValue, _duckAmountValue, _duckSupport, _meterLabel, _meterText }) t.Foreground = onSurfaceVariant;
        foreach (var d in _dividers) d.Background = JamUi.Brush(MaterialColorRole.OutlineVariant, this);
        ApplyStatusBrushes();
    }

    private void ApplyStatusBrushes()
    {
        var vm = _bound;
        var theme = ThemeService.Current;
        if (vm?.IsDucking == true)
        {
            _statusDot.Foreground = JamUi.Brush(MaterialColorRole.Tertiary, this);
        }
        else if (vm?.IsBackingPlaying == true)
        {
            _statusDot.Foreground = theme.GetBrush("M3Success", this);
        }
        else if (vm?.BackingMuted == true)
        {
            _statusDot.Foreground = JamUi.Brush(MaterialColorRole.Error, this);
        }
        else
        {
            _statusDot.Foreground = JamUi.Brush(MaterialColorRole.Outline, this);
        }
        _statusText.Foreground = JamUi.Brush(MaterialColorRole.OnSurfaceVariant, this);
    }
}
