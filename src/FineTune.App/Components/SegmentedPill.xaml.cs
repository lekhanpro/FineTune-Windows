// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using FineTune.DesignSystem;
using FineTune.Material;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;

namespace FineTune.Components;

/// <summary>One segment of a <see cref="SegmentedPill"/> (icon and/or text).</summary>
public sealed class SegmentedPillItem
{
    /// <summary>Material Symbols Rounded glyph (preferred since the M3 redesign, e.g. <see cref="M3Glyphs.VolumeUp"/>).</summary>
    public string? Symbol { get; set; }

    /// <summary>
    /// Legacy Segoe Fluent glyph. The header Output / Input glyphs (<see cref="Glyphs.Speaker"/>,
    /// <see cref="Glyphs.Microphone"/>) are translated to Material; any other value is used as a Material glyph.
    /// Ignored when <see cref="Symbol"/> is set.
    /// </summary>
    public string? Glyph { get; set; }

    /// <summary>Text label (DevicePicker "Single" / "Multi").</summary>
    public string? Text { get; set; }

    /// <summary>Tooltip (icon-only segments). The M3 group uses one string for tooltip + Narrator name.</summary>
    public string? ToolTip { get; set; }

    /// <summary>Screen-reader name (defaults to <see cref="ToolTip"/> / <see cref="Text"/>).</summary>
    public string? AutomationName { get; set; }

    internal string DisplayName => AutomationName ?? ToolTip ?? Text ?? string.Empty;

    internal string ResolvedGlyph
    {
        get
        {
            if (!string.IsNullOrEmpty(Symbol)) return Symbol;
            if (string.IsNullOrEmpty(Glyph)) return string.Empty;
            if (Glyph == Glyphs.Speaker || Glyph == Glyphs.Volume3) return M3Glyphs.VolumeUp;
            if (Glyph == Glyphs.Microphone) return M3Glyphs.Mic;
            return Glyph;
        }
    }
}

/// <summary>
/// Segmented toggle (spec §6 header Output / Input, DevicePicker Single / Multi), rendered since the M3 redesign by the
/// Material 3 Expressive connected button group (<see cref="M3SegmentedButtonGroup"/>: 2 dp gaps, selected segment
/// morphs to a full pill in <c>primary</c>, single Tab stop, arrows / Home / End move the selection, Selection
/// automation with RadioButton items). This wrapper keeps the original API (<see cref="Items"/> as
/// <see cref="SegmentedPillItem"/>s, <see cref="SelectedIndex"/>, <see cref="SegmentWidth"/>,
/// <see cref="SegmentHeight"/>, <see cref="SelectionChanged"/>) so existing hosts compile unchanged.
/// </summary>
[ContentProperty(Name = nameof(Items))]
public sealed partial class SegmentedPill : UserControl
{
    public static readonly DependencyProperty ItemsProperty = DependencyProperty.Register(
        nameof(Items), typeof(IList<SegmentedPillItem>), typeof(SegmentedPill), new PropertyMetadata(null, OnItemsChanged));

    public static readonly DependencyProperty SelectedIndexProperty = DependencyProperty.Register(
        nameof(SelectedIndex), typeof(int), typeof(SegmentedPill), new PropertyMetadata(0, OnSelectedIndexChanged));

    public static readonly DependencyProperty SegmentWidthProperty = DependencyProperty.Register(
        nameof(SegmentWidth), typeof(double), typeof(SegmentedPill), new PropertyMetadata(double.NaN, OnGeometryChanged));

    public static readonly DependencyProperty SegmentHeightProperty = DependencyProperty.Register(
        nameof(SegmentHeight), typeof(double), typeof(SegmentedPill), new PropertyMetadata(DesignTokens.SegmentButtonSize, OnGeometryChanged));

    /// <summary>Gap between connected segments (M3 Expressive button group).</summary>
    private const double SegmentGap = 2.0;

    private INotifyCollectionChanged? _observed;
    private bool _syncing;

    public SegmentedPill()
    {
        InitializeComponent();
        Items = new ObservableCollection<SegmentedPillItem>();
        Group.SelectionChanged += OnGroupSelectionChanged;
        RegisterPropertyChangedCallback(AutomationProperties.NameProperty, (_, _) =>
            AutomationProperties.SetName(Group, AutomationProperties.GetName(this)));
        Loaded += (_, _) =>
        {
            Observe(Items);
            RebuildSegments();
        };
        Unloaded += (_, _) => Observe(null);
    }

    /// <summary>Raised with the new index after the user (or a binding) changed the selection.</summary>
    public event EventHandler<int>? SelectionChanged;

    /// <summary>Segments (XAML content property).</summary>
    public IList<SegmentedPillItem> Items
    {
        get => (IList<SegmentedPillItem>)GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    public int SelectedIndex
    {
        get => (int)GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    /// <summary>Fixed segment width (icon-only header segments); NaN = segments share the control width.</summary>
    public double SegmentWidth
    {
        get => (double)GetValue(SegmentWidthProperty);
        set => SetValue(SegmentWidthProperty, value);
    }

    /// <summary>Segment height (40 default; 32 compact).</summary>
    public double SegmentHeight
    {
        get => (double)GetValue(SegmentHeightProperty);
        set => SetValue(SegmentHeightProperty, value);
    }

    /// <summary>The hosted M3 group (for hosts that want M3-only features such as <c>ShowCheckmark</c>).</summary>
    public M3SegmentedButtonGroup InnerGroup => Group;

    private int Count => Items?.Count ?? 0;

    private static void OnItemsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var pill = (SegmentedPill)d;
        if (pill.IsLoaded) pill.Observe(e.NewValue as IList<SegmentedPillItem>);
        pill.RebuildSegments();
    }

    private static void OnSelectedIndexChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var pill = (SegmentedPill)d;
        pill.PushSelection();
        pill.SelectionChanged?.Invoke(pill, (int)e.NewValue);
    }

    private static void OnGeometryChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((SegmentedPill)d).RebuildSegments();

    private void Observe(IList<SegmentedPillItem>? items)
    {
        if (_observed is not null) _observed.CollectionChanged -= OnItemsCollectionChanged;
        _observed = items as INotifyCollectionChanged;
        if (_observed is not null) _observed.CollectionChanged += OnItemsCollectionChanged;
    }

    private void OnItemsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildSegments();

    private void RebuildSegments()
    {
        if (Group is null) return;
        int count = Count;
        double height = SegmentHeight > 0 ? SegmentHeight : DesignTokens.SegmentButtonSize;
        _syncing = true;
        try
        {
            Group.SegmentHeight = height;
            Group.Items.Clear();
            for (int i = 0; i < count; i++)
            {
                var item = Items[i];
                Group.Items.Add(new M3Segment
                {
                    Text = item.Text ?? string.Empty,
                    Glyph = item.ResolvedGlyph,
                    Label = item.DisplayName,
                    Tag = i,
                });
            }
            bool fixedWidth = !double.IsNaN(SegmentWidth) && SegmentWidth > 0;
            if (fixedWidth && count > 0)
            {
                Group.Width = count * SegmentWidth + (count - 1) * SegmentGap;
                Group.HorizontalAlignment = HorizontalAlignment.Left;
            }
            else
            {
                Group.ClearValue(WidthProperty);
                Group.HorizontalAlignment = HorizontalAlignment.Stretch;
            }
        }
        finally
        {
            _syncing = false;
        }
        PushSelection();
    }

    private void PushSelection()
    {
        if (Group is null) return;
        int count = Count;
        int index = SelectedIndex >= 0 && SelectedIndex < count ? SelectedIndex : -1;
        if (Group.SelectedIndex == index) return;
        _syncing = true;
        try
        {
            Group.SelectedIndex = index;
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnGroupSelectionChanged(object? sender, M3SegmentSelectionChangedEventArgs e)
    {
        if (_syncing || e.SelectedIndex < 0 || e.SelectedIndex >= Count) return;
        SelectedIndex = e.SelectedIndex;
    }
}
