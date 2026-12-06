// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using FineTune.Material;
using FineTune.Material.ColorScience;
using FineTune.ViewModels.JamRoom;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace FineTune.Components.Jam;

/// <summary>
/// Jam Room tuner card (Material 3 Expressive): ±50 cent arc gauge whose needle rides a default-spatial spring,
/// the detected note in display-large type inside a container that shape-morphs (rounded square → circle) and turns
/// success-green when in tune, octave, cents, frequency and hint, and the A4 reference stepper (415…466 Hz, reset to
/// 440). While keyboard focus is inside the card, changes of the reading are announced to Narrator (rate-limited).
/// <para>Parameterless for <c>JamTabView</c>: the card follows its inherited DataContext (the
/// <see cref="JamRoomViewModel"/>) and binds to the room's shared <see cref="TunerViewModel"/>; or set
/// <see cref="ViewModel"/> / <see cref="Room"/> explicitly.</para>
/// </summary>
public sealed partial class TunerCard : UserControl
{
    private const double GaugeWidth = 248;
    private const double GaugeHeight = 136;
    private const double GaugeCx = GaugeWidth / 2;
    private const double GaugeCy = 124;
    private const double ArcRadius = 104;
    private const double ArcThickness = 12;
    private const double SweepDegrees = 60;
    private const double InTuneCents = 5;
    private const double NoteBoxSize = 96;
    private static readonly TimeSpan AnnounceInterval = TimeSpan.FromMilliseconds(1200);

    private readonly M3Card _card;
    private readonly MaterialIcon _headerIcon;
    private readonly TextBlock _title;
    private readonly TextBlock _status;
    private readonly M3Switch _enabled;

    private readonly Path _track;
    private readonly Path _zone;
    private readonly List<Line> _ticks = new();
    private readonly List<bool> _majorTicks = new();
    private readonly TextBlock _flatMark;
    private readonly TextBlock _sharpMark;
    private readonly TextBlock _zeroMark;
    private readonly Rectangle _needle;
    private readonly RotateTransform _needleRotation = new();
    private readonly Ellipse _hub;
    private readonly M3SpringValue _needleSpring;

    private readonly TunerReading _reading;
    private readonly Border _noteBox;
    private readonly ScaleTransform _noteScale = new() { ScaleX = 1, ScaleY = 1 };
    private readonly M3SpringValue _noteRadius;
    private readonly M3SpringValue _noteKick;
    private readonly TextBlock _note;
    private readonly TextBlock _octave;
    private readonly TextBlock _cents;
    private readonly TextBlock _frequency;
    private readonly TextBlock _hint;

    private readonly TextBlock _a4Label;
    private readonly M3IconButton _a4Down;
    private readonly M3IconButton _a4Up;
    private readonly JamValueReadout _a4Readout;
    private readonly TextBlock _a4Value;
    private readonly M3IconButton _a4Reset;

    private TunerViewModel? _vm;
    private TunerViewModel? _explicitVm;
    private bool _attached;
    private bool _syncing;
    private string _shownNote = string.Empty;
    private DispatcherQueueTimer? _announceTimer;
    private string? _pendingAnnouncement;
    private string? _lastAnnouncement;

    public TunerCard()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch;
        IsTabStop = false;
        AutomationProperties.SetName(this, "Tuner");

        // ---- header
        _headerIcon = new MaterialIcon { Glyph = MaterialSymbols.Tune, Size = 24, VerticalAlignment = VerticalAlignment.Center };
        _title = M3Typography.Create(M3TypeRole.TitleMedium, "Tuner");
        _status = M3Typography.Create(M3TypeRole.LabelMedium, string.Empty);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) };
        titles.Children.Add(_title);
        titles.Children.Add(_status);
        _enabled = new M3Switch { VerticalAlignment = VerticalAlignment.Center, Header = "Tuner" };
        AutomationProperties.SetName(_enabled, "Tuner");
        _enabled.Toggled += (_, _) =>
        {
            if (!_syncing && _vm is not null) _vm.IsEnabled = _enabled.IsOn;
        };
        var header = MetronomeCard.Columns(_headerIcon, titles, _enabled, starColumn: 1);

        // ---- gauge
        _track = new Path
        {
            StrokeThickness = ArcThickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Data = Arc(-SweepDegrees, SweepDegrees, ArcRadius),
        };
        double zoneDeg = InTuneCents / TunerViewModel.GaugeRangeCents * SweepDegrees;
        _zone = new Path
        {
            StrokeThickness = ArcThickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Data = Arc(-zoneDeg, zoneDeg, ArcRadius),
        };
        var gauge = new Canvas { Width = GaugeWidth, Height = GaugeHeight, IsHitTestVisible = false };
        gauge.Children.Add(_track);
        gauge.Children.Add(_zone);
        for (int cents = -50; cents <= 50; cents += 10)
        {
            bool major = cents is 0 or -50 or 50;
            double deg = cents / TunerViewModel.GaugeRangeCents * SweepDegrees;
            double inner = ArcRadius - ArcThickness / 2 - (major ? 16 : 10);
            double outer = ArcRadius - ArcThickness / 2 - 4;
            Point a = Polar(deg, inner);
            Point b = Polar(deg, outer);
            var tick = new Line
            {
                X1 = a.X,
                Y1 = a.Y,
                X2 = b.X,
                Y2 = b.Y,
                StrokeThickness = major ? 3 : 2,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
            };
            _ticks.Add(tick);
            _majorTicks.Add(major);
            gauge.Children.Add(tick);
        }
        _flatMark = Mark("♭", -SweepDegrees);
        _sharpMark = Mark("♯", SweepDegrees);
        _zeroMark = M3Typography.Create(M3TypeRole.LabelMedium, "0");
        Point zeroAt = Polar(0, ArcRadius - ArcThickness / 2 - 30);
        Canvas.SetLeft(_zeroMark, zeroAt.X - 4);
        Canvas.SetTop(_zeroMark, zeroAt.Y - 8);
        gauge.Children.Add(_flatMark);
        gauge.Children.Add(_sharpMark);
        gauge.Children.Add(_zeroMark);
        double needleLength = ArcRadius + ArcThickness / 2 - 2;
        _needle = new Rectangle { Width = 4, Height = needleLength, RadiusX = 2, RadiusY = 2 };
        _needleRotation.CenterX = 2;
        _needleRotation.CenterY = needleLength;
        _needle.RenderTransform = _needleRotation;
        Canvas.SetLeft(_needle, GaugeCx - 2);
        Canvas.SetTop(_needle, GaugeCy - needleLength);
        gauge.Children.Add(_needle);
        _hub = new Ellipse { Width = 16, Height = 16 };
        Canvas.SetLeft(_hub, GaugeCx - 8);
        Canvas.SetTop(_hub, GaugeCy - 8);
        gauge.Children.Add(_hub);
        _needleSpring = new M3SpringValue(0, M3Motion.DefaultSpatial,
            cents => _needleRotation.Angle = Math.Clamp(cents, -60, 60) / TunerViewModel.GaugeRangeCents * SweepDegrees);
        var gaugeBox = new Viewbox
        {
            Child = gauge,
            Stretch = Stretch.Uniform,
            StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Center,
            MaxWidth = GaugeWidth,
        };
        AutomationProperties.SetAccessibilityView(gaugeBox, AccessibilityView.Raw);

        // ---- note + reading
        _note = M3Typography.Create(M3TypeRole.DisplayLarge, "–", emphasized: true);
        _note.TextTrimming = TextTrimming.None;
        _note.VerticalAlignment = VerticalAlignment.Center;
        _octave = M3Typography.Create(M3TypeRole.TitleLarge, string.Empty, tabular: true);
        _octave.VerticalAlignment = VerticalAlignment.Bottom;
        _octave.Margin = new Thickness(2, 0, 0, 14);
        var noteRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        noteRow.Children.Add(_note);
        noteRow.Children.Add(_octave);
        _noteBox = new Border
        {
            Width = NoteBoxSize,
            Height = NoteBoxSize,
            Child = noteRow,
            RenderTransform = _noteScale,
            RenderTransformOrigin = new Point(0.5, 0.5),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _noteRadius = new M3SpringValue(M3Shapes.ExtraLargeValue, M3Motion.DefaultSpatial,
            r => _noteBox.CornerRadius = new CornerRadius(Math.Clamp(r, 0, NoteBoxSize / 2)));
        _noteKick = new M3SpringValue(1, M3Motion.FastSpatial, s =>
        {
            _noteScale.ScaleX = s;
            _noteScale.ScaleY = s;
        });
        _cents = M3Typography.Create(M3TypeRole.TitleLarge, string.Empty, emphasized: true, tabular: true);
        _frequency = M3Typography.Create(M3TypeRole.BodyMedium, string.Empty, tabular: true);
        _hint = M3Typography.Create(M3TypeRole.LabelLarge, string.Empty);
        var readingText = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0), Spacing = 2 };
        readingText.Children.Add(_cents);
        readingText.Children.Add(_frequency);
        readingText.Children.Add(_hint);
        var readingRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        readingRow.Children.Add(_noteBox);
        readingRow.Children.Add(readingText);
        _reading = new TunerReading { Child = readingRow, HorizontalAlignment = HorizontalAlignment.Center };

        // ---- A4 reference stepper
        _a4Label = M3Typography.Create(M3TypeRole.BodyLarge, "Reference A4");
        _a4Label.VerticalAlignment = VerticalAlignment.Center;
        _a4Down = new M3IconButton { Variant = M3IconButtonVariant.Tonal, Glyph = MaterialSymbols.Remove, Label = "Lower A4 reference", ButtonSize = 40, VerticalAlignment = VerticalAlignment.Center };
        _a4Up = new M3IconButton { Variant = M3IconButtonVariant.Tonal, Glyph = MaterialSymbols.Add, Label = "Raise A4 reference", ButtonSize = 40, VerticalAlignment = VerticalAlignment.Center };
        _a4Value = M3Typography.Create(M3TypeRole.TitleMedium, "440 Hz", tabular: true);
        _a4Value.TextTrimming = TextTrimming.None;
        _a4Value.MinWidth = 56;
        _a4Value.TextAlignment = TextAlignment.Center;
        _a4Readout = new JamValueReadout
        {
            Child = _a4Value,
            SmallChange = 1,
            LargeChange = 5,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 4, 0),
        };
        AutomationProperties.SetName(_a4Readout, "Reference A4");
        AutomationProperties.SetHelpText(_a4Readout, "Up and Down change the reference by 1 hertz, Page Up and Page Down by 5.");
        _a4Readout.ValueRequested += (_, e) =>
        {
            if (_vm is not null) _vm.A4Hz = Math.Round(e.Value);
        };
        _a4Reset = new M3IconButton { Variant = M3IconButtonVariant.Standard, Glyph = MaterialSymbols.RestartAlt, Label = "Reset A4 to 440 Hz", ButtonSize = 40, VerticalAlignment = VerticalAlignment.Center };
        var stepper = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        stepper.Children.Add(_a4Down);
        stepper.Children.Add(_a4Readout);
        stepper.Children.Add(_a4Up);
        stepper.Children.Add(_a4Reset);
        var a4Row = MetronomeCard.Columns(_a4Label, null, stepper, starColumn: 0);

        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(header);
        body.Children.Add(gaugeBox);
        body.Children.Add(_reading);
        body.Children.Add(a4Row);

        _card = new M3Card { Variant = M3CardVariant.Filled, Child = body, HorizontalAlignment = HorizontalAlignment.Stretch, IsTabStop = false };
        AutomationProperties.SetName(_card, "Tuner");
        Content = _card;

        Loaded += (_, _) => Attach();
        // Reparenting (JamTabView switching one/two columns) can raise a late Unloaded after the new Loaded.
        Unloaded += (_, _) => { if (!IsLoaded) Detach(); };
        DataContextChanged += (_, _) => Resolve();
        ActualThemeChanged += (_, _) => ApplyBrushes();
        ApplyBrushes();
        SetControlsEnabled(false);
    }

    /// <summary>Card bound to <paramref name="viewModel"/>.</summary>
    public TunerCard(TunerViewModel viewModel) : this() => ViewModel = viewModel;

    /// <summary>Card bound to the shared tuner part of <paramref name="room"/>.</summary>
    public TunerCard(JamRoomViewModel room) : this() => Room = room;

    /// <summary>
    /// The tuner view model shown. While not set explicitly the card follows its (inherited)
    /// <see cref="FrameworkElement.DataContext"/>: a <see cref="JamRoomViewModel"/> resolves to its shared
    /// <see cref="TunerViewModel.For"/> part.
    /// </summary>
    public TunerViewModel? ViewModel
    {
        get => _vm;
        set
        {
            _explicitVm = value;
            Resolve();
        }
    }

    /// <summary>The room shown (setting it binds the card to the room's shared tuner part).</summary>
    public JamRoomViewModel? Room
    {
        get => _vm?.Room;
        set => ViewModel = value is null ? null : TunerViewModel.For(value);
    }

    private void Resolve()
    {
        TunerViewModel? target = _explicitVm;
        if (target is null && DataContext is JamRoomViewModel room)
        {
            try
            {
                target = TunerViewModel.For(room);
            }
            catch (ObjectDisposedException)
            {
                target = null;
            }
        }
        if (ReferenceEquals(target, _vm)) return;
        bool wasAttached = _attached;
        Detach();
        _vm = target;
        if (wasAttached || IsLoaded) Attach();
        else Sync(animate: false);
    }

    private void Attach()
    {
        if (_attached) return;
        if (_vm is null)
        {
            SetControlsEnabled(false);
            return;
        }
        _attached = true;
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        ThemeService.Current.ThemeChanged += OnThemeChanged;
        SetControlsEnabled(true);
        _a4Down.Command = _vm.DecreaseA4Command;
        _a4Up.Command = _vm.IncreaseA4Command;
        _a4Reset.Command = _vm.ResetA4Command;
        _lastAnnouncement = _vm.Announcement;
        Sync(animate: false);
        ApplyBrushes();
    }

    private void Detach()
    {
        if (!_attached) return;
        _attached = false;
        if (_vm is not null) _vm.PropertyChanged -= OnViewModelPropertyChanged;
        ThemeService.Current.ThemeChanged -= OnThemeChanged;
        _a4Down.Command = null;
        _a4Up.Command = null;
        _a4Reset.Command = null;
        _announceTimer?.Stop();
        _pendingAnnouncement = null;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null) return;
        switch (e.PropertyName)
        {
            case nameof(TunerViewModel.IsEnabled):
                SyncEnabled();
                SyncReading(animate: true);
                break;
            case nameof(TunerViewModel.HasPitch):
            case nameof(TunerViewModel.NoteName):
            case nameof(TunerViewModel.OctaveText):
            case nameof(TunerViewModel.Cents):
            case nameof(TunerViewModel.CentsText):
            case nameof(TunerViewModel.IsInTune):
            case nameof(TunerViewModel.FrequencyText):
            case nameof(TunerViewModel.Hint):
            case nameof(TunerViewModel.Direction):
            case nameof(TunerViewModel.IsLive):
                SyncReading(animate: true);
                break;
            case nameof(TunerViewModel.AutomationText):
                _reading.SetReading(_vm.AutomationText);
                break;
            case nameof(TunerViewModel.Announcement):
                QueueAnnouncement(_vm.Announcement);
                break;
            case nameof(TunerViewModel.A4Hz):
            case nameof(TunerViewModel.A4ValueText):
            case nameof(TunerViewModel.A4AutomationText):
            case nameof(TunerViewModel.IsStandardA4):
                SyncA4();
                break;
            case "":
            case null:
                Sync(animate: true);
                break;
        }
    }

    private void Sync(bool animate)
    {
        if (_vm is null)
        {
            SetControlsEnabled(false);
            return;
        }
        SetControlsEnabled(true);
        SyncEnabled();
        SyncReading(animate);
        SyncA4();
    }

    private void SyncEnabled()
    {
        if (_vm is null) return;
        _syncing = true;
        try
        {
            _enabled.IsOn = _vm.IsEnabled;
        }
        finally
        {
            _syncing = false;
        }
    }

    private void SyncReading(bool animate)
    {
        if (_vm is null) return;
        bool pitch = _vm.HasPitch;
        bool inTune = _vm.IsInTune;
        animate &= M3Motion.AnimationsEnabled && _attached;

        // Needle: follows the cents with a default-spatial spring; drifts home slowly when the pitch is lost.
        _needleSpring.Spec = pitch ? M3Motion.DefaultSpatial : M3Motion.SlowSpatial;
        if (animate) _needleSpring.Target = _vm.Cents;
        else _needleSpring.Snap(_vm.Cents);

        // Note container: rounded square → circle when in tune.
        double radius = inTune ? NoteBoxSize / 2 : M3Shapes.ExtraLargeValue;
        if (animate) _noteRadius.Target = radius;
        else _noteRadius.Snap(radius);

        string noteKey = pitch ? _vm.NoteName + _vm.OctaveText : string.Empty;
        if (!string.Equals(noteKey, _shownNote, StringComparison.Ordinal))
        {
            _shownNote = noteKey;
            if (animate && pitch)
            {
                _noteKick.Snap(0.86);
                _noteKick.Target = 1;
            }
            else
            {
                _noteKick.Snap(1);
            }
        }

        _note.Text = _vm.NoteName;
        _octave.Text = _vm.OctaveText;
        _cents.Text = pitch ? _vm.CentsText : string.Empty;
        _cents.Visibility = pitch ? Visibility.Visible : Visibility.Collapsed;
        _frequency.Text = _vm.FrequencyText;
        _frequency.Visibility = pitch ? Visibility.Visible : Visibility.Collapsed;
        _hint.Text = _vm.Hint;
        _status.Text = _vm.IsEnabled ? (pitch ? _vm.Hint : _vm.IsLive ? "Listening" : "Idle") : "Off";
        _reading.SetReading(_vm.AutomationText);
        ApplyReadingBrushes();
    }

    private void SyncA4()
    {
        if (_vm is null) return;
        _a4Value.Text = _vm.A4ValueText;
        _a4Readout.Minimum = _vm.MinA4Hz;
        _a4Readout.Maximum = _vm.MaxA4Hz;
        _a4Readout.ValueText = _vm.A4AutomationText;
        _a4Readout.Value = _vm.A4Hz;
        _a4Reset.Visibility = _vm.IsStandardA4 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SetControlsEnabled(bool enabled)
    {
        _enabled.IsEnabled = enabled;
        _a4Readout.IsEnabled = enabled;
        foreach (var button in new[] { _a4Down, _a4Up, _a4Reset })
        {
            if (!enabled)
            {
                button.Command = null;
                button.IsEnabled = false;
            }
            else if (button.Command is null)
            {
                button.IsEnabled = true;
            }
        }
    }

    // ------------------------------------------------------------------ Narrator

    private void QueueAnnouncement(string text)
    {
        if (!_attached || _vm is null || !_vm.IsEnabled || !IsFocusWithin()) return;
        _pendingAnnouncement = text;
        if (_announceTimer is { IsRunning: true }) return;
        FlushAnnouncement();
        if (_announceTimer is null)
        {
            var queue = DispatcherQueue;
            if (queue is null) return;
            _announceTimer = queue.CreateTimer();
            _announceTimer.Interval = AnnounceInterval;
            _announceTimer.IsRepeating = true;
            _announceTimer.Tick += (_, _) =>
            {
                if (_pendingAnnouncement is null) _announceTimer?.Stop();
                else FlushAnnouncement();
            };
        }
        _announceTimer.Start();
    }

    private void FlushAnnouncement()
    {
        string? text = _pendingAnnouncement;
        _pendingAnnouncement = null;
        if (text is null || string.Equals(text, _lastAnnouncement, StringComparison.Ordinal)) return;
        _lastAnnouncement = text;
        var peer = FrameworkElementAutomationPeer.FromElement(_reading) ?? FrameworkElementAutomationPeer.CreatePeerForElement(_reading);
        peer?.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, text, "FineTune.Tuner");
    }

    private bool IsFocusWithin()
    {
        if (XamlRoot is null) return false;
        DependencyObject? node = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
        while (node is not null)
        {
            if (ReferenceEquals(node, this)) return true;
            node = VisualTreeHelper.GetParent(node);
        }
        return false;
    }

    // ------------------------------------------------------------------ colours

    private void OnThemeChanged(object? sender, ThemeChangedEventArgs e) => ApplyBrushes();

    private void ApplyBrushes()
    {
        var theme = ThemeService.Current;
        Brush onSurface = theme.GetBrush(MaterialColorRole.OnSurface, this);
        Brush variant = theme.GetBrush(MaterialColorRole.OnSurfaceVariant, this);
        _headerIcon.Foreground = theme.GetBrush(MaterialColorRole.Primary, this);
        _title.Foreground = onSurface;
        _status.Foreground = variant;
        _track.Stroke = theme.GetBrush(MaterialColorRole.SecondaryContainer, this);
        _zone.Stroke = theme.GetBrush("M3Success", this);
        for (int i = 0; i < _ticks.Count; i++)
        {
            _ticks[i].Stroke = theme.GetBrush(_majorTicks[i] ? MaterialColorRole.Outline : MaterialColorRole.OutlineVariant, this);
        }
        _zeroMark.Foreground = variant;
        _frequency.Foreground = variant;
        _a4Label.Foreground = onSurface;
        _a4Value.Foreground = onSurface;
        ApplyReadingBrushes();
    }

    private void ApplyReadingBrushes()
    {
        var theme = ThemeService.Current;
        bool pitch = _vm?.HasPitch == true;
        bool inTune = _vm?.IsInTune == true;
        int direction = _vm?.Direction ?? 0;

        MaterialColorRole needle = !pitch ? MaterialColorRole.OutlineVariant : MaterialColorRole.Primary;
        Brush needleBrush = pitch && inTune ? theme.GetBrush("M3Success", this) : theme.GetBrush(needle, this);
        _needle.Fill = needleBrush;
        _hub.Fill = needleBrush;

        if (pitch && inTune)
        {
            _noteBox.Background = theme.GetBrush("M3SuccessContainer", this);
            Brush on = theme.GetBrush("M3OnSuccessContainer", this);
            _note.Foreground = on;
            _octave.Foreground = on;
        }
        else if (pitch)
        {
            _noteBox.Background = theme.GetBrush(MaterialColorRole.PrimaryContainer, this);
            Brush on = theme.GetBrush(MaterialColorRole.OnPrimaryContainer, this);
            _note.Foreground = on;
            _octave.Foreground = on;
        }
        else
        {
            _noteBox.Background = theme.GetBrush(MaterialColorRole.SurfaceContainer, this);
            Brush on = theme.GetBrush(MaterialColorRole.OnSurfaceVariant, this);
            _note.Foreground = on;
            _octave.Foreground = on;
        }

        _cents.Foreground = pitch && inTune ? theme.GetBrush("M3Success", this) : theme.GetBrush(MaterialColorRole.OnSurface, this);
        _hint.Foreground = pitch && inTune ? theme.GetBrush("M3Success", this) : theme.GetBrush(MaterialColorRole.OnSurfaceVariant, this);
        _flatMark.Foreground = theme.GetBrush(direction < 0 ? MaterialColorRole.Primary : MaterialColorRole.OnSurfaceVariant, this);
        _sharpMark.Foreground = theme.GetBrush(direction > 0 ? MaterialColorRole.Primary : MaterialColorRole.OnSurfaceVariant, this);
        _flatMark.Opacity = direction < 0 ? 1 : 0.6;
        _sharpMark.Opacity = direction > 0 ? 1 : 0.6;
    }

    // ------------------------------------------------------------------ geometry

    /// <summary>Point on the gauge circle at <paramref name="degrees"/> from 12 o'clock (clockwise).</summary>
    private static Point Polar(double degrees, double radius)
    {
        double rad = degrees * Math.PI / 180.0;
        return new Point(GaugeCx + radius * Math.Sin(rad), GaugeCy - radius * Math.Cos(rad));
    }

    private static PathGeometry Arc(double fromDegrees, double toDegrees, double radius)
    {
        var figure = new PathFigure { StartPoint = Polar(fromDegrees, radius), IsClosed = false, IsFilled = false };
        figure.Segments.Add(new ArcSegment
        {
            Point = Polar(toDegrees, radius),
            Size = new Size(radius, radius),
            SweepDirection = SweepDirection.Clockwise,
            IsLargeArc = Math.Abs(toDegrees - fromDegrees) > 180,
        });
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return geometry;
    }

    private static TextBlock Mark(string text, double degrees)
    {
        var tb = M3Typography.Create(M3TypeRole.TitleMedium, text);
        tb.TextTrimming = TextTrimming.None;
        Point at = Polar(degrees, ArcRadius + 2);
        Canvas.SetLeft(tb, at.X + (degrees < 0 ? -18 : 6));
        Canvas.SetTop(tb, at.Y - 2);
        return tb;
    }

    /// <summary>
    /// Focusable wrapper of the note / cents reading: Narrator reads it as text named with the full reading
    /// ("A2, +12 cents, Sharp"); name changes are raised as property-changed events.
    /// </summary>
    private sealed partial class TunerReading : M3ControlBase
    {
        private readonly Border _presenter = new();
        private string _reading = string.Empty;

        public TunerReading()
        {
            IsTabStop = true;
            Root.Children.Add(_presenter);
            AddFocusRing();
            SetFocusRingShape(M3Shapes.ExtraLarge);
        }

        public UIElement? Child
        {
            get => _presenter.Child;
            set => _presenter.Child = value;
        }

        public string Reading => _reading;

        public void SetReading(string text)
        {
            if (string.Equals(text, _reading, StringComparison.Ordinal)) return;
            string old = _reading;
            _reading = text;
            if (AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged) &&
                FrameworkElementAutomationPeer.FromElement(this) is ReadingAutomationPeer peer)
            {
                peer.RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, NameFor(old), NameFor(text));
            }
        }

        /// <summary>"Tuner, A2, +12 cents, Sharp" (or "Tuner, Play a note").</summary>
        public static string NameFor(string reading) => string.IsNullOrEmpty(reading) ? "Tuner" : "Tuner, " + reading;

        protected override void RefreshVisuals() => RefreshFocusRingBrush();

        protected override AutomationPeer OnCreateAutomationPeer() => new ReadingAutomationPeer(this);

        private sealed partial class ReadingAutomationPeer : FrameworkElementAutomationPeer
        {
            private readonly TunerReading _owner;

            public ReadingAutomationPeer(TunerReading owner) : base(owner) => _owner = owner;

            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;

            protected override string GetClassNameCore() => nameof(TunerReading);

            protected override bool IsKeyboardFocusableCore() => _owner.IsTabStop;

            protected override bool IsControlElementCore() => true;

            protected override bool IsContentElementCore() => true;

            protected override string GetNameCore() => NameFor(_owner.Reading);

            protected override IList<AutomationPeer> GetChildrenCore() => new List<AutomationPeer>();
        }
    }
}
