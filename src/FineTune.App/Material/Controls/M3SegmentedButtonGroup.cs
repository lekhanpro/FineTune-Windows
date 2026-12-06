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
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace FineTune.Material;

public enum M3SelectionMode
{
    Single,
    Multiple,
}

/// <summary>One segment of an <see cref="M3SegmentedButtonGroup"/>.</summary>
public sealed class M3Segment : INotifyPropertyChanged
{
    private string _text = string.Empty;
    private string _glyph = string.Empty;
    private string _label = string.Empty;
    private object? _tag;
    private bool _isSelected;
    private bool _isEnabled = true;

    public M3Segment() { }

    public M3Segment(string text, string? glyph = null, object? tag = null)
    {
        _text = text;
        _glyph = glyph ?? string.Empty;
        _tag = tag;
    }

    public string Text { get => _text; set => Set(ref _text, value ?? string.Empty); }

    /// <summary>Optional icon (<see cref="MaterialSymbols"/>); icon-only segments need <see cref="Label"/>.</summary>
    public string Glyph { get => _glyph; set => Set(ref _glyph, value ?? string.Empty); }

    /// <summary>Accessible name / tooltip (defaults to <see cref="Text"/>).</summary>
    public string Label { get => _label; set => Set(ref _label, value ?? string.Empty); }

    public object? Tag { get => _tag; set => Set(ref _tag, value); }

    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }

    public bool IsEnabled { get => _isEnabled; set => Set(ref _isEnabled, value); }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

/// <summary>Selection change of an <see cref="M3SegmentedButtonGroup"/>.</summary>
public sealed class M3SegmentSelectionChangedEventArgs : EventArgs
{
    public M3SegmentSelectionChangedEventArgs(int selectedIndex, M3Segment? segment)
    {
        SelectedIndex = selectedIndex;
        Segment = segment;
    }

    /// <summary>Selected index (single mode) or the toggled index (multiple mode).</summary>
    public int SelectedIndex { get; }

    public M3Segment? Segment { get; }
}

/// <summary>
/// Material 3 Expressive connected button group: segments separated by 2 dp, outer corners fully rounded, inner
/// corners 8 dp; the selected segment morphs to a full pill and fills with Primary. Arrow keys move the selection
/// (single) or focus (multiple); roving Tab stop; Selection automation.
/// </summary>
[ContentProperty(Name = nameof(Items))]
public sealed partial class M3SegmentedButtonGroup : UserControl
{
    public static readonly DependencyProperty SelectionModeProperty = DependencyProperty.Register(
        nameof(SelectionMode), typeof(M3SelectionMode), typeof(M3SegmentedButtonGroup), new PropertyMetadata(M3SelectionMode.Single, (d, _) => ((M3SegmentedButtonGroup)d).SyncSelectionFromIndex()));

    public static readonly DependencyProperty SelectedIndexProperty = DependencyProperty.Register(
        nameof(SelectedIndex), typeof(int), typeof(M3SegmentedButtonGroup), new PropertyMetadata(-1, OnSelectedIndexChanged));

    public static readonly DependencyProperty ShowCheckmarkProperty = DependencyProperty.Register(
        nameof(ShowCheckmark), typeof(bool), typeof(M3SegmentedButtonGroup), new PropertyMetadata(false, (d, _) => ((M3SegmentedButtonGroup)d).RefreshItems()));

    public static readonly DependencyProperty SegmentHeightProperty = DependencyProperty.Register(
        nameof(SegmentHeight), typeof(double), typeof(M3SegmentedButtonGroup), new PropertyMetadata(40.0, (d, _) => ((M3SegmentedButtonGroup)d).Rebuild()));

    private readonly Grid _host = new() { ColumnSpacing = 2 };
    private readonly List<SegmentItem> _items = new();
    private bool _syncing;

    public M3SegmentedButtonGroup()
    {
        IsTabStop = false;
        HorizontalAlignment = HorizontalAlignment.Left;
        TabFocusNavigation = KeyboardNavigationMode.Once;
        Items = new ObservableCollection<M3Segment>();
        Items.CollectionChanged += OnItemsChanged;
        Content = _host;
    }

    /// <summary>The segments (add in XAML as children or in code).</summary>
    public ObservableCollection<M3Segment> Items { get; }

    public M3SelectionMode SelectionMode
    {
        get => (M3SelectionMode)GetValue(SelectionModeProperty);
        set => SetValue(SelectionModeProperty, value);
    }

    /// <summary>Selected segment (single mode); −1 for none. TwoWay bindable.</summary>
    public int SelectedIndex
    {
        get => (int)GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    /// <summary>Show a check icon in selected segments (replaces the segment glyph).</summary>
    public bool ShowCheckmark
    {
        get => (bool)GetValue(ShowCheckmarkProperty);
        set => SetValue(ShowCheckmarkProperty, value);
    }

    /// <summary>Segment height (40 default; 32 compact, 48/56 large).</summary>
    public double SegmentHeight
    {
        get => (double)GetValue(SegmentHeightProperty);
        set => SetValue(SegmentHeightProperty, value);
    }

    public M3Segment? SelectedItem => SelectedIndex >= 0 && SelectedIndex < Items.Count ? Items[SelectedIndex] : null;

    /// <summary>Indices of selected segments (both modes).</summary>
    public IReadOnlyList<int> SelectedIndices => Items.Select((s, i) => (s, i)).Where(p => p.s.IsSelected).Select(p => p.i).ToList();

    public event EventHandler<M3SegmentSelectionChangedEventArgs>? SelectionChanged;

    private static void OnSelectedIndexChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var g = (M3SegmentedButtonGroup)d;
        g.SyncSelectionFromIndex();
        if (g._syncing) return;
        int index = (int)e.NewValue;
        g.SelectionChanged?.Invoke(g, new M3SegmentSelectionChangedEventArgs(index, g.SelectedItem));
        g.RaiseSelectionAutomation();
    }

    private void SyncSelectionFromIndex()
    {
        if (SelectionMode != M3SelectionMode.Single)
        {
            RefreshItems();
            return;
        }
        // Preserve an outer sync scope (e.g. OnItemsChanged adopting a pre-selected segment) so no event is raised.
        bool wasSyncing = _syncing;
        _syncing = true;
        try
        {
            for (int i = 0; i < Items.Count; i++) Items[i].IsSelected = i == SelectedIndex;
        }
        finally
        {
            _syncing = wasSyncing;
        }
        RefreshItems();
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (M3Segment s in e.OldItems) s.PropertyChanged -= OnSegmentPropertyChanged;
        }
        if (e.NewItems is not null)
        {
            foreach (M3Segment s in e.NewItems) s.PropertyChanged += OnSegmentPropertyChanged;
        }
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            foreach (M3Segment s in Items)
            {
                s.PropertyChanged -= OnSegmentPropertyChanged;
                s.PropertyChanged += OnSegmentPropertyChanged;
            }
        }
        if (SelectionMode == M3SelectionMode.Single && SelectedIndex < 0)
        {
            int preselected = Items.ToList().FindIndex(s => s.IsSelected);
            if (preselected >= 0)
            {
                _syncing = true;
                try
                {
                    SelectedIndex = preselected;
                }
                finally
                {
                    _syncing = false;
                }
            }
        }
        Rebuild();
    }

    private void OnSegmentPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_syncing) return;
        if (e.PropertyName == nameof(M3Segment.IsSelected) && sender is M3Segment seg && SelectionMode == M3SelectionMode.Single)
        {
            int index = Items.IndexOf(seg);
            if (seg.IsSelected)
            {
                SelectedIndex = index;
                return;
            }
            if (index >= 0 && index == SelectedIndex)
            {
                SelectedIndex = -1;
                return;
            }
        }
        RefreshItems();
    }

    private void Rebuild()
    {
        _host.Children.Clear();
        _host.ColumnDefinitions.Clear();
        _items.Clear();
        for (int i = 0; i < Items.Count; i++)
        {
            _host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var item = new SegmentItem(this, i);
            Grid.SetColumn(item, i);
            _host.Children.Add(item);
            _items.Add(item);
        }
        // SelectedIndex may have been set (e.g. in XAML) before the segments were added.
        if (SelectionMode == M3SelectionMode.Single && SelectedIndex >= 0)
        {
            bool wasSyncing = _syncing;
            _syncing = true;
            try
            {
                for (int i = 0; i < Items.Count; i++) Items[i].IsSelected = i == SelectedIndex;
            }
            finally
            {
                _syncing = wasSyncing;
            }
        }
        RefreshItems();
    }

    private void RefreshItems()
    {
        int tabIndex = SelectionMode == M3SelectionMode.Single ? Math.Max(0, SelectedIndex) : -1;
        for (int i = 0; i < _items.Count; i++)
        {
            _items[i].IsTabStop = tabIndex < 0 || i == tabIndex || (SelectedIndex < 0 && i == 0);
            _items[i].Update();
        }
    }

    internal int Count => _items.Count;

    internal M3Segment SegmentAt(int index) => Items[index];

    internal void Activate(int index)
    {
        if (index < 0 || index >= Items.Count || !Items[index].IsEnabled) return;
        if (SelectionMode == M3SelectionMode.Single)
        {
            SelectedIndex = index;
        }
        else
        {
            Items[index].IsSelected = !Items[index].IsSelected;
            SelectionChanged?.Invoke(this, new M3SegmentSelectionChangedEventArgs(index, Items[index]));
            RaiseSelectionAutomation();
        }
    }

    internal void MoveFocus(int from, int delta, bool select)
    {
        int count = _items.Count;
        if (count == 0) return;
        int next = from;
        for (int step = 0; step < count; step++)
        {
            next = (next + delta + count) % count;
            if (Items[next].IsEnabled) break;
        }
        if (select && SelectionMode == M3SelectionMode.Single) SelectedIndex = next;
        _items[next].Focus(FocusState.Keyboard);
    }

    internal void FocusEdge(bool last, bool select)
    {
        if (_items.Count == 0) return;
        int index = last ? _items.Count - 1 : 0;
        if (select && SelectionMode == M3SelectionMode.Single) SelectedIndex = index;
        _items[index].Focus(FocusState.Keyboard);
    }

    private void RaiseSelectionAutomation()
    {
        if (!AutomationPeer.ListenerExists(AutomationEvents.SelectionItemPatternOnElementSelected)) return;
        int index = SelectedIndex;
        if (index >= 0 && index < _items.Count &&
            FrameworkElementAutomationPeer.FromElement(_items[index]) is { } peer)
        {
            peer.RaiseAutomationEvent(AutomationEvents.SelectionItemPatternOnElementSelected);
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new GroupAutomationPeer(this);

    internal IEnumerable<SegmentItem> SelectedItemsVisuals => _items.Where((_, i) => i < Items.Count && Items[i].IsSelected);

    private sealed partial class GroupAutomationPeer : FrameworkElementAutomationPeer, ISelectionProvider
    {
        private readonly M3SegmentedButtonGroup _owner;

        public GroupAutomationPeer(M3SegmentedButtonGroup owner) : base(owner) => _owner = owner;

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;

        protected override string GetClassNameCore() => nameof(M3SegmentedButtonGroup);

        protected override object GetPatternCore(PatternInterface patternInterface)
            => patternInterface == PatternInterface.Selection ? this : base.GetPatternCore(patternInterface);

        public bool CanSelectMultiple => _owner.SelectionMode == M3SelectionMode.Multiple;

        public bool IsSelectionRequired => false;

        public IRawElementProviderSimple[] GetSelection()
            => _owner.SelectedItemsVisuals
                .Select(item => CreatePeerForElement(item))
                .Where(p => p is not null)
                .Select(p => ProviderFromPeer(p))
                .ToArray();
    }

    /// <summary>One clickable segment.</summary>
    internal sealed partial class SegmentItem : M3ControlBase
    {
        private readonly M3SegmentedButtonGroup _group;
        private readonly int _index;
        private readonly Border _container;
        private readonly Border _stateLayer;
        private readonly MaterialIcon _icon;
        private readonly TextBlock _text;
        private readonly M3SpringValue _inner;

        public SegmentItem(M3SegmentedButtonGroup group, int index)
        {
            _group = group;
            _index = index;
            HorizontalAlignment = HorizontalAlignment.Stretch;
            _icon = new MaterialIcon { Size = 18, VerticalAlignment = VerticalAlignment.Center };
            _text = M3Typography.Create(M3TypeRole.LabelLarge);
            _text.VerticalAlignment = VerticalAlignment.Center;
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 16, 0) };
            content.Children.Add(_icon);
            content.Children.Add(_text);
            _stateLayer = new Border { IsHitTestVisible = false };
            var layers = new Grid();
            layers.Children.Add(_stateLayer);
            layers.Children.Add(content);
            _container = new Border { Child = layers };
            Root.Children.Add(_container);
            AddFocusRing();
            _inner = new M3SpringValue(8, M3Motion.FastSpatial, _ => ApplyCorners());
        }

        protected override bool IsPressable => true;

        private bool IsFirst => _index == 0;

        private bool IsLast => _index == _group.Count - 1;

        private M3Segment Segment => _group.SegmentAt(_index);

        private double Height2 => _group.SegmentHeight / 2;

        private double InnerTarget => Segment.IsSelected ? Height2 : IsPressed ? 4 : 8;

        public void Update()
        {
            if (_index >= _group.Items.Count) return;
            M3Segment s = Segment;
            _container.Height = _group.SegmentHeight;
            _container.MinWidth = 48;
            bool showCheck = _group.ShowCheckmark && s.IsSelected;
            string glyph = showCheck ? MaterialSymbols.Check : s.Glyph;
            _icon.Glyph = glyph;
            _icon.Visibility = string.IsNullOrEmpty(glyph) ? Visibility.Collapsed : Visibility.Visible;
            _icon.Fill = s.IsSelected;
            _text.Text = s.Text;
            _text.Visibility = string.IsNullOrEmpty(s.Text) ? Visibility.Collapsed : Visibility.Visible;
            string label = string.IsNullOrEmpty(s.Label) ? s.Text : s.Label;
            AutomationProperties.SetName(this, label);
            if (string.IsNullOrEmpty(s.Text) && !string.IsNullOrEmpty(label)) ToolTipService.SetToolTip(this, label);
            IsEnabled = s.IsEnabled;
            if (IsLoaded) _inner.Target = InnerTarget;
            else _inner.Snap(InnerTarget);
            RefreshVisuals();
        }

        private void ApplyCorners()
        {
            if (_inner is null) return;
            double outer = Height2;
            double inner = Math.Min(_inner.Value, outer);
            CornerRadius r = (IsFirst, IsLast) switch
            {
                (true, true) => new CornerRadius(outer),
                (true, false) => M3Shapes.Leading(outer, inner),
                (false, true) => M3Shapes.Trailing(outer, inner),
                _ => new CornerRadius(inner),
            };
            _container.CornerRadius = r;
            _stateLayer.CornerRadius = r;
            SetFocusRingShape(r);
        }

        protected override void RefreshVisuals()
        {
            if (_inner is null || _index >= _group.Items.Count) return;
            bool selected = Segment.IsSelected;
            MaterialColorRole content = selected ? MaterialColorRole.OnPrimary : MaterialColorRole.OnSurfaceVariant;
            _container.Background = BrushOf(selected ? MaterialColorRole.Primary : MaterialColorRole.SurfaceContainerHighest);
            _text.Foreground = BrushOf(content);
            _icon.Foreground = BrushOf(content);
            _stateLayer.Background = StateLayerBrush(content, StateLayerOpacity);
            RefreshFocusRingBrush();
            ApplyCorners();
        }

        protected override void OnPressStarted() => _inner.Target = InnerTarget;

        protected override void OnPressEnded(bool committed) => _inner.Target = InnerTarget;

        protected override void OnActivated() => _group.Activate(_index);

        protected override void OnKeyDown(KeyRoutedEventArgs e)
        {
            bool single = _group.SelectionMode == M3SelectionMode.Single;
            switch (e.Key)
            {
                case VirtualKey.Left:
                case VirtualKey.Up:
                    _group.MoveFocus(_index, -1, single);
                    e.Handled = true;
                    return;
                case VirtualKey.Right:
                case VirtualKey.Down:
                    _group.MoveFocus(_index, +1, single);
                    e.Handled = true;
                    return;
                case VirtualKey.Home:
                    _group.FocusEdge(last: false, single);
                    e.Handled = true;
                    return;
                case VirtualKey.End:
                    _group.FocusEdge(last: true, single);
                    e.Handled = true;
                    return;
            }
            base.OnKeyDown(e);
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new SegmentAutomationPeer(this);

        private sealed partial class SegmentAutomationPeer : FrameworkElementAutomationPeer, ISelectionItemProvider, IToggleProvider
        {
            private readonly SegmentItem _owner;

            public SegmentAutomationPeer(SegmentItem owner) : base(owner) => _owner = owner;

            private bool Single => _owner._group.SelectionMode == M3SelectionMode.Single;

            protected override AutomationControlType GetAutomationControlTypeCore()
                => Single ? AutomationControlType.RadioButton : AutomationControlType.CheckBox;

            protected override string GetClassNameCore() => "M3Segment";

            protected override object GetPatternCore(PatternInterface patternInterface)
            {
                if (patternInterface == PatternInterface.SelectionItem && Single) return this;
                if (patternInterface == PatternInterface.Toggle && !Single) return this;
                return base.GetPatternCore(patternInterface);
            }

            protected override int GetPositionInSetCore() => _owner._index + 1;

            protected override int GetSizeOfSetCore() => _owner._group.Count;

            public bool IsSelected => _owner.Segment.IsSelected;

            public IRawElementProviderSimple SelectionContainer
                => ProviderFromPeer(CreatePeerForElement(_owner._group));

            public void AddToSelection() => Select();

            public void RemoveFromSelection()
            {
                if (!Single && _owner.Segment.IsSelected) _owner._group.Activate(_owner._index);
            }

            public void Select()
            {
                if (_owner.IsEnabled && !_owner.Segment.IsSelected) _owner._group.Activate(_owner._index);
            }

            public ToggleState ToggleState => _owner.Segment.IsSelected ? ToggleState.On : ToggleState.Off;

            public void Toggle()
            {
                if (_owner.IsEnabled) _owner._group.Activate(_owner._index);
            }
        }
    }
}
