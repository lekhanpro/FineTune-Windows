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
using Microsoft.UI.Xaml.Media;

namespace FineTune.Components;

/// <summary>
/// Popup header chip showing the active scene (icon + name, or "Scenes"); click / Enter / Space opens
/// <see cref="SceneMenu"/> (apply, save current mix as a new scene, update the active scene, manage → Settings).
/// M3 assist-chip geometry (32 dp, 8 dp corners): outlined when no scene is active, secondaryContainer when one is.
/// <see cref="ViewModel"/> defaults to <see cref="SceneMenuViewModel.Shared"/>; with neither the chip collapses.
/// </summary>
public sealed partial class SceneChip : M3ControlBase
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(SceneMenuViewModel), typeof(SceneChip), new PropertyMetadata(null, (d, _) => ((SceneChip)d).Rebind()));

    public static readonly DependencyProperty MaxTextWidthProperty = DependencyProperty.Register(
        nameof(MaxTextWidth), typeof(double), typeof(SceneChip), new PropertyMetadata(132.0, (d, e) => ((SceneChip)d)._text.MaxWidth = (double)e.NewValue));

    private readonly Border _container;
    private readonly Border _stateLayer;
    private readonly MaterialIcon _icon;
    private readonly TextBlock _text;
    private readonly MaterialIcon _chevron;
    private SceneMenuViewModel? _bound;
    private bool _menuOpen;
    private MenuFlyout? _openMenu;

    public SceneChip()
    {
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
        _icon = new MaterialIcon { Size = 18, VerticalAlignment = VerticalAlignment.Center };
        _text = M3Typography.Create(M3TypeRole.LabelLarge);
        _text.VerticalAlignment = VerticalAlignment.Center;
        _text.TextTrimming = TextTrimming.CharacterEllipsis;
        _text.MaxWidth = MaxTextWidth;
        _chevron = new MaterialIcon { Size = 18, Glyph = MaterialSymbols.ExpandMore, VerticalAlignment = VerticalAlignment.Center };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(_icon);
        row.Children.Add(_text);
        row.Children.Add(_chevron);
        _stateLayer = new Border { IsHitTestVisible = false, CornerRadius = M3Shapes.Small };
        var layers = new Grid();
        layers.Children.Add(_stateLayer);
        layers.Children.Add(row);
        _container = new Border { Height = 32, CornerRadius = M3Shapes.Small, Padding = new Thickness(8, 0, 6, 0), Child = layers };
        _stateLayer.Margin = new Thickness(-8, 0, -6, 0);
        Root.Children.Add(_container);
        AddFocusRing();
        SetFocusRingShape(M3Shapes.Small);
        Loaded += (_, _) =>
        {
            SceneMenuViewModel.SharedChanged -= OnSharedChanged;
            SceneMenuViewModel.SharedChanged += OnSharedChanged;
            Rebind();
        };
        Unloaded += (_, _) =>
        {
            SceneMenuViewModel.SharedChanged -= OnSharedChanged;
            CloseMenu();
            Unbind();
        };
        UpdateContent();
    }

    /// <summary>Scene view model (null = <see cref="SceneMenuViewModel.Shared"/>).</summary>
    public SceneMenuViewModel? ViewModel
    {
        get => (SceneMenuViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    public double MaxTextWidth
    {
        get => (double)GetValue(MaxTextWidthProperty);
        set => SetValue(MaxTextWidthProperty, value);
    }

    /// <summary>The view model in use (explicit or shared).</summary>
    public SceneMenuViewModel? EffectiveViewModel => ViewModel ?? SceneMenuViewModel.Shared;

    protected override bool IsPressable => true;

    /// <summary>
    /// Creates a chip bound to <paramref name="vm"/> (null = <see cref="SceneMenuViewModel.Shared"/>) and adds it to the
    /// popup header's <c>HeaderChipsHost</c> panel.
    /// </summary>
    public static SceneChip AttachTo(Panel headerChipsHost, SceneMenuViewModel? vm = null)
    {
        ArgumentNullException.ThrowIfNull(headerChipsHost);
        var chip = new SceneChip { ViewModel = vm };
        headerChipsHost.Children.Add(chip);
        return chip;
    }

    private void OnSharedChanged(object? sender, EventArgs e)
    {
        if (ViewModel is null) Rebind();
    }

    /// <summary>Opens the scene menu below the chip.</summary>
    public void OpenMenu()
    {
        var vm = EffectiveViewModel;
        if (vm is null || XamlRoot is null || _menuOpen) return;
        var menu = SceneMenu.Create(vm, this);
        _openMenu = menu;
        menu.Opened += (_, _) => _menuOpen = true;
        menu.Closed += (_, _) =>
        {
            _menuOpen = false;
            _openMenu = null;
            RaiseExpandCollapseChanged(false);
        };
        menu.ShowAt(this);
        RaiseExpandCollapseChanged(true);
    }

    /// <summary>Closes the scene menu when open.</summary>
    public void CloseMenu() => _openMenu?.Hide();

    protected override void OnActivated() => OpenMenu();

    private void Rebind()
    {
        var vm = IsLoaded ? EffectiveViewModel : null;
        if (ReferenceEquals(vm, _bound))
        {
            UpdateContent();
            return;
        }
        Unbind();
        _bound = vm;
        if (_bound is not null) _bound.PropertyChanged += OnViewModelChanged;
        UpdateContent();
    }

    private void Unbind()
    {
        if (_bound is not null) _bound.PropertyChanged -= OnViewModelChanged;
        _bound = null;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SceneMenuViewModel.ChipText) or nameof(SceneMenuViewModel.ChipGlyph)
            or nameof(SceneMenuViewModel.HasActiveScene) or nameof(SceneMenuViewModel.ChipToolTip) or null)
        {
            UpdateContent();
        }
    }

    private void UpdateContent()
    {
        if (_container is null) return;
        var vm = _bound ?? EffectiveViewModel;
        Visibility = vm is null ? Visibility.Collapsed : Visibility.Visible;
        _text.Text = vm?.ChipText ?? SceneMenuViewModel.ChipFallbackText;
        _icon.Glyph = vm?.ChipGlyph ?? SceneIconCatalog.DefaultGlyph;
        _icon.Fill = vm?.HasActiveScene ?? false;
        AutomationProperties.SetName(this, vm?.ChipAutomationName ?? SceneMenuViewModel.ChipFallbackText);
        M3Tooltip.Set(this, vm?.ChipToolTip);
        RefreshVisuals();
    }

    protected override void RefreshVisuals()
    {
        if (_container is null) return;
        bool active = (_bound ?? EffectiveViewModel)?.HasActiveScene ?? false;
        MaterialColorRole content = active ? MaterialColorRole.OnSecondaryContainer : MaterialColorRole.OnSurfaceVariant;
        if (active)
        {
            _container.Background = BrushOf(MaterialColorRole.SecondaryContainer);
            _container.BorderThickness = new Thickness(0);
        }
        else
        {
            _container.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            _container.BorderBrush = BrushOf(MaterialColorRole.OutlineVariant);
            _container.BorderThickness = new Thickness(1);
        }
        _text.Foreground = BrushOf(content);
        _icon.Foreground = BrushOf(active ? content : MaterialColorRole.Primary);
        _chevron.Foreground = BrushOf(content);
        _stateLayer.Background = StateLayerBrush(content, _menuOpen ? M3StateLayer.Pressed : StateLayerOpacity);
        RefreshFocusRingBrush();
    }

    private void RaiseExpandCollapseChanged(bool expanded)
    {
        RefreshVisuals();
        if (AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged) &&
            FrameworkElementAutomationPeer.FromElement(this) is SceneChipAutomationPeer peer)
        {
            peer.RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty,
                expanded ? ExpandCollapseState.Collapsed : ExpandCollapseState.Expanded,
                expanded ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed);
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new SceneChipAutomationPeer(this);

    private sealed partial class SceneChipAutomationPeer : FrameworkElementAutomationPeer, IExpandCollapseProvider
    {
        private readonly SceneChip _owner;

        public SceneChipAutomationPeer(SceneChip owner) : base(owner) => _owner = owner;

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;

        protected override string GetClassNameCore() => nameof(SceneChip);

        protected override object GetPatternCore(PatternInterface patternInterface)
            => patternInterface == PatternInterface.ExpandCollapse ? this : base.GetPatternCore(patternInterface);

        public ExpandCollapseState ExpandCollapseState => _owner._menuOpen ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

        public void Expand()
        {
            if (_owner.IsEnabled) _owner.OpenMenu();
        }

        public void Collapse() => _owner.CloseMenu();
    }
}
