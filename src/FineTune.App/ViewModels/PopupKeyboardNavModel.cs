// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using CommunityToolkit.Mvvm.ComponentModel;

namespace FineTune.ViewModels;

/// <summary>Keys the popup keyboard model understands (mapped from VirtualKey by the window).</summary>
public enum PopupNavKey
{
    Up,
    Down,
    Left,
    Right,
    Digit0,
    Digit1,
    Digit2,
    Digit3,
    Digit4,
    Digit5,
    Digit6,
    Digit7,
    Digit8,
    Digit9,
    Backspace,
    Enter,
    Space,
    Escape,
    Tab,
    M,
    Q,
}

/// <summary>Kind of a navigable popup row.</summary>
public enum NavRowKind
{
    Device,
    App,
}

/// <summary>A row the keyboard model can focus (device rows and app rows).</summary>
public interface INavigableRow
{
    NavRowKind Kind { get; }

    /// <summary>Stable key (device uid / app id) used to keep focus across list refreshes.</summary>
    string NavKey { get; }

    bool IsKeyboardFocused { get; set; }

    /// <summary>Digit-entry preview shown in the row's percentage label (null = none).</summary>
    string? DigitBuffer { get; set; }

    /// <summary>←/→: one volume step (Shift = 2×); apps use VolumeMapping, devices their tier mapping.</summary>
    void StepVolume(int direction, bool largeStep);

    /// <summary>Commits a typed percentage (0..100).</summary>
    void SetVolumePercent(int percent);

    /// <summary>M.</summary>
    void ToggleMute();
}

/// <summary>The popup surface the keyboard model drives (implemented by <see cref="TrayPopupViewModel"/>).</summary>
public interface IPopupNavHost
{
    /// <summary>Visible devices (current tab) followed by visible apps, in on-screen order.</summary>
    IReadOnlyList<INavigableRow> NavigableRows { get; }

    /// <summary>Row of the current default device of the visible tab (first-keypress wake target).</summary>
    INavigableRow? DefaultDeviceRow { get; }

    bool IsDeviceInspectorExpanded { get; }
    void CollapseDeviceInspector();

    bool IsEditMode { get; }
    void ExitEditMode();

    bool IsAnyAppEQExpanded { get; }
    void CollapseAppEQ();

    /// <summary>Enter/Space on a device row: set as default and close the popup.</summary>
    void ActivateDevice(INavigableRow row);

    /// <summary>Enter/Space on an app row: toggle its EQ panel.</summary>
    void ToggleAppEQ(INavigableRow row);

    /// <summary>Tab on a device row: Output ↔ Input.</summary>
    void ToggleTab();

    void ClosePopup();

    void Quit();
}

/// <summary>
/// Full popup keyboard navigation (spec §6 "Full Popup Keyboard Navigation"):
/// ↑/↓ move across visible devices + apps (first keypress wakes focus onto the default device; the focused row is
/// auto-scrolled to the centre); ←/→ adjust volume (Shift = 2× step); 0–9 type a percentage (Backspace deletes a
/// digit, Enter commits, Esc cancels); M toggles mute; Enter/Space activates (device → default + close,
/// app → toggle EQ); Tab toggles Output ↔ Input on device rows; layered Esc: cancel digit entry → collapse Device
/// Inspector → exit Edit Mode → collapse App EQ → close popup; Ctrl+Q quits.
/// </summary>
public sealed class PopupKeyboardNavModel : ObservableObject
{
    /// <summary>Maximum typed digits ("100").</summary>
    public const int MaxDigits = 3;

    private readonly IPopupNavHost _host;
    private string? _focusedKey;
    private NavRowKind _focusedKind;
    private string _digits = string.Empty;

    public PopupKeyboardNavModel(IPopupNavHost host)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
    }

    /// <summary>Raised when the focused row should be scrolled to the centre of the viewport.</summary>
    public event EventHandler<INavigableRow>? ScrollIntoViewRequested;

    /// <summary>Key of the focused row (null = no keyboard focus yet).</summary>
    public string? FocusedKey
    {
        get => _focusedKey;
        private set => SetProperty(ref _focusedKey, value);
    }

    /// <summary>The digits typed so far ("" when not entering a number).</summary>
    public string Digits
    {
        get => _digits;
        private set
        {
            if (SetProperty(ref _digits, value)) OnPropertyChanged(nameof(IsEnteringDigits));
        }
    }

    public bool IsEnteringDigits => _digits.Length > 0;

    /// <summary>The focused row, if it is still visible.</summary>
    public INavigableRow? FocusedRow
    {
        get
        {
            if (_focusedKey is null) return null;
            foreach (var row in _host.NavigableRows)
            {
                if (row.Kind == _focusedKind && string.Equals(row.NavKey, _focusedKey, StringComparison.OrdinalIgnoreCase)) return row;
            }
            return null;
        }
    }

    /// <summary>Handles one key press. Returns true when the key was consumed.</summary>
    public bool HandleKey(PopupNavKey key, bool shift = false, bool control = false)
    {
        if (control)
        {
            if (key == PopupNavKey.Q)
            {
                _host.Quit();
                return true;
            }
            return false;
        }

        switch (key)
        {
            case PopupNavKey.Up:
                return Move(-1);
            case PopupNavKey.Down:
                return Move(+1);
            case PopupNavKey.Left:
            case PopupNavKey.Right:
            {
                var row = EnsureFocus();
                if (row is null) return false;
                CancelDigits();
                row.StepVolume(key == PopupNavKey.Right ? +1 : -1, shift);
                return true;
            }
            case >= PopupNavKey.Digit0 and <= PopupNavKey.Digit9:
                return TypeDigit((char)('0' + (key - PopupNavKey.Digit0)));
            case PopupNavKey.Backspace:
                if (!IsEnteringDigits) return false;
                SetDigits(_digits[..^1]);
                return true;
            case PopupNavKey.Enter:
                if (IsEnteringDigits) return CommitDigits();
                return Activate();
            case PopupNavKey.Space:
                if (IsEnteringDigits) CancelDigits();
                return Activate();
            case PopupNavKey.M:
            {
                var row = EnsureFocus();
                if (row is null) return false;
                CancelDigits();
                row.ToggleMute();
                return true;
            }
            case PopupNavKey.Tab:
            {
                var row = FocusedRow;
                if (row is null || row.Kind != NavRowKind.Device) return false;
                CancelDigits();
                _host.ToggleTab();
                var target = _host.DefaultDeviceRow ?? FirstOf(NavRowKind.Device);
                if (target is not null) Focus(target);
                else ClearFocus();
                return true;
            }
            case PopupNavKey.Escape:
                return HandleEscape();
            default:
                return false;
        }
    }

    /// <summary>Layered Esc. Always consumed (the last layer closes the popup).</summary>
    public bool HandleEscape()
    {
        if (IsEnteringDigits)
        {
            CancelDigits();
            return true;
        }
        if (_host.IsDeviceInspectorExpanded)
        {
            _host.CollapseDeviceInspector();
            return true;
        }
        if (_host.IsEditMode)
        {
            _host.ExitEditMode();
            return true;
        }
        if (_host.IsAnyAppEQExpanded)
        {
            _host.CollapseAppEQ();
            return true;
        }
        _host.ClosePopup();
        return true;
    }

    /// <summary>Moves focus to <paramref name="row"/> (also used when the mouse clicks a row).</summary>
    public void Focus(INavigableRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var previous = FocusedRow;
        if (previous is not null && !ReferenceEquals(previous, row))
        {
            previous.IsKeyboardFocused = false;
            previous.DigitBuffer = null;
        }
        if (!ReferenceEquals(previous, row)) Digits = string.Empty;
        _focusedKind = row.Kind;
        FocusedKey = row.NavKey;
        row.IsKeyboardFocused = true;
        ScrollIntoViewRequested?.Invoke(this, row);
    }

    /// <summary>Drops keyboard focus (popup hidden, tab switched by mouse...).</summary>
    public void ClearFocus()
    {
        var previous = FocusedRow;
        if (previous is not null)
        {
            previous.IsKeyboardFocused = false;
            previous.DigitBuffer = null;
        }
        foreach (var row in _host.NavigableRows)
        {
            if (row.IsKeyboardFocused) row.IsKeyboardFocused = false;
            if (row.DigitBuffer is not null) row.DigitBuffer = null;
        }
        Digits = string.Empty;
        FocusedKey = null;
    }

    /// <summary>Re-applies the focus flag after the host rebuilt its row list.</summary>
    public void Resync()
    {
        if (_focusedKey is null) return;
        var row = FocusedRow;
        if (row is null)
        {
            Digits = string.Empty;
            FocusedKey = null;
            return;
        }
        foreach (var other in _host.NavigableRows)
        {
            if (!ReferenceEquals(other, row) && other.IsKeyboardFocused) other.IsKeyboardFocused = false;
        }
        row.IsKeyboardFocused = true;
        row.DigitBuffer = IsEnteringDigits ? _digits : null;
    }

    private bool Move(int delta)
    {
        var rows = _host.NavigableRows;
        if (rows.Count == 0) return false;
        CancelDigits();
        var current = FocusedRow;
        if (current is null)
        {
            // First keypress wakes focus onto the current default device.
            var wake = _host.DefaultDeviceRow ?? rows[0];
            Focus(wake);
            return true;
        }
        int index = IndexOf(rows, current);
        int next = Math.Clamp(index + delta, 0, rows.Count - 1);
        Focus(rows[next]);
        return true;
    }

    private INavigableRow? EnsureFocus()
    {
        var row = FocusedRow;
        if (row is not null) return row;
        var wake = _host.DefaultDeviceRow ?? (_host.NavigableRows.Count > 0 ? _host.NavigableRows[0] : null);
        if (wake is null) return null;
        Focus(wake);
        return wake;
    }

    private bool TypeDigit(char digit)
    {
        var row = EnsureFocus();
        if (row is null) return false;
        string next = _digits.Length >= MaxDigits ? _digits : _digits + digit;
        // Leading zeros collapse ("07" → "7"); values above 100 clamp to "100".
        next = next.TrimStart('0');
        if (next.Length == 0) next = "0";
        if (int.TryParse(next, out int value) && value > 100) next = "100";
        SetDigits(next);
        return true;
    }

    private bool CommitDigits()
    {
        var row = FocusedRow;
        string digits = _digits;
        CancelDigits();
        if (row is null || digits.Length == 0) return true;
        if (int.TryParse(digits, out int percent)) row.SetVolumePercent(Math.Clamp(percent, 0, 100));
        return true;
    }

    private void CancelDigits()
    {
        if (_digits.Length == 0) return;
        SetDigits(string.Empty);
    }

    private void SetDigits(string digits)
    {
        Digits = digits;
        var row = FocusedRow;
        if (row is not null) row.DigitBuffer = digits.Length > 0 ? digits : null;
    }

    private bool Activate()
    {
        var row = EnsureFocus();
        if (row is null) return false;
        if (row.Kind == NavRowKind.Device) _host.ActivateDevice(row);
        else _host.ToggleAppEQ(row);
        return true;
    }

    private INavigableRow? FirstOf(NavRowKind kind)
    {
        foreach (var row in _host.NavigableRows)
        {
            if (row.Kind == kind) return row;
        }
        return null;
    }

    private static int IndexOf(IReadOnlyList<INavigableRow> rows, INavigableRow row)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            if (ReferenceEquals(rows[i], row)) return i;
        }
        return 0;
    }
}
