// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Runtime.InteropServices;
using FineTune.Interop;
using FineTune.Models;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Graphics;

namespace FineTune.Views;

/// <summary>Where a HUD is placed on its monitor's work area.</summary>
public enum HudPlacement
{
    /// <summary>Tahoe: horizontally centred, <see cref="HudWindowChrome.TahoeBottomMargin"/> above the work-area bottom.</summary>
    BottomCenter,
    /// <summary>Classic: horizontally centred, <see cref="HudWindowChrome.ClassicBottomMargin"/> above the work-area bottom.</summary>
    LowerCenter,
}

/// <summary>Common surface of the Tahoe and Classic HUD windows (driven by <c>HudController</c>).</summary>
internal interface IHudWindow
{
    /// <summary>HWND of the HUD window.</summary>
    IntPtr Hwnd { get; }

    /// <summary>True while on screen (including the fade-out).</summary>
    bool IsShown { get; }

    /// <summary>True once the window was closed (must be recreated).</summary>
    bool IsClosed { get; }

    /// <summary>True while the pointer hovers the (interactive) HUD; always false for click-through HUDs.</summary>
    bool IsPointerInside { get; }

    /// <summary>Raised when <see cref="IsPointerInside"/> changes.</summary>
    event EventHandler? HoverChanged;

    /// <summary>Positions on the current monitor, applies the theme and shows without activation.</summary>
    void ShowHud(AppearanceMode appearance);

    /// <summary>Hides (optionally after a short fade).</summary>
    void HideHud(bool animate);

    /// <summary>Closes the window for good (app shutdown).</summary>
    void CloseHud();
}

/// <summary>
/// Win32 chrome shared by the Tahoe and Classic HUD windows: borderless, non-activating, topmost tool window
/// (<c>WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE</c>, + <c>WS_EX_TRANSPARENT | WS_EX_LAYERED</c> when
/// click-through), rounded with a DPI-scaled window region, positioned on the monitor of the foreground window.
/// </summary>
internal static partial class HudWindowChrome
{
    /// <summary>Gap between the Tahoe HUD and the bottom of the work area (DIPs).</summary>
    public const double TahoeBottomMargin = 56.0;

    /// <summary>Gap between the Classic HUD and the bottom of the work area (DIPs).</summary>
    public const double ClassicBottomMargin = 120.0;

    /// <summary>
    /// Constant alpha of the (layered, click-through) Classic HUD. Fully opaque: a layered window gets no backdrop
    /// blur, so any translucency would let text of the window underneath bleed through the tile panel.
    /// </summary>
    public const byte ClassicWindowAlpha = 0xFF;

    private const uint LWA_ALPHA = 0x2;

    /// <summary>Applies the HUD window styles once, right after the window was constructed (still hidden).</summary>
    public static IntPtr Configure(Window window, HudMetrics metrics, string title)
    {
        ArgumentNullException.ThrowIfNull(window);
        IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        window.Title = title;

        AppWindow appWindow = window.AppWindow;
        appWindow.IsShownInSwitchers = false;
        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = true;
            presenter.SetBorderAndTitleBar(false, false);
        }
        else
        {
            var overlapped = OverlappedPresenter.CreateForContextMenu();
            overlapped.IsAlwaysOnTop = true;
            appWindow.SetPresenter(overlapped);
        }

        // Plain popup without caption / resize frame: the XAML content fills the whole window, so the HUD is exactly
        // Width × Height DIPs (OverlappedPresenter keeps a 3 px WS_THICKFRAME inset even without border/title bar).
        Win32.SetStyle(hwnd, Win32.WS_POPUP,
            Win32.WS_CAPTION | Win32.WS_THICKFRAME | Win32.WS_SYSMENU | Win32.WS_MINIMIZEBOX | Win32.WS_MAXIMIZEBOX);
        Win32.MakeHudWindow(hwnd, metrics.ClickThrough);
        if (metrics.ClickThrough)
        {
            // A layered window without attributes is never drawn; LWA_ALPHA keeps WinUI's redirection surface.
            SetLayeredWindowAttributes(hwnd, 0, ClassicWindowAlpha, LWA_ALPHA);
        }
        Win32.SetCornerPreference(hwnd, DwmWindowCornerPreference.DoNotRound);
        Win32.SetBorderColor(hwnd, Win32.DWMWA_COLOR_NONE);
        return hwnd;
    }

    /// <summary>
    /// Moves the HUD onto the monitor of the foreground window (cursor monitor as fallback), sizes it for that
    /// monitor's DPI and re-applies the rounded region. Returns the scale used.
    /// </summary>
    public static double Place(IntPtr hwnd, AppWindow appWindow, HudMetrics metrics, HudPlacement placement)
    {
        MONITORINFO? monitor = null;
        IntPtr foreground = Win32.GetForegroundWindow();
        if (foreground != IntPtr.Zero && foreground != hwnd && Win32.IsWindowVisible(foreground))
        {
            monitor = Win32.GetMonitorInfoForWindow(foreground);
        }
        if (monitor is null && Win32.GetCursorPos(out POINT cursor))
        {
            monitor = Win32.GetMonitorInfoForPoint(cursor);
        }
        monitor ??= Win32.GetMonitorInfoForPoint(new POINT());
        if (monitor is null) return 1.0;

        RECT work = monitor.Value.rcWork;
        var center = new POINT { X = work.Left + ((work.Right - work.Left) / 2), Y = work.Top + ((work.Bottom - work.Top) / 2) };
        double scale = Win32.GetScaleForPoint(center);

        int width = (int)Math.Round(metrics.Width * scale);
        int height = (int)Math.Round(metrics.Height * scale);
        double marginDip = placement == HudPlacement.LowerCenter ? ClassicBottomMargin : TahoeBottomMargin;
        int x = work.Left + (((work.Right - work.Left) - width) / 2);
        int y = work.Bottom - height - (int)Math.Round(marginDip * scale);
        y = Math.Max(work.Top, y);

        // Move first so that a WM_DPICHANGED (monitor with another scale) is processed before the final size.
        appWindow.Move(new PointInt32(x, y));
        uint windowDpi = Win32.GetDpiForWindow(hwnd);
        if (windowDpi > 0)
        {
            double actual = windowDpi / 96.0;
            if (Math.Abs(actual - scale) > 0.001)
            {
                scale = actual;
                width = (int)Math.Round(metrics.Width * scale);
                height = (int)Math.Round(metrics.Height * scale);
                x = work.Left + (((work.Right - work.Left) - width) / 2);
                y = Math.Max(work.Top, work.Bottom - height - (int)Math.Round(marginDip * scale));
            }
        }
        appWindow.MoveAndResize(new RectInt32(x, y, width, height));
        ApplyRoundedRegion(hwnd, width, height, metrics.CornerRadius * scale);
        return scale;
    }

    /// <summary>Clips the window to a rounded rectangle (the region is owned by the window afterwards).</summary>
    public static void ApplyRoundedRegion(IntPtr hwnd, int width, int height, double radiusPx)
    {
        int diameter = Math.Max(0, (int)Math.Round(radiusPx * 2));
        IntPtr region = CreateRoundRectRgn(0, 0, width + 1, height + 1, diameter, diameter);
        if (region == IntPtr.Zero) return;
        if (SetWindowRgn(hwnd, region, true) == 0)
        {
            Win32.DeleteObject(region);
        }
    }

    /// <summary>Shows without activating and keeps the window above everything else.</summary>
    public static void ShowNoActivate(IntPtr hwnd, AppWindow appWindow)
    {
        if (appWindow.Presenter is OverlappedPresenter { IsAlwaysOnTop: false } presenter)
        {
            presenter.IsAlwaysOnTop = true; // keep AppWindow's z-order state in sync with WS_EX_TOPMOST
        }
        if (!appWindow.IsVisible) appWindow.Show(false);
        Win32.ShowNoActivate(hwnd);

        // AppWindow applies part of its presenter state asynchronously on the first show; re-assert the topmost
        // band once that has been processed so the HUD can never end up behind the foreground window.
        DispatcherQueue.GetForCurrentThread()?.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (Win32.IsWindowVisible(hwnd) && (Win32.GetExtendedStyle(hwnd) & Win32.WS_EX_TOPMOST) == 0)
            {
                Win32.SetTopmost(hwnd, true);
            }
        });
    }

    /// <summary>Duration of the HUD fade-out after the auto-hide delay (upstream 0.11 s).</summary>
    public static readonly TimeSpan FadeOutDuration = TimeSpan.FromMilliseconds(110);

    /// <summary>Duration of the HUD fade-in (upstream 0.12 s).</summary>
    public static readonly TimeSpan FadeInDuration = TimeSpan.FromMilliseconds(120);

    /// <summary>Windows "Animation effects": when off, HUDs appear and disappear without fades.</summary>
    public static bool AnimationsEnabled => FineTune.Material.ThemeService.Current.AnimationsEnabled;

    /// <summary>Opacity animation of <paramref name="target"/> to <paramref name="to"/> (independent animation).</summary>
    public static Storyboard CreateFade(UIElement target, double to, TimeSpan duration)
    {
        var animation = new DoubleAnimation
        {
            To = to,
            Duration = new Duration(duration),
            EasingFunction = new QuadraticEase { EasingMode = to > 0 ? EasingMode.EaseOut : EasingMode.EaseIn },
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, nameof(UIElement.Opacity));
        var storyboard = new Storyboard();
        storyboard.Children.Add(animation);
        return storyboard;
    }

    public static ElementTheme ThemeFor(AppearanceMode mode) => mode switch
    {
        AppearanceMode.Light => ElementTheme.Light,
        AppearanceMode.Dark => ElementTheme.Dark,
        _ => ElementTheme.Default,
    };

    [LibraryImport("gdi32.dll")]
    private static partial IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int w, int h);

    [LibraryImport("user32.dll")]
    private static partial int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, [MarshalAs(UnmanagedType.Bool)] bool bRedraw);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);
}
