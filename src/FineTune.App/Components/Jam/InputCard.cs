// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Material;
using FineTune.Material.ColorScience;
using FineTune.ViewModels;
using FineTune.ViewModels.JamRoom;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using JamRoomViewModel = FineTune.ViewModels.JamRoom.JamRoomViewModel;

namespace FineTune.Components.Jam;

/// <summary>
/// Jam Room input card (Material 3 filled card): capture device picker + channel segments (L / R / Stereo / Mono),
/// live input VU with dB readout, gain slider (−24…+24 dB, label in dB), noise gate switch + threshold, EQ toggle
/// button revealing the shared <see cref="EQPanel"/>, room reverb mix, monitor switch + output picker + level, a
/// latency chip (tooltip / Narrator detail) with the "use a wired device" tip above 30 ms, a feedback tip when
/// monitoring through speakers, and the microphone-privacy banner ("Open Settings").
/// Fully keyboard operable (Tab order top → bottom); every control has a Narrator name.
/// </summary>
public sealed partial class InputCard : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(InputCardViewModel), typeof(InputCard), new PropertyMetadata(null, (d, _) => ((InputCard)d).Rebind()));

    private readonly M3Card _card;
    private readonly MaterialIcon _headerIcon;
    private readonly TextBlock _title;
    private readonly Border _latencyChip;
    private readonly MaterialIcon _latencyIcon;
    private readonly TextBlock _latencyText;
    private readonly Border _latencyTip;
    private readonly MaterialIcon _latencyTipIcon;
    private readonly TextBlock _latencyTipText;

    private readonly Border _micBanner;
    private readonly MaterialIcon _micBannerIcon;
    private readonly TextBlock _micBannerText;
    private readonly M3Button _micBannerButton;

    private readonly JamPickerButton _devicePicker;
    private readonly TextBlock _formatText;
    private readonly TextBlock _channelLabel;
    private readonly M3SegmentedButtonGroup _channels;
    private bool _syncingChannels;

    private readonly JamLevelMeter _meter;
    private readonly TextBlock _meterText;
    private readonly TextBlock _meterLabel;

    private readonly M3Slider _gain;
    private readonly TextBlock _gainLabel;
    private readonly TextBlock _gainValue;

    private readonly M3Switch _gate;
    private readonly TextBlock _gateLabel;
    private readonly TextBlock _gateSupport;
    private readonly M3Slider _gateThreshold;
    private readonly TextBlock _gateThresholdLabel;
    private readonly TextBlock _gateThresholdValue;
    private readonly FrameworkElement _gateThresholdRow;

    private readonly M3Button _eqButton;
    private readonly EQPanel _eqPanel;

    private readonly M3Slider _reverb;
    private readonly TextBlock _reverbLabel;
    private readonly TextBlock _reverbValue;

    private readonly M3Switch _monitor;
    private readonly TextBlock _monitorLabel;
    private readonly TextBlock _monitorSupport;
    private readonly JamPickerButton _monitorPicker;
    private readonly M3Slider _monitorLevel;
    private readonly TextBlock _monitorLevelLabel;
    private readonly TextBlock _monitorLevelValue;
    private readonly Border _feedbackTip;
    private readonly MaterialIcon _feedbackTipIcon;
    private readonly TextBlock _feedbackTipText;

    private readonly JamBindings _bindings = new();
    private InputCardViewModel? _bound;
    private bool _themeHooked;

    public InputCard()
    {
        IsTabStop = false;
        HorizontalAlignment = HorizontalAlignment.Stretch;

        // ---- header: mic icon, "Input", latency chip
        _latencyIcon = new MaterialIcon { Glyph = MaterialSymbols.Speed, Size = 18, VerticalAlignment = VerticalAlignment.Center };
        _latencyText = M3Typography.Create(M3TypeRole.LabelLarge, "— ms", emphasized: true, tabular: true);
        _latencyText.VerticalAlignment = VerticalAlignment.Center;
        var latencyRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        latencyRow.Children.Add(_latencyIcon);
        latencyRow.Children.Add(_latencyText);
        _latencyChip = new Border
        {
            Height = 32,
            CornerRadius = M3Shapes.Small,
            Padding = new Thickness(8, 0, 12, 0),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = latencyRow,
        };
        AutomationProperties.SetLiveSetting(_latencyChip, AutomationLiveSetting.Off);
        var header = JamUi.CardHeader(MaterialSymbols.Mic, "Input", out _headerIcon, out _title, _latencyChip);

        _latencyTip = JamUi.TipPill(MaterialSymbols.Warning, out _latencyTipIcon, out _latencyTipText);
        _latencyTipText.Text = InputCardViewModel.LatencyTipText;
        AutomationProperties.SetName(_latencyTip, "High latency. " + InputCardViewModel.LatencyTipText);

        // ---- microphone privacy banner
        _micBannerIcon = new MaterialIcon { Glyph = MaterialSymbols.MicOff, Size = 20, Fill = true, VerticalAlignment = VerticalAlignment.Center };
        _micBannerText = M3Typography.Create(M3TypeRole.BodyMedium, JamRoomViewModel.MicrophoneAccessText);
        _micBannerText.TextWrapping = TextWrapping.WrapWholeWords;
        _micBannerText.VerticalAlignment = VerticalAlignment.Center;
        _micBannerButton = new M3Button { Variant = M3ButtonVariant.Text, Size = M3ButtonSize.Small, Text = "Open Settings", VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(_micBannerButton, "Open microphone privacy settings");
        _micBannerButton.Click += async (_, _) =>
        {
            try { await Windows.System.Launcher.LaunchUriAsync(new Uri(JamRoomViewModel.MicrophoneSettingsUri)); }
            catch (Exception ex) when (ex is UriFormatException or InvalidOperationException or System.Runtime.InteropServices.COMException) { }
        };
        var micGrid = new Grid { ColumnSpacing = 12 };
        micGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        micGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        micGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        micGrid.Children.Add(_micBannerIcon);
        Grid.SetColumn(_micBannerText, 1);
        micGrid.Children.Add(_micBannerText);
        Grid.SetColumn(_micBannerButton, 2);
        micGrid.Children.Add(_micBannerButton);
        _micBanner = new Border { CornerRadius = M3Shapes.Medium, Padding = new Thickness(12, 8, 8, 8), Child = micGrid, Visibility = Visibility.Collapsed };
        AutomationProperties.SetLiveSetting(_micBanner, AutomationLiveSetting.Assertive);
        AutomationProperties.SetName(_micBanner, JamRoomViewModel.MicrophoneAccessText);

        // ---- device + channel
        _devicePicker = new JamPickerButton { Caption = "Input device", Glyph = MaterialSymbols.Mic };
        _devicePicker.ChoiceSelected += (_, e) => _bound?.SelectInputDevice(e.Choice.Id);
        _formatText = M3Typography.Create(M3TypeRole.BodySmall, string.Empty, tabular: true);
        // Aligned under the picker's device name (picker padding 16 + icon 24 + column spacing 12 = 52 DIP).
        _formatText.Margin = new Thickness(52, -4, 0, 0);
        AutomationProperties.SetAccessibilityView(_formatText, AccessibilityView.Raw);

        _channels = new M3SegmentedButtonGroup { SegmentHeight = 32, HorizontalAlignment = HorizontalAlignment.Stretch };
        for (int i = 0; i < InputCardViewModel.ChannelLabels.Count; i++)
        {
            _channels.Items.Add(new M3Segment(InputCardViewModel.ChannelLabels[i]) { Label = InputCardViewModel.ChannelAutomationNames[i] });
        }
        AutomationProperties.SetName(_channels, "Input channel");
        _channels.SelectionChanged += (_, e) =>
        {
            if (_syncingChannels || _bound is null || e.SelectedIndex < 0) return;
            _bound.InputChannelIndex = e.SelectedIndex;
            SyncChannels();
        };
        _channelLabel = M3Typography.Create(M3TypeRole.TitleSmall, "Channel");
        _channelLabel.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAccessibilityView(_channelLabel, AccessibilityView.Raw);
        // Label above the group: four equal segments beside the label left ~60 DIP each in the single-column card,
        // which clipped "Stereo" / "Mono" (seen in the Jam Room window screenshots).
        _channelLabel.HorizontalAlignment = HorizontalAlignment.Left;
        var channelRow = new StackPanel { Spacing = 8 };
        channelRow.Children.Add(_channelLabel);
        channelRow.Children.Add(_channels);

        // ---- live input meter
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

        // ---- gain
        var gainRow = JamUi.LabelRow("Gain", out _gainLabel, out _gainValue);
        _gain = new M3Slider
        {
            Minimum = -24,
            Maximum = 24,
            StepFrequency = InputCardViewModel.GainStep,
            SmallChange = InputCardViewModel.GainStep,
            LargeChange = 3,
            OriginValue = 0,
            ShowValueLabel = true,
            ShowStops = false,
            ValueLabelConverter = InputCardViewModel.FormatGain,
        };
        AutomationProperties.SetName(_gain, "Input gain");

        // ---- gate
        _gate = new M3Switch();
        var gateRow = JamUi.SwitchRow(_gate, "Noise gate", out _gateLabel, out _gateSupport);
        AutomationProperties.SetName(_gate, "Noise gate");
        var thresholdRow = JamUi.LabelRow("Threshold", out _gateThresholdLabel, out _gateThresholdValue);
        _gateThreshold = new M3Slider
        {
            Minimum = -80,
            Maximum = 0,
            StepFrequency = 1,
            SmallChange = 1,
            LargeChange = 6,
            ShowValueLabel = true,
            ShowStops = false,
            ValueLabelConverter = InputCardViewModel.FormatThreshold,
        };
        AutomationProperties.SetName(_gateThreshold, "Gate threshold");
        var thresholdStack = new StackPanel { Spacing = 0 };
        thresholdStack.Children.Add(thresholdRow);
        thresholdStack.Children.Add(_gateThreshold);
        _gateThresholdRow = thresholdStack;

        // ---- EQ
        _eqButton = new M3Button
        {
            Variant = M3ButtonVariant.Tonal,
            Size = M3ButtonSize.Small,
            Glyph = MaterialSymbols.GraphicEq,
            Text = "EQ · Off",
            IsToggleButton = true,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        _eqButton.Click += (_, _) =>
        {
            if (_bound is null) return;
            _bound.ToggleEQCommand.Execute(null);
        };
        _eqPanel = new EQPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 0) };
        AutomationProperties.SetName(_eqPanel, "Input equalizer");

        // ---- reverb
        var reverbRow = JamUi.LabelRow("Room reverb", out _reverbLabel, out _reverbValue);
        _reverb = new M3Slider
        {
            Minimum = 0,
            Maximum = 100,
            StepFrequency = 1,
            SmallChange = 5,
            LargeChange = 10,
            ShowValueLabel = true,
            ShowStops = false,
            ValueLabelConverter = InputCardViewModel.FormatReverb,
        };
        AutomationProperties.SetName(_reverb, "Room reverb mix");

        // ---- monitor
        _monitor = new M3Switch();
        var monitorRow = JamUi.SwitchRow(_monitor, "Monitor", out _monitorLabel, out _monitorSupport);
        _monitorSupport.Text = "Hear yourself through the output below";
        _monitorSupport.Visibility = Visibility.Visible;
        AutomationProperties.SetName(_monitor, "Monitor");
        AutomationProperties.SetHelpText(_monitor, _monitorSupport.Text);
        _monitorPicker = new JamPickerButton { Caption = "Monitor output", Glyph = MaterialSymbols.Headphones };
        _monitorPicker.ChoiceSelected += (_, e) => _bound?.SelectMonitorDevice(e.Choice.Id);
        var monitorLevelRow = JamUi.LabelRow("Monitor level", out _monitorLevelLabel, out _monitorLevelValue);
        _monitorLevel = new M3Slider
        {
            Minimum = 0,
            Maximum = 100,
            StepFrequency = 1,
            SmallChange = 1,
            LargeChange = 10,
            ShowValueLabel = true,
            ShowStops = false,
            ValueLabelFormat = "{0:0}%",
        };
        AutomationProperties.SetName(_monitorLevel, "Monitor level");
        _feedbackTip = JamUi.TipPill(MaterialSymbols.Headphones, out _feedbackTipIcon, out _feedbackTipText);
        _feedbackTipText.Text = InputCardViewModel.FeedbackTipText;
        AutomationProperties.SetName(_feedbackTip, InputCardViewModel.FeedbackTipText);

        // ---- assemble
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(header);
        stack.Children.Add(_latencyTip);
        stack.Children.Add(_micBanner);
        stack.Children.Add(_devicePicker);
        stack.Children.Add(_formatText);
        stack.Children.Add(channelRow);
        stack.Children.Add(meterRow);
        stack.Children.Add(Section(gainRow, _gain));
        stack.Children.Add(Divider());
        stack.Children.Add(gateRow);
        stack.Children.Add(_gateThresholdRow);
        stack.Children.Add(Divider());
        stack.Children.Add(_eqButton);
        stack.Children.Add(_eqPanel);
        stack.Children.Add(Section(reverbRow, _reverb));
        stack.Children.Add(Divider());
        stack.Children.Add(monitorRow);
        stack.Children.Add(_monitorPicker);
        stack.Children.Add(Section(monitorLevelRow, _monitorLevel));
        stack.Children.Add(_feedbackTip);

        _card = new M3Card { Variant = M3CardVariant.Filled, Child = stack, Padding = new Thickness(16) };
        AutomationProperties.SetName(_card, "Input");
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
            _eqPanel.ViewModel = null;
        };
        ActualThemeChanged += (_, _) => ApplyBrushes();
    }

    public InputCardViewModel? ViewModel
    {
        get => (InputCardViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    // ------------------------------------------------------------------ binding

    private void BuildBindings()
    {
        var syncGain = JamUi.BindSlider(_gain, () => _bound?.InputGainDb ?? 0, v => { if (_bound is not null) _bound.InputGainDb = v; });
        var syncThreshold = JamUi.BindSlider(_gateThreshold, () => _bound?.GateThresholdDb ?? -50, v => { if (_bound is not null) _bound.GateThresholdDb = v; });
        var syncReverb = JamUi.BindSlider(_reverb, () => _bound?.ReverbMixPercent ?? 0, v => { if (_bound is not null) _bound.ReverbMixPercent = v; });
        var syncMonitorLevel = JamUi.BindSlider(_monitorLevel, () => _bound?.MonitorLevelPercent ?? 80, v => { if (_bound is not null) _bound.MonitorLevelPercent = v; });
        var syncGate = JamUi.BindSwitch(_gate, () => _bound?.GateEnabled ?? false, v => { if (_bound is not null) _bound.GateEnabled = v; });
        var syncMonitor = JamUi.BindSwitch(_monitor, () => _bound?.MonitorEnabled ?? true, v => { if (_bound is not null) _bound.MonitorEnabled = v; });

        _bindings.On(() =>
        {
            syncGain();
            _gainValue.Text = _bound?.InputGainText ?? "0 dB";
        }, nameof(InputCardViewModel.InputGainDb), nameof(InputCardViewModel.InputGainText));

        _bindings.On(() =>
        {
            syncGate();
            syncThreshold();
            bool on = _bound?.GateEnabled == true;
            _gateThreshold.IsEnabled = on && _bound is not null;
            _gateThresholdLabel.Opacity = on ? 1 : M3StateLayer.DisabledContent;
            _gateThresholdValue.Opacity = on ? 1 : M3StateLayer.DisabledContent;
            _gateThresholdValue.Text = _bound?.GateThresholdText ?? string.Empty;
            SyncGateState();
        }, nameof(InputCardViewModel.GateEnabled), nameof(InputCardViewModel.GateThresholdDb), nameof(InputCardViewModel.GateThresholdText));

        _bindings.On(SyncGateState, nameof(InputCardViewModel.IsGateClosed));

        _bindings.On(() =>
        {
            syncReverb();
            _reverbValue.Text = _bound?.ReverbMixText ?? "Off";
        }, nameof(InputCardViewModel.ReverbMixPercent), nameof(InputCardViewModel.ReverbMixText));

        _bindings.On(() =>
        {
            syncMonitor();
            syncMonitorLevel();
            bool on = _bound?.MonitorEnabled == true;
            _monitorPicker.IsEnabled = on;
            _monitorLevel.IsEnabled = on;
            _monitorLevelLabel.Opacity = on ? 1 : M3StateLayer.DisabledContent;
            _monitorLevelValue.Opacity = on ? 1 : M3StateLayer.DisabledContent;
            _monitorLevelValue.Text = _bound?.MonitorLevelText ?? string.Empty;
        }, nameof(InputCardViewModel.MonitorEnabled), nameof(InputCardViewModel.MonitorLevelPercent), nameof(InputCardViewModel.MonitorLevelText));

        _bindings.On(SyncInputDevice,
            nameof(InputCardViewModel.InputDeviceLabel), nameof(InputCardViewModel.InputDeviceCaption), nameof(InputCardViewModel.IsInputDeviceMissing),
            nameof(InputCardViewModel.InputFormatText), nameof(InputCardViewModel.IsMonoDevice), nameof(InputCardViewModel.SelectedInputDevice));

        _bindings.On(SyncChannels, nameof(InputCardViewModel.InputChannelIndex), nameof(InputCardViewModel.IsMonoDevice));

        _bindings.On(SyncMonitorDevice,
            nameof(InputCardViewModel.MonitorDeviceLabel), nameof(InputCardViewModel.MonitorDeviceCaption), nameof(InputCardViewModel.IsMonitorDeviceMissing),
            nameof(InputCardViewModel.MonitorDeviceGlyph), nameof(InputCardViewModel.SelectedMonitorDevice));

        _bindings.On(SyncFeedbackTip, nameof(InputCardViewModel.ShowFeedbackTip));

        _bindings.On(SyncEQ, nameof(InputCardViewModel.IsEQEnabled), nameof(InputCardViewModel.EQSummary), nameof(InputCardViewModel.EQButtonText),
            nameof(InputCardViewModel.IsEQExpanded), nameof(InputCardViewModel.EQAutomationText));

        _bindings.On(SyncMeter, nameof(InputCardViewModel.InputLevelText), nameof(InputCardViewModel.IsClipping), nameof(InputCardViewModel.InputLevelAutomationText));

        _bindings.On(SyncLatency, nameof(InputCardViewModel.HasLatency), nameof(InputCardViewModel.LatencyText), nameof(InputCardViewModel.IsLatencyHigh),
            nameof(InputCardViewModel.LatencyDetail));

        _bindings.On(SyncMicBanner, nameof(InputCardViewModel.IsMicrophoneAccessDenied));
    }

    private void Rebind()
    {
        var vm = IsLoaded ? ViewModel : null;
        if (!ReferenceEquals(_bound, vm))
        {
            _bindings.Attach(vm);
            _bound = vm;
        }
        _meter.Meter = vm?.InputMeter;
        _card.IsEnabled = vm is not null;
        _bindings.RunAll();
    }

    private void SyncInputDevice()
    {
        var vm = _bound;
        _devicePicker.Text = vm?.InputDeviceLabel ?? InputCardViewModel.DefaultInputLabel;
        _devicePicker.Caption = vm?.InputDeviceCaption ?? "Input device";
        _devicePicker.Glyph = vm?.IsInputDeviceMissing == true ? MaterialSymbols.MicOff : MaterialSymbols.Mic;
        _devicePicker.ChoicesProvider = vm is null ? null : vm.GetInputDeviceChoices;
        string format = vm?.InputFormatText ?? string.Empty;
        _formatText.Text = vm?.IsInputDeviceMissing == true ? "Disconnected — pick another input" : format;
        JamUi.SetVisible(_formatText, _formatText.Text.Length > 0);
        AutomationProperties.SetHelpText(_devicePicker, _formatText.Text);
        ApplyMissingBrush(_formatText, vm?.IsInputDeviceMissing == true);
    }

    private void SyncChannels()
    {
        var vm = _bound;
        _syncingChannels = true;
        try
        {
            for (int i = 0; i < _channels.Items.Count; i++)
            {
                _channels.Items[i].IsEnabled = vm?.IsChannelAvailable(i) ?? true;
            }
            int index = vm?.InputChannelIndex ?? 3;
            if (_channels.SelectedIndex != index) _channels.SelectedIndex = index;
        }
        finally
        {
            _syncingChannels = false;
        }
    }

    private void SyncMonitorDevice()
    {
        var vm = _bound;
        _monitorPicker.Text = vm?.MonitorDeviceLabel ?? InputCardViewModel.DefaultOutputLabel;
        _monitorPicker.Caption = vm?.MonitorDeviceCaption ?? "Monitor output";
        _monitorPicker.Glyph = vm?.MonitorDeviceGlyph ?? MaterialSymbols.Headphones;
        _monitorPicker.ChoicesProvider = vm is null ? null : vm.GetMonitorDeviceChoices;
        AutomationProperties.SetHelpText(_monitorPicker, vm?.IsMonitorDeviceMissing == true ? "Disconnected" : string.Empty);
        SyncFeedbackTip();
    }

    private void SyncFeedbackTip() => JamUi.SetVisible(_feedbackTip, _bound?.ShowFeedbackTip == true);

    private void SyncGateState()
    {
        var vm = _bound;
        if (vm is null || !vm.GateEnabled)
        {
            _gateSupport.Visibility = Visibility.Collapsed;
            return;
        }
        _gateSupport.Text = vm.IsGateClosed ? "Closed — input below the threshold" : "Mutes the input below the threshold";
        _gateSupport.Visibility = Visibility.Visible;
        AutomationProperties.SetHelpText(_gate, _gateSupport.Text);
    }

    private void SyncEQ()
    {
        var vm = _bound;
        _eqButton.Text = vm?.EQButtonText ?? "EQ · Off";
        bool expanded = vm?.IsEQExpanded == true;
        if (_eqButton.IsChecked != expanded) _eqButton.IsChecked = expanded;
        AutomationProperties.SetName(_eqButton, vm?.EQAutomationText ?? "Equalizer");
        AutomationProperties.SetHelpText(_eqButton, expanded ? "Hide the input equalizer" : "Show the input equalizer");
        _eqPanel.ViewModel = expanded && vm is not null ? vm.EQ : null;
        JamUi.SetVisible(_eqPanel, expanded);
    }

    private void SyncMeter()
    {
        var vm = _bound;
        _meterText.Text = vm?.InputLevelText ?? "−∞ dB";
        string name = vm?.InputLevelAutomationText ?? "Input level";
        AutomationProperties.SetName(_meter, name);
        _meterText.Foreground = JamUi.Brush(vm?.IsClipping == true ? MaterialColorRole.Error : MaterialColorRole.OnSurfaceVariant, this);
    }

    private void SyncLatency()
    {
        var vm = _bound;
        _latencyText.Text = vm?.LatencyText ?? "— ms";
        string detail = vm?.LatencyDetail ?? "Latency is measured while the room is live.";
        AutomationProperties.SetName(_latencyChip, "Latency " + (vm?.HasLatency == true ? vm.LatencyText : "not measured"));
        AutomationProperties.SetHelpText(_latencyChip, detail);
        M3Tooltip.Set(_latencyChip, detail);
        bool high = vm?.IsLatencyHigh == true;
        _latencyIcon.Glyph = high ? MaterialSymbols.Warning : MaterialSymbols.Speed;
        bool wasVisible = _latencyTip.Visibility == Visibility.Visible;
        JamUi.SetVisible(_latencyTip, high);
        if (high && !wasVisible) JamUi.RaiseLiveRegion(_latencyTip);
        ApplyLatencyBrushes();
    }

    private void SyncMicBanner()
    {
        bool show = _bound?.IsMicrophoneAccessDenied == true;
        bool wasVisible = _micBanner.Visibility == Visibility.Visible;
        JamUi.SetVisible(_micBanner, show);
        if (show && !wasVisible) JamUi.RaiseLiveRegion(_micBanner);
    }

    // ------------------------------------------------------------------ visuals

    private static StackPanel Section(UIElement labelRow, UIElement slider)
    {
        var s = new StackPanel { Spacing = 0 };
        s.Children.Add(labelRow);
        s.Children.Add(slider);
        return s;
    }

    private readonly List<Border> _dividers = new();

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
        foreach (var t in new[] { _channelLabel, _gainLabel, _gateLabel, _gateThresholdLabel, _reverbLabel, _monitorLabel, _monitorLevelLabel })
        {
            t.Foreground = onSurface;
        }
        foreach (var t in new[] { _gainValue, _gateThresholdValue, _reverbValue, _monitorLevelValue, _meterLabel, _gateSupport, _monitorSupport, _formatText })
        {
            t.Foreground = onSurfaceVariant;
        }
        foreach (var d in _dividers) d.Background = JamUi.Brush(MaterialColorRole.OutlineVariant, this);

        _micBanner.Background = JamUi.Brush(MaterialColorRole.ErrorContainer, this);
        _micBannerText.Foreground = JamUi.Brush(MaterialColorRole.OnErrorContainer, this);
        _micBannerIcon.Foreground = JamUi.Brush(MaterialColorRole.OnErrorContainer, this);

        _feedbackTip.Background = JamUi.Brush(MaterialColorRole.SecondaryContainer, this);
        _feedbackTipText.Foreground = JamUi.Brush(MaterialColorRole.OnSecondaryContainer, this);
        _feedbackTipIcon.Foreground = JamUi.Brush(MaterialColorRole.OnSecondaryContainer, this);

        ApplyLatencyBrushes();
        ApplyMissingBrush(_formatText, _bound?.IsInputDeviceMissing == true);
        SyncMeter();
    }

    private void ApplyLatencyBrushes()
    {
        bool high = _bound?.IsLatencyHigh == true;
        var theme = ThemeService.Current;
        if (high)
        {
            _latencyChip.Background = theme.GetBrush("M3WarningContainer", this);
            _latencyChip.BorderBrush = theme.GetBrush("M3WarningContainer", this);
            _latencyText.Foreground = theme.GetBrush("M3OnWarningContainer", this);
            _latencyIcon.Foreground = theme.GetBrush("M3OnWarningContainer", this);
        }
        else
        {
            _latencyChip.Background = null;
            _latencyChip.BorderBrush = JamUi.Brush(MaterialColorRole.OutlineVariant, this);
            _latencyText.Foreground = JamUi.Brush(MaterialColorRole.OnSurfaceVariant, this);
            _latencyIcon.Foreground = JamUi.Brush(MaterialColorRole.Primary, this);
        }
        _latencyTip.Background = theme.GetBrush("M3WarningContainer", this);
        _latencyTipText.Foreground = theme.GetBrush("M3OnWarningContainer", this);
        _latencyTipIcon.Foreground = theme.GetBrush("M3OnWarningContainer", this);
    }

    private void ApplyMissingBrush(TextBlock text, bool missing) =>
        text.Foreground = JamUi.Brush(missing ? MaterialColorRole.Error : MaterialColorRole.OnSurfaceVariant, this);
}
