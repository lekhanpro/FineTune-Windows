// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using System.Globalization;
using FineTune.DesignSystem;
using FineTune.Material;
using FineTune.Material.ColorScience;
using FineTune.Models;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.System;

namespace FineTune.Components;

/// <summary>
/// Expanded inline EQ panel (upstream <c>EQPanelView</c> + <c>EQSliderView</c> + <c>EQPresetPicker</c>), Material 3
/// Expressive: filled card with the EQ <see cref="M3Switch"/>, a header middle slot that shows the save (<c>+</c>,
/// custom curve) or rename (pencil, user preset) action or the inline preset-name field with confirm / cancel icon
/// buttons, the "Preset" caption with a tonal menu button opening the grouped preset menu ("My Presets" first and only
/// when non-empty, then Utility / Speech / Listening / Music / Media; user rows reveal a delete button on hover or
/// focus, Delete key also deletes) and a reset button; below, 10 <see cref="M3VerticalSlider"/> bands (−12…+12 dB,
/// fill from 0 dB, 5 tick marks each side, integer "+3dB" bubble while dragging, double-click resets to 0 dB, frequency
/// and "Hz" labels) over the named <see cref="SpectrumHost"/> layer that hosts the live spectrum. While the EQ is off
/// the bands are disabled (no pointer, wheel or keyboard input). The panel springs open when it loads; hosts can await
/// <see cref="CollapseAsync"/> before unloading it for a springy close.
/// </summary>
public sealed partial class EQPanel : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(EQPanelViewModel), typeof(EQPanel), new PropertyMetadata(null, OnViewModelChanged));

    public static readonly DependencyProperty ShowSpectrumProperty = DependencyProperty.Register(
        nameof(ShowSpectrum), typeof(bool), typeof(EQPanel), new PropertyMetadata(true, (d, _) => ((EQPanel)d).UpdateSpectrum()));

    public static readonly DependencyProperty SpectrumContentProperty = DependencyProperty.Register(
        nameof(SpectrumContent), typeof(UIElement), typeof(EQPanel), new PropertyMetadata(null, (d, _) => ((EQPanel)d).UpdateSpectrum()));

    /// <summary>Header text of the user-preset section (upstream "My Presets").</summary>
    public const string UserPresetsHeader = "My Presets";

    /// <summary>Slider area height (DIP).</summary>
    public const double BandHeight = 132;

    private const double BandSliderWidth = 32;
    private const double BandTrackThickness = 12;

    private readonly List<BandColumn> _columns = new();
    private EQPanelViewModel? _subscribed;
    private SpectrumView? _autoSpectrum;
    private bool _syncingSwitch;
    private bool _syncingName;
    private bool _expanded;

    public EQPanel()
    {
        InitializeComponent();
        TierBIcon.Glyph = M3Glyphs.Warning;
        SaveButton.Glyph = M3Glyphs.AddCircle;
        RenameButton.Glyph = M3Glyphs.Edit;
        ConfirmNameButton.Glyph = M3Glyphs.Check;
        CancelNameButton.Glyph = M3Glyphs.Close;
        ResetButton.Glyph = M3Glyphs.RestartAlt;
        PresetButton.Glyph = M3Glyphs.ExpandMore;
        PanelChrome.StyleTextField(NameEditor, pill: false);
        NameEditor.MinHeight = 32;
        NameEditor.Padding = new Thickness(10, 5, 6, 4);

        EnableSwitch.Toggled += OnEnableSwitchToggled;
        PresetButton.Click += (_, _) => OpenPresetMenu();
        PresetFlyout.Opening += (_, _) => RebuildPresetList();
        PresetFlyout.Opened += (_, _) => FocusSelectedPreset();
        RenameButton.Click += (_, _) =>
        {
            var vm = ViewModel;
            if (vm?.SelectedItem is { IsUser: true } item) vm.BeginRenamePresetCommand.Execute(item);
        };
        NameEditor.TextChanged += OnNameEditorTextChanged;
        NameEditor.KeyDown += OnNameEditorKeyDown;
        PanelChrome.EnableArrowNavigation(PresetList);

        BuildBandColumns();
        Loaded += OnLoaded;
        Unloaded += (_, _) => { if (!IsLoaded) Subscribe(null); }; // late Unloaded after a reparent: still live
    }

    /// <summary>The EQ panel view model (<c>AppRowViewModel.EQ</c>, Jam Room input EQ …).</summary>
    public EQPanelViewModel? ViewModel
    {
        get => (EQPanelViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    /// <summary>
    /// When true (default) and no <see cref="SpectrumContent"/> is set, a <see cref="SpectrumView"/> for the panel's app
    /// is placed in <see cref="SpectrumHost"/> (live while the EQ is on). Set false to keep the layer empty.
    /// </summary>
    public bool ShowSpectrum
    {
        get => (bool)GetValue(ShowSpectrumProperty);
        set => SetValue(ShowSpectrumProperty, value);
    }

    /// <summary>Custom content for the spectrum layer behind the bands (replaces the automatic spectrum view).</summary>
    public UIElement? SpectrumContent
    {
        get => (UIElement?)GetValue(SpectrumContentProperty);
        set => SetValue(SpectrumContentProperty, value);
    }

    /// <summary>The automatic spectrum view (null when not shown).</summary>
    public SpectrumView? Spectrum => _autoSpectrum;

    /// <summary>Springy collapse; await it before unloading the panel for an animated close.</summary>
    public Task CollapseAsync() => PanelChrome.PlayCollapseAsync(RootPanel);

    /// <summary>Opens the preset menu (keyboard shortcut hosts, tests).</summary>
    public void OpenPresetMenu()
    {
        if (ViewModel is null) return;
        PresetFlyout.ShowAt(PresetButton);
    }

    // ------------------------------------------------------------------ lifecycle / view model

    private static void OnViewModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var panel = (EQPanel)d;
        if (panel.PresetFlyout.IsOpen) panel.PresetFlyout.Hide();
        if (panel.IsLoaded) panel.Subscribe(e.NewValue as EQPanelViewModel);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Subscribe(ViewModel);
        if (_expanded) return;
        _expanded = true;
        if (!M3Motion.AnimationsEnabled) return;
        // Hide for the first layout pass, then spring the height open from 0.
        RootPanel.Opacity = 0;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => PanelChrome.PlayExpand(RootPanel));
    }

    private void Subscribe(EQPanelViewModel? vm)
    {
        if (ReferenceEquals(_subscribed, vm))
        {
            if (vm is not null) SyncAll();
            return;
        }
        if (_subscribed is not null)
        {
            _subscribed.PropertyChanged -= OnViewModelPropertyChanged;
            foreach (var column in _columns) column.Detach();
        }
        _subscribed = vm;
        if (vm is not null)
        {
            vm.PropertyChanged += OnViewModelPropertyChanged;
            for (int i = 0; i < _columns.Count && i < vm.Bands.Count; i++) _columns[i].Attach(vm.Bands[i]);
        }
        SyncAll();
    }

    private void SyncAll()
    {
        var vm = _subscribed;
        bool hasVm = vm is not null;
        EnableSwitch.IsEnabled = hasVm;
        PresetButton.IsEnabled = hasVm;
        ResetButton.IsEnabled = hasVm;
        SaveButton.Command = vm?.BeginSavePresetCommand;
        ConfirmNameButton.Command = vm?.CommitPresetNameCommand;
        CancelNameButton.Command = vm?.CancelPresetNameCommand;
        ResetButton.Command = vm?.ResetBandsCommand;
        TierBButton.Command = vm?.InstallFullDspCommand;
        if (vm is not null)
        {
            TierBDetail.Text = vm.TierBCalloutDetail;
            TierBButton.Text = vm.TierBCalloutText;
        }
        SyncEnabled();
        SyncPresetName();
        SyncHeaderActions();
        SyncNaming(focus: false);
        SyncTierB();
        UpdateSpectrum();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!ReferenceEquals(sender, _subscribed)) return;
        switch (e.PropertyName)
        {
            case nameof(EQPanelViewModel.IsEnabled):
                SyncEnabled();
                break;
            case nameof(EQPanelViewModel.CurrentPresetName):
                SyncPresetName();
                break;
            case nameof(EQPanelViewModel.SelectedItem):
            case nameof(EQPanelViewModel.CanSaveUserPreset):
            case nameof(EQPanelViewModel.HasUserPresets):
                SyncHeaderActions();
                break;
            case nameof(EQPanelViewModel.IsNamingPreset):
                SyncNaming(focus: true);
                SyncHeaderActions();
                break;
            case nameof(EQPanelViewModel.NamingTarget):
                SyncNamingLabels();
                break;
            case nameof(EQPanelViewModel.PresetNameDraft):
                SyncNameText();
                break;
            case nameof(EQPanelViewModel.ShowTierBCallout):
                SyncTierB();
                break;
        }
    }

    // ------------------------------------------------------------------ header

    private void SyncEnabled()
    {
        var vm = _subscribed;
        bool on = vm?.IsEnabled == true;
        _syncingSwitch = true;
        try { EnableSwitch.IsOn = on; }
        finally { _syncingSwitch = false; }
        // A disabled EQ blocks all band input (pointer, wheel, keyboard) and dims the bands.
        foreach (var column in _columns) column.SetAvailable(vm is not null && on);
        if (_autoSpectrum is not null) _autoSpectrum.IsLive = on;
    }

    private void OnEnableSwitchToggled(object? sender, RoutedEventArgs e)
    {
        if (_syncingSwitch || _subscribed is null) return;
        _subscribed.IsEnabled = EnableSwitch.IsOn;
    }

    private void SyncPresetName()
    {
        string name = _subscribed?.CurrentPresetName ?? EQPanelViewModel.CustomPresetName;
        PresetButton.Text = name;
        AutomationProperties.SetName(PresetButton, "Preset: " + name);
        M3Tooltip.Set(PresetButton, "Choose a preset");
    }

    private void SyncHeaderActions()
    {
        var vm = _subscribed;
        bool naming = vm?.IsNamingPreset == true;
        bool canSave = vm is not null && !naming && vm.CanSaveUserPreset;
        bool canRename = vm is not null && !naming && vm.SelectedItem is { IsUser: true };
        SaveButton.Visibility = canSave ? Visibility.Visible : Visibility.Collapsed;
        RenameButton.Visibility = canRename ? Visibility.Visible : Visibility.Collapsed;
        ActionSlot.Visibility = naming ? Visibility.Collapsed : Visibility.Visible;
        AnimateIn(SaveButton, canSave);
        AnimateIn(RenameButton, canRename);
    }

    private static void AnimateIn(UIElement element, bool visible)
    {
        if (!visible) return;
        element.Opacity = 0;
        M3Motion.AnimateOpacity(element, 1f, M3Motion.FastEffects);
    }

    private void SyncNaming(bool focus)
    {
        var vm = _subscribed;
        bool naming = vm?.IsNamingPreset == true;
        NamingSlot.Visibility = naming ? Visibility.Visible : Visibility.Collapsed;
        PresetCaption.Visibility = naming ? Visibility.Collapsed : Visibility.Visible;
        ResetButton.Visibility = naming ? Visibility.Collapsed : Visibility.Visible;
        SyncNamingLabels();
        if (!naming || vm is null) return;

        // Upstream starts a new preset name empty (renames start with the current name).
        if (vm.NamingTarget is null && focus && vm.PresetNameDraft.Length > 0) vm.PresetNameDraft = string.Empty;
        SyncNameText();
        if (!focus) return;
        NamingSlot.Opacity = 0;
        M3Motion.AnimateOpacity(NamingSlot, 1f, M3Motion.FastEffects);
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!ReferenceEquals(_subscribed, vm) || !vm.IsNamingPreset) return;
            NameEditor.Focus(FocusState.Programmatic);
            NameEditor.SelectAll();
        });
    }

    private void SyncNamingLabels()
    {
        bool rename = _subscribed?.NamingTarget is not null;
        ConfirmNameButton.Label = rename ? "Confirm rename" : "Save preset";
        AutomationProperties.SetName(ConfirmNameButton, rename ? "Confirm rename preset" : "Confirm save preset");
        AutomationProperties.SetName(CancelNameButton, rename ? "Cancel renaming preset" : "Cancel saving preset");
    }

    private void SyncNameText()
    {
        var vm = _subscribed;
        string draft = vm?.PresetNameDraft ?? string.Empty;
        if (NameEditor.Text == draft) return;
        _syncingName = true;
        try { NameEditor.Text = draft; }
        finally { _syncingName = false; }
    }

    private void OnNameEditorTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingName || _subscribed is null || !_subscribed.IsNamingPreset) return;
        _subscribed.PresetNameDraft = NameEditor.Text;
    }

    private void OnNameEditorKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var vm = _subscribed;
        if (vm is null) return;
        switch (e.Key)
        {
            case VirtualKey.Enter:
                vm.PresetNameDraft = NameEditor.Text;
                if (vm.CommitPresetNameCommand.CanExecute(null)) vm.CommitPresetNameCommand.Execute(null);
                e.Handled = true;
                break;
            case VirtualKey.Escape:
                vm.CancelPresetNameCommand.Execute(null);
                e.Handled = true; // never reaches the popup's layered Esc
                break;
        }
    }

    private void SyncTierB()
    {
        TierBCallout.Visibility = _subscribed?.ShowTierBCallout == true ? Visibility.Visible : Visibility.Collapsed;
    }

    // ------------------------------------------------------------------ spectrum layer

    private void UpdateSpectrum()
    {
        if (SpectrumContent is { } custom)
        {
            RemoveAutoSpectrum();
            if (!SpectrumHost.Children.Contains(custom))
            {
                SpectrumHost.Children.Clear();
                SpectrumHost.Children.Add(custom);
            }
            return;
        }

        string? appId = _subscribed?.App?.AppId;
        if (!ShowSpectrum || appId is null || !IsLoaded)
        {
            RemoveAutoSpectrum();
            return;
        }
        if (_autoSpectrum is null)
        {
            _autoSpectrum = new SpectrumView { BarOpacity = 0.2 };
            SpectrumHost.Children.Insert(0, _autoSpectrum);
        }
        _autoSpectrum.AppId = appId;
        _autoSpectrum.IsLive = _subscribed?.IsEnabled == true;
    }

    private void RemoveAutoSpectrum()
    {
        if (_autoSpectrum is null) return;
        SpectrumHost.Children.Remove(_autoSpectrum);
        _autoSpectrum = null;
    }

    // ------------------------------------------------------------------ bands

    private void BuildBandColumns()
    {
        BandsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(BandHeight) });
        BandsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < EQSettings.BandCount; i++)
        {
            BandsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var column = new BandColumn(i);
            Grid.SetColumn(column.SliderCell, i);
            Grid.SetColumn(column.Labels, i);
            Grid.SetRow(column.Labels, 1);
            BandsGrid.Children.Add(column.SliderCell);
            BandsGrid.Children.Add(column.Labels);
            _columns.Add(column);
        }
    }

    /// <summary>Upstream bubble format: integer dB, explicit sign, no space ("+3dB", "-4dB", "+0dB").</summary>
    public static string FormatBubble(double gainDb)
    {
        int rounded = (int)Math.Round(gainDb, MidpointRounding.AwayFromZero);
        return (rounded < 0 ? "-" : "+") + Math.Abs(rounded).ToString(CultureInfo.InvariantCulture) + "dB";
    }

    /// <summary>Narrator name of a band ("32 Hz", "1 kHz", "16 kHz").</summary>
    public static string BandAutomationName(double frequency) => frequency >= 1000
        ? (frequency / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + " kHz"
        : frequency.ToString("0", CultureInfo.InvariantCulture) + " Hz";

    /// <summary>One band: tick marks + vertical slider, frequency + "Hz" labels; two-way synced with its view model.</summary>
    private sealed class BandColumn
    {
        private readonly M3VerticalSlider _slider;
        private readonly TextBlock _label;
        private readonly TextBlock _unit;
        private EQBandViewModel? _band;
        private bool _syncing;

        public BandColumn(int index)
        {
            _slider = new M3VerticalSlider
            {
                Minimum = EQBandViewModel.MinGainDb,
                Maximum = EQBandViewModel.MaxGainDb,
                OriginValue = 0,
                SmallChange = 0.5,
                LargeChange = 3,
                StepFrequency = 0,
                ShowStops = true,
                ShowValueLabel = true,
                ValueLabelConverter = FormatBubble,
                TrackThickness = BandTrackThickness,
                Width = BandSliderWidth,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Stretch,
                IsEnabled = false,
            };
            _slider.ValueChanged += OnSliderValueChanged;
            _slider.DoubleTapped += (_, e) =>
            {
                if (_band is null || !_slider.IsEnabled) return;
                _band.ResetCommand.Execute(null);
                e.Handled = true;
            };

            SliderCell = new Grid();
            SliderCell.Children.Add(new EQTickMarks { TrackThickness = BandTrackThickness });
            SliderCell.Children.Add(_slider);

            _label = M3Typography.Create(M3TypeRole.LabelSmall, EQSettings.BandLabels[index], tabular: true);
            _label.HorizontalAlignment = HorizontalAlignment.Center;
            _label.TextAlignment = TextAlignment.Center;
            _unit = M3Typography.Create(M3TypeRole.LabelSmall, "Hz");
            _unit.HorizontalAlignment = HorizontalAlignment.Center;
            _unit.Opacity = 0.7;
            Labels = new StackPanel { Margin = new Thickness(0, 2, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
            Labels.Children.Add(_label);
            Labels.Children.Add(_unit);
            AutomationProperties.SetAccessibilityView(Labels, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            Labels.ActualThemeChanged += (_, _) => ApplyLabelBrushes();
            Labels.Loaded += (_, _) => ApplyLabelBrushes();
        }

        public Grid SliderCell { get; }

        public StackPanel Labels { get; }

        public void Attach(EQBandViewModel band)
        {
            Detach();
            _band = band;
            band.PropertyChanged += OnBandPropertyChanged;
            AutomationProperties.SetName(_slider, BandAutomationName(band.Frequency));
            SyncFromBand();
        }

        public void Detach()
        {
            if (_band is null) return;
            _band.PropertyChanged -= OnBandPropertyChanged;
            _band = null;
        }

        public void SetAvailable(bool available)
        {
            _slider.IsEnabled = available && _band is not null;
            M3Motion.AnimateOpacity(Labels, available ? 1f : (float)M3StateLayer.DisabledContent, M3Motion.DefaultEffects);
        }

        private void ApplyLabelBrushes()
        {
            var brush = ThemeService.Current.GetBrush(MaterialColorRole.OnSurfaceVariant, Labels);
            _label.Foreground = brush;
            _unit.Foreground = brush;
        }

        private void SyncFromBand()
        {
            if (_band is null) return;
            _syncing = true;
            try { _slider.Value = _band.GainDb; }
            finally { _syncing = false; }
            M3Tooltip.Set(_slider, _band.ToolTip);
        }

        private void OnBandPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(EQBandViewModel.GainDb) or nameof(EQBandViewModel.ToolTip)) SyncFromBand();
        }

        private void OnSliderValueChanged(object? sender, M3ValueChangedEventArgs e)
        {
            if (_syncing || _band is null || !_slider.IsEnabled) return;
            _band.GainDb = e.NewValue;
        }
    }

    // ------------------------------------------------------------------ preset menu

    private void RebuildPresetList()
    {
        PresetList.Children.Clear();
        var vm = _subscribed;
        if (vm is null) return;

        bool first = true;
        // "My Presets" first, only when it has entries (upstream GroupedDropdownMenu order).
        var user = vm.PresetGroups.FirstOrDefault(g => g.IsUserGroup);
        if (user is not null && user.Items.Count > 0)
        {
            PresetList.Children.Add(PanelChrome.CreateSectionHeader(UserPresetsHeader, first));
            first = false;
            foreach (var item in user.Items) PresetList.Children.Add(CreatePresetRow(vm, item));
        }
        foreach (var group in vm.PresetGroups)
        {
            if (group.IsUserGroup || group.Items.Count == 0) continue;
            PresetList.Children.Add(PanelChrome.CreateSectionHeader(group.Header, first));
            first = false;
            foreach (var item in group.Items) PresetList.Children.Add(CreatePresetRow(vm, item));
        }
    }

    private PanelListItem CreatePresetRow(EQPanelViewModel vm, EQPresetItem item)
    {
        var row = new PanelListItem
        {
            Headline = item.DisplayName,
            IsSelected = item.IsSelected,
            ShowSelectionCheck = true,
            MinHeight = 36,
        };
        AutomationProperties.SetName(row, item.DisplayName);
        row.Click += (_, _) =>
        {
            PresetFlyout.Hide();
            vm.ApplyPresetCommand.Execute(item);
        };

        if (item.IsUser)
        {
            var delete = new M3IconButton
            {
                Glyph = M3Glyphs.Cancel,
                ButtonSize = 28,
                IconSize = 16,
                Label = "Delete preset",
                IsTabStop = false,
                Opacity = 0,
                IsHitTestVisible = false,
            };
            AutomationProperties.SetName(delete, "Delete preset " + item.DisplayName);
            delete.Click += (_, _) => DeleteUserPreset(vm, item, row);
            row.Trailing = delete;
            row.InteractionChanged += (_, _) =>
            {
                bool show = row.IsHoveredOrFocused;
                delete.IsHitTestVisible = show;
                M3Motion.AnimateOpacity(delete, show ? 1f : 0f, M3Motion.FastEffects);
            };
            row.KeyDown += (_, e) =>
            {
                if (e.Key != VirtualKey.Delete) return;
                DeleteUserPreset(vm, item, row);
                e.Handled = true;
            };
            AutomationProperties.SetHelpText(row, "Press Delete to remove this preset");
        }

        PropertyChangedEventHandler handler = (_, e) =>
        {
            if (e.PropertyName == nameof(EQPresetItem.IsSelected)) row.IsSelected = item.IsSelected;
            else if (e.PropertyName == nameof(EQPresetItem.DisplayName)) row.Headline = item.DisplayName;
        };
        PanelChrome.TieToLifetime(row, item, handler);
        return row;
    }

    private void DeleteUserPreset(EQPanelViewModel vm, EQPresetItem item, PanelListItem row)
    {
        int index = Math.Max(0, PresetList.Children.IndexOf(row));
        vm.DeletePresetCommand.Execute(item);
        // The menu stays open (upstream): rebuild and keep keyboard focus near the deleted row.
        RebuildPresetList();
        var rows = PresetList.Children.OfType<PanelListItem>().ToList();
        if (rows.Count == 0) return;
        var target = PresetList.Children.Skip(index).OfType<PanelListItem>().FirstOrDefault() ?? rows[^1];
        target.Focus(FocusState.Keyboard);
    }

    private void FocusSelectedPreset()
    {
        var rows = PresetList.Children.OfType<PanelListItem>().ToList();
        if (rows.Count == 0) return;
        var target = rows.FirstOrDefault(r => r.IsSelected) ?? rows[0];
        target.Focus(FocusState.Programmatic);
        target.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.5, AnimationDesired = false });
    }
}

/// <summary>
/// Tick marks beside an EQ band track (upstream <c>EQSliderView</c>): 5 ticks of 3 × 1 dp on each side at
/// −12 / −6 / 0 / +6 / +12 dB (aligned with the <see cref="M3SliderBase"/> handle travel) in <c>OutlineVariant</c>, the
/// 0 dB tick drawn longer (unity marker). Decorative.
/// </summary>
public sealed partial class EQTickMarks : Canvas
{
    private const int TickCount = 5;
    private const double TickLength = 3;
    private const double UnityLength = 6;
    private const double TickGap = 3;
    private readonly List<Rectangle> _ticks = new();

    public EQTickMarks()
    {
        IsHitTestVisible = false;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
        AutomationProperties.SetAccessibilityView(this, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        for (int i = 0; i < TickCount * 2; i++)
        {
            var tick = new Rectangle { Height = 1, RadiusX = 0.5, RadiusY = 0.5 };
            _ticks.Add(tick);
            Children.Add(tick);
        }
        SizeChanged += (_, _) => LayoutTicks();
        ActualThemeChanged += (_, _) => ApplyBrush();
        Loaded += (_, _) =>
        {
            ApplyBrush();
            LayoutTicks();
        };
    }

    /// <summary>Track thickness of the slider the ticks sit beside.</summary>
    public double TrackThickness { get; set; } = 12;

    private void ApplyBrush()
    {
        Brush brush = ThemeService.Current.GetBrush(MaterialColorRole.OutlineVariant, this);
        foreach (var tick in _ticks) tick.Fill = brush;
    }

    private void LayoutTicks()
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        double travel = Math.Max(0, h - M3SliderBase.HandleThickness);
        double cx = w / 2;
        for (int i = 0; i < TickCount; i++)
        {
            double f = (double)i / (TickCount - 1);
            double y = h - (M3SliderBase.HandleThickness / 2 + f * travel) - 0.5;
            double len = i == TickCount / 2 ? UnityLength : TickLength;
            Rectangle left = _ticks[i * 2];
            Rectangle right = _ticks[i * 2 + 1];
            left.Width = len;
            right.Width = len;
            left.Height = right.Height = i == TickCount / 2 ? 1.5 : 1;
            SetLeft(left, cx - TrackThickness / 2 - TickGap - len);
            SetLeft(right, cx + TrackThickness / 2 + TickGap);
            SetTop(left, y);
            SetTop(right, y);
        }
    }
}
