// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.
// Code-built Material control (no .xaml twin since the M3 redesign); the file name is kept for history.

using System.Numerics;
using FineTune.DesignSystem;
using FineTune.Material;
using FineTune.Material.ColorScience;
using FineTune.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace FineTune.Components;

/// <summary>
/// Per-app boost cycler (upstream <c>BoostChevrons</c>): 1x → 2x → 3x → 4x → 1x on click / Enter / Space.
/// Always draws three stacked up-chevrons (Material <c>keyboard_arrow_up</c>); 0 / 1 / 2 / 3 of them are lit
/// (<c>primary</c>) for 1x–4x, the others are faint (<c>onSurfaceVariant</c> at 38 %, 50 % on hover). A lit-count
/// change pops the stack with a fast-spatial spring. M3 state layer, focus ring and Invoke automation come from
/// <see cref="M3ButtonBase"/>; tooltip "Volume boost: 2x", Narrator name "Volume boost 2x".
/// With a <see cref="M3ButtonBase.Command"/> (e.g. the row's <c>CycleBoostCommand</c>) the command performs the change
/// and <see cref="Boost"/> follows the binding; without one the control cycles <see cref="Boost"/> itself (TwoWay) and
/// raises <see cref="BoostChanged"/>. When <see cref="IsAvailable"/> is false (driverless Tier B) the control is dimmed
/// and its tooltip explains that the Full DSP Engine is required, but it stays clickable so the stored boost can still
/// be configured before the driver is installed.
/// </summary>
public sealed partial class BoostChevrons : M3ButtonBase
{
    public static readonly DependencyProperty BoostProperty = DependencyProperty.Register(
        nameof(Boost), typeof(BoostLevel), typeof(BoostChevrons), new PropertyMetadata(BoostLevel.X1, OnBoostPropertyChanged));

    public static readonly DependencyProperty IsAvailableProperty = DependencyProperty.Register(
        nameof(IsAvailable), typeof(bool), typeof(BoostChevrons), new PropertyMetadata(true, (d, _) => ((BoostChevrons)d).UpdateTexts()));

    /// <summary>Container edge (matches the 32 dp compact row icon buttons).</summary>
    public const double ButtonSizeValue = 32;

    private const double ChevronSize = 16;
    private const double ChevronOverlap = 9;
    private const double UnlitOpacity = 0.38;
    private const double UnlitHoverOpacity = 0.50;

    private readonly Border _container;
    private readonly Border _stateLayer;
    private readonly StackPanel _stack;
    private readonly MaterialIcon[] _chevrons = new MaterialIcon[3];
    private int _renderedLit = -1;

    public BoostChevrons()
    {
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        _stack = new StackPanel
        {
            Orientation = Orientation.Vertical,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        // Top chevron first: index 2 (lit last) at the top, index 0 (lit first) at the bottom.
        for (int i = 2; i >= 0; i--)
        {
            var icon = new MaterialIcon
            {
                Glyph = M3Glyphs.KeyboardArrowUp,
                Size = ChevronSize,
                Margin = new Thickness(0, i == 2 ? 0 : -ChevronOverlap, 0, 0),
            };
            _chevrons[i] = icon;
            _stack.Children.Add(icon);
        }
        _stateLayer = new Border { IsHitTestVisible = false };
        var layers = new Grid();
        layers.Children.Add(_stateLayer);
        layers.Children.Add(_stack);
        _container = new Border
        {
            Width = ButtonSizeValue,
            Height = ButtonSizeValue,
            CornerRadius = new CornerRadius(ButtonSizeValue / 2),
            Child = layers,
        };
        _stateLayer.CornerRadius = _container.CornerRadius;
        Root.Children.Add(_container);
        AddFocusRing();
        SetFocusRingShape(_container.CornerRadius);
        UpdateTexts();
    }

    /// <summary>Raised after the control cycled <see cref="Boost"/> itself (no command bound).</summary>
    public event EventHandler<BoostLevel>? BoostChanged;

    public BoostLevel Boost
    {
        get => (BoostLevel)GetValue(BoostProperty);
        set => SetValue(BoostProperty, value);
    }

    /// <summary>False in Tier B (boost needs the DSP engine): dimmed + explanatory tooltip, still clickable.</summary>
    public bool IsAvailable
    {
        get => (bool)GetValue(IsAvailableProperty);
        set => SetValue(IsAvailableProperty, value);
    }

    /// <summary>Tooltip text for a level (upstream "Volume boost: 2x"; Tier B appends the Full DSP requirement).</summary>
    public static string ToolTipFor(BoostLevel level, bool available)
        => available
            ? $"Volume boost: {level.Normalize().Label()}"
            : $"Volume boost: {level.Normalize().Label()} — {DesignTokens.RequiresFullDspToolTip}";

    /// <summary>Narrator name for a level (upstream "Volume boost 2x").</summary>
    public static string AutomationNameFor(BoostLevel level) => $"Volume boost {level.Normalize().Label()}";

    protected override string? FallbackAutomationName => AutomationNameFor(Boost);

    protected override void OnActivated()
    {
        if (Command is not null)
        {
            base.OnActivated();
            return;
        }
        BoostLevel next = Boost.Normalize().Next();
        Boost = next;
        base.OnActivated(); // Click (no command to run)
        BoostChanged?.Invoke(this, next);
    }

    protected override void OnShapeStateChanged() => RefreshVisuals();

    private static void OnBoostPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var chevrons = (BoostChevrons)d;
        chevrons.UpdateTexts();
        chevrons.RefreshVisuals();
        if (AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged) &&
            FrameworkElementAutomationPeer.FromElement(chevrons) is { } peer)
        {
            peer.RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty,
                AutomationNameFor((BoostLevel)e.OldValue), AutomationNameFor((BoostLevel)e.NewValue));
        }
    }

    private void UpdateTexts()
    {
        if (_container is null) return;
        M3Tooltip.Set(this, ToolTipFor(Boost, IsAvailable));
        Opacity = IsAvailable ? 1.0 : DesignTokens.UnavailableOpacity;
    }

    protected override void RefreshVisuals()
    {
        if (_container is null) return;
        int lit = (int)Boost.Normalize() - 1;
        SolidColorBrush litBrush = BrushOf(MaterialColorRole.Primary);
        Brush unlitBrush = FaintBrush(IsPointerOver ? UnlitHoverOpacity : UnlitOpacity);
        for (int i = 0; i < _chevrons.Length; i++)
        {
            bool on = i < lit;
            _chevrons[i].Fill = on;
            _chevrons[i].Foreground = on ? litBrush : unlitBrush;
        }
        _stateLayer.Background = StateLayerBrush(MaterialColorRole.OnSurfaceVariant, StateLayerOpacity);
        RefreshFocusRingBrush();

        if (_renderedLit >= 0 && lit != _renderedLit && IsLoaded && M3Motion.AnimationsEnabled)
        {
            // Pop: overshoot then settle (fast-spatial spring, ~0.2 s like upstream .snappy(0.2)).
            _stack.CenterPoint = new Vector3((float)(_stack.ActualWidth / 2), (float)(_stack.ActualHeight / 2), 0);
            _stack.Scale = new Vector3(1.18f, 1.18f, 1f);
            M3Motion.AnimateScale(_stack, Vector3.One, M3Motion.FastSpatial);
        }
        _renderedLit = lit;
    }

    private Brush FaintBrush(double opacity)
    {
        if (Theme.IsHighContrast) return BrushOf(MaterialColorRole.OnSurfaceVariant);
        Color c = ColorOf(MaterialColorRole.OnSurfaceVariant);
        return new SolidColorBrush(Color.FromArgb((byte)Math.Round(opacity * 255), c.R, c.G, c.B));
    }
}
