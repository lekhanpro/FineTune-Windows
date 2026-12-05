// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using FineTune.DesignSystem;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.System;

namespace FineTune.Components;

/// <summary>One segment of a <see cref="SegmentedPill"/> (glyph and/or text).</summary>
public sealed class SegmentedPillItem
{
    /// <summary>Segoe Fluent Icons glyph (header Output/Input pill).</summary>
    public string? Glyph { get; set; }

    /// <summary>Text label (DevicePicker "Single" / "Multi").</summary>
    public string? Text { get; set; }

    public string? ToolTip { get; set; }

    /// <summary>Screen-reader name (defaults to <see cref="ToolTip"/> / <see cref="Text"/>).</summary>
    public string? AutomationName { get; set; }

    internal string DisplayName => AutomationName ?? ToolTip ?? Text ?? string.Empty;
}

/// <summary>
/// Segmented pill toggle (spec §6): equal-width segments on a pill track with a raised indicator that slides
/// (200 ms ease-out) to the selected segment. Header Output (<c>speaker</c>) / Input (<c>mic</c>) uses 26 × 26
/// glyph segments; the DevicePicker uses text segments ("Single" / "Multi"). ←/→ change the selection when focused.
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

    private const double TrackPadding = 2.0;
    private readonly List<Button> _buttons = new();
    private INotifyCollectionChanged? _observed;
    private Storyboard? _slide;
    private bool _hasLaidOut;

    public SegmentedPill()
    {
        InitializeComponent();
        Items = new ObservableCollection<SegmentedPillItem>();
        Host.SizeChanged += (_, _) => UpdateIndicator(animate: false);
        ActualThemeChanged += (_, _) => UpdateSelectionVisuals();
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

    /// <summary>Fixed segment width (26 for the header); NaN = segments share the control width equally.</summary>
    public double SegmentWidth
    {
        get => (double)GetValue(SegmentWidthProperty);
        set => SetValue(SegmentWidthProperty, value);
    }

    public double SegmentHeight
    {
        get => (double)GetValue(SegmentHeightProperty);
        set => SetValue(SegmentHeightProperty, value);
    }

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
        pill.UpdateSelectionVisuals();
        pill.UpdateIndicator(animate: pill._hasLaidOut);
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
        int count = Count;
        double height = SegmentHeight > 0 ? SegmentHeight : DesignTokens.SegmentButtonSize;
        bool fixedWidth = !double.IsNaN(SegmentWidth) && SegmentWidth > 0;

        Track.CornerRadius = new CornerRadius((height + 2 * TrackPadding) / 2.0);
        Indicator.CornerRadius = new CornerRadius(height / 2.0);
        Host.Height = height;
        if (fixedWidth)
        {
            Width = count * SegmentWidth + 2 * TrackPadding;
        }

        SegmentsGrid.Children.Clear();
        SegmentsGrid.ColumnDefinitions.Clear();
        _buttons.Clear();
        for (int i = 0; i < count; i++)
        {
            var item = Items[i];
            SegmentsGrid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = fixedWidth ? new GridLength(SegmentWidth) : new GridLength(1, GridUnitType.Star),
            });
            var button = CreateButton(item, i, height);
            Grid.SetColumn(button, i);
            SegmentsGrid.Children.Add(button);
            _buttons.Add(button);
        }
        Indicator.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateSelectionVisuals();
        UpdateIndicator(animate: false);
    }

    private Button CreateButton(SegmentedPillItem item, int index, double height)
    {
        bool hasGlyph = !string.IsNullOrEmpty(item.Glyph);
        bool hasText = !string.IsNullOrEmpty(item.Text);
        object content;
        if (hasGlyph && hasText)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(new TextBlock { Text = item.Glyph, FontFamily = new FontFamily(Glyphs.FontFamily), FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
            panel.Children.Add(new TextBlock { Text = item.Text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
            content = panel;
        }
        else if (hasText)
        {
            content = new TextBlock { Text = item.Text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        }
        else
        {
            content = item.Glyph ?? string.Empty;
        }

        var button = new Button
        {
            Style = FindStyle("FineTuneIconButtonStyle"),
            Content = content,
            Width = double.NaN,
            Height = height,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = new SolidColorBrush(DesignTokens.Clear),
            CornerRadius = new CornerRadius(height / 2.0),
            IsTabStop = false,
            Tag = index,
        };
        if (!string.IsNullOrEmpty(item.ToolTip)) ToolTipService.SetToolTip(button, item.ToolTip);
        AutomationProperties.SetName(button, item.DisplayName);
        AutomationProperties.SetPositionInSet(button, index + 1);
        AutomationProperties.SetSizeOfSet(button, Count);
        button.Click += OnSegmentClick;
        return button;
    }

    private static Style? FindStyle(string key)
    {
        if (Application.Current?.Resources is { } resources && TryFind(resources, key, out object? value) && value is Style style)
        {
            return style;
        }
        return null;
    }

    private static bool TryFind(ResourceDictionary dictionary, string key, out object? value)
    {
        if (dictionary.TryGetValue(key, out value)) return true;
        foreach (var merged in dictionary.MergedDictionaries)
        {
            if (TryFind(merged, key, out value)) return true;
        }
        value = null;
        return false;
    }

    private void OnSegmentClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int index }) Select(index);
    }

    private void Select(int index)
    {
        if (Count == 0) return;
        SelectedIndex = Math.Clamp(index, 0, Count - 1);
    }

    private void UpdateSelectionVisuals()
    {
        int selected = SelectedIndex;
        Brush primary = ThemeBrushes.Get(this, "FineTuneTextPrimaryBrush");
        Brush secondary = ThemeBrushes.Get(this, "FineTuneTextSecondaryBrush");
        for (int i = 0; i < _buttons.Count; i++)
        {
            bool isSelected = i == selected;
            _buttons[i].Foreground = isSelected ? primary : secondary;
            AutomationProperties.SetItemStatus(_buttons[i], isSelected ? "Selected" : string.Empty);
        }
    }

    private void UpdateIndicator(bool animate)
    {
        int count = Count;
        double hostWidth = Host.ActualWidth;
        if (count == 0 || hostWidth <= 0) return;
        bool fixedWidth = !double.IsNaN(SegmentWidth) && SegmentWidth > 0;
        double segment = fixedWidth ? SegmentWidth : hostWidth / count;
        int selected = Math.Clamp(SelectedIndex, 0, count - 1);
        bool valid = SelectedIndex >= 0 && SelectedIndex < count;
        Indicator.Width = segment;
        Indicator.Opacity = valid ? 1.0 : 0.0;
        double target = selected * segment;

        _slide?.Stop();
        _slide = null;
        if (!animate)
        {
            IndicatorTranslate.X = target;
            _hasLaidOut = true;
            return;
        }

        var animation = new DoubleAnimation
        {
            To = target,
            Duration = new Duration(DesignTokens.IndicatorSlideDuration),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        Storyboard.SetTarget(animation, IndicatorTranslate);
        Storyboard.SetTargetProperty(animation, "X");
        var storyboard = new Storyboard();
        storyboard.Children.Add(animation);
        storyboard.Completed += (_, _) =>
        {
            if (!ReferenceEquals(_slide, storyboard)) return;
            // Pin the final value so later layout passes do not snap back to the pre-animation base value.
            storyboard.Stop();
            IndicatorTranslate.X = target;
            _slide = null;
        };
        _slide = storyboard;
        storyboard.Begin();
    }

    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Left:
                Select(SelectedIndex - 1);
                e.Handled = true;
                break;
            case VirtualKey.Right:
                Select(SelectedIndex + 1);
                e.Handled = true;
                break;
            case VirtualKey.Home:
                Select(0);
                e.Handled = true;
                break;
            case VirtualKey.End:
                Select(Count - 1);
                e.Handled = true;
                break;
            default:
                base.OnKeyDown(e);
                break;
        }
    }
}
