// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using System.Numerics;
using FineTune.Material;
using FineTune.Material.ColorScience;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.System;

namespace FineTune.Components;

/// <summary>
/// Popup header recording indicator: errorContainer pill with a level-pulsing record dot, the source name, the
/// elapsed time (tabular) and a stop button. Click / Enter / Space on the chip opens <see cref="RecorderMenu"/>
/// (stop individual recordings, open the recordings folder, show the last recording); Delete / Backspace stops; Narrator
/// reads "Recording Spotify, 01:23" (Button + ExpandCollapse pattern). Collapsed while nothing is
/// recording (unless <see cref="AutoHide"/> is false). <see cref="ViewModel"/> defaults to
/// <see cref="RecorderViewModel.Shared"/>.
/// </summary>
public sealed partial class RecorderChip : M3ControlBase
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(RecorderViewModel), typeof(RecorderChip), new PropertyMetadata(null, (d, _) => ((RecorderChip)d).Rebind()));

    public static readonly DependencyProperty AutoHideProperty = DependencyProperty.Register(
        nameof(AutoHide), typeof(bool), typeof(RecorderChip), new PropertyMetadata(true, (d, _) => ((RecorderChip)d).UpdateContent()));

    public static readonly DependencyProperty ShowTitleProperty = DependencyProperty.Register(
        nameof(ShowTitle), typeof(bool), typeof(RecorderChip), new PropertyMetadata(true, (d, _) => ((RecorderChip)d).UpdateContent()));

    private const double DotSize = 10;

    private readonly Border _container;
    private readonly Border _stateLayer;
    private readonly Ellipse _dot;
    private readonly TextBlock _title;
    private readonly TextBlock _elapsed;
    private readonly M3IconButton _stop;
    private RecorderViewModel? _bound;
    private MenuFlyout? _openMenu;

    public RecorderChip()
    {
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
        _dot = new Ellipse { Width = DotSize, Height = DotSize, VerticalAlignment = VerticalAlignment.Center };
        _title = M3Typography.Create(M3TypeRole.LabelLarge);
        _title.VerticalAlignment = VerticalAlignment.Center;
        _title.TextTrimming = TextTrimming.CharacterEllipsis;
        _title.MaxWidth = 96;
        _elapsed = M3Typography.Create(M3TypeRole.LabelLarge, "00:00", emphasized: true, tabular: true);
        _elapsed.VerticalAlignment = VerticalAlignment.Center;
        _stop = new M3IconButton
        {
            Glyph = MaterialSymbols.Stop,
            Label = "Stop recording",
            ButtonSize = 28,
            IconSize = 18,
            IsDestructive = true,
            Margin = new Thickness(2, 0, 0, 0),
        };
        _stop.Click += (_, _) => (_bound ?? EffectiveViewModel)?.StopCommand.Execute(null);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(_dot);
        row.Children.Add(_title);
        row.Children.Add(_elapsed);
        row.Children.Add(_stop);
        _stateLayer = new Border { IsHitTestVisible = false, CornerRadius = M3Shapes.Small, Margin = new Thickness(-10, 0, -2, 0) };
        var layers = new Grid();
        layers.Children.Add(_stateLayer);
        layers.Children.Add(row);
        _container = new Border { Height = 32, CornerRadius = M3Shapes.Small, Padding = new Thickness(10, 0, 2, 0), Child = layers };
        Root.Children.Add(_container);
        AddFocusRing();
        SetFocusRingShape(M3Shapes.Small);
        Loaded += (_, _) => Rebind();
        Unloaded += (_, _) => Unbind();
        UpdateContent();
    }

    /// <summary>Recorder view model (null = <see cref="RecorderViewModel.Shared"/>).</summary>
    public RecorderViewModel? ViewModel
    {
        get => (RecorderViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    /// <summary>Collapse while nothing is recording (default true).</summary>
    public bool AutoHide
    {
        get => (bool)GetValue(AutoHideProperty);
        set => SetValue(AutoHideProperty, value);
    }

    /// <summary>Show the source name before the time (default true; false in very narrow headers).</summary>
    public bool ShowTitle
    {
        get => (bool)GetValue(ShowTitleProperty);
        set => SetValue(ShowTitleProperty, value);
    }

    public RecorderViewModel? EffectiveViewModel => ViewModel ?? RecorderViewModel.Shared;

    protected override bool IsPressable => true;

    /// <summary>Opens the recorder menu below the chip.</summary>
    public void OpenMenu()
    {
        var vm = _bound ?? EffectiveViewModel;
        if (vm is null || XamlRoot is null || _openMenu is not null) return;
        var menu = RecorderMenu.Create(vm);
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

    /// <summary>Delete / Backspace on the focused chip stops recording (same as the stop button).</summary>
    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        if (!e.Handled && IsEnabled && e.Key is VirtualKey.Delete or VirtualKey.Back && FocusState != FocusState.Unfocused
            && ReferenceEquals(e.OriginalSource, this) && (_bound ?? EffectiveViewModel) is { IsRecording: true } vm)
        {
            vm.StopCommand.Execute(null);
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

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
        if (e.PropertyName == nameof(RecorderViewModel.Peak))
        {
            UpdatePulse();
            return;
        }
        UpdateContent();
    }

    private void UpdateContent()
    {
        if (_container is null) return;
        var vm = _bound ?? EffectiveViewModel;
        bool recording = vm?.IsRecording ?? false;
        Visibility = vm is null || (AutoHide && !recording) ? Visibility.Collapsed : Visibility.Visible;
        _title.Text = vm?.ChipTitle ?? string.Empty;
        _title.Visibility = ShowTitle && !string.IsNullOrEmpty(_title.Text) ? Visibility.Visible : Visibility.Collapsed;
        _elapsed.Text = vm?.ElapsedLabel ?? "00:00";
        _stop.Label = vm?.StopToolTip ?? "Stop recording";
        _stop.IsEnabled = recording;
        AutomationProperties.SetName(this, vm?.ChipAutomationName ?? "Not recording");
        M3Tooltip.Set(_container, vm?.ChipToolTip);
        UpdatePulse();
        RefreshVisuals();
    }

    private void UpdatePulse()
    {
        var vm = _bound ?? EffectiveViewModel;
        float peak = Math.Clamp(vm?.Peak ?? 0f, 0f, 1f);
        bool countIn = vm?.IsCountingIn ?? false;
        // Dot: 55 % … 100 % opacity and 1.0 … 1.3 scale with the written level (static when animations are off).
        double opacity = countIn ? 0.5 : 0.55 + 0.45 * peak;
        float scale = M3Motion.AnimationsEnabled && !countIn ? 1f + 0.3f * peak : 1f;
        _dot.Opacity = opacity;
        _dot.CenterPoint = new Vector3((float)(DotSize / 2), (float)(DotSize / 2), 0);
        _dot.Scale = new Vector3(scale, scale, 1);
    }

    protected override void RefreshVisuals()
    {
        if (_container is null) return;
        _container.Background = BrushOf(MaterialColorRole.ErrorContainer);
        _dot.Fill = BrushOf(MaterialColorRole.Error);
        _title.Foreground = BrushOf(MaterialColorRole.OnErrorContainer);
        _elapsed.Foreground = BrushOf(MaterialColorRole.OnErrorContainer);
        double layer = _openMenu is not null ? M3StateLayer.Pressed : StateLayerOpacity;
        _stateLayer.Background = StateLayerBrush(MaterialColorRole.OnErrorContainer, layer);
        RefreshFocusRingBrush();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new RecorderChipAutomationPeer(this);

    private sealed partial class RecorderChipAutomationPeer : FrameworkElementAutomationPeer, IExpandCollapseProvider
    {
        private readonly RecorderChip _owner;

        public RecorderChipAutomationPeer(RecorderChip owner) : base(owner) => _owner = owner;

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;

        protected override string GetClassNameCore() => nameof(RecorderChip);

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
