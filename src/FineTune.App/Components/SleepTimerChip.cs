// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using FineTune.Material;
using FineTune.Material.ColorScience;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace FineTune.Components;

/// <summary>
/// Popup header sleep-timer chip: nights-stay icon, remaining time (tabular) and an <see cref="M3WavyProgress"/>
/// showing the remaining fraction (tertiary colours while the final fade runs). Click / Enter / Space opens
/// <see cref="SleepTimerMenu"/> (+15 min, presets, custom, turn off). Collapsed while the timer is off (unless
/// <see cref="AutoHide"/> is false). <see cref="ViewModel"/> defaults to <see cref="SleepTimerViewModel.Shared"/>.
/// </summary>
public sealed partial class SleepTimerChip : M3ControlBase
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(SleepTimerViewModel), typeof(SleepTimerChip), new PropertyMetadata(null, (d, _) => ((SleepTimerChip)d).Rebind()));

    public static readonly DependencyProperty AutoHideProperty = DependencyProperty.Register(
        nameof(AutoHide), typeof(bool), typeof(SleepTimerChip), new PropertyMetadata(true, (d, _) => ((SleepTimerChip)d).UpdateContent()));

    private readonly Border _container;
    private readonly Border _stateLayer;
    private readonly MaterialIcon _icon;
    private readonly TextBlock _label;
    private readonly M3WavyProgress _progress;
    private SleepTimerViewModel? _bound;
    private MenuFlyout? _openMenu;

    public SleepTimerChip()
    {
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
        _icon = new MaterialIcon { Glyph = MaterialSymbols.Bedtime, Size = 18, Fill = true, VerticalAlignment = VerticalAlignment.Center };
        _label = M3Typography.Create(M3TypeRole.LabelLarge, "0:00", emphasized: true, tabular: true);
        _label.VerticalAlignment = VerticalAlignment.Center;
        _progress = new M3WavyProgress
        {
            Width = 44,
            Height = 12,
            Thickness = 3,
            Amplitude = 2,
            Wavelength = 12,
            Maximum = 1,
            VerticalAlignment = VerticalAlignment.Center,
            ActiveRole = MaterialColorRole.Primary,
        };
        AutomationProperties.SetAccessibilityView(_progress, AccessibilityView.Raw);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(_icon);
        row.Children.Add(_label);
        row.Children.Add(_progress);
        _stateLayer = new Border { IsHitTestVisible = false, CornerRadius = M3Shapes.Small, Margin = new Thickness(-8, 0, -12, 0) };
        var layers = new Grid();
        layers.Children.Add(_stateLayer);
        layers.Children.Add(row);
        _container = new Border { Height = 32, CornerRadius = M3Shapes.Small, Padding = new Thickness(8, 0, 12, 0), Child = layers };
        Root.Children.Add(_container);
        AddFocusRing();
        SetFocusRingShape(M3Shapes.Small);
        Loaded += (_, _) =>
        {
            SleepTimerViewModel.SharedChanged -= OnSharedChanged;
            SleepTimerViewModel.SharedChanged += OnSharedChanged;
            Rebind();
        };
        Unloaded += (_, _) =>
        {
            SleepTimerViewModel.SharedChanged -= OnSharedChanged;
            CloseMenu();
            Unbind();
        };
        UpdateContent();
    }

    /// <summary>Sleep-timer view model (null = <see cref="SleepTimerViewModel.Shared"/>).</summary>
    public SleepTimerViewModel? ViewModel
    {
        get => (SleepTimerViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    /// <summary>Collapse while the timer is off (default true).</summary>
    public bool AutoHide
    {
        get => (bool)GetValue(AutoHideProperty);
        set => SetValue(AutoHideProperty, value);
    }

    public SleepTimerViewModel? EffectiveViewModel => ViewModel ?? SleepTimerViewModel.Shared;

    protected override bool IsPressable => true;

    /// <summary>
    /// Creates a chip bound to <paramref name="vm"/> (null = <see cref="SleepTimerViewModel.Shared"/>) and adds it to
    /// the popup header's <c>HeaderChipsHost</c> panel (it stays collapsed while the timer is off).
    /// </summary>
    public static SleepTimerChip AttachTo(Panel headerChipsHost, SleepTimerViewModel? vm = null)
    {
        ArgumentNullException.ThrowIfNull(headerChipsHost);
        var chip = new SleepTimerChip { ViewModel = vm };
        headerChipsHost.Children.Add(chip);
        return chip;
    }

    private void OnSharedChanged(object? sender, EventArgs e)
    {
        if (ViewModel is null) Rebind();
    }

    /// <summary>Opens the sleep-timer menu below the chip.</summary>
    public void OpenMenu()
    {
        var vm = _bound ?? EffectiveViewModel;
        if (vm is null || XamlRoot is null || _openMenu is not null) return;
        var menu = SleepTimerMenu.Create(vm, this);
        _openMenu = menu;
        menu.Closed += (_, _) =>
        {
            _openMenu = null;
            RefreshVisuals();
        };
        menu.ShowAt(this);
        RefreshVisuals();
    }

    public void CloseMenu() => _openMenu?.Hide();

    protected override void OnActivated() => OpenMenu();

    private void Rebind()
    {
        var vm = IsLoaded ? EffectiveViewModel : null;
        if (!ReferenceEquals(vm, _bound))
        {
            Unbind();
            _bound = vm;
            if (_bound is not null) _bound.PropertyChanged += OnViewModelChanged;
        }
        UpdateContent();
    }

    private void Unbind()
    {
        if (_bound is not null) _bound.PropertyChanged -= OnViewModelChanged;
        _bound = null;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The service publishes one State per tick; refresh once per State change.
        if (e.PropertyName is nameof(SleepTimerViewModel.State) or null) UpdateContent();
    }

    private void UpdateContent()
    {
        if (_container is null) return;
        var vm = _bound ?? EffectiveViewModel;
        bool active = vm?.IsActive ?? false;
        Visibility = vm is null || (AutoHide && !active) ? Visibility.Collapsed : Visibility.Visible;
        _label.Text = active ? vm!.RemainingLabel : "Off";
        _progress.Value = vm?.RemainingFraction ?? 0;
        _progress.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(this, vm?.ChipAutomationName ?? "Sleep timer off");
        M3Tooltip.Set(_container, active ? vm!.ChipToolTip : "Sleep timer");
        RefreshVisuals();
    }

    protected override void RefreshVisuals()
    {
        if (_container is null) return;
        bool fading = (_bound ?? EffectiveViewModel)?.IsFading ?? false;
        MaterialColorRole container = fading ? MaterialColorRole.TertiaryContainer : MaterialColorRole.SecondaryContainer;
        MaterialColorRole content = fading ? MaterialColorRole.OnTertiaryContainer : MaterialColorRole.OnSecondaryContainer;
        _container.Background = BrushOf(container);
        _icon.Foreground = BrushOf(content);
        _label.Foreground = BrushOf(content);
        _progress.ActiveRole = fading ? MaterialColorRole.Tertiary : MaterialColorRole.Primary;
        double layer = _openMenu is not null ? M3StateLayer.Pressed : StateLayerOpacity;
        _stateLayer.Background = StateLayerBrush(content, layer);
        RefreshFocusRingBrush();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new SleepTimerChipAutomationPeer(this);

    private sealed partial class SleepTimerChipAutomationPeer : FrameworkElementAutomationPeer, IExpandCollapseProvider
    {
        private readonly SleepTimerChip _owner;

        public SleepTimerChipAutomationPeer(SleepTimerChip owner) : base(owner) => _owner = owner;

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;

        protected override string GetClassNameCore() => nameof(SleepTimerChip);

        protected override object GetPatternCore(PatternInterface patternInterface)
            => patternInterface == PatternInterface.ExpandCollapse ? this : base.GetPatternCore(patternInterface);

        public ExpandCollapseState ExpandCollapseState => _owner._openMenu is not null ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

        public void Expand()
        {
            if (_owner.IsEnabled) _owner.OpenMenu();
        }

        public void Collapse() => _owner.CloseMenu();
    }
}
