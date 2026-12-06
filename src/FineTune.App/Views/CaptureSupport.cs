// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Runtime.InteropServices.WindowsRuntime;
using FineTune.Interop;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace FineTune.Views;

/// <summary>
/// Optional contract for windows rendered by the off-screen screenshot mode (<c>FineTune.exe --screenshots &lt;dir&gt;</c>).
/// A window that implements it controls its own capture layout; windows that do not are captured generically
/// (moved off-screen, shown without activation, <see cref="Window.Content"/> rendered).
/// </summary>
public interface ICaptureTarget
{
    /// <summary>The element rendered into the PNG (normally the window's root content).</summary>
    FrameworkElement CaptureRoot { get; }

    /// <summary>
    /// Shows the window for capture: at x = −32000 (see <see cref="CaptureSupport.OffscreenOrigin"/>), never activated,
    /// <c>WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE</c>, sized to its content, with <paramref name="theme"/> applied.
    /// </summary>
    void ShowForCapture(ElementTheme theme);
}

/// <summary>Helpers shared by the screenshot harness and <see cref="ICaptureTarget"/> implementations.</summary>
public static class CaptureSupport
{
    /// <summary>Top-left corner used for off-screen windows (physical pixels).</summary>
    public static readonly PointInt32 OffscreenOrigin = new(-32000, -32000);

    /// <summary>
    /// Turns <paramref name="window"/> into a never-activated tool window parked at <see cref="OffscreenOrigin"/> with a
    /// client size of <paramref name="widthDip"/> × <paramref name="heightDip"/> (at 100 % scale), then shows it without
    /// activation. Safe to call repeatedly (re-sizes).
    /// </summary>
    public static void ShowOffscreen(Window window, double widthDip, double heightDip)
    {
        ArgumentNullException.ThrowIfNull(window);
        IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        AppWindow app = window.AppWindow;
        app.IsShownInSwitchers = false;
        if (app.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = false;
            presenter.IsMinimizable = false;
            presenter.IsMaximizable = false;
        }
        Win32.SetExtendedStyle(hwnd, Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE, Win32.WS_EX_APPWINDOW | Win32.WS_EX_TOPMOST);
        // Move first so the window adopts the DPI of the (nearest) monitor, then size in physical pixels.
        app.Move(OffscreenOrigin);
        double scale = WindowScale(hwnd);
        int width = Math.Max(1, (int)Math.Ceiling(widthDip * scale));
        int height = Math.Max(1, (int)Math.Ceiling(heightDip * scale));
        app.MoveAndResize(new RectInt32(OffscreenOrigin.X, OffscreenOrigin.Y, width, height));
        if (!app.IsVisible) app.Show(false);
        Win32.ShowWindow(hwnd, Win32.SW_SHOWNA);
        // Re-assert the position: a first show may apply the presenter's restore bounds.
        app.Move(OffscreenOrigin);
    }

    /// <summary>Rasterization scale of <paramref name="hwnd"/> (1.0 at 96 DPI).</summary>
    public static double WindowScale(IntPtr hwnd)
    {
        uint dpi = hwnd == IntPtr.Zero ? 0 : Win32.GetDpiForWindow(hwnd);
        return dpi == 0 ? 1.0 : dpi / 96.0;
    }

    /// <summary>
    /// Measures <paramref name="root"/> at <paramref name="widthDip"/> and returns the desired height (DIPs), clamped
    /// to <paramref name="minHeight"/> … <paramref name="maxHeight"/>.
    /// </summary>
    public static double MeasureHeight(FrameworkElement root, double widthDip, double minHeight, double maxHeight)
    {
        ArgumentNullException.ThrowIfNull(root);
        root.Measure(new Windows.Foundation.Size(widthDip, double.PositiveInfinity));
        double h = root.DesiredSize.Height;
        if (double.IsNaN(h) || double.IsInfinity(h) || h <= 0) h = maxHeight;
        return Math.Clamp(Math.Ceiling(h), minHeight, maxHeight);
    }

    /// <summary>Renders <paramref name="element"/> (must be in a shown window) and writes a PNG to <paramref name="path"/>.</summary>
    /// <returns>The pixel size written.</returns>
    public static async Task<(int Width, int Height)> RenderToPngAsync(FrameworkElement element, string path)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentException.ThrowIfNullOrEmpty(path);
        var bitmap = new RenderTargetBitmap();
        await bitmap.RenderAsync(element);
        if (bitmap.PixelWidth <= 0 || bitmap.PixelHeight <= 0)
        {
            throw new InvalidOperationException("RenderTargetBitmap produced an empty image (element not laid out or not visible).");
        }
        IBuffer pixels = await bitmap.GetPixelsAsync();
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, pixels.ToArray());
        await encoder.FlushAsync();
        stream.Seek(0);
        var bytes = new byte[stream.Size];
        await stream.ReadAsync(bytes.AsBuffer(), (uint)stream.Size, InputStreamOptions.None);
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        await File.WriteAllBytesAsync(path, bytes);
        return (bitmap.PixelWidth, bitmap.PixelHeight);
    }
}
