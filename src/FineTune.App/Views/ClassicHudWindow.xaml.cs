// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using System.Numerics;
using FineTune.Material;
using FineTune.Models;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;

namespace FineTune.Views;

/// <summary>
/// Classic-style volume HUD in the Material 3 Expressive look: 200 × 200 DIP, radius 48, click-through
/// (<c>WS_EX_TRANSPARENT | WS_EX_LAYERED</c>), 80 DIP filled speaker glyph and 16 rounded tiles whose lit state springs
/// (fast-spatial) in primary over an onSurface 20 % track. Never activated, never hit-tested. Show / hide use M3
/// springs (<see cref="HudTransition"/>), instant when "Animation effects" are off; every show raises a Narrator
/// notification with <see cref="HudViewModel.AnnouncementText"/>.
/// </summary>
public sealed partial class ClassicHudWindow : Window, IHudWindow, ICaptureTarget
{
    /// <summary>M3 extra-extra-large corner radius of the Classic square.</summary>
    public const double SquareCornerRadius = 48;

    /// <summary>Tile height (the width stays the upstream 7.5 DIP): rounded M3 pills instead of tiny squares.</summary>
    public const double TileHeight = 14;

    /// <summary>Opacity of the onSurface track behind every tile (upstream inactive tile: 20 %).</summary>
    private const double TrackOpacity = 0.2;

    private static readonly HudMetrics Metrics = HudStyle.Classic.Metrics() with { CornerRadius = SquareCornerRadius };

    private readonly Border[] _litTiles = new Border[HudStyleExtensions.ClassicSegmentCount];
    private readonly M3SpringValue[] _tileSprings = new M3SpringValue[HudStyleExtensions.ClassicSegmentCount];
    private readonly HudTransition _transition;

    public ClassicHudWindow(HudViewModel viewModel)
    {
        ViewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        InitializeComponent();
        // Generated x:Bind code for a Window initializes on Window.Activated, which never happens for this
        // non-activating HUD: start the bindings (and their change tracking) explicitly.
        Bindings.Initialize();
        Hwnd = HudWindowChrome.Configure(this, Metrics, "FineTune Volume");
        _transition = new HudTransition(RootGrid, ContentGrid, HideNow);

        BuildSegmentBar();
        UpdateSegments(animate: false);
        UpdateGlyphOffset();
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        Closed += OnClosed;
    }

    public HudViewModel ViewModel { get; }

    public IntPtr Hwnd { get; }

    public bool IsShown { get; private set; }

    public bool IsClosed { get; private set; }

    /// <summary>Always false: the Classic HUD is click-through, so it never pauses the auto-hide timer.</summary>
    public bool IsPointerInside => false;

    /// <summary>Never raised (click-through window).</summary>
    public event EventHandler? HoverChanged
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public FrameworkElement CaptureRoot => RootGrid;

    public void ShowHud(AppearanceMode appearance)
    {
        if (IsClosed) return;
        RootGrid.RequestedTheme = HudWindowChrome.ThemeFor(appearance);
        bool wasShown = IsShown;
        // A fresh show starts from the current level; a visible HUD springs the tiles to the new level.
        UpdateSegments(animate: wasShown);
        UpdateGlyphOffset();
        HudWindowChrome.Place(Hwnd, AppWindow, Metrics, HudPlacement.LowerCenter);
        _transition.Show(fromHidden: !wasShown);
        HudWindowChrome.ShowNoActivate(Hwnd, AppWindow);
        IsShown = true;
        HudAnnouncer.Announce(RootGrid, SpeakerIcon, ViewModel.AnnouncementText);
    }

    /// <inheritdoc />
    public void ShowForCapture(ElementTheme theme)
    {
        if (IsClosed) return;
        RootGrid.RequestedTheme = theme;
        _transition.SnapVisible();
        UpdateSegments(animate: false);
        UpdateGlyphOffset();
        CaptureSupport.ShowOffscreen(this, Metrics.Width, Metrics.Height);
        IsShown = true;
    }

    public void HideHud(bool animate)
    {
        if (IsClosed || !IsShown) return;
        if (!animate)
        {
            _transition.SnapHidden();
            HideNow();
            return;
        }
        _transition.Hide(); // calls HideNow when the exit spring settles (immediately without animations)
    }

    public void CloseHud()
    {
        if (IsClosed) return;
        _transition.SnapHidden();
        Close();
    }

    private void HideNow()
    {
        if (!IsClosed) AppWindow.Hide();
        IsShown = false;
    }

    private void BuildSegmentBar()
    {
        SegmentBar.Spacing = HudStyleExtensions.ClassicSegmentSpacing;
        SegmentBar.Children.Clear();
        double width = HudStyleExtensions.ClassicSegmentSize;
        var corner = new CornerRadius(width / 2);
        for (int i = 0; i < _litTiles.Length; i++)
        {
            var track = new Border
            {
                Width = width,
                Height = TileHeight,
                CornerRadius = corner,
                Opacity = TrackOpacity,
            };
            track.SetBinding(Border.BackgroundProperty, BrushBinding(UnlitTileBrushSource));

            var lit = new Border
            {
                Width = width,
                Height = TileHeight,
                CornerRadius = corner,
                Opacity = 0,
                CenterPoint = new Vector3((float)(width / 2), (float)(TileHeight / 2), 0),
            };
            lit.SetBinding(Border.BackgroundProperty, BrushBinding(LitTileBrushSource));

            var cell = new Grid { Width = width, Height = TileHeight };
            cell.Children.Add(track);
            cell.Children.Add(lit);
            SegmentBar.Children.Add(cell);

            _litTiles[i] = lit;
            _tileSprings[i] = new M3SpringValue(0, M3Motion.FastSpatial, v => ApplyTile(lit, v));
        }
    }

    private static Binding BrushBinding(Border source) => new()
    {
        Source = source,
        Path = new PropertyPath(nameof(Border.Background)),
        Mode = BindingMode.OneWay,
    };

    /// <summary>0 = unlit (transparent, 60 % tall), 1 = lit; overshoot only stretches the pill a little.</summary>
    private static void ApplyTile(Border tile, double value)
    {
        tile.Opacity = Math.Clamp(value, 0, 1);
        float scaleY = (float)Math.Clamp(0.6 + (0.4 * value), 0.6, 1.08);
        tile.Scale = new Vector3(1, scaleY, 1);
    }

    private void UpdateSegments(bool animate)
    {
        int lit = ViewModel.LitSegments;
        for (int i = 0; i < _tileSprings.Length; i++)
        {
            double target = i < lit ? 1.0 : 0.0;
            if (animate) _tileSprings[i].Target = target;
            else _tileSprings[i].Snap(target);
        }
    }

    private void UpdateGlyphOffset()
    {
        GlyphHost.Translation = new Vector3(0, (float)ViewModel.ClassicGlyphOffset, 0);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (IsClosed) return;
        switch (e.PropertyName)
        {
            case nameof(HudViewModel.LitSegments):
                UpdateSegments(animate: IsShown);
                break;
            case nameof(HudViewModel.IsSilent):
            case nameof(HudViewModel.ClassicGlyphOffset):
                UpdateGlyphOffset();
                break;
            case null:
            case "":
                UpdateSegments(animate: IsShown);
                UpdateGlyphOffset();
                break;
        }
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        IsClosed = true;
        IsShown = false;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
    }
}
