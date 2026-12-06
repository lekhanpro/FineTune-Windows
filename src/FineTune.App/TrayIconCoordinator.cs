// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using FineTune.DesignSystem;
using FineTune.Interop;
using FineTune.Material;
using FineTune.Material.ColorScience;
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
/// <item>device-glyph flash for <see cref="FlashDuration"/> (1.1 s = HUD hide delay, upstream parity) on default output
///   switches and media-key presses (<see cref="FlashDevice"/>); the Device style falls back to the first output in
///   priority order when the default device is unavailable;</item>
/// <item>left click → <see cref="LeftClicked"/> (toggle popup); right click → Material-styled Win32 context menu
///   (see <see cref="ShowContextMenu"/>): Open FineTune, Jam Room, Scenes ▸, Sleep timer ▸, Settings…, Quit FineTune.</item>
/// </list>
/// The context menu stays a native Win32 menu (a XAML menu would need a window; Win32 menus are fully keyboard and
/// Narrator accessible): it follows the FineTune Theme setting (light / dark), is filled with the M3
/// <c>surfaceContainer</c> colour of the current seed, and carries 20 dp Material Symbols Rounded icons tinted
/// <c>onSurfaceVariant</c> (<c>primary</c> for live states). Windows contrast themes keep the system menu colours.
/// Create, use and dispose on the UI thread (the hidden window's messages are pumped by the WinUI message loop).
/// </summary>
public sealed unsafe partial class TrayIconCoordinator : IDisposable
{
    /// <summary>Device-glyph flash length (upstream <c>flashDuration</c> = HUD auto-hide delay).</summary>
    public static readonly TimeSpan FlashDuration = HudStyleExtensions.AutoHideDelay;

    private const int MenuIdOpen = 1;
    private const int MenuIdSettings = 2;
    private const int MenuIdQuit = 3;
    private const int MenuIdJamRoom = 4;
    private const int MenuIdJamStop = 5;
    private const int MenuIdSceneClear = 6;
    private const int MenuIdSleepCancel = 7;
    private const int MenuIdSleepExtend = 8;
    private const int MenuIdSleepPresetBase = 100;
    private const int MenuIdSceneBase = 1000;
    private const int MaxMenuScenes = 30;
    private const string SymbolsFontFile = "MaterialSymbolsRounded.ttf";
    private const string SymbolsFontFace = "Material Symbols Rounded";
    private const int Supersample = 4;
    private const int MaxTooltipLength = 127;

    private static readonly (byte R, byte G, byte B) DarkTaskbarInk = (0xFF, 0xFF, 0xFF);
    private static readonly (byte R, byte G, byte B) LightTaskbarInk = (0x1C, 0x1C, 0x1C);
    private static string? _iconFontFace;
    private static int _symbolsFontState; // 0 = not tried, 1 = loaded, -1 = unavailable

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

    /// <summary>Context menu "Jam Room…" (open the pop-out Jam Room window).</summary>
    public event EventHandler? JamRoomRequested;

    /// <summary>Scenes listed in the context menu (null = no Scenes submenu).</summary>
    public SceneManager? Scenes { get; set; }

    /// <summary>Sleep timer driven from the context menu (null = no Sleep timer submenu).</summary>
    public SleepTimerService? SleepTimer { get; set; }

    /// <summary>Jam Room state shown in the context menu (null = the Jam Room item has no state / stop entry).</summary>
    public JamRoomService? JamRoom { get; set; }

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
        _coordinator.OutputDevices.CollectionChanged += OnOutputDevicesChanged;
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
        _flashTimer.Change(FlashDuration, Timeout.InfiniteTimeSpan);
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
            _coordinator.OutputDevices.CollectionChanged -= OnOutputDevicesChanged;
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

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        // Priority order / hidden devices / icon overrides can change the fallback device.
        ObserveDefaultDevice();
        Render(force: false);
    }

    private void OnOutputDevicesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        ObserveDefaultDevice();
        Render(force: false);
    }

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

    /// <summary>
    /// Device shown by the Device style / flash (upstream <c>MenuBarDeviceIconResolver</c>): the default output device,
    /// else the first visible output in priority order, else none (neutral speaker glyph).
    /// </summary>
    private AudioDevice? ResolveIconDevice()
    {
        return _coordinator.DefaultOutputDevice ?? _coordinator.GetVisibleDevices(DataFlow.Render).FirstOrDefault();
    }

    private void ObserveDefaultDevice()
    {
        var device = ResolveIconDevice();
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

    /// <summary>
    /// GDI text rendering of an icon-font glyph (white on black) into a big×big coverage map: Segoe Fluent Icons (tray
    /// icon) or the face given in <paramref name="face"/> (Material Symbols for the context menu).
    /// </summary>
    private static byte[] RenderGlyphCoverage(string glyph, int big, string? face = null)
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

            if (face is null)
            {
                font = CreateIconFont(hdc, big, out oldFont);
            }
            else
            {
                font = CreateFont(face, big);
                if (font == IntPtr.Zero) throw new Win32Exception("CreateFontW failed for " + face);
                oldFont = Gdi.SelectObject(hdc, font);
            }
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

    /// <summary>Colours of one context-menu showing (M3 roles resolved for the FineTune theme).</summary>
    private readonly record struct MenuPalette(bool Dark, bool HighContrast, uint BackgroundColorRef,
        (byte R, byte G, byte B) Icon, (byte R, byte G, byte B) Accent, bool HasColors);

    /// <summary>GDI objects and command actions owned by one open context menu.</summary>
    private sealed class MenuSession : IDisposable
    {
        public MenuSession(MenuPalette palette, int iconSize)
        {
            Palette = palette;
            IconSize = iconSize;
        }

        public MenuPalette Palette { get; }

        public int IconSize { get; }

        public Dictionary<int, Action> Actions { get; } = new();

        public List<IntPtr> GdiObjects { get; } = new();

        public void Dispose()
        {
            foreach (IntPtr handle in GdiObjects) Win32.DeleteObject(handle);
            GdiObjects.Clear();
        }
    }

    /// <summary>
    /// Right-click menu (Windows-only extra, docs/parity/shell.md §3/§9), native Win32 so it is keyboard (mnemonics,
    /// arrows, Esc) and Narrator accessible:
    /// <c>Open FineTune</c> (default) · <c>Jam Room…</c> (+ <c>Stop Jam Room</c> while live) · <c>Scenes ▸</c> (radio list,
    /// clear) · <c>Sleep timer ▸</c> (remaining time, +15 min, turn off, presets) · <c>Settings…</c> · <c>Quit FineTune</c>.
    /// </summary>
    private void ShowContextMenu(POINT anchor)
    {
        if (_disposed || _menuOpen) return;
        IntPtr menu = Gdi.CreatePopupMenu();
        if (menu == IntPtr.Zero) return;
        _menuOpen = true;
        int command = 0;
        using var session = new MenuSession(ResolveMenuPalette(), Math.Clamp(_tray.GetIconPixelSize(), 16, 64));
        try
        {
            DarkMenuSupport.Apply(session.Palette.Dark);
            BuildContextMenu(menu, session);
            if (session.Palette.HasColors && !session.Palette.HighContrast) ApplyMenuBackground(menu, session);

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
            Gdi.DestroyMenu(menu); // also destroys the attached submenus
            _menuOpen = false;
        }

        if (command == 0 || _disposed || !session.Actions.TryGetValue(command, out Action? action)) return;
        try
        {
            action();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException)
        {
            Program.Log("Tray menu command " + command.ToString(CultureInfo.InvariantCulture) + " failed: " + ex.Message);
        }
    }

    private void BuildContextMenu(IntPtr menu, MenuSession session)
    {
        AddMenuItem(menu, session, MenuIdOpen, "&Open FineTune", MaterialSymbols.Tune,
            () => OpenRequested?.Invoke(this, EventArgs.Empty), isDefault: true);

        var jam = JamRoom;
        string jamState = jam?.State switch
        {
            JamRoomState.Starting => "Starting",
            JamRoomState.Live => "Live",
            JamRoomState.Recording => "Recording",
            JamRoomState.Error => "Error",
            _ => string.Empty,
        };
        bool jamActive = jam is { CanStop: true };
        AddMenuItem(menu, session, MenuIdJamRoom, "&Jam Room…" + (jamState.Length > 0 ? "\t" + jamState : string.Empty),
            MaterialSymbols.Piano, () => JamRoomRequested?.Invoke(this, EventArgs.Empty), accent: jamActive);
        if (jam is not null && jamActive)
        {
            AddMenuItem(menu, session, MenuIdJamStop, "S&top Jam Room", MaterialSymbols.Stop, jam.Stop);
        }

        if (Scenes is not null || SleepTimer is not null) AddSeparator(menu);
        if (Scenes is { } scenes) BuildScenesMenu(menu, session, scenes);
        if (SleepTimer is { } sleep) BuildSleepTimerMenu(menu, session, sleep);

        AddSeparator(menu);
        AddMenuItem(menu, session, MenuIdSettings, "&Settings…", MaterialSymbols.Settings,
            () => SettingsRequested?.Invoke(this, EventArgs.Empty));
        AddMenuItem(menu, session, MenuIdQuit, "&Quit FineTune", MaterialSymbols.PowerSettingsNew,
            () => QuitRequested?.Invoke(this, EventArgs.Empty));
        Gdi.SetMenuDefaultItem(menu, MenuIdOpen, 0);
    }

    private static void BuildScenesMenu(IntPtr menu, MenuSession session, SceneManager scenes)
    {
        IntPtr sub = Gdi.CreatePopupMenu();
        if (sub == IntPtr.Zero) return;
        string? activeId = scenes.ActiveSceneId;
        string? activeName = null;
        if (scenes.Scenes.Count == 0)
        {
            AddInfoItem(sub, session, "No scenes yet — save one from the popup", MaterialSymbols.Info);
        }
        else
        {
            int index = 0;
            foreach (Scene scene in scenes.Scenes.Take(MaxMenuScenes))
            {
                string id = scene.Id;
                bool active = string.Equals(id, activeId, StringComparison.Ordinal);
                if (active) activeName = scene.Name;
                AddRadioItem(sub, session, MenuIdSceneBase + index, EscapeMnemonics(scene.Name), active,
                    () => scenes.ApplyScene(id));
                index++;
            }
            if (activeId is not null)
            {
                AddSeparator(sub);
                AddMenuItem(sub, session, MenuIdSceneClear, "C&lear active scene", MaterialSymbols.Close, scenes.ClearActiveScene);
            }
        }
        AddSubMenu(menu, session, sub, "S&cenes" + (activeName is null ? string.Empty : "\t" + EscapeMnemonics(activeName)),
            MaterialSymbols.LibraryMusic, accent: activeName is not null);
    }

    private static void BuildSleepTimerMenu(IntPtr menu, MenuSession session, SleepTimerService sleep)
    {
        IntPtr sub = Gdi.CreatePopupMenu();
        if (sub == IntPtr.Zero) return;
        bool active = sleep.IsActive;
        string remaining = active ? sleep.State.RemainingLabel : string.Empty;
        if (active)
        {
            AddInfoItem(sub, session, "Ends in " + remaining, MaterialSymbols.Timer);
            AddMenuItem(sub, session, MenuIdSleepExtend, "&Add 15 minutes", MaterialSymbols.Add,
                () => sleep.Extend(TimeSpan.FromMinutes(15)));
            AddMenuItem(sub, session, MenuIdSleepCancel, "&Turn off", MaterialSymbols.TimerOff, sleep.Cancel);
            AddSeparator(sub);
        }
        int index = 0;
        foreach (int minutes in SleepTimerService.PresetMinutes)
        {
            int m = minutes;
            AddRadioItem(sub, session, MenuIdSleepPresetBase + index, FormatMinutes(m), isChecked: false,
                () => sleep.StartMinutes(m));
            index++;
        }
        AddSubMenu(menu, session, sub, "S&leep timer" + (active ? "\t" + remaining : string.Empty), MaterialSymbols.Bedtime,
            accent: active);
    }

    /// <summary>"15 minutes", "1 hour", "1 hour 30 minutes".</summary>
    internal static string FormatMinutes(int minutes)
    {
        var c = CultureInfo.CurrentCulture;
        if (minutes < 60) return minutes.ToString(c) + (minutes == 1 ? " minute" : " minutes");
        int hours = minutes / 60, rest = minutes % 60;
        string h = hours.ToString(c) + (hours == 1 ? " hour" : " hours");
        return rest == 0 ? h : h + " " + rest.ToString(c) + (rest == 1 ? " minute" : " minutes");
    }

    private static string EscapeMnemonics(string text) => text.Replace("&", "&&", StringComparison.Ordinal);

    /// <summary>Theme of the menu: the FineTune Theme setting (System = Windows apps theme) and the M3 seed colours.</summary>
    private MenuPalette ResolveMenuPalette()
    {
        bool dark = _settings.AppSettings.Appearance switch
        {
            AppearanceMode.Light => false,
            AppearanceMode.Dark => true,
            _ => !TrayIcon.IsAppsLightTheme(),
        };
        var theme = ThemeService.Current;
        bool highContrast = theme.IsHighContrast;
        if (theme.LightScheme is null || theme.DarkScheme is null)
        {
            // ThemeService not started (App starts it before the tray exists): neutral icons, system menu colours.
            (byte, byte, byte) neutral = dark ? ((byte)0xCA, (byte)0xC4, (byte)0xD0) : ((byte)0x49, (byte)0x45, (byte)0x4F);
            return new MenuPalette(dark, highContrast, 0, neutral, neutral, HasColors: false);
        }
        Windows.UI.Color bg = theme.GetColor(MaterialColorRole.SurfaceContainer, dark);
        Windows.UI.Color icon = theme.GetColor(MaterialColorRole.OnSurfaceVariant, dark);
        Windows.UI.Color accent = theme.GetColor(MaterialColorRole.Primary, dark);
        uint colorRef = bg.R | ((uint)bg.G << 8) | ((uint)bg.B << 16);
        return new MenuPalette(dark, highContrast, colorRef, (icon.R, icon.G, icon.B), (accent.R, accent.G, accent.B), HasColors: true);
    }

    private static void ApplyMenuBackground(IntPtr menu, MenuSession session)
    {
        IntPtr brush = Gdi.CreateSolidBrush(session.Palette.BackgroundColorRef);
        if (brush == IntPtr.Zero) return;
        session.GdiObjects.Add(brush);
        var info = new MENUINFO
        {
            cbSize = (uint)sizeof(MENUINFO),
            fMask = Gdi.MIM_BACKGROUND | Gdi.MIM_APPLYTOSUBMENUS,
            hbrBack = brush,
        };
        Gdi.SetMenuInfo(menu, &info);
    }

    private static void AddMenuItem(IntPtr menu, MenuSession session, int id, string text, string? glyph, Action action,
        bool isDefault = false, bool accent = false)
    {
        session.Actions[id] = action;
        InsertItem(menu, session, id, text, glyph, Gdi.MFT_STRING, isDefault ? Gdi.MFS_DEFAULT : 0, IntPtr.Zero, accent);
    }

    private static void AddRadioItem(IntPtr menu, MenuSession session, int id, string text, bool isChecked, Action action)
    {
        session.Actions[id] = action;
        // Radio items show the check bullet in the gutter instead of an icon.
        InsertItem(menu, session, id, text, glyph: null, Gdi.MFT_STRING | Gdi.MFT_RADIOCHECK, isChecked ? Gdi.MFS_CHECKED : 0,
            IntPtr.Zero, accent: false);
    }

    /// <summary>Disabled status row (Narrator still reads it).</summary>
    private static void AddInfoItem(IntPtr menu, MenuSession session, string text, string? glyph)
        => InsertItem(menu, session, 0, text, glyph, Gdi.MFT_STRING, Gdi.MFS_DISABLED, IntPtr.Zero, accent: false);

    private static void AddSubMenu(IntPtr menu, MenuSession session, IntPtr sub, string text, string? glyph, bool accent)
        => InsertItem(menu, session, 0, text, glyph, Gdi.MFT_STRING, 0, sub, accent);

    private static void AddSeparator(IntPtr menu)
    {
        var item = new MENUITEMINFOW
        {
            cbSize = (uint)sizeof(MENUITEMINFOW),
            fMask = Gdi.MIIM_FTYPE,
            fType = Gdi.MFT_SEPARATOR,
        };
        Gdi.InsertMenuItemW(menu, (uint)Math.Max(0, Gdi.GetMenuItemCount(menu)), 1, &item);
    }

    private static void InsertItem(IntPtr menu, MenuSession session, int id, string text, string? glyph, uint type, uint state,
        IntPtr subMenu, bool accent)
    {
        IntPtr bitmap = IntPtr.Zero;
        if (glyph is not null)
        {
            bitmap = CreateMenuBitmap(glyph, session.IconSize, accent ? session.Palette.Accent : session.Palette.Icon);
            if (bitmap != IntPtr.Zero) session.GdiObjects.Add(bitmap);
        }
        fixed (char* p = text)
        {
            var item = new MENUITEMINFOW
            {
                cbSize = (uint)sizeof(MENUITEMINFOW),
                fMask = Gdi.MIIM_FTYPE | Gdi.MIIM_STRING | Gdi.MIIM_STATE | Gdi.MIIM_ID
                        | (subMenu != IntPtr.Zero ? Gdi.MIIM_SUBMENU : 0) | (bitmap != IntPtr.Zero ? Gdi.MIIM_BITMAP : 0),
                fType = type,
                fState = state,
                wID = (uint)id,
                hSubMenu = subMenu,
                dwTypeData = p,
                cch = (uint)text.Length,
                hbmpItem = bitmap,
            };
            Gdi.InsertMenuItemW(menu, (uint)Math.Max(0, Gdi.GetMenuItemCount(menu)), 1, &item);
        }
    }

    /// <summary>
    /// 32-bpp premultiplied top-down DIB of a Material Symbols Rounded glyph (FILL 0, wght 400) tinted with
    /// <paramref name="color"/>, <paramref name="size"/> px square (the tray's small-icon size = 16 dp × DPI). Returns
    /// zero when the bundled font is unavailable (the item is then text-only).
    /// </summary>
    private static IntPtr CreateMenuBitmap(string glyph, int size, (byte R, byte G, byte B) color)
    {
        if (!EnsureSymbolsFont()) return IntPtr.Zero;
        byte[] coverage;
        try
        {
            coverage = RenderGlyphCoverage(glyph, size * Supersample, SymbolsFontFace);
        }
        catch (Exception ex) when (ex is Win32Exception or ExternalException)
        {
            Program.Log("Tray menu icon rendering failed: " + ex.Message);
            return IntPtr.Zero;
        }

        var bih = new BITMAPINFOHEADER
        {
            biSize = (uint)sizeof(BITMAPINFOHEADER),
            biWidth = size,
            biHeight = -size, // top-down
            biPlanes = 1,
            biBitCount = 32,
            biCompression = Win32.BI_RGB,
        };
        void* bits;
        IntPtr bitmap = Win32.CreateDIBSection(IntPtr.Zero, &bih, Win32.DIB_RGB_COLORS, &bits, IntPtr.Zero, 0);
        if (bitmap == IntPtr.Zero) return IntPtr.Zero;
        if (bits == null)
        {
            Win32.DeleteObject(bitmap);
            return IntPtr.Zero;
        }

        int big = size * Supersample;
        const int samples = Supersample * Supersample;
        byte* p = (byte*)bits;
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
                int alpha = (sum + samples / 2) / samples;
                int o = (y * size + x) * 4;
                // Premultiplied alpha (menus blend 32-bpp item bitmaps with AlphaBlend semantics).
                p[o] = (byte)((color.B * alpha + 127) / 255);
                p[o + 1] = (byte)((color.G * alpha + 127) / 255);
                p[o + 2] = (byte)((color.R * alpha + 127) / 255);
                p[o + 3] = (byte)alpha;
            }
        }
        return bitmap;
    }

    /// <summary>Loads the bundled Material Symbols Rounded font privately for GDI (once) and verifies GDI picks it.</summary>
    private static bool EnsureSymbolsFont()
    {
        if (_symbolsFontState != 0) return _symbolsFontState > 0;
        _symbolsFontState = -1;
        string path = Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts", SymbolsFontFile);
        if (!File.Exists(path))
        {
            Program.Log("Tray menu icons disabled: " + path + " is missing.");
            return false;
        }
        fixed (char* name = path)
        {
            if (Gdi.AddFontResourceExW(name, Gdi.FR_PRIVATE, IntPtr.Zero) <= 0)
            {
                Program.Log("Tray menu icons disabled: AddFontResourceEx failed for " + path + ".");
                return false;
            }
        }

        IntPtr hdc = Gdi.CreateCompatibleDC(IntPtr.Zero);
        if (hdc == IntPtr.Zero) return false;
        IntPtr font = CreateFont(SymbolsFontFace, 32);
        try
        {
            if (font == IntPtr.Zero) return false;
            IntPtr previous = Gdi.SelectObject(hdc, font);
            char* buffer = stackalloc char[64];
            buffer[0] = '\0';
            string actual = Gdi.GetTextFaceW(hdc, 64, buffer) > 0 ? new string(buffer) : string.Empty;
            Gdi.SelectObject(hdc, previous);
            if (!string.Equals(actual, SymbolsFontFace, StringComparison.OrdinalIgnoreCase))
            {
                Program.Log("Tray menu icons disabled: GDI resolved '" + SymbolsFontFace + "' to '" + actual + "'.");
                return false;
            }
            _symbolsFontState = 1;
            return true;
        }
        finally
        {
            if (font != IntPtr.Zero) Win32.DeleteObject(font);
            Gdi.DeleteDC(hdc);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MENUITEMINFOW
    {
        public uint cbSize;
        public uint fMask;
        public uint fType;
        public uint fState;
        public uint wID;
        public IntPtr hSubMenu;
        public IntPtr hbmpChecked;
        public IntPtr hbmpUnchecked;
        public nuint dwItemData;
        public char* dwTypeData;
        public uint cch;
        public IntPtr hbmpItem;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MENUINFO
    {
        public uint cbSize;
        public uint fMask;
        public uint dwStyle;
        public uint cyMax;
        public IntPtr hbrBack;
        public uint dwContextHelpID;
        public nuint dwMenuData;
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
        public const uint MFT_STRING = 0x0;
        public const uint MFT_RADIOCHECK = 0x200;
        public const uint MFT_SEPARATOR = 0x800;
        public const uint MFS_DISABLED = 0x3;
        public const uint MFS_CHECKED = 0x8;
        public const uint MFS_DEFAULT = 0x1000;
        public const uint MIIM_STATE = 0x1;
        public const uint MIIM_ID = 0x2;
        public const uint MIIM_SUBMENU = 0x4;
        public const uint MIIM_STRING = 0x40;
        public const uint MIIM_BITMAP = 0x80;
        public const uint MIIM_FTYPE = 0x100;
        public const uint MIM_BACKGROUND = 0x2;
        public const uint MIM_APPLYTOSUBMENUS = 0x80000000;
        public const uint FR_PRIVATE = 0x10;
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
        public static partial int InsertMenuItemW(IntPtr hmenu, uint item, int fByPosition, MENUITEMINFOW* lpmi);

        [LibraryImport("user32.dll")]
        public static partial int GetMenuItemCount(IntPtr hMenu);

        [LibraryImport("user32.dll", SetLastError = true)]
        public static partial int SetMenuInfo(IntPtr hmenu, MENUINFO* lpcmi);

        [LibraryImport("gdi32.dll")]
        public static partial IntPtr CreateSolidBrush(uint color);

        [LibraryImport("gdi32.dll")]
        public static partial int AddFontResourceExW(char* name, uint fl, IntPtr res);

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
