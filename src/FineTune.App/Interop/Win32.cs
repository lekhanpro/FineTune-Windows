// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace FineTune.Interop;

[StructLayout(LayoutKind.Sequential)]
public struct RECT
{
    public int Left, Top, Right, Bottom;

    public RECT(int left, int top, int right, int bottom)
    {
        Left = left; Top = top; Right = right; Bottom = bottom;
    }

    public readonly int Width => Right - Left;
    public readonly int Height => Bottom - Top;
    public readonly bool Contains(POINT p) => p.X >= Left && p.X < Right && p.Y >= Top && p.Y < Bottom;
    public override readonly string ToString() => $"({Left},{Top})-({Right},{Bottom})";
}

[StructLayout(LayoutKind.Sequential)]
public struct POINT
{
    public int X, Y;

    public POINT(int x, int y)
    {
        X = x; Y = y;
    }
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct NOTIFYICONDATAW
{
    public uint cbSize;
    public IntPtr hWnd;
    public uint uID;
    public uint uFlags;
    public uint uCallbackMessage;
    public IntPtr hIcon;
    public fixed char szTip[128];
    public uint dwState;
    public uint dwStateMask;
    public fixed char szInfo[256];
    public uint uTimeoutOrVersion;
    public fixed char szInfoTitle[64];
    public uint dwInfoFlags;
    public Guid guidItem;
    public IntPtr hBalloonIcon;

    public static NOTIFYICONDATAW Create(IntPtr hwnd, uint id)
    {
        var d = new NOTIFYICONDATAW { cbSize = (uint)sizeof(NOTIFYICONDATAW), hWnd = hwnd, uID = id };
        return d;
    }

    /// <summary>Copies <paramref name="text"/> (truncated) into szTip.</summary>
    public void SetTip(string? text)
    {
        fixed (char* p = szTip) Win32.CopyToFixed(p, 128, text);
    }

    public void SetInfo(string? title, string? text)
    {
        fixed (char* p = szInfoTitle) Win32.CopyToFixed(p, 64, title);
        fixed (char* p = szInfo) Win32.CopyToFixed(p, 256, text);
    }
}

[StructLayout(LayoutKind.Sequential)]
public struct NOTIFYICONIDENTIFIER
{
    public uint cbSize;
    public IntPtr hWnd;
    public uint uID;
    public Guid guidItem;
}

[StructLayout(LayoutKind.Sequential)]
public struct MONITORINFO
{
    public uint cbSize;
    public RECT rcMonitor;
    public RECT rcWork;
    public uint dwFlags;
}

[StructLayout(LayoutKind.Sequential)]
public struct APPBARDATA
{
    public uint cbSize;
    public IntPtr hWnd;
    public uint uCallbackMessage;
    public uint uEdge;
    public RECT rc;
    public IntPtr lParam;
}

[StructLayout(LayoutKind.Sequential)]
public struct ICONINFO
{
    public int fIcon;
    public uint xHotspot;
    public uint yHotspot;
    public IntPtr hbmMask;
    public IntPtr hbmColor;
}

[StructLayout(LayoutKind.Sequential)]
public struct BITMAPINFOHEADER
{
    public uint biSize;
    public int biWidth;
    public int biHeight;
    public ushort biPlanes;
    public ushort biBitCount;
    public uint biCompression;
    public uint biSizeImage;
    public int biXPelsPerMeter;
    public int biYPelsPerMeter;
    public uint biClrUsed;
    public uint biClrImportant;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct SHFILEINFOW
{
    public IntPtr hIcon;
    public int iIcon;
    public uint dwAttributes;
    public fixed char szDisplayName[260];
    public fixed char szTypeName[80];
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct PROCESSENTRY32W
{
    public uint dwSize;
    public uint cntUsage;
    public uint th32ProcessID;
    public UIntPtr th32DefaultHeapID;
    public uint th32ModuleID;
    public uint cntThreads;
    public uint th32ParentProcessID;
    public int pcPriClassBase;
    public uint dwFlags;
    public fixed char szExeFile[260];
}

[StructLayout(LayoutKind.Sequential)]
public struct MSG
{
    public IntPtr hwnd;
    public uint message;
    public IntPtr wParam;
    public IntPtr lParam;
    public uint time;
    public POINT pt;
    public uint lPrivate;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct WNDCLASSEXW
{
    public uint cbSize;
    public uint style;
    public delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr> lpfnWndProc;
    public int cbClsExtra;
    public int cbWndExtra;
    public IntPtr hInstance;
    public IntPtr hIcon;
    public IntPtr hCursor;
    public IntPtr hbrBackground;
    public char* lpszMenuName;
    public char* lpszClassName;
    public IntPtr hIconSm;
}

/// <summary>SHQueryUserNotificationState results.</summary>
public enum QueryUserNotificationState
{
    NotPresent = 1,
    Busy = 2,
    RunningD3DFullScreen = 3,
    PresentationMode = 4,
    AcceptsNotifications = 5,
    QuietTime = 6,
    App = 7,
}

/// <summary>DWMWA_WINDOW_CORNER_PREFERENCE values.</summary>
public enum DwmWindowCornerPreference
{
    Default = 0,
    DoNotRound = 1,
    Round = 2,
    RoundSmall = 3,
}

/// <summary>Taskbar edge (ABE_*).</summary>
public enum TaskbarEdge
{
    Left = 0,
    Top = 1,
    Right = 2,
    Bottom = 3,
}

/// <summary>Win32 P/Invoke helpers used by the tray, popup, HUD, hotkeys, foreground resolution and login services.</summary>
public static unsafe partial class Win32
{
    // ---------------------------------------------------------------- constants
    public const uint WM_NULL = 0x0000;
    public const uint WM_DESTROY = 0x0002;
    public const uint WM_CLOSE = 0x0010;
    public const uint WM_QUERYENDSESSION = 0x0011;
    public const uint WM_ENDSESSION = 0x0016;
    public const uint WM_SETTINGCHANGE = 0x001A;
    public const uint WM_DISPLAYCHANGE = 0x007E;
    public const uint WM_CONTEXTMENU = 0x007B;
    public const uint WM_HOTKEY = 0x0312;
    public const uint WM_DPICHANGED = 0x02E0;
    public const uint WM_POWERBROADCAST = 0x0218;
    public const uint WM_WTSSESSION_CHANGE = 0x02B1;
    public const uint WM_LBUTTONUP = 0x0202;
    public const uint WM_RBUTTONUP = 0x0205;
    public const uint WM_MBUTTONUP = 0x0208;
    public const uint WM_LBUTTONDBLCLK = 0x0203;
    public const uint WM_MOUSEMOVE = 0x0200;
    public const uint WM_USER = 0x0400;
    public const uint WM_APP = 0x8000;
    public const uint WM_QUIT = 0x0012;

    // Shell_NotifyIcon
    public const uint NIM_ADD = 0x0;
    public const uint NIM_MODIFY = 0x1;
    public const uint NIM_DELETE = 0x2;
    public const uint NIM_SETFOCUS = 0x3;
    public const uint NIM_SETVERSION = 0x4;
    public const uint NIF_MESSAGE = 0x1;
    public const uint NIF_ICON = 0x2;
    public const uint NIF_TIP = 0x4;
    public const uint NIF_STATE = 0x8;
    public const uint NIF_INFO = 0x10;
    public const uint NIF_GUID = 0x20;
    public const uint NIF_SHOWTIP = 0x80;
    public const uint NIIF_NONE = 0x0;
    public const uint NIIF_INFO = 0x1;
    public const uint NIIF_WARNING = 0x2;
    public const uint NIIF_NOSOUND = 0x10;
    public const uint NOTIFYICON_VERSION_4 = 4;
    public const uint NIN_SELECT = WM_USER + 0;
    public const uint NIN_KEYSELECT = WM_USER + 1;
    public const uint NIN_POPUPOPEN = WM_USER + 6;
    public const uint NIN_POPUPCLOSE = WM_USER + 7;

    // Window styles
    public const int GWL_STYLE = -16;
    public const int GWL_EXSTYLE = -20;
    public const long WS_POPUP = 0x80000000L;
    public const long WS_CAPTION = 0x00C00000L;
    public const long WS_THICKFRAME = 0x00040000L;
    public const long WS_SYSMENU = 0x00080000L;
    public const long WS_MINIMIZEBOX = 0x00020000L;
    public const long WS_MAXIMIZEBOX = 0x00010000L;
    public const long WS_EX_TOPMOST = 0x00000008L;
    public const long WS_EX_TRANSPARENT = 0x00000020L;
    public const long WS_EX_TOOLWINDOW = 0x00000080L;
    public const long WS_EX_LAYERED = 0x00080000L;
    public const long WS_EX_NOACTIVATE = 0x08000000L;
    public const long WS_EX_APPWINDOW = 0x00040000L;

    // SetWindowPos
    public static readonly IntPtr HWND_TOPMOST = new(-1);
    public static readonly IntPtr HWND_NOTOPMOST = new(-2);
    public static readonly IntPtr HWND_TOP = IntPtr.Zero;
    public static readonly IntPtr HWND_MESSAGE = new(-3);
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_FRAMECHANGED = 0x0020;
    public const uint SWP_SHOWWINDOW = 0x0040;
    public const uint SWP_HIDEWINDOW = 0x0080;
    public const uint SWP_NOOWNERZORDER = 0x0200;

    // ShowWindow
    public const int SW_HIDE = 0;
    public const int SW_SHOWNORMAL = 1;
    public const int SW_SHOWMINIMIZED = 2;
    public const int SW_SHOWMAXIMIZED = 3;
    public const int SW_SHOWNOACTIVATE = 4;
    public const int SW_SHOW = 5;
    public const int SW_MINIMIZE = 6;
    public const int SW_SHOWNA = 8;
    public const int SW_RESTORE = 9;

    // DWM
    public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    public const int DWMWA_BORDER_COLOR = 34;
    public const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    public const uint DWMWA_COLOR_NONE = 0xFFFFFFFE;

    // Hotkeys
    public const uint MOD_ALT = 0x1;
    public const uint MOD_CONTROL = 0x2;
    public const uint MOD_SHIFT = 0x4;
    public const uint MOD_WIN = 0x8;
    public const uint MOD_NOREPEAT = 0x4000;
    public const int VK_SHIFT = 0x10;
    public const int VK_CONTROL = 0x11;
    public const int VK_MENU = 0x12;
    public const int VK_LWIN = 0x5B;
    public const int VK_RWIN = 0x5C;

    // Monitors / appbar
    public const uint MONITOR_DEFAULTTONULL = 0;
    public const uint MONITOR_DEFAULTTOPRIMARY = 1;
    public const uint MONITOR_DEFAULTTONEAREST = 2;
    public const uint ABM_GETSTATE = 0x4;
    public const uint ABM_GETTASKBARPOS = 0x5;
    public const uint ABS_AUTOHIDE = 0x1;
    public const int MDT_EFFECTIVE_DPI = 0;

    // Processes
    public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    public const uint TH32CS_SNAPPROCESS = 0x2;
    public const int APPMODEL_ERROR_NO_APPLICATION = 15703;
    public const int ERROR_INSUFFICIENT_BUFFER = 122;
    public const uint GA_ROOT = 2;
    public const uint GA_ROOTOWNER = 3;
    public const uint GW_OWNER = 4;
    public const uint ASFW_ANY = 0xFFFFFFFF;

    // Icons / GDI
    public const uint SHGFI_ICON = 0x100;
    public const uint SHGFI_LARGEICON = 0x0;
    public const uint SHGFI_SMALLICON = 0x1;
    public const uint BI_RGB = 0;
    public const uint DIB_RGB_COLORS = 0;

    // Power / session
    public const int PBT_APMSUSPEND = 0x4;
    public const int PBT_APMRESUMEAUTOMATIC = 0x12;
    public const int WTS_SESSION_LOCK = 0x7;
    public const int WTS_SESSION_UNLOCK = 0x8;

    /// <summary>HKCU Run key used by "Launch at Login".</summary>
    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    // ---------------------------------------------------------------- shell / tray
    [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool Shell_NotifyIcon(uint dwMessage, NOTIFYICONDATAW* lpData);

    [LibraryImport("shell32.dll")]
    public static partial int Shell_NotifyIconGetRect(NOTIFYICONIDENTIFIER* identifier, RECT* iconLocation);

    [LibraryImport("shell32.dll")]
    public static partial int SHQueryUserNotificationState(out QueryUserNotificationState state);

    [LibraryImport("shell32.dll")]
    public static partial UIntPtr SHAppBarMessage(uint dwMessage, APPBARDATA* pData);

    [LibraryImport("shell32.dll", EntryPoint = "SHGetFileInfoW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, SHFILEINFOW* psfi, uint cbFileInfo, uint uFlags);

    [LibraryImport("shell32.dll", EntryPoint = "ExtractIconExW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint ExtractIconEx(string lpszFile, int nIconIndex, IntPtr* phiconLarge, IntPtr* phiconSmall, uint nIcons);

    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint RegisterWindowMessage(string lpString);

    // ---------------------------------------------------------------- DWM
    [LibraryImport("dwmapi.dll")]
    public static partial int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, void* pvAttribute, int cbAttribute);

    // ---------------------------------------------------------------- windows
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    public static partial IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    public static partial IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsWindowVisible(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsIconic(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsWindow(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetCursorPos(out POINT lpPoint);

    [LibraryImport("user32.dll")]
    public static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetForegroundWindow(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool BringWindowToTop(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AllowSetForegroundWindow(uint dwProcessId);

    [LibraryImport("user32.dll")]
    public static partial uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AttachThreadInput(uint idAttach, uint idAttachTo, [MarshalAs(UnmanagedType.Bool)] bool fAttach);

    [LibraryImport("kernel32.dll")]
    public static partial uint GetCurrentThreadId();

    [LibraryImport("user32.dll")]
    public static partial IntPtr GetShellWindow();

    [LibraryImport("user32.dll")]
    public static partial IntPtr GetDesktopWindow();

    [LibraryImport("user32.dll")]
    public static partial IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

    [LibraryImport("user32.dll")]
    public static partial IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")]
    public static partial int GetClassName(IntPtr hWnd, char* lpClassName, int nMaxCount);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW")]
    public static partial int GetWindowText(IntPtr hWnd, char* lpString, int nMaxCount);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EnumWindows(delegate* unmanaged<IntPtr, IntPtr, int> lpEnumFunc, IntPtr lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EnumChildWindows(IntPtr hWndParent, delegate* unmanaged<IntPtr, IntPtr, int> lpEnumFunc, IntPtr lParam);

    [LibraryImport("user32.dll")]
    public static partial uint GetDpiForWindow(IntPtr hwnd);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll", EntryPoint = "PostThreadMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

    // ---------------------------------------------------------------- message-only windows / loop
    [LibraryImport("user32.dll", EntryPoint = "RegisterClassExW", SetLastError = true)]
    public static partial ushort RegisterClassEx(WNDCLASSEXW* lpwcx);

    [LibraryImport("user32.dll", EntryPoint = "UnregisterClassW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnregisterClass(string lpClassName, IntPtr hInstance);

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial IntPtr CreateWindowEx(uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyWindow(IntPtr hWnd);

    [LibraryImport("user32.dll", EntryPoint = "DefWindowProcW")]
    public static partial IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll", EntryPoint = "GetMessageW")]
    public static partial int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool TranslateMessage(in MSG lpMsg);

    [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")]
    public static partial IntPtr DispatchMessage(in MSG lpMsg);

    [LibraryImport("user32.dll")]
    public static partial void PostQuitMessage(int nExitCode);

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial IntPtr GetModuleHandle(string? lpModuleName);

    // ---------------------------------------------------------------- hotkeys / keyboard
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnregisterHotKey(IntPtr hWnd, int id);

    [LibraryImport("user32.dll")]
    public static partial short GetAsyncKeyState(int vKey);

    /// <summary>True while the virtual key is physically held down.</summary>
    public static bool IsKeyDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    // ---------------------------------------------------------------- monitors
    [LibraryImport("user32.dll")]
    public static partial IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [LibraryImport("user32.dll")]
    public static partial IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [LibraryImport("shcore.dll")]
    public static partial int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    // ---------------------------------------------------------------- processes
    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseHandle(IntPtr hObject);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool QueryFullProcessImageName(IntPtr hProcess, uint dwFlags, char* lpExeName, ref uint lpdwSize);

    [LibraryImport("kernel32.dll")]
    public static partial int GetApplicationUserModelId(IntPtr hProcess, ref uint applicationUserModelIdLength, char* applicationUserModelId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    [LibraryImport("kernel32.dll", EntryPoint = "Process32FirstW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool Process32First(IntPtr hSnapshot, PROCESSENTRY32W* lppe);

    [LibraryImport("kernel32.dll", EntryPoint = "Process32NextW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool Process32Next(IntPtr hSnapshot, PROCESSENTRY32W* lppe);

    // ---------------------------------------------------------------- icons / GDI
    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial IntPtr CreateIconIndirect(ICONINFO* piconinfo);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyIcon(IntPtr hIcon);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);

    [LibraryImport("gdi32.dll")]
    public static partial IntPtr CreateBitmap(int nWidth, int nHeight, uint nPlanes, uint nBitCount, void* lpBits);

    [LibraryImport("gdi32.dll")]
    public static partial IntPtr CreateDIBSection(IntPtr hdc, BITMAPINFOHEADER* pbmi, uint usage, void** ppvBits, IntPtr hSection, uint offset);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DeleteObject(IntPtr ho);

    [LibraryImport("gdi32.dll")]
    public static partial int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint cLines, void* lpvBits, BITMAPINFOHEADER* lpbmi, uint usage);

    [LibraryImport("user32.dll")]
    public static partial IntPtr GetDC(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    public static partial int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    // ---------------------------------------------------------------- session notifications
    [LibraryImport("wtsapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool WTSRegisterSessionNotification(IntPtr hWnd, uint dwFlags);

    [LibraryImport("wtsapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool WTSUnRegisterSessionNotification(IntPtr hWnd);

    // ================================================================ helpers

    /// <summary>Copies a string into a fixed char buffer (NUL-terminated, truncated).</summary>
    public static void CopyToFixed(char* destination, int capacity, string? text)
    {
        if (capacity <= 0) return;
        var span = new Span<char>(destination, capacity);
        span.Clear();
        if (string.IsNullOrEmpty(text)) return;
        int n = Math.Min(text.Length, capacity - 1);
        text.AsSpan(0, n).CopyTo(span);
    }

    // ---- window styles ----

    public static long GetExtendedStyle(IntPtr hwnd) => GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();

    /// <summary>Adds / removes extended styles and refreshes the frame.</summary>
    public static void SetExtendedStyle(IntPtr hwnd, long add, long remove = 0)
    {
        long ex = GetExtendedStyle(hwnd);
        long updated = (ex | add) & ~remove;
        if (updated == ex) return;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(updated));
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    public static void SetStyle(IntPtr hwnd, long add, long remove = 0)
    {
        long st = GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64();
        long updated = (st | add) & ~remove;
        if (updated == st) return;
        SetWindowLongPtr(hwnd, GWL_STYLE, new IntPtr(updated));
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    /// <summary>HUD: WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE (+ WS_EX_TRANSPARENT | WS_EX_LAYERED when click-through).</summary>
    public static void MakeHudWindow(IntPtr hwnd, bool clickThrough)
    {
        long add = WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE;
        if (clickThrough) add |= WS_EX_TRANSPARENT | WS_EX_LAYERED;
        SetExtendedStyle(hwnd, add, WS_EX_APPWINDOW | (clickThrough ? 0 : WS_EX_TRANSPARENT));
        SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    /// <summary>Tray popup: tool window (no taskbar button), no caption / resize frame.</summary>
    public static void MakePopupWindow(IntPtr hwnd)
    {
        SetStyle(hwnd, WS_POPUP, WS_CAPTION | WS_THICKFRAME | WS_SYSMENU | WS_MINIMIZEBOX | WS_MAXIMIZEBOX);
        SetExtendedStyle(hwnd, WS_EX_TOOLWINDOW, WS_EX_APPWINDOW);
    }

    public static void SetTopmost(IntPtr hwnd, bool topmost)
        => SetWindowPos(hwnd, topmost ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

    /// <summary>Shows without activating (HUD).</summary>
    public static void ShowNoActivate(IntPtr hwnd)
    {
        ShowWindow(hwnd, SW_SHOWNA);
        SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    // ---- DWM ----

    /// <summary>DWMWA_WINDOW_CORNER_PREFERENCE (Windows 11; returns false on Windows 10).</summary>
    public static bool SetCornerPreference(IntPtr hwnd, DwmWindowCornerPreference preference)
    {
        int value = (int)preference;
        return DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, &value, sizeof(int)) >= 0;
    }

    public static bool SetImmersiveDarkMode(IntPtr hwnd, bool dark)
    {
        int value = dark ? 1 : 0;
        return DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, &value, sizeof(int)) >= 0;
    }

    /// <summary>COLORREF 0x00BBGGRR, or <see cref="DWMWA_COLOR_NONE"/> to hide the border.</summary>
    public static bool SetBorderColor(IntPtr hwnd, uint colorRef)
    {
        uint value = colorRef;
        return DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, &value, sizeof(uint)) >= 0;
    }

    // ---- tray ----

    /// <summary>Screen rectangle of a tray icon (null when it cannot be determined, e.g. overflow hidden).</summary>
    public static RECT? GetTrayIconRect(IntPtr hwnd, uint id)
    {
        var ident = new NOTIFYICONIDENTIFIER { cbSize = (uint)sizeof(NOTIFYICONIDENTIFIER), hWnd = hwnd, uID = id };
        RECT rc;
        return Shell_NotifyIconGetRect(&ident, &rc) >= 0 ? rc : null;
    }

    // ---- monitors / taskbar ----

    public static MONITORINFO? GetMonitorInfoForPoint(POINT pt)
    {
        var mon = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
        return GetMonitorInfoFor(mon);
    }

    public static MONITORINFO? GetMonitorInfoForWindow(IntPtr hwnd)
    {
        var mon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        return GetMonitorInfoFor(mon);
    }

    public static MONITORINFO? GetMonitorInfoFor(IntPtr hmonitor)
    {
        if (hmonitor == IntPtr.Zero) return null;
        var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        return GetMonitorInfo(hmonitor, ref info) ? info : null;
    }

    /// <summary>Effective DPI scale (1.0 = 96 DPI) of the monitor containing <paramref name="pt"/>.</summary>
    public static double GetScaleForPoint(POINT pt)
    {
        var mon = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
        return GetDpiForMonitor(mon, MDT_EFFECTIVE_DPI, out uint dpiX, out _) >= 0 && dpiX > 0 ? dpiX / 96.0 : 1.0;
    }

    /// <summary>Primary taskbar rectangle and edge (ABM_GETTASKBARPOS).</summary>
    public static (RECT Bounds, TaskbarEdge Edge, bool AutoHide)? GetTaskbarInfo()
    {
        var data = new APPBARDATA { cbSize = (uint)sizeof(APPBARDATA) };
        if (SHAppBarMessage(ABM_GETTASKBARPOS, &data) == UIntPtr.Zero) return null;
        var state = new APPBARDATA { cbSize = (uint)sizeof(APPBARDATA) };
        bool autoHide = ((ulong)SHAppBarMessage(ABM_GETSTATE, &state) & ABS_AUTOHIDE) != 0;
        return (data.rc, (TaskbarEdge)Math.Clamp((int)data.uEdge, 0, 3), autoHide);
    }

    // ---- fullscreen detection ----

    /// <summary>
    /// True when a fullscreen game / video / presentation is in the foreground: SHQueryUserNotificationState
    /// (QUNS_BUSY, QUNS_RUNNING_D3D_FULL_SCREEN, QUNS_PRESENTATION_MODE) or the foreground window covers its monitor.
    /// The desktop / shell windows and <paramref name="ignoreWindow"/> (FineTune's popup) are ignored.
    /// </summary>
    public static bool IsFullscreenAppActive(IntPtr ignoreWindow = default)
    {
        if (SHQueryUserNotificationState(out var state) >= 0 &&
            state is QueryUserNotificationState.Busy or QueryUserNotificationState.RunningD3DFullScreen or QueryUserNotificationState.PresentationMode)
        {
            return true;
        }

        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == ignoreWindow || fg == GetShellWindow() || fg == GetDesktopWindow()) return false;
        string cls = GetWindowClassName(fg);
        if (cls is "WorkerW" or "Progman" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;
        if (!GetWindowRect(fg, out var rc)) return false;
        var info = GetMonitorInfoForWindow(fg);
        if (info is null) return false;
        var m = info.Value.rcMonitor;
        return rc.Left <= m.Left && rc.Top <= m.Top && rc.Right >= m.Right && rc.Bottom >= m.Bottom;
    }

    public static string GetWindowClassName(IntPtr hwnd)
    {
        char* buffer = stackalloc char[256];
        int n = GetClassName(hwnd, buffer, 256);
        return n > 0 ? new string(buffer, 0, n) : string.Empty;
    }

    public static string GetWindowTitle(IntPtr hwnd)
    {
        char* buffer = stackalloc char[512];
        int n = GetWindowText(hwnd, buffer, 512);
        return n > 0 ? new string(buffer, 0, n) : string.Empty;
    }

    // ---- processes ----

    public static uint GetWindowProcessId(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out uint pid);
        return pid;
    }

    /// <summary>Full image path of a process (null when access is denied or it exited).</summary>
    public static string? GetProcessImagePath(uint pid)
    {
        if (pid == 0) return null;
        IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            char* buffer = stackalloc char[1024];
            uint size = 1024;
            return QueryFullProcessImageName(h, 0, buffer, ref size) ? new string(buffer, 0, (int)size) : null;
        }
        finally
        {
            CloseHandle(h);
        }
    }

    /// <summary>AppUserModelID of a packaged process (null for classic desktop apps).</summary>
    public static string? GetProcessAumid(uint pid)
    {
        if (pid == 0) return null;
        IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            uint length = 0;
            int rc = GetApplicationUserModelId(h, ref length, null);
            if (rc != ERROR_INSUFFICIENT_BUFFER || length == 0 || length > 1024) return null;
            char* buffer = stackalloc char[(int)length];
            rc = GetApplicationUserModelId(h, ref length, buffer);
            return rc == 0 ? new string(buffer, 0, (int)Math.Max(0, length - 1)) : null;
        }
        finally
        {
            CloseHandle(h);
        }
    }

    /// <summary>Snapshot of pid → (parent pid, exe name) for every process.</summary>
    public static Dictionary<uint, (uint ParentId, string ExeName)> GetProcessTable()
    {
        var table = new Dictionary<uint, (uint, string)>();
        IntPtr snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return table;
        try
        {
            var entry = new PROCESSENTRY32W { dwSize = (uint)sizeof(PROCESSENTRY32W) };
            if (!Process32First(snap, &entry)) return table;
            do
            {
                table[entry.th32ProcessID] = (entry.th32ParentProcessID, new string(entry.szExeFile));
                entry.dwSize = (uint)sizeof(PROCESSENTRY32W);
            }
            while (Process32Next(snap, &entry));
        }
        finally
        {
            CloseHandle(snap);
        }
        return table;
    }

    /// <summary>pid followed by its ancestors (nearest first, max 16, cycle-safe).</summary>
    public static IReadOnlyList<uint> GetProcessAncestry(uint pid, Dictionary<uint, (uint ParentId, string ExeName)>? table = null)
    {
        table ??= GetProcessTable();
        var chain = new List<uint>();
        var seen = new HashSet<uint>();
        uint current = pid;
        while (current != 0 && chain.Count < 16 && seen.Add(current))
        {
            chain.Add(current);
            if (!table.TryGetValue(current, out var e)) break;
            current = e.ParentId;
        }
        return chain;
    }

    // ---- restore / activate ----

    /// <summary>Restores (if minimized) and brings a window to the foreground, working around focus-stealing rules.</summary>
    public static bool RestoreAndActivate(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return false;
        if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);
        else if (!IsWindowVisible(hwnd)) ShowWindow(hwnd, SW_SHOW);

        IntPtr fg = GetForegroundWindow();
        uint fgThread = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out _) : 0;
        uint myThread = GetCurrentThreadId();
        bool attached = fgThread != 0 && fgThread != myThread && AttachThreadInput(myThread, fgThread, true);
        try
        {
            AllowSetForegroundWindow(ASFW_ANY);
            BringWindowToTop(hwnd);
            return SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached) AttachThreadInput(myThread, fgThread, false);
        }
    }

    /// <summary>Main (top-level, visible, unowned) window of a process, falling back to any top-level window.</summary>
    public static IntPtr FindMainWindow(uint pid)
    {
        if (pid == 0) return IntPtr.Zero;
        var ctx = new FindWindowContext { Pid = pid };
        var handle = GCHandle.Alloc(ctx);
        try
        {
            EnumWindows(&EnumFindMainWindow, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }
        if (ctx.Best != IntPtr.Zero) return ctx.Best;
        try
        {
            using var p = Process.GetProcessById((int)pid);
            return p.MainWindowHandle;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return IntPtr.Zero;
        }
    }

    /// <summary>App icon click: brings the app's window to the foreground (restoring minimized windows).
    /// Tries each pid of the app's process group.</summary>
    public static bool ActivateProcessWindow(IEnumerable<uint> processIds)
    {
        foreach (var pid in processIds)
        {
            IntPtr hwnd = FindMainWindow(pid);
            if (hwnd != IntPtr.Zero && RestoreAndActivate(hwnd)) return true;
        }
        return false;
    }

    public static bool ActivateProcessWindow(uint pid) => ActivateProcessWindow(new[] { pid });

    private sealed class FindWindowContext
    {
        public uint Pid;
        public IntPtr Best;
        public IntPtr Fallback;
    }

    [UnmanagedCallersOnly]
    private static int EnumFindMainWindow(IntPtr hwnd, IntPtr lParam)
    {
        var ctx = (FindWindowContext)GCHandle.FromIntPtr(lParam).Target!;
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid != ctx.Pid) return 1;
        if (GetWindow(hwnd, GW_OWNER) == IntPtr.Zero && (IsWindowVisible(hwnd) || IsIconic(hwnd)))
        {
            long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            if ((ex & WS_EX_TOOLWINDOW) == 0)
            {
                ctx.Best = hwnd;
                return 0;
            }
        }
        if (ctx.Fallback == IntPtr.Zero) ctx.Fallback = hwnd;
        return 1;
    }

    /// <summary>UWP apps render inside ApplicationFrameHost: returns the pid of the hosted CoreWindow, or the window's own pid.</summary>
    public static uint ResolveHostedProcessId(IntPtr hwnd)
    {
        uint framePid = GetWindowProcessId(hwnd);
        if (!string.Equals(GetWindowClassName(hwnd), "ApplicationFrameWindow", StringComparison.Ordinal)) return framePid;
        var ctx = new HostedContext { FramePid = framePid };
        var handle = GCHandle.Alloc(ctx);
        try
        {
            EnumChildWindows(hwnd, &EnumHostedChild, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }
        return ctx.HostedPid != 0 ? ctx.HostedPid : framePid;
    }

    private sealed class HostedContext
    {
        public uint FramePid;
        public uint HostedPid;
    }

    [UnmanagedCallersOnly]
    private static int EnumHostedChild(IntPtr hwnd, IntPtr lParam)
    {
        var ctx = (HostedContext)GCHandle.FromIntPtr(lParam).Target!;
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid != 0 && pid != ctx.FramePid)
        {
            ctx.HostedPid = pid;
            return 0;
        }
        return 1;
    }

    // ---- icons ----

    /// <summary>
    /// Creates an HICON from 32-bpp premultiplied-or-straight BGRA pixels (top-down rows, width*4 stride).
    /// The caller owns the icon (DestroyIcon).
    /// </summary>
    public static IntPtr CreateIconFromBgra(int width, int height, ReadOnlySpan<byte> bgra)
    {
        if (width <= 0 || height <= 0 || bgra.Length < width * height * 4) throw new ArgumentException("Invalid icon pixel buffer.");
        var bih = new BITMAPINFOHEADER
        {
            biSize = (uint)sizeof(BITMAPINFOHEADER),
            biWidth = width,
            biHeight = -height, // top-down
            biPlanes = 1,
            biBitCount = 32,
            biCompression = BI_RGB,
        };
        void* bits;
        IntPtr color = CreateDIBSection(IntPtr.Zero, &bih, DIB_RGB_COLORS, &bits, IntPtr.Zero, 0);
        if (color == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateDIBSection failed");
        IntPtr mask = IntPtr.Zero;
        try
        {
            bgra[..(width * height * 4)].CopyTo(new Span<byte>(bits, width * height * 4));
            mask = CreateBitmap(width, height, 1, 1, null);
            if (mask == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateBitmap failed");
            var ii = new ICONINFO { fIcon = 1, hbmMask = mask, hbmColor = color };
            IntPtr icon = CreateIconIndirect(&ii);
            if (icon == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateIconIndirect failed");
            return icon;
        }
        finally
        {
            DeleteObject(color);
            if (mask != IntPtr.Zero) DeleteObject(mask);
        }
    }

    /// <summary>Shell icon for a file (exe). Caller owns the HICON. Returns IntPtr.Zero on failure.</summary>
    public static IntPtr GetFileIcon(string path, bool large)
    {
        var info = new SHFILEINFOW();
        IntPtr r = SHGetFileInfo(path, 0, &info, (uint)sizeof(SHFILEINFOW), SHGFI_ICON | (large ? SHGFI_LARGEICON : SHGFI_SMALLICON));
        return r == IntPtr.Zero ? IntPtr.Zero : info.hIcon;
    }

    /// <summary>
    /// Copies an HICON's color bitmap as top-down BGRA (straight alpha; icons without alpha get opaque pixels
    /// where the mask is set). Returns null on failure. Does not destroy the icon.
    /// </summary>
    public static (int Width, int Height, byte[] Bgra)? GetIconPixels(IntPtr hIcon)
    {
        if (!GetIconInfo(hIcon, out var ii)) return null;
        try
        {
            if (ii.hbmColor == IntPtr.Zero) return null;
            var bih = new BITMAPINFOHEADER { biSize = (uint)sizeof(BITMAPINFOHEADER) };
            IntPtr dc = GetDC(IntPtr.Zero);
            try
            {
                if (GetDIBits(dc, ii.hbmColor, 0, 0, null, &bih, DIB_RGB_COLORS) == 0) return null;
                int w = bih.biWidth, h = Math.Abs(bih.biHeight);
                if (w <= 0 || h <= 0 || w > 1024 || h > 1024) return null;
                var query = new BITMAPINFOHEADER
                {
                    biSize = (uint)sizeof(BITMAPINFOHEADER), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32, biCompression = BI_RGB,
                };
                var pixels = new byte[w * h * 4];
                fixed (byte* p = pixels)
                {
                    if (GetDIBits(dc, ii.hbmColor, 0, (uint)h, p, &query, DIB_RGB_COLORS) == 0) return null;
                }
                bool hasAlpha = false;
                for (int i = 3; i < pixels.Length; i += 4)
                {
                    if (pixels[i] != 0) { hasAlpha = true; break; }
                }
                if (!hasAlpha)
                {
                    for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
                }
                return (w, h, pixels);
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, dc);
            }
        }
        finally
        {
            if (ii.hbmColor != IntPtr.Zero) DeleteObject(ii.hbmColor);
            if (ii.hbmMask != IntPtr.Zero) DeleteObject(ii.hbmMask);
        }
    }

    // ---- registry Run key ----

    /// <summary>Reads HKCU\…\Run\<paramref name="valueName"/> (null when absent).</summary>
    public static string? GetRunKeyValue(string valueName)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        return key?.GetValue(valueName) as string;
    }

    /// <summary>Writes (command != null) or deletes the Run value. Returns false on access errors.</summary>
    public static bool SetRunKeyValue(string valueName, string? command)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key is null) return false;
            if (command is null) key.DeleteValue(valueName, throwOnMissingValue: false);
            else key.SetValue(valueName, command, RegistryValueKind.String);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false;
        }
    }

    /// <summary>Quotes a path for a command line ("C:\x y\FineTune.exe").</summary>
    public static string Quote(string path) => path.Contains('"') ? path : "\"" + path + "\"";
}
