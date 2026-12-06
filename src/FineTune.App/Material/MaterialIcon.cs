// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FineTune.Material;

/// <summary>
/// A Material Symbols Rounded glyph. <see cref="Fill"/> switches to the filled glyph set (selected / active state).
/// Decorative by default (hidden from UI Automation) unless <see cref="AutomationProperties.NameProperty"/> is set.
/// </summary>
public sealed partial class MaterialIcon : UserControl
{
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(MaterialIcon), new PropertyMetadata(string.Empty, OnVisualChanged));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(bool), typeof(MaterialIcon), new PropertyMetadata(false, OnVisualChanged));

    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(double), typeof(MaterialIcon), new PropertyMetadata(24.0, OnVisualChanged));

    private readonly TextBlock _text;

    public MaterialIcon()
    {
        IsTabStop = false;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        _text = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            IsTextScaleFactorEnabled = false,
            TextLineBounds = TextLineBounds.Tight,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        };
        Content = _text;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        RegisterPropertyChangedCallback(ForegroundProperty, (_, _) => ApplyForeground());
        RegisterPropertyChangedCallback(AutomationProperties.NameProperty, (_, _) =>
            AutomationProperties.SetAccessibilityView(this,
                string.IsNullOrEmpty(AutomationProperties.GetName(this)) ? AccessibilityView.Raw : AccessibilityView.Content));
        Render();
    }

    /// <summary>Glyph string, normally a <see cref="MaterialSymbols"/> constant.</summary>
    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    /// <summary>Filled variant (FILL = 1).</summary>
    public bool Fill
    {
        get => (bool)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    /// <summary>Optical size in DIP (20, 24, 40, 48 are the designed sizes).</summary>
    public double Size
    {
        get => (double)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((MaterialIcon)d).Render();

    private void Render()
    {
        double size = Size > 0 ? Size : 24;
        _text.Text = Glyph ?? string.Empty;
        _text.FontFamily = Fill ? M3Typography.SymbolsFilledFont : M3Typography.SymbolsFont;
        _text.FontSize = size;
        _text.LineHeight = size;
        Width = size;
        Height = size;
    }

    private void ApplyForeground()
    {
        if (ReadLocalValue(ForegroundProperty) == DependencyProperty.UnsetValue) _text.ClearValue(TextBlock.ForegroundProperty);
        else _text.Foreground = Foreground;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new MaterialIconAutomationPeer(this);

    private sealed partial class MaterialIconAutomationPeer : FrameworkElementAutomationPeer
    {
        public MaterialIconAutomationPeer(MaterialIcon owner) : base(owner) { }

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;

        protected override string GetClassNameCore() => nameof(MaterialIcon);
    }
}
