// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using System.Runtime.InteropServices;
using FineTune.DesignSystem;
using FineTune.Interop;
using FineTune.Models;
using FineTune.Services;

namespace FineTune;

/// <summary>
/// Spec §6 "Tray Icon (MenuBarIconCoordinator)". Owns the notification-area icon (<see cref="TrayIcon"/>: own
/// NOTIFYICONDATAW + hidden message window, TaskbarCreated re-add) and renders it:
/// <list type="bullet">
/// <item>5 styles (<see cref="MenuBarIconStyle"/>): Default (monochrome FineTune slider logo), Speaker (zero / low &lt;34% /
///   mid &lt;67% / high / muted), Device (active output device glyph), Waveform, Equalizer;</item>
/// <item>drawn at the tray's current pixel size (16 px × DPI scale, re-rendered on DPI / display changes) with GDI text
///   (Segoe Fluent Icons, Segoe MDL2 Assets fallback) and analytic shapes, 4× supersampled for anti-aliasing;</item>
/// <item>white glyphs on a dark taskbar, near-black on a light taskbar (SystemUsesLightTheme), re-rendered on
///   WM_SETTINGCHANGE "ImmersiveColorSet";</item>
/// <item>1.5 s device-glyph flash on default output switches and media-key presses (<see cref="FlashDevice"/>);</item>
/// <item>left click → <see cref="LeftClicked"/> (toggle popup); right click → Win32 context menu
///   Open FineTune / Settings… / Quit FineTune.</item>
/// </list>
/// Create, use and dispose on the UI thread (the hidden window's messages are pumped by the WinUI message loop).
/// </summary>
public sealed unsafe partial class TrayIconCoordinator : IDisposable
{
    private const int MenuIdOpen = 1;
    private const int MenuIdSettings = 2;
    private const int MenuIdQuit = 3;
    private const int Supersample = 4;
    private const int MaxTooltipLength = 127;

    private static readonly (byte R, byte G, byte B) DarkTaskbarInk = (0xFF, 0xFF, 0xFF);
    private static readonly (byte R, byte G, byte B) LightTaskbarInk = (0x1C, 0x1C, 0x1C);
    private static string? _iconFontFace;

    private readonly AudioEngineCoordinator _coordinator;
    private readonly SettingsManager _settings;
    private readonly IDispatcher _dispatcher;
    private readonly TrayIcon _tray;
    private AudioDevice? _observedDevice;
    private Timer? _flashTimer;
    private int _flashGeneration;
    private bool _flashing;
    private string? _renderedKey;
    private string? _tooltip;
    private bool _menuOpen;
    private bool _started;
    private bool _disposed;

    public TrayIconCoordinator(AudioEngineCoordinator coordinator, SettingsManager settings, IDispatcher dispatcher)
    {
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _tray = new TrayIcon();
    }

    /// <summary>The underlying icon (hidden window handle, icon bounds).</summary>
    public TrayIcon Icon => _tray;

    /// <summary>Left click / keyboard select on the icon (toggle the popup). Raised on the UI thread.</summary>
    public event EventHandler<TrayIconClickEventArgs>? LeftClicked;

    /// <summary>Context menu "Open FineTune".</summary>
    public event EventHandler? OpenRequested;

    /// <summary>Context menu "Settings…".</summary>
    public event EventHandler? SettingsRequested;

    /// <summary>Context menu "Quit FineTune".</summary>
    public event EventHandler? QuitRequested;

    /// <summary>WM_QUERYENDSESSION / WM_ENDSESSION (raised synchronously inside the window procedure; may fire twice).</summary>
    public event EventHandler? SessionEnding;

    /// <summary>The taskbar / apps theme changed (WM_SETTINGCHANGE "ImmersiveColorSet").</summary>
    public event EventHandler? ThemeChanged;

    /// <summary>Screen rectangle of the icon (null in the overflow flyout or before <see cref="Start"/>).</summary>
    public RECT? GetIconBounds() => _tray.GetIconBounds();

    /// <summary>Adds the icon and starts tracking the default output device / settings / theme.</summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started) return;
        _started = true;

        _tray.Invoked += OnTrayInvoked;
        _tray.ContextMenuRequested += OnTrayContextMenu;
        _tray.ThemeChanged += OnTrayThemeChanged;
        _tray.DisplayChanged += OnTrayDisplayChanged;
        _tray.Recreated += OnTrayRecreated;
        _tray.SessionEnding += OnTraySessionEnding;
        _coordinator.PropertyChanged += OnCoordinatorPropertyChanged;
        _coordinator.DefaultDeviceChanged += OnDefaultDeviceChanged;
        _settings.Changed += OnSettingsChanged;
        _settings.DataReplaced += OnSettingsChanged;

        ObserveDefaultDevice();
        Render(force: true);
        if (!_tray.Show())
        {
            // Explorer may not be ready yet (early logon): TaskbarCreated re-adds the icon when it is.
            Program.Log("Tray icon could not be added yet; waiting for TaskbarCreated.");
        }
    }

    /// <summary>Flashes the active output device glyph for 1.5 s (default device switch, media-key press).</summary>
    public void FlashDevice()
    {
        if (_disposed || !_started) return;
        Interlocked.Increment(ref _flashGeneration);
        _flashing = true;
        Render(force: false);
        _flashTimer ??= new Timer(OnFlashTimer);
        _flashTimer.Change(MenuBarIconStyleExtensions.DeviceFlashDuration, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Re-renders icon and tooltip from the current state (no-op when nothing changed).</summary>
    public void Refresh() => Render(force: false);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _flashTimer?.Dispose();
        _flashTimer = null;
        if (_started)
        {
            _tray.Invoked -= OnTrayInvoked;
            _tray.ContextMenuRequested -= OnTrayContextMenu;
            _tray.ThemeChanged -= OnTrayThemeChanged;
            _tray.DisplayChanged -= OnTrayDisplayChanged;
            _tray.Recreated -= OnTrayRecreated;
            _tray.SessionEnding -= OnTraySessionEnding;
            _coordinator.PropertyChanged -= OnCoordinatorPropertyChanged;
            _coordinator.DefaultDeviceChanged -= OnDefaultDeviceChanged;
            _settings.Changed -= OnSettingsChanged;
            _settings.DataReplaced -= OnSettingsChanged;
        }
        if (_observedDevice is not null)
        {
            _observedDevice.PropertyChanged -= OnDevicePropertyChanged;
            _observedDevice = null;
        }
        _tray.Dispose();
    }

    // ------------------------------------------------------------------ event handlers

    private void OnTrayInvoked(object? sender, TrayIconClickEventArgs e)
    {
        if (_menuOpen) return;
        LeftClicked?.Invoke(this, e);
    }

    private void OnTrayContextMenu(object? sender, TrayIconClickEventArgs e)
    {
        // TrackPopupMenuEx runs a modal loop: never start it inside the notification callback itself.
        var anchor = e.Anchor;
        _dispatcher.Post(() => ShowContextMenu(anchor));
    }

    private void OnTrayThemeChanged(object? sender, EventArgs e)
    {
        Render(force: true);
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnTrayDisplayChanged(object? sender, EventArgs e) => Render(force: true);

    private void OnTrayRecreated(object? sender, EventArgs e) => Render(force: true);

    private void OnTraySessionEnding(object? sender, EventArgs e) => SessionEnding?.Invoke(this, EventArgs.Empty);

    private void OnCoordinatorPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or nameof(AudioEngineCoordinator.DefaultOutputDevice) or nameof(AudioEngineCoordinator.DefaultOutputDeviceUid))
        {
            ObserveDefaultDevice();
            Render(force: false);
        }
    }

    private void OnDefaultDeviceChanged(object? sender, DefaultDeviceChangedEventArgs e)
    {
        if (e.Flow != DataFlow.Render) return;
        ObserveDefaultDevice();
        FlashDevice();
    }

    private void OnDevicePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case null:
            case nameof(AudioDevice.Volume):
            case nameof(AudioDevice.VolumePercent):
            case nameof(AudioDevice.IsMuted):
            case nameof(AudioDevice.Name):
            case nameof(AudioDevice.IconOverride):
            case nameof(AudioDevice.FormFactor):
            case nameof(AudioDevice.Transport):
                Render(force: false);
                break;
        }
    }

    private void OnSettingsChanged(object? sender, EventArgs e) => Render(force: false);

    private void OnFlashTimer(object? state)
    {
        int generation = Volatile.Read(ref _flashGeneration);
        _dispatcher.Post(() =>
        {
            if (_disposed || generation != Volatile.Read(ref _flashGeneration)) return; // re-flashed meanwhile
            _flashing = false;
            Render(force: false);
        });
    }

    private void ObserveDefaultDevice()
    {
        var device = _coordinator.DefaultOutputDevice;
        if (ReferenceEquals(device, _observedDevice)) return;
        if (_observedDevice is not null) _observedDevice.PropertyChanged -= OnDevicePropertyChanged;
        _observedDevice = device;
        if (device is not null) device.PropertyChanged += OnDevicePropertyChanged;
    }

    // ------------------------------------------------------------------ rendering

    /// <summary>What to draw: a font glyph or one of the built-in vector shapes.</summary>
    private readonly record struct IconContent(string? Glyph, BuiltInShape Shape)
    {
        public string Key => Glyph is not null ? "g" + ((int)Glyph[0]).ToString("X4", System.Globalization.CultureInfo.InvariantCulture) : "s" + Shape;
    }

    private enum BuiltInShape
    {
        None,
        Logo,
        Waveform,
    }

    private void Render(bool force)
    {
        if (_disposed || !_started) return;

        var device = _observedDevice;
        var style = _settings.AppSettings.MenuBarIconStyle;
        var content = ResolveContent(style, device, _flashing);
        int size = Math.Clamp(_tray.GetIconPixelSize(), 16, 64);
        bool light = TrayIcon.IsTaskbarLightTheme();
        string key = content.Key + "|" + size.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + (light ? "L" : "D");

        if (force || key != _renderedKey)
        {
            IntPtr icon = IntPtr.Zero;
            try
            {
                icon = CreateIcon(content, size, light ? LightTaskbarInk : DarkTaskbarInk);
            }
            catch (Exception ex) when (ex is Win32Exception or ArgumentException or ExternalException)
            {
                Program.Log("Tray icon rendering failed: " + ex.Message);
            }
            if (icon != IntPtr.Zero)
            {
                _tray.SetIcon(icon); // ownership transfers to TrayIcon
                _renderedKey = key;
            }
        }

        string tooltip = BuildTooltip(device);
        if (force || tooltip != _tooltip)
        {
            _tooltip = tooltip;
            _tray.SetTooltip(tooltip);
        }
    }

    private static IconContent ResolveContent(MenuBarIconStyle style, AudioDevice? device, bool flashing)
    {
        if (flashing) return new IconContent(device is null ? Glyphs.Speakers : Glyphs.ForDevice(device), BuiltInShape.None);
        return style switch
        {
            MenuBarIconStyle.Speaker => new IconContent(SpeakerGlyph(device), BuiltInShape.None),
            MenuBarIconStyle.Device => new IconContent(device is null ? Glyphs.Speakers : Glyphs.ForDevice(device), BuiltInShape.None),
            MenuBarIconStyle.Waveform => new IconContent(null, BuiltInShape.Waveform),
            MenuBarIconStyle.Equalizer => new IconContent(Glyphs.Equalizer, BuiltInShape.None),
            _ => new IconContent(null, BuiltInShape.Logo),
        };
    }

    private static string SpeakerGlyph(AudioDevice? device)
    {
        if (device is null) return Glyphs.Volume0;
        return SpeakerIconLevelHelper.From(device.Volume, device.IsMuted) switch
        {
            SpeakerIconLevel.Muted => Glyphs.Muted,
            SpeakerIconLevel.Zero => Glyphs.Volume0,
            SpeakerIconLevel.Low => Glyphs.Volume1,
            SpeakerIconLevel.Mid => Glyphs.Volume2,
            _ => Glyphs.Volume3,
        };
    }

    private static string BuildTooltip(AudioDevice? device)
    {
        if (device is null) return "FineTune";
        string state = device.IsMuted ? "Muted" : device.VolumePercent.ToString(System.Globalization.CultureInfo.CurrentCulture) + "%";
        string text = "FineTune\n" + device.Name + " · " + state;
        return text.Length <= MaxTooltipLength ? text : text[..(MaxTooltipLength - 1)] + "…";
    }

    /// <summary>Renders <paramref name="content"/> into a new HICON of <paramref name="size"/> px (caller owns it).</summary>
    private static IntPtr CreateIcon(IconContent content, int size, (byte R, byte G, byte B) ink)
    {
        int big = size * Supersample;
        byte[] coverage = content.Glyph is not null
            ? RenderGlyphCoverage(content.Glyph, big)
            : RenderShapeCoverage(content.Shape, big);

        var bgra = new byte[size * size * 4];
        const int samples = Supersample * Supersample;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int sum = 0;
                for (int sy = 0; sy < Supersample; sy++)
                {
                    int row = (y * Supersample + sy) * big + x * Supersample;
                    for (int sx = 0; sx < Supersample; sx++) sum += coverage[row + sx];
                }
                byte alpha = (byte)((sum + samples / 2) / samples);
                int o = (y * size + x) * 4;
                // Straight (non-premultiplied) alpha, as in 32-bpp .ico images.
                bgra[o] = ink.B;
                bgra[o + 1] = ink.G;
                bgra[o + 2] = ink.R;
                bgra[o + 3] = alpha;
            }
        }
        return Win32.CreateIconFromBgra(size, size, bgra);
    }

    /// <summary>GDI text rendering of a Segoe Fluent Icons glyph (white on black) into a big×big coverage map.</summary>
    private static byte[] RenderGlyphCoverage(string glyph, int big)
    {
        var coverage = new byte[big * big];
        IntPtr hdc = Gdi.CreateCompatibleDC(IntPtr.Zero);
        if (hdc == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateCompatibleDC failed");
        IntPtr dib = IntPtr.Zero, oldBitmap = IntPtr.Zero, font = IntPtr.Zero, oldFont = IntPtr.Zero;
        try
        {
            var bih = new BITMAPINFOHEADER
            {
                biSize = (uint)sizeof(BITMAPINFOHEADER),
                biWidth = big,
                biHeight = -big, // top-down
                biPlanes = 1,
                biBitCount = 32,
                biCompression = Win32.BI_RGB,
            };
            void* bits;
            dib = Win32.CreateDIBSection(hdc, &bih, Win32.DIB_RGB_COLORS, &bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero || bits == null) throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateDIBSection failed");
            new Span<byte>(bits, big * big * 4).Clear();
            oldBitmap = Gdi.SelectObject(hdc, dib);

            font = CreateIconFont(hdc, big, out oldFont);
            Gdi.SetBkMode(hdc, Gdi.TRANSPARENT);
            Gdi.SetTextColor(hdc, 0x00FFFFFF);
            var rect = new RECT(0, 0, big, big);
            fixed (char* text = glyph)
            {
                Gdi.DrawTextW(hdc, text, glyph.Length, &rect, Gdi.DT_CENTER | Gdi.DT_VCENTER | Gdi.DT_SINGLELINE | Gdi.DT_NOPREFIX | Gdi.DT_NOCLIP);
            }
            Gdi.GdiFlush();

            byte* p = (byte*)bits;
            for (int i = 0; i < big * big; i++)
            {
                // Grey-scale anti-aliased text: R = G = B = coverage (alpha channel is not written by GDI).
                byte r = p[i * 4 + 2], g = p[i * 4 + 1], b = p[i * 4];
                coverage[i] = Math.Max(r, Math.Max(g, b));
            }
        }
        finally
        {
            if (oldFont != IntPtr.Zero) Gdi.SelectObject(hdc, oldFont);
            if (font != IntPtr.Zero) Win32.DeleteObject(font);
            if (oldBitmap != IntPtr.Zero) Gdi.SelectObject(hdc, oldBitmap);
            if (dib != IntPtr.Zero) Win32.DeleteObject(dib);
            Gdi.DeleteDC(hdc);
        }
        return coverage;
    }

    /// <summary>Creates and selects the icon font (Segoe Fluent Icons on Windows 11, Segoe MDL2 Assets on Windows 10).</summary>
    private static IntPtr CreateIconFont(IntPtr hdc, int emPixels, out IntPtr oldFont)
    {
        if (_iconFontFace is not null)
        {
            IntPtr cached = CreateFont(_iconFontFace, emPixels);
            oldFont = Gdi.SelectObject(hdc, cached);
            return cached;
        }

        char* buffer = stackalloc char[64];
        foreach (string face in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
        {
            IntPtr font = CreateFont(face, emPixels);
            if (font == IntPtr.Zero) continue;
            IntPtr previous = Gdi.SelectObject(hdc, font);
            buffer[0] = '\0';
            string actual = Gdi.GetTextFaceW(hdc, 64, buffer) > 0 ? new string(buffer) : string.Empty;
            if (string.Equals(actual, face, StringComparison.OrdinalIgnoreCase))
            {
                _iconFontFace = face;
                oldFont = previous;
                return font;
            }
            Gdi.SelectObject(hdc, previous);
            Win32.DeleteObject(font);
        }

        // Neither icon font is installed (very old Windows 10): Segoe MDL2 Assets ships with every supported build,
        // so this only happens on stripped images. Fall back to it anyway; the font mapper picks a substitute.
        _iconFontFace = "Segoe MDL2 Assets";
        IntPtr fallback = CreateFont(_iconFontFace, emPixels);
        oldFont = Gdi.SelectObject(hdc, fallback);
        return fallback;
    }

    private static IntPtr CreateFont(string face, int emPixels)
    {
        fixed (char* name = face)
        {
            return Gdi.CreateFontW(-emPixels, 0, 0, 0, Gdi.FW_NORMAL, 0, 0, 0, Gdi.DEFAULT_CHARSET, Gdi.OUT_TT_PRECIS,
                Gdi.CLIP_DEFAULT_PRECIS, Gdi.ANTIALIASED_QUALITY, Gdi.DEFAULT_PITCH, name);
        }
    }

    /// <summary>Analytic shapes in a 0..256 design space (same geometry as assets/icon.svg), sampled at big×big.</summary>
    private static byte[] RenderShapeCoverage(BuiltInShape shape, int big)
    {
        var canvas = new ShapeCanvas(big);
        switch (shape)
        {
            case BuiltInShape.Waveform:
            {
                // Seven rounded bars, an audio-waveform silhouette.
                ReadOnlySpan<double> heights = stackalloc double[] { 0.34, 0.66, 0.48, 1.0, 0.58, 0.80, 0.40 };
                const double barWidth = 22, gap = 12, total = 7 * barWidth + 6 * gap;
                double x0 = 128 - total / 2;
                for (int i = 0; i < heights.Length; i++)
                {
                    double h = 200 * heights[i];
                    canvas.FillRoundRect(x0 + i * (barWidth + gap), 128 - h / 2, barWidth, h, barWidth / 2, 255);
                }
                break;
            }
            case BuiltInShape.Logo:
            default:
            {
                // Monochrome FineTune logo: three slider tracks (30% ink), filled lower parts and knobs with a hole.
                // Design-space content spans x 34..222 so the logo fills the small tray square.
                ReadOnlySpan<double> knobY = stackalloc double[] { 148, 94, 124 };
                ReadOnlySpan<double> trackX = stackalloc double[] { 58, 128, 198 };
                const double trackW = 22, trackTop = 30, trackBottom = 226, knobR = 30, holeR = 10;
                for (int i = 0; i < 3; i++)
                {
                    double cx = trackX[i];
                    canvas.FillRoundRect(cx - trackW / 2, trackTop, trackW, trackBottom - trackTop, trackW / 2, 92);
                    canvas.FillRoundRect(cx - trackW / 2, knobY[i], trackW, trackBottom - knobY[i], trackW / 2, 255);
                    canvas.FillCircle(cx, knobY[i], knobR, 255);
                    canvas.ClearCircle(cx, knobY[i], holeR);
                }
                break;
            }
        }
        return canvas.Coverage;
    }

    /// <summary>Binary supersampled rasterizer (anti-aliasing comes from the 4× box-filter downsample).</summary>
    private sealed class ShapeCanvas
    {
        private const double DesignSize = 256;
        private readonly int _size;
        private readonly double _scale;

        public ShapeCanvas(int size)
        {
            _size = size;
            _scale = size / DesignSize;
            Coverage = new byte[size * size];
        }

        public byte[] Coverage { get; }

        public void FillRoundRect(double x, double y, double w, double h, double r, byte value)
        {
            r = Math.Min(r, Math.Min(w, h) / 2);
            Visit(x, y, x + w, y + h, (px, py) =>
            {
                double cx = Math.Clamp(px, x + r, x + w - r);
                double cy = Math.Clamp(py, y + r, y + h - r);
                double dx = px - cx, dy = py - cy;
                return dx * dx + dy * dy <= r * r;
            }, value, clear: false);
        }

        public void FillCircle(double cx, double cy, double r, byte value)
            => Visit(cx - r, cy - r, cx + r, cy + r, (px, py) => (px - cx) * (px - cx) + (py - cy) * (py - cy) <= r * r, value, clear: false);

        public void ClearCircle(double cx, double cy, double r)
            => Visit(cx - r, cy - r, cx + r, cy + r, (px, py) => (px - cx) * (px - cx) + (py - cy) * (py - cy) <= r * r, 0, clear: true);

        private void Visit(double left, double top, double right, double bottom, Func<double, double, bool> inside, byte value, bool clear)
        {
            int x0 = Math.Max(0, (int)Math.Floor(left * _scale));
            int y0 = Math.Max(0, (int)Math.Floor(top * _scale));
            int x1 = Math.Min(_size - 1, (int)Math.Ceiling(right * _scale));
            int y1 = Math.Min(_size - 1, (int)Math.Ceiling(bottom * _scale));
            for (int y = y0; y <= y1; y++)
            {
                double py = (y + 0.5) / _scale;
                for (int x = x0; x <= x1; x++)
                {
                    double px = (x + 0.5) / _scale;
                    if (!inside(px, py)) continue;
                    int i = y * _size + x;
                    Coverage[i] = clear ? (byte)0 : Math.Max(Coverage[i], value);
                }
            }
        }
    }

    // ------------------------------------------------------------------ context menu

    private void ShowContextMenu(POINT anchor)
    {
        if (_disposed || _menuOpen) return;
        IntPtr menu = Gdi.CreatePopupMenu();
        if (menu == IntPtr.Zero) return;
        _menuOpen = true;
        int command = 0;
        try
        {
            DarkMenuSupport.Apply(!TrayIcon.IsAppsLightTheme());
            AppendItem(menu, Gdi.MF_STRING, MenuIdOpen, "Open FineTune");
            AppendItem(menu, Gdi.MF_STRING, MenuIdSettings, "Settings…");
            AppendItem(menu, Gdi.MF_SEPARATOR, 0, null);
            AppendItem(menu, Gdi.MF_STRING, MenuIdQuit, "Quit FineTune");
            Gdi.SetMenuDefaultItem(menu, MenuIdOpen, 0);

            if (anchor.X == 0 && anchor.Y == 0) Win32.GetCursorPos(out anchor);
            IntPtr owner = _tray.Handle;
            // Required so the menu dismisses when the user clicks elsewhere (KB135788).
            Win32.SetForegroundWindow(owner);
            uint flags = Gdi.TPM_RIGHTBUTTON | Gdi.TPM_RETURNCMD | Gdi.TPM_NONOTIFY | Gdi.TPM_BOTTOMALIGN
                         | (Gdi.GetSystemMetrics(Gdi.SM_MENUDROPALIGNMENT) != 0 ? Gdi.TPM_RIGHTALIGN : Gdi.TPM_LEFTALIGN);
            command = Gdi.TrackPopupMenuEx(menu, flags, anchor.X, anchor.Y, owner, IntPtr.Zero);
            Win32.PostMessage(owner, Win32.WM_NULL, IntPtr.Zero, IntPtr.Zero);
        }
        finally
        {
            Gdi.DestroyMenu(menu);
            _menuOpen = false;
        }

        switch (command)
        {
            case MenuIdOpen:
                OpenRequested?.Invoke(this, EventArgs.Empty);
                break;
            case MenuIdSettings:
                SettingsRequested?.Invoke(this, EventArgs.Empty);
                break;
            case MenuIdQuit:
                QuitRequested?.Invoke(this, EventArgs.Empty);
                break;
        }
    }

    private static void AppendItem(IntPtr menu, uint flags, int id, string? text)
    {
        if (text is null)
        {
            Gdi.AppendMenuW(menu, flags, (nuint)id, null);
            return;
        }
        fixed (char* p = text)
        {
            Gdi.AppendMenuW(menu, flags, (nuint)id, p);
        }
    }

    /// <summary>
    /// Opts the process into dark Win32 context menus when the apps theme is dark (uxtheme ordinals 135
    /// SetPreferredAppMode / 136 FlushMenuThemes, Windows 10 1903+; the same mechanism Explorer uses).
    /// Silently does nothing on builds without these exports.
    /// </summary>
    private static class DarkMenuSupport
    {
        private static bool _resolved;
        private static delegate* unmanaged<int, int> _setPreferredAppMode;
        private static delegate* unmanaged<void> _flushMenuThemes;
        private static int _lastMode = -1;

        public static void Apply(bool dark)
        {
            if (!_resolved)
            {
                _resolved = true;
                if (Environment.OSVersion.Version.Build >= 18362 && NativeLibrary.TryLoad("uxtheme.dll", out IntPtr uxtheme))
                {
                    _setPreferredAppMode = (delegate* unmanaged<int, int>)Gdi.GetProcAddress(uxtheme, (IntPtr)135);
                    _flushMenuThemes = (delegate* unmanaged<void>)Gdi.GetProcAddress(uxtheme, (IntPtr)136);
                }
            }
            if (_setPreferredAppMode == null) return;
            int mode = dark ? 2 /* ForceDark */ : 3 /* ForceLight */;
            if (mode == _lastMode) return;
            _lastMode = mode;
            _setPreferredAppMode(mode);
            if (_flushMenuThemes != null) _flushMenuThemes();
        }
    }

    /// <summary>GDI / menu entry points not in <see cref="Win32"/> (kept private to the tray renderer).</summary>
    private static partial class Gdi
    {
        public const int TRANSPARENT = 1;
        public const int FW_NORMAL = 400;
        public const uint DEFAULT_CHARSET = 1;
        public const uint OUT_TT_PRECIS = 4;
        public const uint CLIP_DEFAULT_PRECIS = 0;
        public const uint ANTIALIASED_QUALITY = 4;
        public const uint DEFAULT_PITCH = 0;
        public const uint DT_CENTER = 0x1;
        public const uint DT_VCENTER = 0x4;
        public const uint DT_SINGLELINE = 0x20;
        public const uint DT_NOCLIP = 0x100;
        public const uint DT_NOPREFIX = 0x800;
        public const uint MF_STRING = 0x0;
        public const uint MF_SEPARATOR = 0x800;
        public const uint TPM_LEFTALIGN = 0x0;
        public const uint TPM_RIGHTBUTTON = 0x2;
        public const uint TPM_RIGHTALIGN = 0x8;
        public const uint TPM_BOTTOMALIGN = 0x20;
        public const uint TPM_NONOTIFY = 0x80;
        public const uint TPM_RETURNCMD = 0x100;
        public const int SM_MENUDROPALIGNMENT = 40;

        [LibraryImport("gdi32.dll", SetLastError = true)]
        public static partial IntPtr CreateCompatibleDC(IntPtr hdc);

        [LibraryImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool DeleteDC(IntPtr hdc);

        [LibraryImport("gdi32.dll")]
        public static partial IntPtr SelectObject(IntPtr hdc, IntPtr h);

        [LibraryImport("gdi32.dll")]
        public static partial IntPtr CreateFontW(int cHeight, int cWidth, int cEscapement, int cOrientation, int cWeight,
            uint bItalic, uint bUnderline, uint bStrikeOut, uint iCharSet, uint iOutPrecision, uint iClipPrecision,
            uint iQuality, uint iPitchAndFamily, char* pszFaceName);

        [LibraryImport("gdi32.dll")]
        public static partial int GetTextFaceW(IntPtr hdc, int c, char* lpName);

        [LibraryImport("gdi32.dll")]
        public static partial int SetBkMode(IntPtr hdc, int mode);

        [LibraryImport("gdi32.dll")]
        public static partial uint SetTextColor(IntPtr hdc, uint color);

        [LibraryImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool GdiFlush();

        [LibraryImport("user32.dll")]
        public static partial int DrawTextW(IntPtr hdc, char* lpchText, int cchText, RECT* lprc, uint format);

        [LibraryImport("user32.dll", SetLastError = true)]
        public static partial IntPtr CreatePopupMenu();

        [LibraryImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool AppendMenuW(IntPtr hMenu, uint uFlags, nuint uIDNewItem, char* lpNewItem);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool SetMenuDefaultItem(IntPtr hMenu, uint uItem, uint fByPos);

        [LibraryImport("user32.dll", SetLastError = true)]
        public static partial int TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool DestroyMenu(IntPtr hMenu);

        [LibraryImport("user32.dll")]
        public static partial int GetSystemMetrics(int nIndex);

        [LibraryImport("kernel32.dll")]
        public static partial IntPtr GetProcAddress(IntPtr hModule, IntPtr ordinal);
    }
}
