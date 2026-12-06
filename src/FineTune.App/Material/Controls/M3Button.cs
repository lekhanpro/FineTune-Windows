// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Numerics;
using System.Windows.Input;
using FineTune.Material.ColorScience;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FineTune.Material;

public enum M3ButtonVariant
{
    Filled,
    Tonal,
    Outlined,
    Text,
    Elevated,
}

public enum M3ButtonSize
{
    /// <summary>32 dp.</summary>
    ExtraSmall,

    /// <summary>40 dp (default).</summary>
    Small,

    /// <summary>56 dp.</summary>
    Medium,
}

/// <summary>
/// Shared behaviour of Material buttons: Click / Command, optional toggle (IsChecked), press and selection shape
/// morph driven by a spring, Invoke or Toggle automation.
/// </summary>
public abstract partial class M3ButtonBase : M3ControlBase
{
    public static readonly DependencyProperty CommandProperty = DependencyProperty.Register(
        nameof(Command), typeof(ICommand), typeof(M3ButtonBase), new PropertyMetadata(null, OnCommandChanged));

    public static readonly DependencyProperty CommandParameterProperty = DependencyProperty.Register(
        nameof(CommandParameter), typeof(object), typeof(M3ButtonBase), new PropertyMetadata(null, (d, _) => ((M3ButtonBase)d).UpdateCanExecute()));

    public static readonly DependencyProperty IsToggleButtonProperty = DependencyProperty.Register(
        nameof(IsToggleButton), typeof(bool), typeof(M3ButtonBase), new PropertyMetadata(false, (d, _) => ((M3ButtonBase)d).OnShapeStateChanged()));

    public static readonly DependencyProperty IsCheckedProperty = DependencyProperty.Register(
        nameof(IsChecked), typeof(bool), typeof(M3ButtonBase), new PropertyMetadata(false, OnIsCheckedChanged));

    private ICommand? _subscribedCommand;
    private bool _commandDisabled;

    protected M3ButtonBase()
    {
        Unloaded += (_, _) => { if (!IsLoaded) Unsubscribe(); }; // late Unloaded after a reparent: still live
        Loaded += (_, _) =>
        {
            if (Command is not null && _subscribedCommand is null) Subscribe(Command);
        };
    }

    public ICommand? Command
    {
        get => (ICommand?)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    public object? CommandParameter
    {
        get => GetValue(CommandParameterProperty);
        set => SetValue(CommandParameterProperty, value);
    }

    /// <summary>Behaves as a toggle: activation flips <see cref="IsChecked"/>.</summary>
    public bool IsToggleButton
    {
        get => (bool)GetValue(IsToggleButtonProperty);
        set => SetValue(IsToggleButtonProperty, value);
    }

    /// <summary>Toggle state (TwoWay bindable).</summary>
    public bool IsChecked
    {
        get => (bool)GetValue(IsCheckedProperty);
        set => SetValue(IsCheckedProperty, value);
    }

    public event EventHandler<RoutedEventArgs>? Click;

    public event EventHandler<RoutedEventArgs>? Checked;

    public event EventHandler<RoutedEventArgs>? Unchecked;

    protected override bool IsPressable => true;

    /// <summary>Programmatic click (same path as the user).</summary>
    public void PerformClick()
    {
        if (IsEnabled) OnActivated();
    }

    protected override void OnActivated()
    {
        if (IsToggleButton) IsChecked = !IsChecked;
        Click?.Invoke(this, new RoutedEventArgs());
        ICommand? command = Command;
        object? parameter = CommandParameter;
        if (command is not null && command.CanExecute(parameter)) command.Execute(parameter);
    }

    protected override void OnPressStarted() => OnShapeStateChanged();

    protected override void OnPressEnded(bool committed) => OnShapeStateChanged();

    /// <summary>Pressed / checked changed: retarget the shape spring.</summary>
    protected abstract void OnShapeStateChanged();

    private static void OnIsCheckedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var b = (M3ButtonBase)d;
        b.OnShapeStateChanged();
        b.RefreshVisuals();
        if (b.IsChecked) b.Checked?.Invoke(b, new RoutedEventArgs());
        else b.Unchecked?.Invoke(b, new RoutedEventArgs());
        if (b.IsToggleButton && AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged) &&
            FrameworkElementAutomationPeer.FromElement(b) is M3ButtonAutomationPeer peer)
        {
            peer.RaisePropertyChangedEvent(TogglePatternIdentifiers.ToggleStateProperty,
                (bool)e.OldValue ? ToggleState.On : ToggleState.Off, b.IsChecked ? ToggleState.On : ToggleState.Off);
        }
    }

    private static void OnCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var b = (M3ButtonBase)d;
        b.Unsubscribe();
        if (e.NewValue is ICommand command) b.Subscribe(command);
        else b.SetCommandEnabled(true);
    }

    private void Subscribe(ICommand command)
    {
        _subscribedCommand = command;
        command.CanExecuteChanged += OnCanExecuteChanged;
        UpdateCanExecute();
    }

    private void Unsubscribe()
    {
        if (_subscribedCommand is not null) _subscribedCommand.CanExecuteChanged -= OnCanExecuteChanged;
        _subscribedCommand = null;
    }

    private void OnCanExecuteChanged(object? sender, EventArgs e) => UpdateCanExecute();

    private void UpdateCanExecute()
    {
        if (Command is { } command) SetCommandEnabled(command.CanExecute(CommandParameter));
    }

    private void SetCommandEnabled(bool canExecute)
    {
        // Only undo what the command did; never re-enable a control the app disabled.
        if (!canExecute && IsEnabled)
        {
            _commandDisabled = true;
            IsEnabled = false;
        }
        else if (canExecute && _commandDisabled)
        {
            _commandDisabled = false;
            IsEnabled = true;
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new M3ButtonAutomationPeer(this);

    /// <summary>Invoke (or Toggle, for toggle buttons) automation.</summary>
    public sealed partial class M3ButtonAutomationPeer : FrameworkElementAutomationPeer, IInvokeProvider, IToggleProvider
    {
        private readonly M3ButtonBase _owner;

        public M3ButtonAutomationPeer(M3ButtonBase owner) : base(owner) => _owner = owner;

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;

        protected override string GetClassNameCore() => _owner.GetType().Name;

        protected override string GetNameCore()
        {
            string name = base.GetNameCore();
            if (!string.IsNullOrEmpty(name)) return name;
            return _owner.FallbackAutomationName ?? string.Empty;
        }

        protected override object GetPatternCore(PatternInterface patternInterface)
        {
            if (patternInterface == PatternInterface.Toggle && _owner.IsToggleButton) return this;
            if (patternInterface == PatternInterface.Invoke && !_owner.IsToggleButton) return this;
            return base.GetPatternCore(patternInterface);
        }

        public void Invoke()
        {
            if (_owner.IsEnabled) _owner.OnActivated();
        }

        public ToggleState ToggleState => _owner.IsChecked ? ToggleState.On : ToggleState.Off;

        public void Toggle()
        {
            if (_owner.IsEnabled) _owner.OnActivated();
        }
    }

    /// <summary>Name used by automation when none is set explicitly (button text, icon label).</summary>
    protected abstract string? FallbackAutomationName { get; }

    /// <summary>Applies an elevation shadow (0 = none).</summary>
    protected static void SetElevation(UIElement element, float z)
    {
        if (z <= 0)
        {
            element.Translation = Vector3.Zero;
            return;
        }
        if (element is FrameworkElement fe && fe.Shadow is null) fe.Shadow = new ThemeShadow();
        element.Translation = new Vector3(0, 0, z);
    }
}

/// <summary>
/// Material 3 Expressive common button: Filled / Tonal / Outlined / Text / Elevated, optional leading icon,
/// pill shape that morphs to a rounded square while pressed (and when checked, for toggle buttons).
/// </summary>
public sealed partial class M3Button : M3ButtonBase
{
    public static readonly DependencyProperty VariantProperty = DependencyProperty.Register(
        nameof(Variant), typeof(M3ButtonVariant), typeof(M3Button), new PropertyMetadata(M3ButtonVariant.Filled, (d, _) => ((M3Button)d).RefreshVisuals()));

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(M3Button), new PropertyMetadata(string.Empty, (d, _) => ((M3Button)d).UpdateContent()));

    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(M3Button), new PropertyMetadata(string.Empty, (d, _) => ((M3Button)d).UpdateContent()));

    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(M3ButtonSize), typeof(M3Button), new PropertyMetadata(M3ButtonSize.Small, (d, _) => ((M3Button)d).UpdateContent()));

    private readonly Border _container;
    private readonly Border _stateLayer;
    private readonly Grid _content;
    private readonly MaterialIcon _icon;
    private readonly TextBlock _text;
    private readonly M3SpringValue _radius;

    public M3Button()
    {
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
        _icon = new MaterialIcon { Size = 20, VerticalAlignment = VerticalAlignment.Center };
        _text = M3Typography.Create(M3TypeRole.LabelLarge);
        _text.VerticalAlignment = VerticalAlignment.Center;
        _text.TextTrimming = TextTrimming.CharacterEllipsis;
        // Icon (Auto) + label (Star): a label wider than the button (MaxWidth, long device names) ends in an ellipsis
        // instead of the centred row being clipped on both sides (icon and the start of the text cut off).
        _content = new Grid { ColumnSpacing = 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _content.Children.Add(_icon);
        Grid.SetColumn(_text, 1);
        _content.Children.Add(_text);
        _stateLayer = new Border { IsHitTestVisible = false };
        var layers = new Grid();
        layers.Children.Add(_stateLayer);
        layers.Children.Add(_content);
        _container = new Border { Child = layers, BorderThickness = new Thickness(0) };
        Root.Children.Add(_container);
        AddFocusRing();
        _radius = new M3SpringValue(20, M3Motion.FastSpatial, ApplyRadius);
        UpdateContent();
    }

    public M3ButtonVariant Variant
    {
        get => (M3ButtonVariant)GetValue(VariantProperty);
        set => SetValue(VariantProperty, value);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>Optional leading icon (<see cref="MaterialSymbols"/>).</summary>
    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public M3ButtonSize Size
    {
        get => (M3ButtonSize)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    protected override string? FallbackAutomationName => Text;

    private double ContainerHeight => Size switch
    {
        M3ButtonSize.ExtraSmall => 32,
        M3ButtonSize.Medium => 56,
        _ => 40,
    };

    private double PressedRadius => Size == M3ButtonSize.Medium ? 12 : 8;

    private double CheckedRadius => Size == M3ButtonSize.Medium ? 16 : 12;

    private double TargetRadius => IsPressed ? PressedRadius : IsToggleButton && IsChecked ? CheckedRadius : ContainerHeight / 2;

    private void UpdateContent()
    {
        if (_radius is null) return;
        double h = ContainerHeight;
        _container.Height = h;
        _container.MinWidth = h;
        double pad = Size switch { M3ButtonSize.ExtraSmall => 12, M3ButtonSize.Medium => 24, _ => 16 };
        _container.Padding = new Thickness(pad, 0, pad, 0);
        M3Typography.Apply(_text, Size == M3ButtonSize.Medium ? M3TypeRole.TitleMedium : M3TypeRole.LabelLarge);
        _text.Text = Text ?? string.Empty;
        _text.Visibility = string.IsNullOrEmpty(Text) ? Visibility.Collapsed : Visibility.Visible;
        _icon.Glyph = Glyph ?? string.Empty;
        _icon.Size = Size == M3ButtonSize.Medium ? 24 : 20;
        _icon.Visibility = string.IsNullOrEmpty(Glyph) ? Visibility.Collapsed : Visibility.Visible;
        _content.ColumnSpacing = _icon.Visibility == Visibility.Visible && _text.Visibility == Visibility.Visible ? 8 : 0;
        _text.TextTrimming = TextTrimming.CharacterEllipsis;
        _radius.Snap(TargetRadius);
    }

    private void ApplyRadius(double r)
    {
        var radius = new CornerRadius(Math.Max(0, r));
        _container.CornerRadius = radius;
        _stateLayer.CornerRadius = radius;
        _stateLayer.Margin = new Thickness(-_container.Padding.Left, 0, -_container.Padding.Right, 0);
        SetFocusRingShape(radius);
    }

    protected override void OnShapeStateChanged()
    {
        if (_radius is not null) _radius.Target = TargetRadius;
    }

    protected override void RefreshVisuals()
    {
        if (_radius is null) return;
        bool toggle = IsToggleButton;
        bool on = IsChecked;
        MaterialColorRole? container;
        MaterialColorRole content;
        MaterialColorRole? outline = null;
        switch (Variant)
        {
            case M3ButtonVariant.Tonal:
                container = toggle && on ? MaterialColorRole.Secondary : MaterialColorRole.SecondaryContainer;
                content = toggle && on ? MaterialColorRole.OnSecondary : MaterialColorRole.OnSecondaryContainer;
                break;
            case M3ButtonVariant.Outlined:
                container = toggle && on ? MaterialColorRole.InverseSurface : null;
                content = toggle && on ? MaterialColorRole.InverseOnSurface : MaterialColorRole.OnSurfaceVariant;
                outline = toggle && on ? null : MaterialColorRole.OutlineVariant;
                break;
            case M3ButtonVariant.Text:
                container = null;
                content = MaterialColorRole.Primary;
                break;
            case M3ButtonVariant.Elevated:
                container = toggle && on ? MaterialColorRole.Primary : MaterialColorRole.SurfaceContainerLow;
                content = toggle && on ? MaterialColorRole.OnPrimary : MaterialColorRole.Primary;
                break;
            default:
                container = toggle && !on ? MaterialColorRole.SurfaceContainer : MaterialColorRole.Primary;
                content = toggle && !on ? MaterialColorRole.OnSurfaceVariant : MaterialColorRole.OnPrimary;
                break;
        }
        _container.Background = container is { } c ? BrushOf(c) : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        _container.BorderBrush = outline is { } o ? BrushOf(o) : null;
        _container.BorderThickness = new Thickness(outline is null ? 0 : 1);
        _text.Foreground = BrushOf(content);
        _icon.Foreground = BrushOf(content);
        _icon.Fill = toggle && on;
        _stateLayer.Background = StateLayerBrush(content, StateLayerOpacity);
        float z = Variant == M3ButtonVariant.Elevated ? (IsPointerOver && !IsPressed ? M3Elevation.Level2 : M3Elevation.Level1) : 0f;
        if (!IsEnabled) z = 0;
        SetElevation(_container, z);
        RefreshFocusRingBrush();
    }
}
