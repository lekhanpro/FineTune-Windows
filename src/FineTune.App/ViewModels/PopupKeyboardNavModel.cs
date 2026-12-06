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
    /// <summary>Visible devices (current tab) followed by visible apps, in on-screen order. Empty while editing / on the Jam tab.</summary>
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

    /// <summary>Selected header tab (0 Output, 1 Input, 2 Jam).</summary>
    int SelectedTabIndex { get; }

    /// <summary>Number of header tabs.</summary>
    int TabCount { get; }

    /// <summary>Selects a header tab (Ctrl+1…3).</summary>
    void SelectTab(int index);

    void ClosePopup();

    void Quit();
}

/// <summary>
/// Full popup keyboard navigation (spec §6 "Full Popup Keyboard Navigation", parity <c>PopupKeyboardNavModel.swift</c>):
/// ↑/↓ move across visible devices + apps (the first key wakes focus onto the default device without moving; the
/// focused row is auto-scrolled to the centre); ←/→ adjust volume (Shift = 2× step); 0–9 type a percentage (up to four
/// digits, Backspace deletes, Enter commits only values within 0–100, Esc cancels); M toggles mute; Enter/Space
/// activates (device → default + close, app → toggle EQ); Tab toggles Output ↔ Input on device rows; Ctrl+Tab /
/// Ctrl+Shift+Tab cycle the header tabs (Output → Input → Jam); Ctrl+1…3 select a tab; layered Esc: cancel digit entry
/// → collapse Device Inspector → exit Edit Mode → collapse App EQ → close popup; Ctrl+Q quits.
/// <para>The keyboard highlight is keyboard-only: pointer clicks (<see cref="Focus"/>) remember the row but show the
/// highlight only once a navigation key engaged the keyboard (<see cref="IsEngaged"/>).</para>
/// </summary>
public sealed class PopupKeyboardNavModel : ObservableObject
{
    /// <summary>Maximum typed digits (upstream buffer: 4, values above 100 are rejected at commit).</summary>
    public const int MaxDigits = 4;

    private readonly IPopupNavHost _host;
    private string? _focusedKey;
    private NavRowKind _focusedKind;
    private string _digits = string.Empty;
    private bool _isEngaged;

    public PopupKeyboardNavModel(IPopupNavHost host)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
    }

    /// <summary>Raised when the focused row should be scrolled into view (centre after keyboard moves).</summary>
    public event EventHandler<INavigableRow>? ScrollIntoViewRequested;

    /// <summary>A header tab was selected with the keyboard (Ctrl+Tab, Ctrl+digit, Tab on a device row). Arg = tab index.</summary>
    public event EventHandler<int>? TabSelectedByKeyboard;

    /// <summary>Key of the focused row (null = no focus yet).</summary>
    public string? FocusedKey
    {
        get => _focusedKey;
        private set => SetProperty(ref _focusedKey, value);
    }

    /// <summary>True once a navigation key was pressed since the popup opened (the highlight is shown only then).</summary>
    public bool IsEngaged
    {
        get => _isEngaged;
        private set => SetProperty(ref _isEngaged, value);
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
        if (control) return HandleControlKey(key, shift);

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
                if (row is null || row.Kind != NavRowKind.Device || shift) return false;
                CancelDigits();
                _host.ToggleTab();
                TabSelectedByKeyboard?.Invoke(this, _host.SelectedTabIndex);
                IsEngaged = true;
                var target = _host.DefaultDeviceRow ?? FirstOf(NavRowKind.Device);
                if (target is not null) FocusCore(target, fromKeyboard: true);
                else ClearFocusCore(keepEngaged: true);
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

    /// <summary>
    /// Pointer focus (a mouse click on a row): remembers the row so keyboard actions continue from it, but shows the
    /// keyboard highlight only when the keyboard is already engaged.
    /// </summary>
    public void Focus(INavigableRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        FocusCore(row, fromKeyboard: false);
    }

    /// <summary>Keyboard focus: engages the keyboard and shows the highlight.</summary>
    public void FocusFromKeyboard(INavigableRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        IsEngaged = true;
        FocusCore(row, fromKeyboard: true);
    }

    /// <summary>Drops focus and the engaged state (popup hidden, tab switched by mouse, edit mode entered…).</summary>
    public void ClearFocus() => ClearFocusCore(keepEngaged: false);

    /// <summary>Re-applies the focus flag after the host rebuilt its row list.</summary>
    public void Resync()
    {
        if (_focusedKey is null)
        {
            foreach (var other in _host.NavigableRows)
            {
                if (other.IsKeyboardFocused) other.IsKeyboardFocused = false;
            }
            return;
        }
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
        row.IsKeyboardFocused = _isEngaged;
        row.DigitBuffer = IsEnteringDigits ? _digits : null;
    }

    private bool HandleControlKey(PopupNavKey key, bool shift)
    {
        switch (key)
        {
            case PopupNavKey.Q:
                _host.Quit();
                return true;
            case PopupNavKey.Tab:
                return SelectTabByKeyboard(Wrap(_host.SelectedTabIndex + (shift ? -1 : 1)));
            case >= PopupNavKey.Digit1 and <= PopupNavKey.Digit9:
            {
                int index = key - PopupNavKey.Digit1;
                if (index >= _host.TabCount) return false;
                return SelectTabByKeyboard(index);
            }
            default:
                return false;
        }
    }

    private bool SelectTabByKeyboard(int index)
    {
        CancelDigits();
        if (index != _host.SelectedTabIndex) _host.SelectTab(index);
        IsEngaged = true;
        TabSelectedByKeyboard?.Invoke(this, _host.SelectedTabIndex);
        return true;
    }

    private int Wrap(int index)
    {
        int count = Math.Max(1, _host.TabCount);
        return ((index % count) + count) % count;
    }

    private void FocusCore(INavigableRow row, bool fromKeyboard)
    {
        var previous = FocusedRow;
        if (previous is not null && !ReferenceEquals(previous, row))
        {
            previous.IsKeyboardFocused = false;
            previous.DigitBuffer = null;
        }
        if (!ReferenceEquals(previous, row)) Digits = string.Empty;
        _focusedKind = row.Kind;
        FocusedKey = row.NavKey;
        row.IsKeyboardFocused = _isEngaged;
        if (fromKeyboard || _isEngaged) ScrollIntoViewRequested?.Invoke(this, row);
    }

    private void ClearFocusCore(bool keepEngaged)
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
        if (!keepEngaged) IsEngaged = false;
    }

    private bool Move(int delta)
    {
        var rows = _host.NavigableRows;
        if (rows.Count == 0) return false;
        CancelDigits();
        var current = FocusedRow;
        bool wasEngaged = _isEngaged;
        IsEngaged = true;
        if (current is null)
        {
            // First keypress wakes focus onto the current default device (no move).
            FocusCore(_host.DefaultDeviceRow ?? rows[0], fromKeyboard: true);
            return true;
        }
        if (!wasEngaged)
        {
            // A row remembered from a mouse click becomes visible without moving.
            FocusCore(current, fromKeyboard: true);
            return true;
        }
        int index = IndexOf(rows, current);
        int next = Math.Clamp(index + delta, 0, rows.Count - 1);
        FocusCore(rows[next], fromKeyboard: true);
        return true;
    }

    private INavigableRow? EnsureFocus()
    {
        var row = FocusedRow;
        if (row is null)
        {
            row = _host.DefaultDeviceRow ?? (_host.NavigableRows.Count > 0 ? _host.NavigableRows[0] : null);
            if (row is null) return null;
        }
        bool wasEngaged = _isEngaged;
        IsEngaged = true;
        if (!wasEngaged || !ReferenceEquals(row, FocusedRow)) FocusCore(row, fromKeyboard: true);
        return row;
    }

    private bool TypeDigit(char digit)
    {
        var row = EnsureFocus();
        if (row is null) return false;
        if (_digits.Length >= MaxDigits) return true; // buffer full: ignore further digits
        SetDigits(_digits + digit);
        return true;
    }

    private bool CommitDigits()
    {
        var row = FocusedRow;
        string digits = _digits;
        CancelDigits();
        if (row is null || digits.Length == 0) return true;
        // Upstream: only values within 0–100 are applied; anything else leaves the volume unchanged.
        if (int.TryParse(digits, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int percent)
            && percent is >= 0 and <= 100)
        {
            row.SetVolumePercent(percent);
        }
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
