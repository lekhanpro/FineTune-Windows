// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Interop;

namespace FineTune.DesignSystem;

/// <summary>Inputs of <see cref="PopupPlacement.Compute"/> (all physical pixels).</summary>
/// <param name="MonitorBounds">Full monitor rectangle.</param>
/// <param name="WorkArea">Monitor work area (excludes docked taskbars).</param>
/// <param name="Edge">Taskbar edge on that monitor.</param>
/// <param name="TaskbarBounds">Taskbar rectangle on that monitor, when known (needed for auto-hide taskbars).</param>
/// <param name="IconBounds">Tray icon rectangle, when known.</param>
/// <param name="Anchor">Fallback anchor (cursor position) when the icon rectangle is unknown.</param>
/// <param name="Width">Popup width.</param>
/// <param name="Height">Popup height.</param>
/// <param name="Margin">Gap to the taskbar / screen edges.</param>
public readonly record struct PopupPlacementInput(
    RECT MonitorBounds,
    RECT WorkArea,
    TaskbarEdge Edge,
    RECT? TaskbarBounds,
    RECT? IconBounds,
    POINT Anchor,
    int Width,
    int Height,
    int Margin);

/// <summary>
/// Pure tray-popup placement: the popup sits against the taskbar edge (bottom / top / left / right), centred on the
/// tray icon (or the anchor point) along that edge, clamped into the usable area with <c>Margin</c> on every side.
/// Height is clamped to the usable height (the caller scrolls content).
/// </summary>
public static class PopupPlacement
{
    public static RECT Compute(in PopupPlacementInput input)
    {
        RECT usable = UsableArea(input);
        int margin = Math.Max(0, input.Margin);
        int maxWidth = Math.Max(1, usable.Width - 2 * margin);
        int maxHeight = Math.Max(1, usable.Height - 2 * margin);
        int width = Math.Clamp(input.Width, 1, maxWidth);
        int height = Math.Clamp(input.Height, 1, maxHeight);

        POINT center = input.IconBounds is RECT icon
            ? new POINT(icon.Left + icon.Width / 2, icon.Top + icon.Height / 2)
            : input.Anchor;

        int x;
        int y;
        switch (input.Edge)
        {
            case TaskbarEdge.Top:
                x = center.X - width / 2;
                y = usable.Top + margin;
                break;
            case TaskbarEdge.Left:
                x = usable.Left + margin;
                y = center.Y - height / 2;
                break;
            case TaskbarEdge.Right:
                x = usable.Right - margin - width;
                y = center.Y - height / 2;
                break;
            default:
                x = center.X - width / 2;
                y = usable.Bottom - margin - height;
                break;
        }

        x = Math.Clamp(x, usable.Left + margin, Math.Max(usable.Left + margin, usable.Right - margin - width));
        y = Math.Clamp(y, usable.Top + margin, Math.Max(usable.Top + margin, usable.Bottom - margin - height));
        return new RECT(x, y, x + width, y + height);
    }

    /// <summary>
    /// The work area, additionally excluding an auto-hide taskbar (whose work area equals the monitor) so the popup
    /// never sits underneath the revealed taskbar.
    /// </summary>
    public static RECT UsableArea(in PopupPlacementInput input)
    {
        RECT area = input.WorkArea.Width > 0 && input.WorkArea.Height > 0 ? input.WorkArea : input.MonitorBounds;
        if (input.TaskbarBounds is not RECT bar) return area;

        switch (input.Edge)
        {
            case TaskbarEdge.Bottom when bar.Top > area.Top && bar.Top < area.Bottom:
                area.Bottom = Math.Min(area.Bottom, bar.Top);
                break;
            case TaskbarEdge.Top when bar.Bottom > area.Top && bar.Bottom < area.Bottom:
                area.Top = Math.Max(area.Top, bar.Bottom);
                break;
            case TaskbarEdge.Left when bar.Right > area.Left && bar.Right < area.Right:
                area.Left = Math.Max(area.Left, bar.Right);
                break;
            case TaskbarEdge.Right when bar.Left > area.Left && bar.Left < area.Right:
                area.Right = Math.Min(area.Right, bar.Left);
                break;
        }
        return area;
    }

    /// <summary>
    /// Infers the taskbar edge of a monitor from where its work area is inset (secondary monitors, or when
    /// <c>SHAppBarMessage</c> fails). Defaults to <see cref="TaskbarEdge.Bottom"/>.
    /// </summary>
    public static TaskbarEdge InferEdge(RECT monitor, RECT work)
    {
        int bottom = monitor.Bottom - work.Bottom;
        int top = work.Top - monitor.Top;
        int left = work.Left - monitor.Left;
        int right = monitor.Right - work.Right;
        int max = Math.Max(Math.Max(bottom, top), Math.Max(left, right));
        if (max <= 0) return TaskbarEdge.Bottom;
        if (bottom == max) return TaskbarEdge.Bottom;
        if (top == max) return TaskbarEdge.Top;
        if (left == max) return TaskbarEdge.Left;
        return TaskbarEdge.Right;
    }

    /// <summary>True when the rectangles overlap.</summary>
    public static bool Intersects(RECT a, RECT b)
        => a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;
}
