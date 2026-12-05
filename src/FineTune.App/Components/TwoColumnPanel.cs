// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace FineTune.Components;

/// <summary>
/// Lays children out in two equal-width columns, row by row (the compact Edit Mode apps grid, spec §6).
/// Each child is measured with exactly half the available width, so long app names trim instead of widening
/// the grid; a row is as tall as its taller cell.
/// </summary>
public sealed partial class TwoColumnPanel : Panel
{
    public static readonly DependencyProperty ColumnSpacingProperty = DependencyProperty.Register(
        nameof(ColumnSpacing), typeof(double), typeof(TwoColumnPanel), new PropertyMetadata(4.0, OnLayoutPropertyChanged));

    public static readonly DependencyProperty RowSpacingProperty = DependencyProperty.Register(
        nameof(RowSpacing), typeof(double), typeof(TwoColumnPanel), new PropertyMetadata(2.0, OnLayoutPropertyChanged));

    public double ColumnSpacing
    {
        get => (double)GetValue(ColumnSpacingProperty);
        set => SetValue(ColumnSpacingProperty, value);
    }

    public double RowSpacing
    {
        get => (double)GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    private static void OnLayoutPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((TwoColumnPanel)d).InvalidateMeasure();

    protected override Size MeasureOverride(Size availableSize)
    {
        double spacing = Math.Max(0, ColumnSpacing);
        bool unbounded = double.IsInfinity(availableSize.Width) || double.IsNaN(availableSize.Width);
        double column = unbounded ? double.PositiveInfinity : Math.Max(0, (availableSize.Width - spacing) / 2);

        double widest = 0;
        double height = 0;
        int rows = 0;
        var children = VisibleChildren();
        for (int i = 0; i < children.Count; i += 2)
        {
            double rowHeight = 0;
            for (int j = i; j < Math.Min(i + 2, children.Count); j++)
            {
                var child = children[j];
                child.Measure(new Size(column, double.PositiveInfinity));
                rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
                widest = Math.Max(widest, child.DesiredSize.Width);
            }
            height += rowHeight;
            rows++;
        }
        if (rows > 1) height += (rows - 1) * Math.Max(0, RowSpacing);

        double width = unbounded ? (children.Count > 1 ? widest * 2 + spacing : widest) : availableSize.Width;
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double spacing = Math.Max(0, ColumnSpacing);
        double rowSpacing = Math.Max(0, RowSpacing);
        double column = Math.Max(0, (finalSize.Width - spacing) / 2);

        var children = VisibleChildren();
        double y = 0;
        for (int i = 0; i < children.Count; i += 2)
        {
            double rowHeight = 0;
            for (int j = i; j < Math.Min(i + 2, children.Count); j++)
            {
                rowHeight = Math.Max(rowHeight, children[j].DesiredSize.Height);
            }
            for (int j = i; j < Math.Min(i + 2, children.Count); j++)
            {
                double x = (j - i) * (column + spacing);
                children[j].Arrange(new Rect(x, y, column, rowHeight));
            }
            y += rowHeight + rowSpacing;
        }

        // Collapsed children still need an arrange pass (zero rect) to keep the layout system consistent.
        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed) child.Arrange(new Rect(0, 0, 0, 0));
        }
        return finalSize;
    }

    private List<UIElement> VisibleChildren()
    {
        var list = new List<UIElement>(Children.Count);
        foreach (var child in Children)
        {
            if (child.Visibility != Visibility.Collapsed) list.Add(child);
        }
        return list;
    }
}
