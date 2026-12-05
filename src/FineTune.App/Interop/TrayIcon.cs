// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace FineTune.Interop;

/// <summary>Click on the tray icon. <see cref="Anchor"/> is the screen point (physical pixels) supplied by the shell.</summary>
public sealed class TrayIconClickEventArgs : EventArgs
{
    public TrayIconClickEventArgs(POINT anchor, RECT? iconBounds)
    {
        Anchor = anchor;
        IconBounds = iconBounds;
    }

    public POINT Anchor { get; }

    /// <summary>Icon rectangle (Shell_NotifyIconGetRect), null when unavailable (e.g. in the overflow flyout).</summary>
    public RECT? IconBounds { get; }
}

/// <summary>
/// Own NOTIFYICONDATAW tray icon (no H.NotifyIcon). Creates a hidden message window on the CALLING thread
/// (create it on the WinUI UI thread — its message loop dispatches our window's messages), uses
/// NOTIFYICON_VERSION_4 semantics, re-adds itself when Explorer restarts ("TaskbarCreated"), and reports
/// theme / DPI / session / power notifications the shell needs.
/// </summary>
public sealed unsafe class TrayIcon : IDisposable
{
    private const string WindowClassName = "FineTune.TrayIconWindow";
    private const uint CallbackMessage = Win32.WM_APP + 0x10;
    private const uint IconId = 1;

    private static readonly ConcurrentDictionary<IntPtr, TrayIcon> Instances = new();
    private static readonly uint TaskbarCreatedMessage = Win32.RegisterWindowMessage("TaskbarCreated");
    private static bool _classRegistered;

    private IntPtr _hwnd;
    private IntPtr _icon;
    private string _tooltip = "FineTune";
    private bool _added;
    private bool _disposed;

    public TrayIcon()
    {
        EnsureClass();
        _hwnd = Win32.CreateWindowEx(0, WindowClassName, "FineTune Tray", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, Win32.GetModuleHandle(null), IntPtr.Zero);
        if (_hwnd == IntPtr.Zero) throw new InvalidOperationException("Could not create the tray message window (error " + Marshal.GetLastWin32Error() + ").");
        Instances[_hwnd] = this;
        Win32.WTSRegisterSessionNotification(_hwnd, 0);
    }

    /// <summary>The hidden window that receives tray / session / power messages.</summary>
    public IntPtr Handle => _hwnd;

    public bool IsVisible => _added;

    /// <summary>Left click or keyboard select (toggle the popup).</summary>
    public event EventHandler<TrayIconClickEventArgs>? Invoked;

    /// <summary>Right click / context-menu key (show the Quit / Settings menu).</summary>
    public event EventHandler<TrayIconClickEventArgs>? ContextMenuRequested;

    /// <summary>Taskbar light/dark theme or accent changed (WM_SETTINGCHANGE "ImmersiveColorSet").</summary>
    public event EventHandler? ThemeChanged;

    /// <summary>Monitor / DPI configuration changed: re-render the icon at the new size.</summary>
    public event EventHandler? DisplayChanged;

    /// <summary>Explorer restarted and the icon was re-added.</summary>
    public event EventHandler? Recreated;

    /// <summary>WM_QUERYENDSESSION / WM_ENDSESSION: flush settings and restore redirected apps NOW.</summary>
    public event EventHandler? SessionEnding;

    /// <summary>Resumed from sleep (PBT_APMRESUMEAUTOMATIC).</summary>
    public event EventHandler? PowerResumed;

    /// <summary>Workstation unlocked (WTS_SESSION_UNLOCK).</summary>
    public event EventHandler? SessionUnlocked;

    /// <summary>Adds the icon to the notification area.</summary>
    public bool Show()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_added) return true;
        var data = CreateData(Win32.NIF_MESSAGE | Win32.NIF_ICON | Win32.NIF_TIP | Win32.NIF_SHOWTIP);
        _added = Win32.Shell_NotifyIcon(Win32.NIM_ADD, &data);
        if (_added)
        {
            data.uTimeoutOrVersion = Win32.NOTIFYICON_VERSION_4;
            Win32.Shell_NotifyIcon(Win32.NIM_SETVERSION, &data);
        }
        return _added;
    }

    public void Hide()
    {
        if (!_added) return;
        var data = CreateData(0);
        Win32.Shell_NotifyIcon(Win32.NIM_DELETE, &data);
        _added = false;
    }

    /// <summary>
    /// Replaces the icon. The tray keeps its own copy; ownership of <paramref name="hIcon"/> transfers to this
    /// object (the previous icon is destroyed).
    /// </summary>
    public void SetIcon(IntPtr hIcon)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        IntPtr old = _icon;
        _icon = hIcon;
        if (_added)
        {
            var data = CreateData(Win32.NIF_ICON);
            Win32.Shell_NotifyIcon(Win32.NIM_MODIFY, &data);
        }
        if (old != IntPtr.Zero && old != hIcon) Win32.DestroyIcon(old);
    }

    public void SetTooltip(string tooltip)
    {
        _tooltip = string.IsNullOrWhiteSpace(tooltip) ? "FineTune" : tooltip;
        if (!_added) return;
        var data = CreateData(Win32.NIF_TIP | Win32.NIF_SHOWTIP);
        Win32.Shell_NotifyIcon(Win32.NIM_MODIFY, &data);
    }

    /// <summary>Moves keyboard focus back to the icon (after the popup closes via keyboard).</summary>
    public void SetFocus()
    {
        if (!_added) return;
        var data = CreateData(0);
        Win32.Shell_NotifyIcon(Win32.NIM_SETFOCUS, &data);
    }

    public RECT? GetIconBounds() => _added ? Win32.GetTrayIconRect(_hwnd, IconId) : null;

    /// <summary>Recommended small-icon pixel size for the tray at the current DPI (16 @ 96 DPI).</summary>
    public int GetIconPixelSize()
    {
        uint dpi = Win32.GetDpiForWindow(_hwnd);
        if (dpi == 0) dpi = 96;
        return (int)Math.Round(16 * dpi / 96.0);
    }

    /// <summary>True when the taskbar uses the light theme (HKCU …\Themes\Personalize\SystemUsesLightTheme = 1).</summary>
    public static bool IsTaskbarLightTheme()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", writable: false);
        return key?.GetValue("SystemUsesLightTheme") is int v && v != 0;
    }

    /// <summary>True when apps use the light theme (AppsUseLightTheme = 1, default when absent).</summary>
    public static bool IsAppsLightTheme()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", writable: false);
        return key?.GetValue("AppsUseLightTheme") is not int v || v != 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Hide();
        if (_icon != IntPtr.Zero)
        {
            Win32.DestroyIcon(_icon);
            _icon = IntPtr.Zero;
        }
        if (_hwnd != IntPtr.Zero)
        {
            Win32.WTSUnRegisterSessionNotification(_hwnd);
            Instances.TryRemove(_hwnd, out _);
            Win32.DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }
    }

    private NOTIFYICONDATAW CreateData(uint flags)
    {
        var data = NOTIFYICONDATAW.Create(_hwnd, IconId);
        data.uFlags = flags;
        data.uCallbackMessage = CallbackMessage;
        data.hIcon = _icon;
        data.SetTip(_tooltip);
        return data;
    }

    private static void EnsureClass()
    {
        if (_classRegistered) return;
        fixed (char* name = WindowClassName)
        {
            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &WndProc,
                hInstance = Win32.GetModuleHandle(null),
                lpszClassName = name,
            };
            Win32.RegisterClassEx(&wc);
        }
        _classRegistered = true;
    }

    [UnmanagedCallersOnly]
    private static IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (Instances.TryGetValue(hwnd, out var self) && self.HandleMessage(msg, wParam, lParam, out IntPtr result))
            {
                return result;
            }
        }
        catch
        {
            // Never unwind into user32.
        }
        return Win32.DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private bool HandleMessage(uint msg, IntPtr wParam, IntPtr lParam, out IntPtr result)
    {
        result = IntPtr.Zero;
        if (msg == CallbackMessage)
        {
            uint evt = (uint)(lParam.ToInt64() & 0xFFFF);
            var anchor = new POINT((short)(wParam.ToInt64() & 0xFFFF), (short)((wParam.ToInt64() >> 16) & 0xFFFF));
            switch (evt)
            {
                case Win32.NIN_SELECT:
                case Win32.NIN_KEYSELECT:
                    Invoked?.Invoke(this, new TrayIconClickEventArgs(anchor, GetIconBounds()));
                    return true;
                case Win32.WM_CONTEXTMENU:
                    ContextMenuRequested?.Invoke(this, new TrayIconClickEventArgs(anchor, GetIconBounds()));
                    return true;
            }
            return true;
        }
        if (TaskbarCreatedMessage != 0 && msg == TaskbarCreatedMessage)
        {
            _added = false;
            Show();
            Recreated?.Invoke(this, EventArgs.Empty);
            return true;
        }
        switch (msg)
        {
            case Win32.WM_SETTINGCHANGE:
            {
                string? area = lParam == IntPtr.Zero ? null : Marshal.PtrToStringUni(lParam);
                if (area is null || area == "ImmersiveColorSet") ThemeChanged?.Invoke(this, EventArgs.Empty);
                return false;
            }
            case Win32.WM_DISPLAYCHANGE:
            case Win32.WM_DPICHANGED:
                DisplayChanged?.Invoke(this, EventArgs.Empty);
                return false;
            case Win32.WM_QUERYENDSESSION:
                SessionEnding?.Invoke(this, EventArgs.Empty);
                result = new IntPtr(1); // allow the session to end
                return true;
            case Win32.WM_ENDSESSION:
                if (wParam != IntPtr.Zero) SessionEnding?.Invoke(this, EventArgs.Empty);
                return true;
            case Win32.WM_POWERBROADCAST:
                if (wParam.ToInt64() == Win32.PBT_APMRESUMEAUTOMATIC) PowerResumed?.Invoke(this, EventArgs.Empty);
                result = new IntPtr(1);
                return true;
            case Win32.WM_WTSSESSION_CHANGE:
                if (wParam.ToInt64() == Win32.WTS_SESSION_UNLOCK) SessionUnlocked?.Invoke(this, EventArgs.Empty);
                return false;
        }
        return false;
    }
}
