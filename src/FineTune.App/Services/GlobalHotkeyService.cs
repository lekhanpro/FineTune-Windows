// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using FineTune.Interop;
using FineTune.Models;

namespace FineTune.Services;

/// <summary>
/// Registers the <see cref="ShortcutsRegistry"/> bindings as system-wide hotkeys (RegisterHotKey with MOD_NOREPEAT)
/// on a dedicated thread that owns a message-only window, and forwards WM_HOTKEY to
/// <see cref="ShortcutsRegistry.Invoke"/> on the UI thread.
/// Key-repeat for App Volume Up/Down: while the hotkey's key (and modifiers) stay held, repeats fire after
/// 450 ms and then every 60 ms (<see cref="ShortcutsRegistry.KeyRepeatInitialDelay"/> / <see cref="ShortcutsRegistry.KeyRepeatInterval"/>).
/// </summary>
public sealed unsafe class GlobalHotkeyService : IDisposable
{
    private const string WindowClassName = "FineTune.GlobalHotkeyWindow";
    private const uint WM_APP_REREGISTER = Win32.WM_APP + 1;
    private const uint WM_APP_SHUTDOWN = Win32.WM_APP + 2;

    private static readonly ConcurrentDictionary<IntPtr, GlobalHotkeyService> Windows = new();

    private readonly ShortcutsRegistry _registry;
    private readonly IDispatcher _dispatcher;
    private readonly object _gate = new();
    private readonly Dictionary<int, (ShortcutAction Action, KeyBinding Binding)> _registered = new();
    private readonly ManualResetEventSlim _ready = new(false);
    private Thread? _thread;
    private IntPtr _hwnd;
    private uint _threadId;
    private Timer? _repeatTimer;
    private (ShortcutAction Action, KeyBinding Binding)? _held;
    private IReadOnlyList<ShortcutAction> _failures = Array.Empty<ShortcutAction>();
    private bool _suspended;
    private List<KeyValuePair<ShortcutAction, KeyBinding>> _snapshot = new();
    private bool _disposed;

    public GlobalHotkeyService(ShortcutsRegistry registry, IDispatcher dispatcher)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _registry.BindingsChanged += OnBindingsChanged;
    }

    /// <summary>Actions whose binding could not be registered (already taken by another application).</summary>
    public IReadOnlyList<ShortcutAction> RegistrationFailures
    {
        get { lock (_gate) return _failures; }
    }

    /// <summary>Raised on the UI thread after (re)registration.</summary>
    public event EventHandler? RegistrationChanged;

    public bool IsRunning => _hwnd != IntPtr.Zero;

    /// <summary>Starts the hotkey thread and registers all bindings.</summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_thread is not null) return;
        TakeSnapshot();
        _thread = new Thread(ThreadMain) { IsBackground = true, Name = "FineTune Hotkeys" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(5));
    }

    /// <summary>Temporarily unregisters every hotkey (while the Settings recorder captures keys).</summary>
    public void Suspend()
    {
        _suspended = true;
        RequestReregister();
    }

    public void Resume()
    {
        _suspended = false;
        RequestReregister();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _registry.BindingsChanged -= OnBindingsChanged;
        StopRepeat();
        if (_hwnd != IntPtr.Zero) Win32.PostMessage(_hwnd, WM_APP_SHUTDOWN, IntPtr.Zero, IntPtr.Zero);
        _thread?.Join(TimeSpan.FromSeconds(2));
        _thread = null;
        _ready.Dispose();
    }

    private void OnBindingsChanged(object? sender, EventArgs e)
    {
        TakeSnapshot();
        RequestReregister();
    }

    /// <summary>Copies the bindings on the UI thread (the registry is not thread-safe).</summary>
    private void TakeSnapshot()
    {
        var copy = _registry.Bindings.ToList();
        lock (_gate) _snapshot = copy;
    }

    private void RequestReregister()
    {
        if (_hwnd != IntPtr.Zero) Win32.PostMessage(_hwnd, WM_APP_REREGISTER, IntPtr.Zero, IntPtr.Zero);
    }

    // ------------------------------------------------------------------ hotkey thread

    private void ThreadMain()
    {
        _threadId = Win32.GetCurrentThreadId();
        IntPtr hInstance = Win32.GetModuleHandle(null);
        fixed (char* className = WindowClassName)
        {
            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &WndProc,
                hInstance = hInstance,
                lpszClassName = className,
            };
            Win32.RegisterClassEx(&wc); // fails harmlessly if already registered by a previous instance of the service
        }

        _hwnd = Win32.CreateWindowEx(0, WindowClassName, "FineTune Hotkeys", 0, 0, 0, 0, 0, Win32.HWND_MESSAGE, IntPtr.Zero, hInstance, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
        {
            _ready.Set();
            return;
        }
        Windows[_hwnd] = this;
        RegisterAll();
        _ready.Set();

        while (Win32.GetMessage(out MSG msg, IntPtr.Zero, 0, 0) > 0)
        {
            Win32.TranslateMessage(msg);
            Win32.DispatchMessage(msg);
        }

        UnregisterAll();
        Windows.TryRemove(_hwnd, out _);
        Win32.DestroyWindow(_hwnd);
        _hwnd = IntPtr.Zero;
    }

    [UnmanagedCallersOnly]
    private static IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (Windows.TryGetValue(hwnd, out var self))
            {
                switch (msg)
                {
                    case Win32.WM_HOTKEY:
                        self.OnHotkey((int)wParam);
                        return IntPtr.Zero;
                    case WM_APP_REREGISTER:
                        self.RegisterAll();
                        return IntPtr.Zero;
                    case WM_APP_SHUTDOWN:
                        Win32.PostQuitMessage(0);
                        return IntPtr.Zero;
                }
            }
        }
        catch
        {
            // Never unwind into user32.
        }
        return Win32.DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private void RegisterAll()
    {
        UnregisterAll();
        var failures = new List<ShortcutAction>();
        if (!_suspended && !_disposed)
        {
            int id = 1;
            List<KeyValuePair<ShortcutAction, KeyBinding>> bindings;
            lock (_gate) bindings = _snapshot;
            foreach (var kv in bindings)
            {
                var binding = kv.Value;
                if (!binding.IsValid) continue;
                uint mods = ToWin32Modifiers(binding.Modifiers) | Win32.MOD_NOREPEAT;
                if (Win32.RegisterHotKey(_hwnd, id, mods, (uint)binding.VirtualKey))
                {
                    lock (_gate) _registered[id] = (kv.Key, binding);
                }
                else
                {
                    failures.Add(kv.Key);
                }
                id++;
            }
        }
        lock (_gate) _failures = failures;
        _dispatcher.Post(() => RegistrationChanged?.Invoke(this, EventArgs.Empty));
    }

    private void UnregisterAll()
    {
        StopRepeat();
        List<int> ids;
        lock (_gate)
        {
            ids = _registered.Keys.ToList();
            _registered.Clear();
        }
        foreach (int id in ids) Win32.UnregisterHotKey(_hwnd, id);
    }

    private void OnHotkey(int id)
    {
        (ShortcutAction Action, KeyBinding Binding) entry;
        lock (_gate)
        {
            if (!_registered.TryGetValue(id, out entry)) return;
        }
        var action = entry.Action;
        _dispatcher.Post(() => _registry.Invoke(action, isRepeat: false));
        if (action.SupportsKeyRepeat()) StartRepeat(entry);
    }

    // ------------------------------------------------------------------ key repeat (450 ms, then 60 ms)

    private void StartRepeat((ShortcutAction Action, KeyBinding Binding) entry)
    {
        lock (_gate)
        {
            _repeatTimer?.Dispose();
            _held = entry;
            _repeatTimer = new Timer(OnRepeatTick, null, ShortcutsRegistry.KeyRepeatInitialDelay, ShortcutsRegistry.KeyRepeatInterval);
        }
    }

    private void StopRepeat()
    {
        lock (_gate)
        {
            _repeatTimer?.Dispose();
            _repeatTimer = null;
            _held = null;
        }
    }

    private void OnRepeatTick(object? state)
    {
        (ShortcutAction Action, KeyBinding Binding)? held;
        lock (_gate) held = _held;
        if (held is null || _disposed) return;
        if (!IsStillHeld(held.Value.Binding))
        {
            StopRepeat();
            return;
        }
        var action = held.Value.Action;
        _dispatcher.Post(() => _registry.Invoke(action, isRepeat: true));
    }

    private static bool IsStillHeld(KeyBinding binding)
    {
        if (!Win32.IsKeyDown(binding.VirtualKey)) return false;
        var m = binding.Modifiers;
        if (m.HasFlag(HotkeyModifiers.Control) && !Win32.IsKeyDown(Win32.VK_CONTROL)) return false;
        if (m.HasFlag(HotkeyModifiers.Alt) && !Win32.IsKeyDown(Win32.VK_MENU)) return false;
        if (m.HasFlag(HotkeyModifiers.Shift) && !Win32.IsKeyDown(Win32.VK_SHIFT)) return false;
        if (m.HasFlag(HotkeyModifiers.Windows) && !Win32.IsKeyDown(Win32.VK_LWIN) && !Win32.IsKeyDown(Win32.VK_RWIN)) return false;
        return true;
    }

    public static uint ToWin32Modifiers(HotkeyModifiers modifiers)
    {
        uint m = 0;
        if (modifiers.HasFlag(HotkeyModifiers.Alt)) m |= Win32.MOD_ALT;
        if (modifiers.HasFlag(HotkeyModifiers.Control)) m |= Win32.MOD_CONTROL;
        if (modifiers.HasFlag(HotkeyModifiers.Shift)) m |= Win32.MOD_SHIFT;
        if (modifiers.HasFlag(HotkeyModifiers.Windows)) m |= Win32.MOD_WIN;
        return m;
    }
}
