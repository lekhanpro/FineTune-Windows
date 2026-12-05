// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using FineTune.Models;
using FineTune.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media.Animation;

namespace FineTune.Views;

/// <summary>
/// Classic-style volume HUD: 200 × 200 DIP, radius 16, click-through (<c>WS_EX_TRANSPARENT | WS_EX_LAYERED</c>),
/// 80 pt speaker glyph and a 16-tile segment bar (7.5 × 7.5, 2 pt spacing). Never activated, never hit-tested.
/// </summary>
public sealed partial class ClassicHudWindow : Window, IHudWindow
{
    /// <summary>Opacity of an unlit tile (lit tiles are fully opaque).</summary>
    private const double UnlitTileOpacity = 0.22;

    private static readonly HudMetrics Metrics = HudStyle.Classic.Metrics();

    private readonly Border[] _tiles = new Border[HudStyleExtensions.ClassicSegmentCount];
    private Storyboard? _fade;

    public ClassicHudWindow(HudViewModel viewModel)
    {
        ViewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        InitializeComponent();
        // Generated x:Bind code for a Window initializes on Window.Activated, which never happens for this
        // non-activating HUD: start the bindings (and their change tracking) explicitly.
        Bindings.Initialize();
        Hwnd = HudWindowChrome.Configure(this, Metrics, "FineTune Volume");

        BuildSegmentBar();
        UpdateSegments();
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

    public void ShowHud(AppearanceMode appearance)
    {
        if (IsClosed) return;
        StopFade();
        RootGrid.RequestedTheme = HudWindowChrome.ThemeFor(appearance);
        RootGrid.Opacity = 1.0;
        UpdateSegments();
        HudWindowChrome.Place(Hwnd, AppWindow, Metrics, HudPlacement.LowerCenter);
        HudWindowChrome.ShowNoActivate(Hwnd, AppWindow);
        IsShown = true;
    }

    public void HideHud(bool animate)
    {
        if (IsClosed || !IsShown) return;
        StopFade();
        if (!animate)
        {
            HideNow();
            return;
        }

        var fade = HudWindowChrome.CreateFade(RootGrid, 0.0, HudWindowChrome.FadeOutDuration);
        fade.Completed += (sender, _) =>
        {
            if (!ReferenceEquals(sender, _fade)) return; // superseded by a new show
            HideNow();
        };
        _fade = fade;
        fade.Begin();
    }

    public void CloseHud()
    {
        if (IsClosed) return;
        StopFade();
        Close();
    }

    private void HideNow()
    {
        StopFade();
        if (!IsClosed) AppWindow.Hide();
        IsShown = false;
    }

    private void StopFade()
    {
        if (_fade is null) return;
        var fade = _fade;
        _fade = null;
        fade.Stop(); // reverts Opacity to its base value
    }

    private void BuildSegmentBar()
    {
        SegmentBar.Spacing = HudStyleExtensions.ClassicSegmentSpacing;
        SegmentBar.Children.Clear();
        for (int i = 0; i < _tiles.Length; i++)
        {
            var tile = new Border
            {
                Width = HudStyleExtensions.ClassicSegmentSize,
                Height = HudStyleExtensions.ClassicSegmentSize,
                CornerRadius = new CornerRadius(1),
                Opacity = UnlitTileOpacity,
            };
            // Same theme-aware brush as the glyph (follows RequestedTheme changes).
            tile.SetBinding(Border.BackgroundProperty, new Binding
            {
                Source = SpeakerIcon,
                Path = new PropertyPath(nameof(FontIcon.Foreground)),
                Mode = BindingMode.OneWay,
            });
            _tiles[i] = tile;
            SegmentBar.Children.Add(tile);
        }
    }

    private void UpdateSegments()
    {
        int lit = ViewModel.LitSegments;
        for (int i = 0; i < _tiles.Length; i++)
        {
            _tiles[i].Opacity = i < lit ? 1.0 : UnlitTileOpacity;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (IsClosed) return;
        if (e.PropertyName is nameof(HudViewModel.LitSegments) or null or "")
        {
            UpdateSegments();
        }
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        IsClosed = true;
        IsShown = false;
        _fade = null;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
    }
}
