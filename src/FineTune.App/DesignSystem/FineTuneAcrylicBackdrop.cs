// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace FineTune.DesignSystem;

/// <summary>
/// Desktop acrylic (the material behind <c>DesktopAcrylicBackdrop</c>) driven by our own
/// <see cref="DesktopAcrylicController"/>, so it can stay in its "active" look while the window is not the foreground
/// window (<see cref="AlwaysActive"/>): the tray popup is shown from a tray click and the HUD never activates, and the
/// stock backdrop would otherwise flatten to its inactive fallback colour. Theme and high-contrast changes are
/// tracked through the default configuration. Instances may be shared between windows.
/// </summary>
public sealed partial class FineTuneAcrylicBackdrop : SystemBackdrop
{
    private readonly Dictionary<ICompositionSupportsSystemBackdrop, (DesktopAcrylicController Controller, SystemBackdropConfiguration Config)> _targets = new();

    /// <summary>Keep the acrylic in its active (translucent) state regardless of window activation. Default true.</summary>
    public bool AlwaysActive { get; init; } = true;

    /// <summary>True when desktop acrylic is supported on this system (Windows 10 1809+ with composition effects).</summary>
    public static bool IsSupported => DesktopAcrylicController.IsSupported();

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);
        if (_targets.ContainsKey(connectedTarget)) return;

        var config = new SystemBackdropConfiguration();
        CopyConfiguration(GetDefaultSystemBackdropConfiguration(connectedTarget, xamlRoot), config);
        var controller = new DesktopAcrylicController();
        controller.SetSystemBackdropConfiguration(config);
        controller.AddSystemBackdropTarget(connectedTarget);
        _targets[connectedTarget] = (controller, config);
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        base.OnTargetDisconnected(disconnectedTarget);
        if (!_targets.Remove(disconnectedTarget, out var entry)) return;
        entry.Controller.RemoveSystemBackdropTarget(disconnectedTarget);
        entry.Controller.Dispose();
    }

    protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
        base.OnDefaultSystemBackdropConfigurationChanged(target, xamlRoot);
        if (!_targets.TryGetValue(target, out var entry)) return;
        CopyConfiguration(GetDefaultSystemBackdropConfiguration(target, xamlRoot), entry.Config);
    }

    private void CopyConfiguration(SystemBackdropConfiguration source, SystemBackdropConfiguration destination)
    {
        destination.Theme = source.Theme;
        destination.IsHighContrast = source.IsHighContrast;
        destination.HighContrastBackgroundColor = source.HighContrastBackgroundColor;
        destination.IsInputActive = AlwaysActive || source.IsInputActive;
    }
}
