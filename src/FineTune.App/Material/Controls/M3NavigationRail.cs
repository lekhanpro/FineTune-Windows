// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using FineTune.Material.ColorScience;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Windows.System;

namespace FineTune.Material;

/// <summary>A destination of an <see cref="M3NavigationRail"/>.</summary>
public sealed class M3NavigationRailItem : INotifyPropertyChanged
{
    private string _label = string.Empty;
    private string _glyph = string.Empty;
    private string _badge = string.Empty;
    private object? _tag;

    public M3NavigationRailItem() { }

    public M3NavigationRailItem(string label, string glyph, object? tag = null)
    {
        _label = label;
        _glyph = glyph;
        _tag = tag;
    }

    public string Label { get => _label; set => Set(ref _label, value ?? string.Empty); }

    public string Glyph { get => _glyph; set => Set(ref _glyph, value ?? string.Empty); }

    /// <summary>Badge text ("" = none, " " = small dot).</summary>
    public string Badge { get => _badge; set => Set(ref _badge, value ?? string.Empty); }

    public object? Tag { get => _tag; set => Set(ref _tag, value); }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

/// <summary>Selection change of an <see cref="M3NavigationRail"/>.</summary>
public sealed class M3NavigationSelectionChangedEventArgs : EventArgs
{
    public M3NavigationSelectionChangedEventArgs(int oldIndex, int newIndex, M3NavigationRailItem? item)
    {
        OldIndex = oldIndex;
        NewIndex = newIndex;
        Item = item;
    }

    public int OldIndex { get; }

    public int NewIndex { get; }

    public M3NavigationRailItem? Item { get; }
}

/// <summary>
/// Material 3 navigation rail (settings window): 80 dp column, optional <see cref="Header"/> (menu / FAB), items
/// with a 56 × 32 active-indicator pill that springs open on selection and filled icons. Up/Down/Home/End move
/// focus, Enter/Space select; Tab enters at the selected item once. Selection automation (tab list).
/// </summary>
[ContentProperty(Name = nameof(Items))]
public sealed partial class M3NavigationRail : UserControl
{
    public static readonly DependencyProperty SelectedIndexProperty = DependencyProperty.Register(
        nameof(SelectedIndex), typeof(int), typeof(M3NavigationRail), new PropertyMetadata(-1, OnSelectedIndexChanged));

    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header), typeof(UIElement), typeof(M3NavigationRail), new PropertyMetadata(null, (d, e) => ((M3NavigationRail)d)._header.Child = e.NewValue as UIElement));

    private readonly Border _header = new() { Margin = new Thickness(0, 0, 0, 20), HorizontalAlignment = HorizontalAlignment.Center };
    private readonly StackPanel _itemsPanel = new() { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly List<RailItem> _items = new();

    public M3NavigationRail()
    {
        IsTabStop = false;
        Width = 80;
        VerticalAlignment = VerticalAlignment.Stretch;
        _itemsPanel.TabFocusNavigation = KeyboardNavigationMode.Once;
        var stack = new StackPanel { Padding = new Thickness(0, 12, 0, 12) };
        stack.Children.Add(_header);
        stack.Children.Add(_itemsPanel);
        Content = stack;
        Items = new ObservableCollection<M3NavigationRailItem>();
        Items.CollectionChanged += OnItemsChanged;
        ActualThemeChanged += (_, _) => Refresh();
    }

    public ObservableCollection<M3NavigationRailItem> Items { get; }

    public int SelectedIndex
    {
        get => (int)GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    public M3NavigationRailItem? SelectedItem => SelectedIndex >= 0 && SelectedIndex < Items.Count ? Items[SelectedIndex] : null;

    /// <summary>Content above the destinations (e.g. an <see cref="M3Fab"/> or menu <see cref="M3IconButton"/>).</summary>
    public UIElement? Header
    {
        get => (UIElement?)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public event EventHandler<M3NavigationSelectionChangedEventArgs>? SelectionChanged;

    /// <summary>Moves keyboard focus to the selected destination.</summary>
    public bool FocusSelected()
    {
        int index = Math.Clamp(SelectedIndex, 0, Math.Max(0, _items.Count - 1));
        return _items.Count > 0 && _items[index].Focus(FocusState.Keyboard);
    }

    private static void OnSelectedIndexChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var rail = (M3NavigationRail)d;
        rail.Refresh();
        int newIndex = (int)e.NewValue;
        rail.SelectionChanged?.Invoke(rail, new M3NavigationSelectionChangedEventArgs((int)e.OldValue, newIndex, rail.SelectedItem));
        if (newIndex >= 0 && newIndex < rail._items.Count &&
            AutomationPeer.ListenerExists(AutomationEvents.SelectionItemPatternOnElementSelected) &&
            FrameworkElementAutomationPeer.FromElement(rail._items[newIndex]) is { } peer)
        {
            peer.RaiseAutomationEvent(AutomationEvents.SelectionItemPatternOnElementSelected);
        }
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (M3NavigationRailItem item in e.OldItems) item.PropertyChanged -= OnItemPropertyChanged;
        }
        if (e.NewItems is not null)
        {
            foreach (M3NavigationRailItem item in e.NewItems) item.PropertyChanged += OnItemPropertyChanged;
        }
        Rebuild();
    }

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    private void Rebuild()
    {
        _itemsPanel.Children.Clear();
        _items.Clear();
        for (int i = 0; i < Items.Count; i++)
        {
            var item = new RailItem(this, i);
            _items.Add(item);
            _itemsPanel.Children.Add(item);
        }
        Refresh();
    }

    private void Refresh()
    {
        foreach (RailItem item in _items) item.Update();
    }

    internal void Select(int index)
    {
        if (index >= 0 && index < Items.Count) SelectedIndex = index;
    }

    internal void MoveFocus(int from, int delta)
    {
        if (_items.Count == 0) return;
        int next = Math.Clamp(from + delta, 0, _items.Count - 1);
        _items[next].Focus(FocusState.Keyboard);
    }

    internal void FocusAt(int index)
    {
        if (index >= 0 && index < _items.Count) _items[index].Focus(FocusState.Keyboard);
    }

    internal int Count => _items.Count;

    protected override AutomationPeer OnCreateAutomationPeer() => new RailAutomationPeer(this);

    private sealed partial class RailAutomationPeer : FrameworkElementAutomationPeer, ISelectionProvider
    {
        private readonly M3NavigationRail _owner;

        public RailAutomationPeer(M3NavigationRail owner) : base(owner) => _owner = owner;

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Tab;

        protected override string GetClassNameCore() => nameof(M3NavigationRail);

        protected override object GetPatternCore(PatternInterface patternInterface)
            => patternInterface == PatternInterface.Selection ? this : base.GetPatternCore(patternInterface);

        public bool CanSelectMultiple => false;

        public bool IsSelectionRequired => true;

        public IRawElementProviderSimple[] GetSelection()
        {
            int index = _owner.SelectedIndex;
            if (index < 0 || index >= _owner._items.Count) return Array.Empty<IRawElementProviderSimple>();
            AutomationPeer? peer = CreatePeerForElement(_owner._items[index]);
            return peer is null ? Array.Empty<IRawElementProviderSimple>() : new[] { ProviderFromPeer(peer) };
        }
    }

    /// <summary>One destination.</summary>
    internal sealed partial class RailItem : M3ControlBase
    {
        private const double IndicatorWidth = 56;
        private const double IndicatorHeight = 32;

        private readonly M3NavigationRail _rail;
        private readonly int _index;
        private readonly Border _indicator;
        private readonly Border _stateLayer;
        private readonly MaterialIcon _icon;
        private readonly TextBlock _label;
        private readonly Border _badge;
        private readonly TextBlock _badgeText;
        private readonly M3SpringValue _indicatorWidth;

        public RailItem(M3NavigationRail rail, int index)
        {
            _rail = rail;
            _index = index;
            Width = 80;
            HorizontalAlignment = HorizontalAlignment.Center;
            _icon = new MaterialIcon { Size = 24, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _indicator = new Border { Height = IndicatorHeight, CornerRadius = new CornerRadius(IndicatorHeight / 2), HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
            _stateLayer = new Border { Width = IndicatorWidth, Height = IndicatorHeight, CornerRadius = new CornerRadius(IndicatorHeight / 2), HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
            _badgeText = M3Typography.Create(M3TypeRole.LabelSmall);
            _badgeText.HorizontalAlignment = HorizontalAlignment.Center;
            _badgeText.VerticalAlignment = VerticalAlignment.Center;
            _badge = new Border
            {
                MinWidth = 6,
                Height = 6,
                CornerRadius = new CornerRadius(8),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(22, 2, 0, 0),
                Child = _badgeText,
                IsHitTestVisible = false,
            };
            var iconHost = new Grid { Width = IndicatorWidth, Height = IndicatorHeight, HorizontalAlignment = HorizontalAlignment.Center };
            iconHost.Children.Add(_indicator);
            iconHost.Children.Add(_stateLayer);
            iconHost.Children.Add(_icon);
            iconHost.Children.Add(_badge);
            _label = M3Typography.Create(M3TypeRole.LabelMedium);
            _label.HorizontalAlignment = HorizontalAlignment.Center;
            _label.TextAlignment = TextAlignment.Center;
            _label.TextWrapping = TextWrapping.WrapWholeWords;
            _label.MaxLines = 2;
            var stack = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(iconHost);
            stack.Children.Add(_label);
            Root.Children.Add(stack);
            AddFocusRing();
            SetFocusRingShape(new CornerRadius(12));
            _indicatorWidth = new M3SpringValue(0, M3Motion.DefaultSpatial, w =>
            {
                _indicator.Width = Math.Max(0, w);
                _indicator.Opacity = Math.Clamp(w / IndicatorWidth * 1.5, 0, 1);
            });
        }

        protected override bool IsPressable => true;

        private bool Selected => _rail.SelectedIndex == _index;

        private M3NavigationRailItem Item => _rail.Items[_index];

        public void Update()
        {
            if (_index >= _rail.Items.Count) return;
            M3NavigationRailItem item = Item;
            _icon.Glyph = item.Glyph;
            _label.Text = item.Label;
            AutomationProperties.SetName(this, item.Label);
            bool hasBadge = !string.IsNullOrEmpty(item.Badge);
            bool dot = hasBadge && string.IsNullOrWhiteSpace(item.Badge);
            _badge.Visibility = hasBadge ? Visibility.Visible : Visibility.Collapsed;
            _badge.Height = dot ? 6 : 16;
            _badge.Padding = dot ? new Thickness(0) : new Thickness(4, 0, 4, 0);
            _badgeText.Text = dot ? string.Empty : item.Badge;
            double target = Selected ? IndicatorWidth : 0;
            if (IsLoaded) _indicatorWidth.Target = target;
            else _indicatorWidth.Snap(target);
            RefreshVisuals();
        }

        protected override void RefreshVisuals()
        {
            if (_indicatorWidth is null || _index >= _rail.Items.Count) return;
            bool selected = Selected;
            _indicator.Background = BrushOf(MaterialColorRole.SecondaryContainer);
            MaterialColorRole iconRole = selected ? MaterialColorRole.OnSecondaryContainer : MaterialColorRole.OnSurfaceVariant;
            _icon.Foreground = BrushOf(iconRole);
            _icon.Fill = selected;
            M3Typography.Apply(_label, M3TypeRole.LabelMedium, emphasized: selected);
            _label.Foreground = BrushOf(selected ? MaterialColorRole.OnSurface : MaterialColorRole.OnSurfaceVariant);
            _stateLayer.Background = StateLayerBrush(iconRole, StateLayerOpacity);
            _badge.Background = BrushOf(MaterialColorRole.Error);
            _badgeText.Foreground = BrushOf(MaterialColorRole.OnError);
            RefreshFocusRingBrush();
        }

        protected override void OnActivated() => _rail.Select(_index);

        protected override void OnKeyDown(KeyRoutedEventArgs e)
        {
            switch (e.Key)
            {
                case VirtualKey.Up:
                    _rail.MoveFocus(_index, -1);
                    e.Handled = true;
                    return;
                case VirtualKey.Down:
                    _rail.MoveFocus(_index, +1);
                    e.Handled = true;
                    return;
                case VirtualKey.Home:
                    _rail.FocusAt(0);
                    e.Handled = true;
                    return;
                case VirtualKey.End:
                    _rail.FocusAt(_rail.Count - 1);
                    e.Handled = true;
                    return;
            }
            base.OnKeyDown(e);
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new RailItemAutomationPeer(this);

        private sealed partial class RailItemAutomationPeer : FrameworkElementAutomationPeer, ISelectionItemProvider
        {
            private readonly RailItem _owner;

            public RailItemAutomationPeer(RailItem owner) : base(owner) => _owner = owner;

            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.TabItem;

            protected override string GetClassNameCore() => "M3NavigationRailItem";

            protected override object GetPatternCore(PatternInterface patternInterface)
                => patternInterface == PatternInterface.SelectionItem ? this : base.GetPatternCore(patternInterface);

            protected override int GetPositionInSetCore() => _owner._index + 1;

            protected override int GetSizeOfSetCore() => _owner._rail.Count;

            public bool IsSelected => _owner.Selected;

            public IRawElementProviderSimple SelectionContainer => ProviderFromPeer(CreatePeerForElement(_owner._rail));

            public void AddToSelection() => Select();

            public void RemoveFromSelection() { }

            public void Select()
            {
                if (_owner.IsEnabled) _owner._rail.Select(_owner._index);
            }
        }
    }
}
