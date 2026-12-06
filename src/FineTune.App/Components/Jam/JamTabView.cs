// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using FineTune.Material;
using FineTune.Material.ColorScience;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using JamRoomViewModel = FineTune.ViewModels.JamRoom.JamRoomViewModel;

namespace FineTune.Components.Jam;

/// <summary>
/// Content of the popup's "Jam" tab and of the pop-out <c>JamRoomWindow</c> (spec "Jam Room"): a header with the
/// room status chip, Start / Stop button, pop-out button and error banner; a scrolling stack of cards —
/// <see cref="InputCard"/>, <see cref="BackingCard"/>, <c>MetronomeCard</c>, <c>TunerCard</c> — laid out in two
/// columns when at least <see cref="TwoColumnMinWidth"/> wide (pop-out window), one column otherwise (popup);
/// and the <c>RecordBar</c> pinned at the bottom.
/// <para>The input / backing cards get <see cref="JamRoomViewModel.Input"/> / <see cref="JamRoomViewModel.Backing"/>;
/// the metronome / tuner / record cards get the room through their <c>Room</c> property (they build their own facade
/// view models). <see cref="ViewModel"/> is also this control's <see cref="FrameworkElement.DataContext"/>.</para>
/// <para>Status polling runs while the view is loaded, visible and <see cref="IsViewActive"/> (the popup sets it to
/// false while hidden or while another tab is selected).</para>
/// </summary>
public sealed partial class JamTabView : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(JamRoomViewModel), typeof(JamTabView), new PropertyMetadata(null, (d, _) => ((JamTabView)d).Rebind()));

    public static readonly DependencyProperty IsViewActiveProperty = DependencyProperty.Register(
        nameof(IsViewActive), typeof(bool), typeof(JamTabView), new PropertyMetadata(true, (d, _) => ((JamTabView)d).UpdateAttachment()));

    public static readonly DependencyProperty ShowPopOutButtonProperty = DependencyProperty.Register(
        nameof(ShowPopOutButton), typeof(bool), typeof(JamTabView), new PropertyMetadata(true, (d, _) => ((JamTabView)d).SyncHeader()));

    /// <summary>Width from which the cards are arranged in two columns.</summary>
    public const double TwoColumnMinWidth = 600;

    private readonly InputCard _input = new();
    private readonly BackingCard _backing = new();
    private readonly MetronomeCard _metronome = new();
    private readonly TunerCard _tuner = new();
    private readonly RecordBar _recordBar = new();

    private readonly Grid _root = new();
    private readonly Grid _cards = new() { ColumnSpacing = 12, RowSpacing = 12 };
    private readonly StackPanel _leftColumn = new() { Spacing = 12 };
    private readonly StackPanel _rightColumn = new() { Spacing = 12 };
    private readonly ScrollViewer _scroller;

    private readonly Border _statusChip;
    private readonly MaterialIcon _statusIcon;
    private readonly TextBlock _statusText;
    private readonly M3LoadingIndicator _startingIndicator;
    private readonly M3Button _runButton;
    private readonly M3IconButton _popOutButton;
    private readonly Border _errorBanner;
    private readonly TextBlock _errorText;
    private readonly MaterialIcon _errorIcon;
    private readonly TextBlock _title;

    private readonly JamBindings _bindings = new();
    private JamRoomViewModel? _bound;
    private JamRoomViewModel? _attachedTo;
    private bool _twoColumns;
    private bool _themeHooked;
    private long _visibilityToken;

    public JamTabView()
    {
        IsTabStop = false;
        AutomationProperties.SetName(this, "Jam Room");
        AutomationProperties.SetLandmarkType(this, AutomationLandmarkType.Main);

        // ---- header: title + status chip + run button + pop-out
        _title = M3Typography.Create(M3TypeRole.TitleLarge, "Jam Room", emphasized: true);
        _title.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetHeadingLevel(_title, AutomationHeadingLevel.Level1);

        _statusIcon = new MaterialIcon { Size = 18, Fill = true, VerticalAlignment = VerticalAlignment.Center };
        _statusText = M3Typography.Create(M3TypeRole.LabelLarge, "Off", emphasized: true);
        _statusText.VerticalAlignment = VerticalAlignment.Center;
        _startingIndicator = new M3LoadingIndicator { IndicatorSize = 20, IsActive = false, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAccessibilityView(_startingIndicator, AccessibilityView.Raw);
        var chipRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        chipRow.Children.Add(_statusIcon);
        chipRow.Children.Add(_startingIndicator);
        chipRow.Children.Add(_statusText);
        _statusChip = new Border
        {
            Height = 32,
            Padding = new Thickness(10, 0, 14, 0),
            CornerRadius = M3Shapes.Small,
            VerticalAlignment = VerticalAlignment.Center,
            Child = chipRow,
        };
        AutomationProperties.SetLiveSetting(_statusChip, AutomationLiveSetting.Polite);

        _runButton = new M3Button { Variant = M3ButtonVariant.Filled, Size = M3ButtonSize.Small, VerticalAlignment = VerticalAlignment.Center };
        _runButton.Click += (_, _) => _bound?.ToggleRunCommand.Execute(null);

        _popOutButton = new M3IconButton
        {
            Variant = M3IconButtonVariant.Standard,
            Glyph = MaterialSymbols.OpenInNew,
            Label = "Open Jam Room window",
            VerticalAlignment = VerticalAlignment.Center,
        };
        _popOutButton.Click += (_, _) => _bound?.PopOutCommand.Execute(null);

        // Three columns only: Grid.ColumnSpacing is also applied around empty Auto columns, which used to push the
        // pop-out button past the right edge of the Compact popup (446 DIP of content).
        var header = new Grid { ColumnSpacing = 8, Padding = new Thickness(4, 0, 0, 0), MinHeight = 40 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        // Title + status chip: the title takes a star column inside a left-aligned grid, so it sits right next to the
        // chip when there is room and ellipsizes (instead of the chip being clipped) when the popup is narrow.
        _title.TextTrimming = TextTrimming.CharacterEllipsis;
        _title.TextWrapping = TextWrapping.NoWrap;
        _title.MinWidth = 0;
        var titleRow = new Grid { ColumnSpacing = 12, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleRow.Children.Add(_title);
        Grid.SetColumn(_statusChip, 1);
        titleRow.Children.Add(_statusChip);
        header.Children.Add(titleRow);
        Grid.SetColumn(_runButton, 1);
        header.Children.Add(_runButton);
        Grid.SetColumn(_popOutButton, 2);
        header.Children.Add(_popOutButton);

        // ---- error banner (errorContainer); the microphone-privacy case is shown on the input card instead
        _errorIcon = new MaterialIcon { Glyph = MaterialSymbols.Error, Size = 20, Fill = true, VerticalAlignment = VerticalAlignment.Top };
        _errorText = M3Typography.Create(M3TypeRole.BodyMedium);
        _errorText.TextWrapping = TextWrapping.WrapWholeWords;
        var errorRow = new Grid { ColumnSpacing = 12 };
        errorRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        errorRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        errorRow.Children.Add(_errorIcon);
        Grid.SetColumn(_errorText, 1);
        errorRow.Children.Add(_errorText);
        _errorBanner = new Border
        {
            CornerRadius = M3Shapes.Large,
            Padding = new Thickness(16, 12, 16, 12),
            Child = errorRow,
            Visibility = Visibility.Collapsed,
        };
        AutomationProperties.SetLiveSetting(_errorBanner, AutomationLiveSetting.Assertive);
        AutomationProperties.SetName(_errorBanner, "Jam Room error");

        // ---- cards
        AutomationProperties.SetName(_metronome, "Metronome");
        AutomationProperties.SetName(_tuner, "Tuner");
        AutomationProperties.SetName(_recordBar, "Recording");
        _cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        _cards.Children.Add(_leftColumn);
        Grid.SetColumn(_rightColumn, 1);
        _cards.Children.Add(_rightColumn);
        ArrangeCards(twoColumns: false, force: true);

        _scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled,
            IsTabStop = false,
            Content = new Border { Padding = new Thickness(0, 0, 0, 12), Child = _cards },
        };

        _root.RowSpacing = 12;
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.Children.Add(header);
        Grid.SetRow(_errorBanner, 1);
        _root.Children.Add(_errorBanner);
        Grid.SetRow(_scroller, 2);
        _root.Children.Add(_scroller);
        Grid.SetRow(_recordBar, 3);
        _root.Children.Add(_recordBar);
        Content = _root;

        BuildBindings();

        SizeChanged += (_, e) => ArrangeCards(e.NewSize.Width >= TwoColumnMinWidth, force: false);
        Loaded += (_, _) =>
        {
            if (!_themeHooked)
            {
                ThemeService.Current.ThemeChanged += OnThemeChanged;
                _themeHooked = true;
            }
            _visibilityToken = RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => UpdateAttachment());
            Rebind();
            ApplyBrushes();
            UpdateAttachment();
        };
        Unloaded += (_, _) =>
        {
            // Reparenting can raise a late Unloaded after the new Loaded: stay attached while still in the tree.
            if (IsLoaded) return;
            if (_themeHooked)
            {
                ThemeService.Current.ThemeChanged -= OnThemeChanged;
                _themeHooked = false;
            }
            UnregisterPropertyChangedCallback(VisibilityProperty, _visibilityToken);
            UpdateAttachment();
        };
        ActualThemeChanged += (_, _) => ApplyBrushes();
    }

    /// <summary>The room (shared by the popup tab and the pop-out window).</summary>
    public JamRoomViewModel? ViewModel
    {
        get => (JamRoomViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    /// <summary>False while the host hides this view without unloading it (popup closed, another tab selected).</summary>
    public bool IsViewActive
    {
        get => (bool)GetValue(IsViewActiveProperty);
        set => SetValue(IsViewActiveProperty, value);
    }

    /// <summary>Shows the pop-out button (popup tab); the pop-out window sets it to false.</summary>
    public bool ShowPopOutButton
    {
        get => (bool)GetValue(ShowPopOutButtonProperty);
        set => SetValue(ShowPopOutButtonProperty, value);
    }

    public InputCard InputCard => _input;

    public BackingCard BackingCard => _backing;

    public MetronomeCard MetronomeCard => _metronome;

    public TunerCard TunerCard => _tuner;

    public RecordBar RecordBar => _recordBar;

    /// <summary>The cards are currently arranged in two columns.</summary>
    public bool IsTwoColumnLayout => _twoColumns;

    /// <summary>Moves keyboard focus to the Start / Stop button (e.g. when the tab is selected with the keyboard).</summary>
    public bool FocusPrimaryAction() => _runButton.Focus(FocusState.Keyboard);

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    // ------------------------------------------------------------------ binding

    private void BuildBindings()
    {
        _bindings.On(SyncHeader,
            nameof(JamRoomViewModel.StatusText), nameof(JamRoomViewModel.StatusGlyph), nameof(JamRoomViewModel.StatusAutomationText),
            nameof(JamRoomViewModel.RunButtonText), nameof(JamRoomViewModel.RunButtonGlyph), nameof(JamRoomViewModel.State),
            nameof(JamRoomViewModel.IsStarting), nameof(JamRoomViewModel.IsActive));
        _bindings.On(SyncError,
            nameof(JamRoomViewModel.ErrorMessage), nameof(JamRoomViewModel.HasError), nameof(JamRoomViewModel.IsMicrophoneAccessDenied));
    }

    private void Rebind()
    {
        var vm = IsLoaded ? ViewModel : null;
        if (!ReferenceEquals(_bound, vm))
        {
            _bindings.Attach(vm);
            _bound = vm;
        }
        DataContext = ViewModel;
        _input.ViewModel = ViewModel?.Input;
        _backing.ViewModel = ViewModel?.Backing;
        _metronome.Room = ViewModel;
        _tuner.Room = ViewModel;
        _recordBar.Room = ViewModel;
        SyncHeader();
        SyncError();
        UpdateAttachment();
    }

    private void UpdateAttachment()
    {
        var target = IsLoaded && Visibility == Visibility.Visible && IsViewActive ? ViewModel : null;
        if (ReferenceEquals(target, _attachedTo)) return;
        _attachedTo?.DetachView();
        _attachedTo = target;
        _attachedTo?.AttachView();
    }

    private void SyncHeader()
    {
        if (_runButton is null) return;
        var vm = _bound;
        string status = vm?.StatusText ?? "Off";
        _statusText.Text = status;
        _statusIcon.Glyph = vm?.StatusGlyph ?? MaterialSymbols.PowerSettingsNew;
        bool starting = vm?.IsStarting == true;
        _startingIndicator.IsActive = starting;
        _statusIcon.Visibility = starting ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(_statusChip, vm?.StatusAutomationText ?? "Jam Room off");
        M3Tooltip.Set(_statusChip, vm?.StatusAutomationText ?? "Jam Room off");

        _runButton.Text = vm?.RunButtonText ?? "Start jamming";
        _runButton.Glyph = vm?.RunButtonGlyph ?? MaterialSymbols.PlayArrow;
        _runButton.Variant = vm?.IsActive == true ? M3ButtonVariant.Tonal : M3ButtonVariant.Filled;
        _runButton.IsEnabled = vm is not null;
        AutomationProperties.SetName(_runButton, vm?.IsActive == true ? "Stop the Jam Room" : "Start jamming");

        _popOutButton.Visibility = ShowPopOutButton ? Visibility.Visible : Visibility.Collapsed;
        _popOutButton.IsEnabled = vm is not null;
        ApplyStatusBrushes();
        JamUi.RaiseLiveRegion(_statusChip);
    }

    private void SyncError()
    {
        if (_errorBanner is null) return;
        var vm = _bound;
        bool show = vm is not null && vm.HasError && !vm.IsMicrophoneAccessDenied;
        string text = show ? vm!.ErrorMessage ?? string.Empty : string.Empty;
        bool changed = !string.Equals(_errorText.Text, text, StringComparison.Ordinal);
        _errorText.Text = text;
        AutomationProperties.SetFullDescription(_errorBanner, text);
        AutomationProperties.SetName(_errorBanner, show ? "Jam Room error: " + text : "Jam Room error");
        _errorBanner.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show && changed) JamUi.RaiseLiveRegion(_errorBanner);
    }

    // ------------------------------------------------------------------ layout

    private void ArrangeCards(bool twoColumns, bool force)
    {
        if (!force && twoColumns == _twoColumns) return;
        _twoColumns = twoColumns;
        _leftColumn.Children.Clear();
        _rightColumn.Children.Clear();
        if (twoColumns)
        {
            _leftColumn.Children.Add(_input);
            _rightColumn.Children.Add(_backing);
            _rightColumn.Children.Add(_metronome);
            _rightColumn.Children.Add(_tuner);
            _cards.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);
            _cards.ColumnSpacing = 12;
            _rightColumn.Visibility = Visibility.Visible;
        }
        else
        {
            _leftColumn.Children.Add(_input);
            _leftColumn.Children.Add(_backing);
            _leftColumn.Children.Add(_metronome);
            _leftColumn.Children.Add(_tuner);
            _cards.ColumnDefinitions[1].Width = new GridLength(0);
            _cards.ColumnSpacing = 0;
            _rightColumn.Visibility = Visibility.Collapsed;
        }
    }

    // ------------------------------------------------------------------ theme

    private void OnThemeChanged(object? sender, ThemeChangedEventArgs e) => ApplyBrushes();

    private void ApplyBrushes()
    {
        _title.Foreground = JamUi.Brush(MaterialColorRole.OnSurface, this);
        _errorBanner.Background = JamUi.Brush(MaterialColorRole.ErrorContainer, this);
        _errorText.Foreground = JamUi.Brush(MaterialColorRole.OnErrorContainer, this);
        _errorIcon.Foreground = JamUi.Brush(MaterialColorRole.OnErrorContainer, this);
        ApplyStatusBrushes();
    }

    private void ApplyStatusBrushes()
    {
        if (_statusChip is null) return;
        var state = _bound?.State ?? FineTune.Models.JamRoomState.Idle;
        (MaterialColorRole bg, MaterialColorRole fg) = state switch
        {
            FineTune.Models.JamRoomState.Live => (MaterialColorRole.PrimaryContainer, MaterialColorRole.OnPrimaryContainer),
            FineTune.Models.JamRoomState.Recording => (MaterialColorRole.Error, MaterialColorRole.OnError),
            FineTune.Models.JamRoomState.Error => (MaterialColorRole.ErrorContainer, MaterialColorRole.OnErrorContainer),
            FineTune.Models.JamRoomState.Starting => (MaterialColorRole.SecondaryContainer, MaterialColorRole.OnSecondaryContainer),
            _ => (MaterialColorRole.SurfaceContainerHighest, MaterialColorRole.OnSurfaceVariant),
        };
        _statusChip.Background = JamUi.Brush(bg, this);
        _statusText.Foreground = JamUi.Brush(fg, this);
        _statusIcon.Foreground = JamUi.Brush(fg, this);
    }
}

/// <summary>
/// Property-name → update-action table over an <see cref="INotifyPropertyChanged"/> source (code-built Jam views).
/// Unknown names are ignored; a null / empty name (all properties) runs every action once.
/// </summary>
internal sealed class JamBindings
{
    private readonly Dictionary<string, List<Action>> _map = new(StringComparer.Ordinal);
    private readonly List<Action> _all = new();
    private INotifyPropertyChanged? _source;

    public void On(Action update, params string[] propertyNames)
    {
        _all.Add(update);
        foreach (var name in propertyNames)
        {
            if (!_map.TryGetValue(name, out var list)) _map[name] = list = new List<Action>();
            if (!list.Contains(update)) list.Add(update);
        }
    }

    public void Attach(INotifyPropertyChanged? source)
    {
        if (ReferenceEquals(_source, source)) return;
        if (_source is not null) _source.PropertyChanged -= OnPropertyChanged;
        _source = source;
        if (_source is not null) _source.PropertyChanged += OnPropertyChanged;
    }

    public void RunAll()
    {
        foreach (var a in _all) a();
    }

    private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName))
        {
            RunAll();
            return;
        }
        if (_map.TryGetValue(e.PropertyName, out var list))
        {
            foreach (var a in list) a();
        }
    }
}

/// <summary>Small builders shared by the Jam cards (Material controls + M3 colour roles only).</summary>
internal static class JamUi
{
    public static SolidColorBrush Brush(MaterialColorRole role, FrameworkElement forElement) => ThemeService.Current.GetBrush(role, forElement);

    /// <summary>Card header: leading icon, title (heading level 2) and an optional trailing element.</summary>
    public static Grid CardHeader(string glyph, string title, out MaterialIcon icon, out TextBlock titleText, UIElement? trailing = null)
    {
        icon = new MaterialIcon { Glyph = glyph, Size = 24, Fill = true, VerticalAlignment = VerticalAlignment.Center };
        titleText = M3Typography.Create(M3TypeRole.TitleMedium, title, emphasized: true);
        titleText.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetHeadingLevel(titleText, AutomationHeadingLevel.Level2);
        var grid = new Grid { ColumnSpacing = 12, MinHeight = 40 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(icon);
        Grid.SetColumn(titleText, 1);
        grid.Children.Add(titleText);
        if (trailing is not null)
        {
            Grid.SetColumn((FrameworkElement)trailing, 2);
            grid.Children.Add(trailing);
        }
        return grid;
    }

    /// <summary>"Label ........ value" row above a slider (label = title-small, value = label-large tabular).</summary>
    public static Grid LabelRow(string label, out TextBlock labelText, out TextBlock valueText, UIElement? leading = null)
    {
        labelText = M3Typography.Create(M3TypeRole.TitleSmall, label);
        labelText.VerticalAlignment = VerticalAlignment.Center;
        labelText.TextTrimming = TextTrimming.CharacterEllipsis;
        valueText = M3Typography.Create(M3TypeRole.LabelLarge, string.Empty, emphasized: true, tabular: true);
        valueText.VerticalAlignment = VerticalAlignment.Center;
        valueText.HorizontalAlignment = HorizontalAlignment.Right;
        AutomationProperties.SetAccessibilityView(valueText, AccessibilityView.Raw);
        // No ColumnSpacing: WinUI applies it around the empty leading column too, which indented every label by 8 DIP
        // relative to the card's other rows. The gaps are margins instead (leading -> label 8, label -> value 8).
        var grid = new Grid { MinHeight = 24 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        valueText.Margin = new Thickness(8, 0, 0, 0);
        if (leading is FrameworkElement leadingElement)
        {
            leadingElement.Margin = new Thickness(0, 0, 8, 0);
            grid.Children.Add(leadingElement);
        }
        Grid.SetColumn(labelText, 1);
        grid.Children.Add(labelText);
        Grid.SetColumn(valueText, 2);
        grid.Children.Add(valueText);
        return grid;
    }

    /// <summary>Switch row: label (+ optional supporting text) on the left, <see cref="M3Switch"/> on the right.</summary>
    public static Grid SwitchRow(M3Switch toggle, string label, out TextBlock labelText, out TextBlock supportText)
    {
        labelText = M3Typography.Create(M3TypeRole.TitleSmall, label);
        labelText.TextWrapping = TextWrapping.WrapWholeWords;
        supportText = M3Typography.Create(M3TypeRole.BodySmall);
        supportText.TextWrapping = TextWrapping.WrapWholeWords;
        supportText.Visibility = Visibility.Collapsed;
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(labelText);
        texts.Children.Add(supportText);
        toggle.Header = label;
        toggle.VerticalAlignment = VerticalAlignment.Center;
        var grid = new Grid { ColumnSpacing = 12, MinHeight = 40 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(texts);
        Grid.SetColumn(toggle, 1);
        grid.Children.Add(toggle);
        return grid;
    }

    /// <summary>Tonal "tip" pill: icon + wrapped body-small text (warning or info colours applied by the caller).</summary>
    public static Border TipPill(string glyph, out MaterialIcon icon, out TextBlock text)
    {
        icon = new MaterialIcon { Glyph = glyph, Size = 18, Fill = true, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0) };
        text = M3Typography.Create(M3TypeRole.BodySmall);
        text.TextWrapping = TextWrapping.WrapWholeWords;
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(icon);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        var border = new Border { CornerRadius = M3Shapes.Medium, Padding = new Thickness(12, 8, 12, 8), Child = grid, Visibility = Visibility.Collapsed };
        AutomationProperties.SetLiveSetting(border, AutomationLiveSetting.Polite);
        return border;
    }

    /// <summary>
    /// Two-way glue between an <see cref="M3SliderBase"/> and a view-model value: user changes call
    /// <paramref name="set"/>; the returned action pushes the model value into the slider without echoing it back.
    /// </summary>
    public static Action BindSlider(M3SliderBase slider, Func<double> get, Action<double> set)
    {
        bool syncing = false;
        slider.ValueChanged += (_, e) =>
        {
            if (syncing) return;
            set(e.NewValue);
        };
        return () =>
        {
            double v = get();
            if (Math.Abs(slider.Value - v) < 1e-9) return;
            syncing = true;
            try { slider.Value = v; }
            finally { syncing = false; }
        };
    }

    /// <summary>Two-way glue for an <see cref="M3Switch"/>.</summary>
    public static Action BindSwitch(M3Switch toggle, Func<bool> get, Action<bool> set)
    {
        bool syncing = false;
        toggle.Toggled += (_, _) =>
        {
            if (syncing) return;
            set(toggle.IsOn);
        };
        return () =>
        {
            bool v = get();
            if (toggle.IsOn == v) return;
            syncing = true;
            try { toggle.IsOn = v; }
            finally { syncing = false; }
        };
    }

    public static void SetVisible(UIElement element, bool visible) => element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Asks Narrator to re-read a live region.</summary>
    public static void RaiseLiveRegion(UIElement element)
    {
        if (!AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged)) return;
        if (FrameworkElementAutomationPeer.CreatePeerForElement(element) is { } peer)
        {
            peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }
}
