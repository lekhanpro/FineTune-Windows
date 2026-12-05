// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

namespace FineTune.Models;

/// <summary>Immutable snapshot of FT_DeviceInfo (strings already copied).</summary>
public sealed record AudioDeviceInfo
{
    public required string Uid { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? IconPath { get; init; }
    public DataFlow Flow { get; init; }
    public DeviceTransport Transport { get; init; }
    public DeviceFormFactor FormFactor { get; init; } = DeviceFormFactor.Unknown;
    public bool IsDefault { get; init; }
    public bool IsDefaultComms { get; init; }
    public bool SupportsAutoEQ { get; init; }
    /// <summary>Auto-detected tier, before user override.</summary>
    public VolumeTier VolumeTier { get; init; }
    public uint SampleRate { get; init; }
    public int BitsPerSample { get; init; }
    public int Channels { get; init; }
    public bool IsFloat { get; init; }
    public bool ExclusiveInUse { get; init; }
}

/// <summary>Immutable snapshot of FT_SessionInfo (strings already copied).</summary>
public sealed record AudioSessionInfo
{
    public uint ProcessId { get; init; }
    /// <summary>Normalized persistence id: lowercase exe name or AUMID.</summary>
    public required string AppId { get; init; }
    public string DisplayName { get; init; } = string.Empty;
    public string? ExePath { get; init; }
    public string? DeviceUid { get; init; }
    /// <summary>ISimpleAudioVolume scalar 0..1 (session gain, NOT slider).</summary>
    public float Volume { get; init; } = 1f;
    public bool Muted { get; init; }
    public bool IsActive { get; init; }
    public bool IsSystemSounds { get; init; }

    /// <summary>Key identifying one session of an app (pid + endpoint).</summary>
    public string SessionKey => ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + (DeviceUid ?? string.Empty);
}

/// <summary>Full per-app state pushed to the engine (managed mirror of FT_AppState).</summary>
public sealed record AppAudioState
{
    public const int MaxMultiDevices = 8;

    public required string AppId { get; init; }
    /// <summary>Slider 0..1 (engine applies x^2).</summary>
    public double SliderVolume { get; init; } = 1.0;
    public bool Muted { get; init; }
    public BoostLevel Boost { get; init; } = BoostLevel.X1;
    public DeviceSelectionMode RoutingMode { get; init; } = DeviceSelectionMode.Single;
    public bool FollowsDefault { get; init; } = true;
    /// <summary>Single mode explicit device (null when following default).</summary>
    public string? DeviceUid { get; init; }
    public IReadOnlyList<string> MultiDeviceUids { get; init; } = Array.Empty<string>();
    public EQSettings EQ { get; init; } = EQSettings.Flat;
}
