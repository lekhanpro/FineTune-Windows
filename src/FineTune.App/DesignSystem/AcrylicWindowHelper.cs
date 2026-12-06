// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Interop;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace FineTune.DesignSystem;

/// <summary>
/// Window chrome for the tray popup (and HUD windows): borderless tool window, Material 3 surface backdrop (solid by
/// default; Mica / acrylic only for the "Translucent background" setting), rounded window regions (M3 shape scale) or
/// DWM corners, and DPI-aware placement next to the tray icon (taskbar edge from <c>SHAppBarMessage</c>).
/// The class keeps its historical name; all Win32 for these surfaces lives here / in <see cref="Win32"/>.
/// </summary>
public static partial class AcrylicWindowHelper
{
    /// <summary>
    /// Clips the window to a rounded rectangle of <paramref name="radiusDip"/> (M3 shapes such as the 28 dp popup corner,
    /// which DWM cannot draw). Uses the current window size and DPI, so call it after every resize / move between
    /// monitors. DWM rounding is turned off (a region replaces it). Returns false when the region could not be set.
    /// </summary>
    public static bool ApplyRoundedRegion(IntPtr hwnd, double radiusDip)
    {
        if (hwnd == IntPtr.Zero || !Win32.GetWindowRect(hwnd, out RECT rect) || rect.Width <= 0 || rect.Height <= 0) return false;
        Win32.SetCornerPreference(hwnd, DwmWindowCornerPreference.DoNotRound);
        int diameter = Math.Max(0, (int)Math.Round(radiusDip * GetScale(hwnd) * 2));
        IntPtr region = CreateRoundRectRgn(0, 0, rect.Width + 1, rect.Height + 1, diameter, diameter);
        if (region == IntPtr.Zero) return false;
        if (SetWindowRgn(hwnd, region, true) != 0) return true; // the window owns the region now
        Win32.DeleteObject(region);
        return false;
    }

    /// <summary>
    /// Material 3 surface backdrop: <paramref name="translucent"/> false (default) → no system backdrop (the caller
    /// paints the solid <c>M3SurfaceContainer</c>); true → Mica (Windows 11), else desktop acrylic, else none.
    /// Returns true when a translucent backdrop is active (paint the surface at
    /// <see cref="DesignTokens.TranslucentSurfaceOpacity"/>).
    /// </summary>
    public static bool ApplySurfaceBackdrop(Window window, bool translucent)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (!translucent)
        {
            window.SystemBackdrop = null;
            return false;
        }
        if (Microsoft.UI.Composition.SystemBackdrops.MicaController.IsSupported())
        {
            if (window.SystemBackdrop is not MicaBackdrop)
            {
                window.SystemBackdrop = new MicaBackdrop { Kind = Microsoft.UI.Composition.SystemBackdrops.MicaKind.BaseAlt };
            }
            return true;
        }
        return ApplyAcrylic(window, alwaysActive: true);
    }

    [System.Runtime.InteropServices.LibraryImport("gdi32.dll")]
    private static partial IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int w, int h);

    [System.Runtime.InteropServices.LibraryImport("user32.dll")]
    private static partial int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)] bool bRedraw);

    /// <summary>The window's HWND.</summary>
    public static IntPtr GetHwnd(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        return WinRT.Interop.WindowNative.GetWindowHandle(window);
    }

    /// <summary>
    /// No title bar, no border / resize frame, no minimize / maximize, hidden from Alt+Tab and the taskbar
    /// (<c>WS_EX_TOOLWINDOW</c>), optionally topmost (so the popup also appears over fullscreen apps).
    /// </summary>
    public static void ApplyBorderlessToolWindow(Window window, bool topmost)
    {
        ArgumentNullException.ThrowIfNull(window);
        AppWindow appWindow = window.AppWindow;
        if (appWindow.Presenter is not OverlappedPresenter presenter)
        {
            presenter = OverlappedPresenter.Create();
            appWindow.SetPresenter(presenter);
        }
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsAlwaysOnTop = topmost;
        appWindow.IsShownInSwitchers = false;

        IntPtr hwnd = GetHwnd(window);
        Win32.MakePopupWindow(hwnd);
        Win32.SetTopmost(hwnd, topmost);
    }

    /// <summary>
    /// Applies Win11 desktop acrylic. Returns false when unsupported (caller paints <c>FineTunePopupFallbackBrush</c>).
    /// <paramref name="alwaysActive"/> keeps the translucent look while the window is not activated.
    /// </summary>
    public static bool ApplyAcrylic(Window window, bool alwaysActive = true)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (!FineTuneAcrylicBackdrop.IsSupported)
        {
            window.SystemBackdrop = null;
            return false;
        }
        window.SystemBackdrop = alwaysActive
            ? new FineTuneAcrylicBackdrop { AlwaysActive = true }
            : new DesktopAcrylicBackdrop();
        return true;
    }

    /// <summary>
    /// DWM corner rounding (Windows 11): radius ≥ 8 → <c>DWMWCP_ROUND</c> (system radius), &gt; 0 → <c>DWMWCP_ROUNDSMALL</c>,
    /// 0 → square. DWM keeps its native hairline border and shadow. Returns false on Windows 10 (no rounding).
    /// </summary>
    public static bool ApplyRoundedCorners(IntPtr hwnd, double radiusDip)
    {
        if (hwnd == IntPtr.Zero) return false;
        var preference = radiusDip >= DesignTokens.DwmRoundThreshold
            ? DwmWindowCornerPreference.Round
            : radiusDip > 0 ? DwmWindowCornerPreference.RoundSmall : DwmWindowCornerPreference.DoNotRound;
        return Win32.SetCornerPreference(hwnd, preference);
    }

    /// <summary>Tells DWM whether the (borderless) frame should use dark-mode colours.</summary>
    public static void ApplyFrameTheme(IntPtr hwnd, bool dark)
    {
        if (hwnd != IntPtr.Zero) Win32.SetImmersiveDarkMode(hwnd, dark);
    }

    /// <summary>DPI scale of the window (1.0 = 96 DPI).</summary>
    public static double GetScale(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return 1.0;
        uint dpi = Win32.GetDpiForWindow(hwnd);
        return dpi > 0 ? dpi / 96.0 : 1.0;
    }

    /// <summary>
    /// Sizes and moves the window next to the tray icon (or <paramref name="anchor"/> when the icon rectangle is
    /// unknown), on the monitor that contains it, against its taskbar edge. Sizes are DIPs; the result is the applied
    /// physical rectangle.
    /// </summary>
    public static RECT PositionNearTray(Window window, RECT? iconBounds, POINT anchor, double widthDip, double heightDip,
        double marginDip = DesignTokens.PopupScreenMargin)
    {
        ArgumentNullException.ThrowIfNull(window);
        POINT reference = iconBounds is RECT icon
            ? new POINT(icon.Left + icon.Width / 2, icon.Top + icon.Height / 2)
            : anchor;
        RECT rect = ComputeRect(reference, iconBounds, anchor, widthDip, heightDip, marginDip, preferIconEdge: iconBounds is not null);
        Apply(window, rect);

        // Moving between monitors with different DPI makes the window rescale itself (WM_DPICHANGED): re-apply.
        IntPtr hwnd = GetHwnd(window);
        if (Win32.GetWindowRect(hwnd, out RECT actual) && (actual.Width != rect.Width || actual.Height != rect.Height || actual.Left != rect.Left || actual.Top != rect.Top))
        {
            rect = ComputeRect(reference, iconBounds, anchor, widthDip, heightDip, marginDip, preferIconEdge: iconBounds is not null);
            Apply(window, rect);
        }
        return rect;
    }

    /// <summary>
    /// Resizes the window (DIPs) in place, keeping it docked against the taskbar edge of its monitor (bottom taskbar:
    /// the bottom edge stays put and the popup grows upwards).
    /// </summary>
    public static RECT Resize(Window window, double widthDip, double heightDip, double marginDip = DesignTokens.PopupScreenMargin)
    {
        ArgumentNullException.ThrowIfNull(window);
        IntPtr hwnd = GetHwnd(window);
        if (!Win32.GetWindowRect(hwnd, out RECT current))
        {
            Win32.GetCursorPos(out POINT cursor);
            return PositionNearTray(window, null, cursor, widthDip, heightDip, marginDip);
        }
        var center = new POINT(current.Left + current.Width / 2, current.Top + current.Height / 2);
        RECT rect = ComputeRect(center, null, center, widthDip, heightDip, marginDip, preferIconEdge: false);
        Apply(window, rect);
        return rect;
    }

    /// <summary>Monitor / taskbar / DPI lookup + <see cref="PopupPlacement.Compute"/>.</summary>
    public static RECT ComputeRect(POINT reference, RECT? iconBounds, POINT anchor, double widthDip, double heightDip,
        double marginDip, bool preferIconEdge)
    {
        double scale = Win32.GetScaleForPoint(reference);
        MONITORINFO monitor = Win32.GetMonitorInfoForPoint(reference) ?? FallbackMonitor(reference);

        TaskbarEdge edge;
        RECT? bar = null;
        var taskbar = Win32.GetTaskbarInfo();
        if (taskbar is { } tb && PopupPlacement.Intersects(tb.Bounds, monitor.rcMonitor))
        {
            edge = tb.Edge;
            bar = tb.Bounds;
        }
        else if (preferIconEdge && iconBounds is RECT icon)
        {
            edge = NearestEdge(monitor.rcMonitor, icon);
        }
        else
        {
            edge = PopupPlacement.InferEdge(monitor.rcMonitor, monitor.rcWork);
        }

        var input = new PopupPlacementInput(
            monitor.rcMonitor,
            monitor.rcWork,
            edge,
            bar,
            iconBounds,
            anchor,
            (int)Math.Round(widthDip * scale),
            (int)Math.Round(heightDip * scale),
            (int)Math.Round(marginDip * scale));
        return PopupPlacement.Compute(input);
    }

    private static void Apply(Window window, RECT rect)
        => window.AppWindow.MoveAndResize(new RectInt32(rect.Left, rect.Top, rect.Width, rect.Height));

    private static TaskbarEdge NearestEdge(RECT monitor, RECT icon)
    {
        int cx = icon.Left + icon.Width / 2;
        int cy = icon.Top + icon.Height / 2;
        int bottom = monitor.Bottom - cy;
        int top = cy - monitor.Top;
        int left = cx - monitor.Left;
        int right = monitor.Right - cx;
        int min = Math.Min(Math.Min(bottom, top), Math.Min(left, right));
        if (min == bottom) return TaskbarEdge.Bottom;
        if (min == top) return TaskbarEdge.Top;
        if (min == left) return TaskbarEdge.Left;
        return TaskbarEdge.Right;
    }

    private static MONITORINFO FallbackMonitor(POINT reference)
    {
        // No monitor found (should not happen with MONITOR_DEFAULTTONEAREST): assume a 1920×1080 screen around the point.
        var bounds = new RECT(reference.X - 960, reference.Y - 1080, reference.X + 960, reference.Y);
        return new MONITORINFO { rcMonitor = bounds, rcWork = bounds };
    }
}
