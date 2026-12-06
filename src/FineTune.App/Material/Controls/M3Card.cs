// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Numerics;
using FineTune.Material.ColorScience;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

namespace FineTune.Material;

public enum M3CardVariant
{
    Filled,
    Elevated,
    Outlined,
}

/// <summary>
/// Material 3 card container (Filled = surfaceContainerHighest, Elevated = surfaceContainerLow + shadow,
/// Outlined = surface + outlineVariant). XAML children go to <see cref="Child"/>. With <see cref="IsClickable"/>
/// it becomes a focusable, pressable surface raising <see cref="Click"/>.
/// </summary>
[ContentProperty(Name = nameof(Child))]
public sealed partial class M3Card : M3ControlBase
{
    public static readonly DependencyProperty VariantProperty = DependencyProperty.Register(
        nameof(Variant), typeof(M3CardVariant), typeof(M3Card), new PropertyMetadata(M3CardVariant.Filled, (d, _) => ((M3Card)d).RefreshVisuals()));

    public static readonly DependencyProperty ChildProperty = DependencyProperty.Register(
        nameof(Child), typeof(UIElement), typeof(M3Card), new PropertyMetadata(null, (d, e) => ((M3Card)d)._presenter.Child = e.NewValue as UIElement));

    public static readonly DependencyProperty IsClickableProperty = DependencyProperty.Register(
        nameof(IsClickable), typeof(bool), typeof(M3Card), new PropertyMetadata(false, (d, _) => ((M3Card)d).OnClickableChanged()));

    private readonly Border _surface;
    private readonly Border _stateLayer;
    private readonly Border _presenter;

    public M3Card()
    {
        _surface = new Border();
        _stateLayer = new Border { IsHitTestVisible = false };
        _presenter = new Border { Padding = new Thickness(16) };
        Root.Children.Add(_surface);
        Root.Children.Add(_stateLayer);
        Root.Children.Add(_presenter);
        AddFocusRing();
        // Card shape and padding use the inherited Control.CornerRadius / Control.Padding (defaults 20 dp / 16 dp).
        CornerRadius = M3Shapes.LargeIncreased;
        Padding = new Thickness(16);
        RegisterPropertyChangedCallback(CornerRadiusProperty, (_, _) => ApplyShape());
        RegisterPropertyChangedCallback(PaddingProperty, (_, _) => _presenter.Padding = Padding);
        OnClickableChanged();
        ApplyShape();
    }

    public M3CardVariant Variant
    {
        get => (M3CardVariant)GetValue(VariantProperty);
        set => SetValue(VariantProperty, value);
    }

    /// <summary>Card content.</summary>
    public UIElement? Child
    {
        get => (UIElement?)GetValue(ChildProperty);
        set => SetValue(ChildProperty, value);
    }

    public bool IsClickable
    {
        get => (bool)GetValue(IsClickableProperty);
        set => SetValue(IsClickableProperty, value);
    }

    public event EventHandler<RoutedEventArgs>? Click;

    protected override bool IsPressable => IsClickable;

    private void OnClickableChanged()
    {
        IsTabStop = IsClickable;
        RefreshVisuals();
    }

    private void ApplyShape()
    {
        _surface.CornerRadius = CornerRadius;
        _stateLayer.CornerRadius = CornerRadius;
        SetFocusRingShape(CornerRadius);
    }

    protected override void OnActivated() => Click?.Invoke(this, new RoutedEventArgs());

    protected override void RefreshVisuals()
    {
        if (_surface is null) return;
        switch (Variant)
        {
            case M3CardVariant.Elevated:
                _surface.Background = BrushOf(MaterialColorRole.SurfaceContainerLow);
                _surface.BorderThickness = new Thickness(0);
                break;
            case M3CardVariant.Outlined:
                _surface.Background = BrushOf(MaterialColorRole.Surface);
                _surface.BorderBrush = BrushOf(MaterialColorRole.OutlineVariant);
                _surface.BorderThickness = new Thickness(1);
                break;
            default:
                _surface.Background = BrushOf(MaterialColorRole.SurfaceContainerHighest);
                _surface.BorderThickness = new Thickness(0);
                break;
        }
        float z = Variant == M3CardVariant.Elevated ? (IsClickable && IsPointerOver && !IsPressed ? M3Elevation.Level2 : M3Elevation.Level1) : 0f;
        if (z > 0)
        {
            _surface.Shadow ??= new ThemeShadow();
            _surface.Translation = new Vector3(0, 0, z);
        }
        else
        {
            _surface.Translation = Vector3.Zero;
        }
        _stateLayer.Background = IsClickable ? StateLayerBrush(MaterialColorRole.OnSurface, StateLayerOpacity) : null;
        RefreshFocusRingBrush();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new CardAutomationPeer(this);

    private sealed partial class CardAutomationPeer : FrameworkElementAutomationPeer, IInvokeProvider
    {
        private readonly M3Card _owner;

        public CardAutomationPeer(M3Card owner) : base(owner) => _owner = owner;

        protected override AutomationControlType GetAutomationControlTypeCore()
            => _owner.IsClickable ? AutomationControlType.Button : AutomationControlType.Group;

        protected override string GetClassNameCore() => nameof(M3Card);

        protected override bool IsControlElementCore() => true;

        protected override object GetPatternCore(PatternInterface patternInterface)
            => patternInterface == PatternInterface.Invoke && _owner.IsClickable ? this : base.GetPatternCore(patternInterface);

        public void Invoke()
        {
            if (_owner.IsEnabled && _owner.IsClickable) _owner.OnActivated();
        }
    }
}
