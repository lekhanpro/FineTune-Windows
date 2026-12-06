// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.Specialized;
using System.ComponentModel;
using System.Numerics;
using FineTune.DesignSystem;
using FineTune.Material;
using FineTune.Material.ColorScience;
using FineTune.ViewModels;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace FineTune.Components;

/// <summary>
/// App routing picker (upstream <c>DevicePicker</c> popover): an M3 icon button showing the routed device glyph (or
/// the multi-device glyph plus an M3 badge with the device count) that opens an M3 popover with a connected
/// <c>Single</c> / <c>Multi</c> segmented button group. Single lists "System Audio (Follows Windows default)" and the
/// output devices as M3 list items (a click selects and closes); Multi lists the devices as check items (max 8) and
/// shows the Tier B callout while the engine is driverless. Up / Down / Home / End move between items, Enter / Space
/// activate, Esc closes.
/// </summary>
public sealed partial class DevicePicker : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(DevicePickerViewModel), typeof(DevicePicker), new PropertyMetadata(null, OnViewModelChanged));

    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.Register(
        nameof(IsOpen), typeof(bool), typeof(DevicePicker), new PropertyMetadata(false));

    private DevicePickerViewModel? _buttonVm;
    private DevicePickerViewModel? _listVm;
    private bool _rebuildQueued;

    public DevicePicker()
    {
        InitializeComponent();
        PickerFlyout.Opening += (_, _) =>
        {
            ViewModel?.Refresh();
            SubscribeLists(ViewModel);
            RebuildLists();
        };
        PickerFlyout.Opened += (_, _) =>
        {
            IsOpen = true;
            FocusFirstItem();
        };
        PickerFlyout.Closed += (_, _) =>
        {
            IsOpen = false;
            SubscribeLists(null);
        };
        PickerButton.Click += (_, _) => Open();
        ModeGroup.SelectionChanged += OnModeSelectionChanged;
        InstallButton.Click += (_, _) =>
        {
            PickerFlyout.Hide();
            ViewModel?.InstallFullDspCommand.Execute(null);
        };
        PanelChrome.EnableArrowNavigation(SingleList);
        PanelChrome.EnableArrowNavigation(MultiList);
        Loaded += (_, _) => SubscribeButton(ViewModel);
        Unloaded += (_, _) =>
        {
            SubscribeButton(null);
            SubscribeLists(null);
        };
        UpdateButton();
    }

    /// <summary>The app's picker view model (<c>AppRowViewModel.DevicePicker</c>).</summary>
    public DevicePickerViewModel? ViewModel
    {
        get => (DevicePickerViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    /// <summary>True while the popover is open.</summary>
    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        private set => SetValue(IsOpenProperty, value);
    }

    /// <summary>Opens the popover below the button.</summary>
    public void Open()
    {
        if (ViewModel is null) return;
        PickerFlyout.ShowAt(PickerButton);
    }

    /// <summary>Closes the popover.</summary>
    public void Close() => PickerFlyout.Hide();

    /// <summary>x:Bind helper: check mark opacity of a selected entry.</summary>
    public static double SelectedOpacity(bool isSelected) => isSelected ? 1.0 : 0.0;

    /// <summary>Material Symbols glyph for a legacy Segoe device glyph (view-model glyph strings).</summary>
    public static string MaterialGlyph(string? segoeGlyph) => PanelChrome.MaterialGlyphForSegoe(segoeGlyph);

    private static void OnViewModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var picker = (DevicePicker)d;
        if (picker.PickerFlyout.IsOpen) picker.PickerFlyout.Hide();
        if (picker.IsLoaded) picker.SubscribeButton(e.NewValue as DevicePickerViewModel);
        picker.UpdateButton();
    }

    private void UpdateButton()
    {
        var vm = ViewModel;
        PickerButton.IsEnabled = vm is not null;
        if (vm is null)
        {
            CountBadge.Visibility = Visibility.Collapsed;
            return;
        }
        PickerButton.Glyph = MaterialGlyph(vm.ButtonGlyph);
        PickerButton.Label = vm.ButtonToolTip;
        CountText.Text = vm.CountBadgeText;
        CountBadge.Visibility = vm.ShowCountBadge ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SubscribeButton(DevicePickerViewModel? vm)
    {
        if (ReferenceEquals(_buttonVm, vm)) return;
        if (_buttonVm is not null) _buttonVm.PropertyChanged -= OnViewModelPropertyChanged;
        _buttonVm = vm;
        if (vm is not null) vm.PropertyChanged += OnViewModelPropertyChanged;
        UpdateButton();
    }

    private void SubscribeLists(DevicePickerViewModel? vm)
    {
        if (ReferenceEquals(_listVm, vm)) return;
        if (_listVm is not null)
        {
            _listVm.SingleOptions.CollectionChanged -= OnOptionsChanged;
            _listVm.MultiOptions.CollectionChanged -= OnOptionsChanged;
        }
        _listVm = vm;
        if (vm is not null)
        {
            vm.SingleOptions.CollectionChanged += OnOptionsChanged;
            vm.MultiOptions.CollectionChanged += OnOptionsChanged;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(DevicePickerViewModel.IsSingleMode):
            case nameof(DevicePickerViewModel.IsMultiMode):
            case nameof(DevicePickerViewModel.ShowTierBCallout):
                if (PickerFlyout.IsOpen) UpdateModeVisibility();
                break;
            case nameof(DevicePickerViewModel.ButtonGlyph):
            case nameof(DevicePickerViewModel.ButtonToolTip):
            case nameof(DevicePickerViewModel.CountBadgeText):
            case nameof(DevicePickerViewModel.ShowCountBadge):
            case nameof(DevicePickerViewModel.MultiCount):
                UpdateButton();
                if (PickerFlyout.IsOpen) UpdateCountLabel();
                break;
        }
    }

    private void OnOptionsChanged(object? sender, NotifyCollectionChangedEventArgs e) => QueueRebuild();

    private void QueueRebuild()
    {
        if (_rebuildQueued) return;
        _rebuildQueued = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            _rebuildQueued = false;
            if (PickerFlyout.IsOpen) RebuildLists();
        });
    }

    // ------------------------------------------------------------------ popover content

    private void RebuildLists()
    {
        SingleList.Children.Clear();
        MultiList.Children.Clear();
        var vm = ViewModel;
        if (vm is null) return;

        foreach (var choice in vm.SingleOptions) SingleList.Children.Add(CreateSingleItem(choice));
        foreach (var choice in vm.MultiOptions) MultiList.Children.Add(CreateMultiItem(choice));
        UpdateModeVisibility();
        UpdateCountLabel();
    }

    private PanelListItem CreateSingleItem(DeviceChoiceViewModel choice)
    {
        var item = new PanelListItem
        {
            LeadingGlyph = MaterialGlyph(choice.Glyph),
            Headline = choice.Name,
            Supporting = choice.Subtitle ?? string.Empty,
            IsSelected = choice.IsSelected,
            ShowSelectionCheck = true,
        };
        AutomationProperties.SetName(item, choice.IsFollowDefault ? DesignTokens.FollowsDefaultLabel : choice.Name);
        item.Click += (_, _) =>
        {
            ViewModel?.Select(choice);
            PickerFlyout.Hide();
        };
        PropertyChangedEventHandler handler = (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(DeviceChoiceViewModel.IsSelected): item.IsSelected = choice.IsSelected; break;
                case nameof(DeviceChoiceViewModel.Name):
                    item.Headline = choice.Name;
                    if (!choice.IsFollowDefault) AutomationProperties.SetName(item, choice.Name);
                    break;
                case nameof(DeviceChoiceViewModel.Subtitle): item.Supporting = choice.Subtitle ?? string.Empty; break;
                case nameof(DeviceChoiceViewModel.Glyph): item.LeadingGlyph = MaterialGlyph(choice.Glyph); break;
            }
        };
        PanelChrome.TieToLifetime(item, choice, handler);
        return item;
    }

    private PanelListItem CreateMultiItem(DeviceChoiceViewModel choice)
    {
        var item = new PanelListItem
        {
            LeadingGlyph = MaterialGlyph(choice.Glyph),
            Headline = choice.Name,
            Supporting = choice.Subtitle ?? string.Empty,
            IsToggleButton = true,
            IsChecked = choice.IsChecked,
            ShowCheckbox = true,
            IsEnabled = choice.IsEnabled,
        };
        AutomationProperties.SetName(item, choice.Name);
        item.Click += (_, _) =>
        {
            // M3ButtonBase already flipped item.IsChecked: push it to the view model, then re-sync so a refusal
            // (8-device limit) bounces the check back.
            choice.IsChecked = item.IsChecked;
            item.IsChecked = choice.IsChecked;
        };
        PropertyChangedEventHandler handler = (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(DeviceChoiceViewModel.IsChecked): item.IsChecked = choice.IsChecked; break;
                case nameof(DeviceChoiceViewModel.IsEnabled): item.IsEnabled = choice.IsEnabled; break;
                case nameof(DeviceChoiceViewModel.Name):
                    item.Headline = choice.Name;
                    AutomationProperties.SetName(item, choice.Name);
                    break;
                case nameof(DeviceChoiceViewModel.Subtitle): item.Supporting = choice.Subtitle ?? string.Empty; break;
                case nameof(DeviceChoiceViewModel.Glyph): item.LeadingGlyph = MaterialGlyph(choice.Glyph); break;
            }
        };
        PanelChrome.TieToLifetime(item, choice, handler);
        return item;
    }

    private void UpdateModeVisibility()
    {
        var vm = ViewModel;
        bool multi = vm?.IsMultiMode == true;
        SinglePanel.Visibility = multi ? Visibility.Collapsed : Visibility.Visible;
        MultiPanel.Visibility = multi ? Visibility.Visible : Visibility.Collapsed;
        TierBCallout.Visibility = vm?.ShowTierBCallout == true ? Visibility.Visible : Visibility.Collapsed;
        if (vm is null) return;
        TierBDetail.Text = vm.TierBCalloutDetail;
        InstallButton.Text = vm.TierBCalloutText;
        if (ModeGroup.SelectedIndex != vm.SelectedModeIndex) ModeGroup.SelectedIndex = vm.SelectedModeIndex;
    }

    private void UpdateCountLabel()
    {
        var vm = ViewModel;
        if (vm is null) return;
        int count = vm.MultiCount;
        MultiCountText.Text = count == 1 ? "1 of 8 devices selected" : $"{count} of 8 devices selected";
    }

    private void FocusFirstItem()
    {
        var vm = ViewModel;
        if (vm is null) return;
        var host = vm.IsMultiMode ? MultiList : SingleList;
        PanelListItem? target = null;
        foreach (var child in host.Children)
        {
            if (child is not PanelListItem item || !item.IsEnabled) continue;
            target ??= item;
            if (item.IsSelected || (vm.IsMultiMode && item.IsChecked))
            {
                target = item;
                break;
            }
        }
        if (target is not null) target.Focus(FocusState.Programmatic);
        else ModeGroup.Focus(FocusState.Programmatic);
    }

    private void OnModeSelectionChanged(object? sender, M3SegmentSelectionChangedEventArgs e)
    {
        var vm = ViewModel;
        if (vm is null || e.SelectedIndex < 0 || vm.SelectedModeIndex == e.SelectedIndex) return;
        vm.SelectedModeIndex = e.SelectedIndex;
        if (PickerFlyout.IsOpen) RebuildLists();
    }
}

/// <summary>
/// Material 3 list item used by the popup popovers (device picker, preset menu, AutoEQ lists): 12 dp corners,
/// optional leading icon, one- or two-line text, optional trailing element, selected state
/// (<c>SecondaryContainer</c> + semibold headline + optional trailing check), keyboard highlight, hover / focus / press
/// state layers, M3 focus ring and Invoke (or Toggle, for check items) automation. Derives from
/// <see cref="M3ButtonBase"/>, so <c>Command</c>, <c>Click</c> and Enter / Space activation work as for M3 buttons.
/// </summary>
public sealed partial class PanelListItem : M3ButtonBase
{
    public static readonly DependencyProperty HeadlineProperty = DependencyProperty.Register(
        nameof(Headline), typeof(string), typeof(PanelListItem), new PropertyMetadata(string.Empty, (d, _) => ((PanelListItem)d).UpdateText()));

    public static readonly DependencyProperty SupportingProperty = DependencyProperty.Register(
        nameof(Supporting), typeof(string), typeof(PanelListItem), new PropertyMetadata(string.Empty, (d, _) => ((PanelListItem)d).UpdateText()));

    public static readonly DependencyProperty LeadingGlyphProperty = DependencyProperty.Register(
        nameof(LeadingGlyph), typeof(string), typeof(PanelListItem), new PropertyMetadata(string.Empty, (d, _) => ((PanelListItem)d).RefreshVisuals()));

    public static readonly DependencyProperty TrailingProperty = DependencyProperty.Register(
        nameof(Trailing), typeof(UIElement), typeof(PanelListItem), new PropertyMetadata(null, (d, e) => ((PanelListItem)d)._trailingHost.Child = e.NewValue as UIElement));

    public static readonly DependencyProperty IsSelectedProperty = DependencyProperty.Register(
        nameof(IsSelected), typeof(bool), typeof(PanelListItem), new PropertyMetadata(false, (d, _) => ((PanelListItem)d).OnSelectedChanged()));

    public static readonly DependencyProperty IsHighlightedProperty = DependencyProperty.Register(
        nameof(IsHighlighted), typeof(bool), typeof(PanelListItem), new PropertyMetadata(false, (d, _) => ((PanelListItem)d).RefreshVisuals()));

    private const double CornerRadiusValue = 12;

    private readonly Border _surface = new() { CornerRadius = new CornerRadius(CornerRadiusValue), IsHitTestVisible = false };
    private readonly Border _stateLayer = new() { CornerRadius = new CornerRadius(CornerRadiusValue), IsHitTestVisible = false };
    private readonly MaterialIcon _leading = new() { Size = 20, Margin = new Thickness(0, 0, 12, 0) };
    private readonly TextBlock _headline;
    private readonly TextBlock _supporting;
    private readonly Border _trailingHost = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly MaterialIcon _check = new() { Size = 18, Glyph = M3Glyphs.Check, Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
    private bool _showSelectionCheck;
    private bool _showCheckbox;

    public PanelListItem()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch;
        MinHeight = 40;

        _headline = M3Typography.Create(M3TypeRole.BodyMedium);
        _headline.TextTrimming = TextTrimming.CharacterEllipsis;
        _headline.TextWrapping = TextWrapping.NoWrap;
        _headline.MaxLines = 1;
        _supporting = M3Typography.Create(M3TypeRole.BodySmall);
        _supporting.TextTrimming = TextTrimming.CharacterEllipsis;
        _supporting.TextWrapping = TextWrapping.NoWrap;
        _supporting.MaxLines = 1;

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(_headline);
        text.Children.Add(_supporting);

        var layout = new Grid { Padding = new Thickness(12, 6, 8, 6), MinHeight = 40 };
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(text, 1);
        Grid.SetColumn(_trailingHost, 2);
        Grid.SetColumn(_check, 3);
        layout.Children.Add(_leading);
        layout.Children.Add(text);
        layout.Children.Add(_trailingHost);
        layout.Children.Add(_check);

        Root.Children.Add(_surface);
        Root.Children.Add(_stateLayer);
        Root.Children.Add(layout);
        AddFocusRing();
        SetFocusRingShape(new CornerRadius(CornerRadiusValue));
        UpdateText();
    }

    /// <summary>First line (body-medium; semibold while selected).</summary>
    public string Headline
    {
        get => (string)GetValue(HeadlineProperty);
        set => SetValue(HeadlineProperty, value);
    }

    /// <summary>Optional second line (body-small, <c>OnSurfaceVariant</c>).</summary>
    public string Supporting
    {
        get => (string)GetValue(SupportingProperty);
        set => SetValue(SupportingProperty, value);
    }

    /// <summary>Optional leading Material Symbols glyph (20 dp).</summary>
    public string LeadingGlyph
    {
        get => (string)GetValue(LeadingGlyphProperty);
        set => SetValue(LeadingGlyphProperty, value);
    }

    /// <summary>Optional trailing element (icon buttons, spinners).</summary>
    public UIElement? Trailing
    {
        get => (UIElement?)GetValue(TrailingProperty);
        set => SetValue(TrailingProperty, value);
    }

    /// <summary>Selected (current preset / route / profile): secondary-container fill.</summary>
    public bool IsSelected
    {
        get => (bool)GetValue(IsSelectedProperty);
        set => SetValue(IsSelectedProperty, value);
    }

    /// <summary>Keyboard highlight driven by a list owner (search lists keep focus in the search box).</summary>
    public bool IsHighlighted
    {
        get => (bool)GetValue(IsHighlightedProperty);
        set => SetValue(IsHighlightedProperty, value);
    }

    /// <summary>Show a trailing check while <see cref="IsSelected"/>.</summary>
    public bool ShowSelectionCheck
    {
        get => _showSelectionCheck;
        set
        {
            _showSelectionCheck = value;
            RefreshVisuals();
        }
    }

    /// <summary>Check item: the leading icon is a check box that follows <see cref="M3ButtonBase.IsChecked"/>.</summary>
    public bool ShowCheckbox
    {
        get => _showCheckbox;
        set
        {
            _showCheckbox = value;
            RefreshVisuals();
        }
    }

    /// <summary>Pointer over the item or keyboard focus on it (hover-revealed trailing actions).</summary>
    public bool IsHoveredOrFocused => IsPointerOver || IsKeyboardFocused;

    /// <summary>Raised when <see cref="IsHoveredOrFocused"/> may have changed.</summary>
    public event EventHandler? InteractionChanged;

    protected override string? FallbackAutomationName =>
        string.IsNullOrEmpty(Supporting) ? Headline : Headline + ", " + Supporting;

    protected override void OnShapeStateChanged() => RefreshVisuals();

    protected override void OnInteractionStateChanged()
    {
        RefreshVisuals();
        InteractionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnSelectedChanged()
    {
        UpdateText();
        RefreshVisuals();
        AutomationProperties.SetItemStatus(this, IsSelected ? "Selected" : string.Empty);
    }

    private void UpdateText()
    {
        if (_headline is null) return;
        _headline.Text = Headline ?? string.Empty;
        _headline.FontWeight = IsSelected ? FontWeights.SemiBold : FontWeights.Normal;
        _supporting.Text = Supporting ?? string.Empty;
        _supporting.Visibility = string.IsNullOrEmpty(Supporting) ? Visibility.Collapsed : Visibility.Visible;
    }

    protected override void RefreshVisuals()
    {
        if (_headline is null) return;
        bool selected = IsSelected;
        MaterialColorRole content = selected ? MaterialColorRole.OnSecondaryContainer : MaterialColorRole.OnSurface;
        _surface.Background = selected ? BrushOf(MaterialColorRole.SecondaryContainer) : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        double layer = Math.Max(StateLayerOpacity, IsHighlighted && IsEnabled ? M3StateLayer.Focus : 0);
        _stateLayer.Background = StateLayerBrush(content, layer);
        _headline.Foreground = BrushOf(content);
        _supporting.Foreground = BrushOf(selected ? MaterialColorRole.OnSecondaryContainer : MaterialColorRole.OnSurfaceVariant);

        string glyph = _showCheckbox ? (IsChecked ? M3Glyphs.CheckBox : M3Glyphs.CheckBoxBlank) : LeadingGlyph;
        _leading.Glyph = glyph ?? string.Empty;
        _leading.Fill = _showCheckbox ? IsChecked : selected;
        _leading.Visibility = string.IsNullOrEmpty(glyph) ? Visibility.Collapsed : Visibility.Visible;
        _leading.Foreground = BrushOf(_showCheckbox && IsChecked ? MaterialColorRole.Primary
            : selected ? MaterialColorRole.OnSecondaryContainer : MaterialColorRole.OnSurfaceVariant);

        _check.Visibility = _showSelectionCheck && selected ? Visibility.Visible : Visibility.Collapsed;
        _check.Foreground = BrushOf(MaterialColorRole.OnSecondaryContainer);
        RefreshFocusRingBrush();
    }
}

/// <summary>Shared Material 3 chrome helpers for the popup panels (text fields, headers, motion, glyph mapping).</summary>
public static class PanelChrome
{
    /// <summary>
    /// Styles a <see cref="TextBox"/> as an M3 search bar (full pill) or filled field (12 dp): <c>SurfaceContainerHighest</c>
    /// container, <c>OnSurface</c> text, <c>OnSurfaceVariant</c> placeholder, 2 dp <c>Primary</c> outline while focused.
    /// Follows light / dark and seed changes.
    /// </summary>
    public static void StyleTextField(TextBox box, bool pill = true)
    {
        ArgumentNullException.ThrowIfNull(box);
        box.FontFamily = M3Typography.TextFont;
        box.FontSize = 14;
        box.MinHeight = pill ? 40 : 36;
        box.CornerRadius = pill ? new CornerRadius(20) : M3Shapes.Medium;
        box.Padding = new Thickness(pill ? 16 : 12, 9, pill ? 16 : 8, 8);
        ApplyTextFieldBrushes(box);
        box.ActualThemeChanged += (_, _) => ApplyTextFieldBrushes(box);
        EventHandler<ThemeChangedEventArgs> onTheme = (_, _) => ApplyTextFieldBrushes(box);
        box.Loaded += (_, _) =>
        {
            ThemeService.Current.ThemeChanged -= onTheme;
            ThemeService.Current.ThemeChanged += onTheme;
            ApplyTextFieldBrushes(box);
        };
        box.Unloaded += (_, _) => ThemeService.Current.ThemeChanged -= onTheme;
    }

    private static void ApplyTextFieldBrushes(TextBox box)
    {
        var theme = ThemeService.Current;
        SolidColorBrush container = theme.GetBrush(MaterialColorRole.SurfaceContainerHighest, box);
        SolidColorBrush onSurface = theme.GetBrush(MaterialColorRole.OnSurface, box);
        SolidColorBrush variant = theme.GetBrush(MaterialColorRole.OnSurfaceVariant, box);
        SolidColorBrush primary = theme.GetBrush(MaterialColorRole.Primary, box);
        var transparent = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        var r = box.Resources;
        r["TextControlBackground"] = container;
        r["TextControlBackgroundPointerOver"] = container;
        r["TextControlBackgroundFocused"] = container;
        r["TextControlBackgroundDisabled"] = container;
        r["TextControlForeground"] = onSurface;
        r["TextControlForegroundPointerOver"] = onSurface;
        r["TextControlForegroundFocused"] = onSurface;
        r["TextControlPlaceholderForeground"] = variant;
        r["TextControlPlaceholderForegroundPointerOver"] = variant;
        r["TextControlPlaceholderForegroundFocused"] = variant;
        r["TextControlBorderBrush"] = transparent;
        r["TextControlBorderBrushPointerOver"] = transparent;
        r["TextControlBorderBrushFocused"] = primary;
        r["TextControlButtonForeground"] = variant;
        r["TextControlButtonForegroundPointerOver"] = onSurface;
        r["TextControlButtonForegroundPressed"] = onSurface;
        box.Background = container;
        box.Foreground = onSurface;
        box.BorderBrush = transparent;
        box.BorderThickness = new Thickness(2);
        box.SelectionHighlightColor = primary;
    }

    /// <summary>M3 list sub-header ("MY PRESETS", "FAVORITES"): label-medium emphasized in <c>Primary</c>.</summary>
    public static TextBlock CreateSectionHeader(string text, bool first)
    {
        var header = M3Typography.Create(M3TypeRole.LabelMedium, text, emphasized: true);
        header.Margin = new Thickness(12, first ? 4 : 12, 12, 4);
        header.Foreground = ThemeService.Current.GetBrush(MaterialColorRole.Primary, header);
        header.ActualThemeChanged += (_, _) => header.Foreground = ThemeService.Current.GetBrush(MaterialColorRole.Primary, header);
        AutomationProperties.SetHeadingLevel(header, AutomationHeadingLevel.Level3);
        return header;
    }

    /// <summary>M3 divider (1 dp <c>OutlineVariant</c>).</summary>
    public static Border CreateDivider(double verticalMargin = 4)
    {
        var divider = new Border { Height = 1, Margin = new Thickness(8, verticalMargin, 8, verticalMargin), IsHitTestVisible = false };
        divider.Background = ThemeService.Current.GetBrush(MaterialColorRole.OutlineVariant, divider);
        divider.ActualThemeChanged += (_, _) => divider.Background = ThemeService.Current.GetBrush(MaterialColorRole.OutlineVariant, divider);
        AutomationProperties.SetAccessibilityView(divider, AccessibilityView.Raw);
        return divider;
    }

    /// <summary>
    /// Subscribes <paramref name="handler"/> to <paramref name="source"/> while <paramref name="element"/> is in the
    /// visual tree (re-subscribes on re-load), so code-built rows never leak view-model subscriptions.
    /// </summary>
    public static void TieToLifetime(FrameworkElement element, INotifyPropertyChanged source, PropertyChangedEventHandler handler)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(handler);
        bool subscribed = true;
        source.PropertyChanged += handler;
        element.Loaded += (_, _) =>
        {
            if (subscribed) return;
            subscribed = true;
            source.PropertyChanged += handler;
        };
        element.Unloaded += (_, _) =>
        {
            if (!subscribed) return;
            subscribed = false;
            source.PropertyChanged -= handler;
        };
    }

    /// <summary>Up / Down / Home / End move keyboard focus between the focusable children of a list panel.</summary>
    public static void EnableArrowNavigation(Panel list)
    {
        ArgumentNullException.ThrowIfNull(list);
        list.KeyDown += (_, e) =>
        {
            var items = list.Children.OfType<Control>()
                .Where(c => c.IsEnabled && c.IsTabStop && c.Visibility == Visibility.Visible)
                .ToList();
            if (items.Count == 0) return;
            int index = items.FindIndex(c => c.FocusState != FocusState.Unfocused);
            int next = e.Key switch
            {
                VirtualKey.Down => index < 0 ? 0 : Math.Min(items.Count - 1, index + 1),
                VirtualKey.Up => index < 0 ? items.Count - 1 : Math.Max(0, index - 1),
                VirtualKey.Home => 0,
                VirtualKey.End => items.Count - 1,
                _ => -2,
            };
            if (next == -2) return;
            items[next].Focus(FocusState.Keyboard);
            items[next].StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.5, AnimationDesired = true });
            e.Handled = true;
        };
    }

    /// <summary>
    /// Springy expand of an inline panel: its height grows from 0 to the natural height (default-spatial spring) while
    /// the content fades in and settles from a 0.98 scale anchored at the top. Instant when animations are off.
    /// </summary>
    public static void PlayExpand(FrameworkElement panel)
    {
        ArgumentNullException.ThrowIfNull(panel);
        panel.ClearValue(FrameworkElement.HeightProperty);
        if (!M3Motion.AnimationsEnabled)
        {
            panel.Opacity = 1;
            panel.Scale = Vector3.One;
            return;
        }
        double width = panel.ActualWidth > 0 ? panel.ActualWidth : (panel.Parent as FrameworkElement)?.ActualWidth ?? 0;
        double natural = panel.ActualHeight;
        if (natural <= 0)
        {
            panel.Measure(new Windows.Foundation.Size(width > 0 ? width : double.PositiveInfinity, double.PositiveInfinity));
            natural = panel.DesiredSize.Height;
        }
        if (natural <= 0)
        {
            panel.Opacity = 1;
            return;
        }

        panel.Height = 0;
        panel.Opacity = 0;
        panel.CenterPoint = new Vector3((float)(width / 2), 0, 0);
        panel.Scale = new Vector3(0.98f, 0.98f, 1);
        var spring = new M3SpringValue(0, M3Motion.DefaultSpatial, v => panel.Height = Math.Max(0, v));
        spring.Completed += (_, _) => panel.ClearValue(FrameworkElement.HeightProperty);
        spring.Target = natural;
        M3Motion.AnimateOpacity(panel, 1f, M3Motion.DefaultEffects);
        M3Motion.AnimateScale(panel, Vector3.One, M3Motion.DefaultSpatial);
    }

    /// <summary>
    /// Springy collapse (height to 0, fade out, 0.98 scale). Completes when the motion settles; hosts await it before
    /// unloading the panel (<c>x:Load</c> false) to get an animated close.
    /// </summary>
    public static Task PlayCollapseAsync(FrameworkElement panel)
    {
        ArgumentNullException.ThrowIfNull(panel);
        if (!M3Motion.AnimationsEnabled || panel.ActualHeight <= 0 || panel.XamlRoot is null) return Task.CompletedTask;
        var done = new TaskCompletionSource();
        panel.CenterPoint = new Vector3((float)(panel.ActualWidth / 2), 0, 0);
        var spring = new M3SpringValue(panel.ActualHeight, M3Motion.FastSpatial, v => panel.Height = Math.Max(0, v));
        spring.Completed += (_, _) => done.TrySetResult();
        spring.Target = 0;
        M3Motion.AnimateOpacity(panel, 0f, M3Motion.FastEffects);
        M3Motion.AnimateScale(panel, new Vector3(0.98f, 0.98f, 1), M3Motion.FastSpatial);
        return done.Task;
    }

    /// <summary>
    /// Material Symbols glyph for a legacy Segoe Fluent device glyph (view models still expose Segoe strings for the
    /// GDI tray renderer): fixed mappings, then the 12 legacy gallery keys, then any catalog entry with that Segoe glyph.
    /// </summary>
    public static string MaterialGlyphForSegoe(string? segoe)
    {
        if (string.IsNullOrEmpty(segoe)) return M3Glyphs.Speaker;
        if (segoe == Glyphs.Speaker) return M3Glyphs.Speaker;
        if (segoe == Glyphs.Multi) return M3Glyphs.SpeakerGroup;
        if (segoe == Glyphs.Microphone || segoe == Glyphs.Microphone2) return M3Glyphs.Mic;
        if (segoe == Glyphs.MicrophoneOff) return M3Glyphs.MicOff;
        if (segoe == Glyphs.Bluetooth) return M3Glyphs.Bluetooth;
        foreach (var choice in Glyphs.DeviceIconGallery)
        {
            if (choice.Glyph == segoe && DeviceIconCatalog.Find(choice.Key) is { } legacy) return legacy.Glyph;
        }
        foreach (var entry in DeviceIconCatalog.All)
        {
            if (entry.SegoeGlyph == segoe) return entry.Glyph;
        }
        return M3Glyphs.Speaker;
    }
}
