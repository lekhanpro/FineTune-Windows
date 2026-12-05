// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;

namespace FineTune.Services;

public sealed class ShortcutInvokedEventArgs : EventArgs
{
    public ShortcutInvokedEventArgs(ShortcutAction action, bool isRepeat)
    {
        Action = action;
        IsRepeat = isRepeat;
    }

    public ShortcutAction Action { get; }
    public bool IsRepeat { get; }
}

/// <summary>
/// The 4 recordable global shortcuts (persisted in appSettings.customShortcuts) plus the key-repeat
/// and volume-step semantics as data. GlobalHotkeyService (App) registers the bindings with RegisterHotKey
/// and calls <see cref="Invoke"/>; the shell routes <see cref="ActionInvoked"/> to
/// AudioEngineCoordinator.ExecuteShortcut.
/// </summary>
public sealed class ShortcutsRegistry
{
    /// <summary>Delay before the first repeat while a repeatable hotkey is held.</summary>
    public static readonly TimeSpan KeyRepeatInitialDelay = TimeSpan.FromMilliseconds(450);

    /// <summary>Interval between subsequent repeats.</summary>
    public static readonly TimeSpan KeyRepeatInterval = TimeSpan.FromMilliseconds(60);

    private readonly SettingsManager? _settings;
    private readonly Dictionary<ShortcutAction, KeyBinding> _bindings = new();

    public ShortcutsRegistry(SettingsManager? settings = null)
    {
        _settings = settings;
        Reload();
    }

    public IReadOnlyDictionary<ShortcutAction, KeyBinding> Bindings => _bindings;

    public event EventHandler? BindingsChanged;

    public event EventHandler<ShortcutInvokedEventArgs>? ActionInvoked;

    /// <summary>Re-reads bindings from settings (after Reset All Settings).</summary>
    public void Reload()
    {
        _bindings.Clear();
        if (_settings is not null)
        {
            foreach (var kv in _settings.AppSettings.CustomShortcuts)
            {
                var action = ShortcutActionExtensions.FromKey(kv.Key);
                if (action is not null && kv.Value is not null && kv.Value.IsValid) _bindings[action.Value] = kv.Value;
            }
        }
        BindingsChanged?.Invoke(this, EventArgs.Empty);
    }

    public KeyBinding? GetBinding(ShortcutAction action) => _bindings.TryGetValue(action, out var b) ? b : null;

    public ShortcutAction? FindAction(KeyBinding binding)
    {
        foreach (var kv in _bindings)
        {
            if (kv.Value == binding) return kv.Key;
        }
        return null;
    }

    /// <summary>
    /// Assigns a binding. If another action already used the same keys it is cleared and returned
    /// (so the recorder can tell the user). Throws for invalid bindings.
    /// </summary>
    public ShortcutAction? SetBinding(ShortcutAction action, KeyBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        if (!binding.IsValid) throw new ArgumentException($"Invalid shortcut '{binding.DisplayString}'. Use at least one modifier.", nameof(binding));
        ShortcutAction? displaced = null;
        foreach (var kv in _bindings.ToList())
        {
            if (kv.Key != action && kv.Value == binding)
            {
                _bindings.Remove(kv.Key);
                displaced = kv.Key;
            }
        }
        _bindings[action] = binding;
        Persist();
        return displaced;
    }

    public void ClearBinding(ShortcutAction action)
    {
        if (_bindings.Remove(action)) Persist();
    }

    public void ClearAll()
    {
        if (_bindings.Count == 0) return;
        _bindings.Clear();
        Persist();
    }

    /// <summary>Called by the hotkey service. Repeats are dropped for actions without key-repeat support.</summary>
    public bool Invoke(ShortcutAction action, bool isRepeat = false)
    {
        if (isRepeat && !action.SupportsKeyRepeat()) return false;
        ActionInvoked?.Invoke(this, new ShortcutInvokedEventArgs(action, isRepeat));
        return true;
    }

    /// <summary>How many repeat events should have fired after holding a repeatable key for <paramref name="heldFor"/>
    /// (0 before 450 ms, then 1 + one per 60 ms).</summary>
    public static int RepeatCountAfter(TimeSpan heldFor)
    {
        if (heldFor < KeyRepeatInitialDelay) return 0;
        return 1 + (int)((heldFor - KeyRepeatInitialDelay).Ticks / KeyRepeatInterval.Ticks);
    }

    /// <summary>Delay until the next repeat given how many repeats already fired.</summary>
    public static TimeSpan NextRepeatDelay(int repeatsFired) => repeatsFired <= 0 ? KeyRepeatInitialDelay : KeyRepeatInterval;

    /// <summary>
    /// Volume semantics for the app actions: Up = step up and auto-unmute; Down = step down and auto-mute at ≤ 0.001;
    /// MuteToggle flips mute. TogglePopup leaves the state unchanged.
    /// </summary>
    public static VolumeState ApplyVolumeStep(VolumeState current, ShortcutAction action, VolumeHotkeyStep step) => action switch
    {
        ShortcutAction.FrontmostAppVolumeUp => current.Stepped(+1, step.Fraction()),
        ShortcutAction.FrontmostAppVolumeDown => current.Stepped(-1, step.Fraction()),
        ShortcutAction.FrontmostAppMuteToggle => current.WithMuteToggled(),
        _ => current,
    };

    private void Persist()
    {
        var snapshot = _bindings.ToDictionary(kv => kv.Key.Key(), kv => kv.Value, StringComparer.OrdinalIgnoreCase);
        _settings?.Update(s => s.AppSettings.CustomShortcuts = new Dictionary<string, KeyBinding>(snapshot, StringComparer.OrdinalIgnoreCase));
        BindingsChanged?.Invoke(this, EventArgs.Empty);
    }
}
