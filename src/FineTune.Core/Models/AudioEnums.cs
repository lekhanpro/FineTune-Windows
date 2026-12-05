// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

namespace FineTune.Models;

// Managed mirrors of the enums in src/FineTune.Engine/include/FineTuneEngine.h.
// Numeric values MUST match the native header exactly.

/// <summary>FT_DataFlow.</summary>
public enum DataFlow
{
    Render = 0,
    Capture = 1,
}

/// <summary>FT_EngineTier.</summary>
public enum EngineTier
{
    /// <summary>Tier B: session volume / policy routing only (no virtual sink).</summary>
    Driverless = 0,
    /// <summary>Tier A: virtual sink present, process-loopback taps, full DSP.</summary>
    FullDsp = 1,
}

/// <summary>FT_Transport.</summary>
public enum DeviceTransport
{
    Unknown = 0,
    BuiltIn = 1,
    Usb = 2,
    Bluetooth = 3,
    Hdmi = 4,
    DisplayPort = 5,
    Spdif = 6,
    Virtual = 7,
    Line = 8,
}

/// <summary>FT_FormFactor (mirrors EndpointFormFactor).</summary>
public enum DeviceFormFactor
{
    RemoteNetwork = 0,
    Speakers = 1,
    LineLevel = 2,
    Headphones = 3,
    Microphone = 4,
    Headset = 5,
    Handset = 6,
    DigitalPassthrough = 7,
    Spdif = 8,
    DigitalDisplay = 9,
    Unknown = 10,
}

/// <summary>FT_VolumeTier. JSON: "hardware" | "ddc" | "software".</summary>
public enum VolumeTier
{
    Hardware = 0,
    Ddc = 1,
    Software = 2,
}

/// <summary>FT_RoutingMode. JSON: "single" | "multi".</summary>
public enum DeviceSelectionMode
{
    Single = 0,
    Multi = 1,
}

/// <summary>FT_DeviceEvent.</summary>
public enum DeviceEventKind
{
    Added = 0,
    Removed = 1,
    StateChanged = 2,
    DefaultChanged = 3,
    PropertyChanged = 4,
    FormatChanged = 5,
    VolumeChanged = 6,
}

/// <summary>FT_SessionEvent.</summary>
public enum SessionEventKind
{
    Added = 0,
    Removed = 1,
    VolumeChanged = 2,
    StateChanged = 3,
}

/// <summary>FT_MediaKey.</summary>
public enum MediaKey
{
    VolumeUp = 0,
    VolumeDown = 1,
    VolumeMute = 2,
}

/// <summary>FT_RESULT codes. Raw HRESULTs may also be carried (any negative value = failure).</summary>
public enum EngineResult
{
    Ok = 0,
    Fail = -1,
    InvalidArg = -2,
    NotInitialized = -3,
    NotFound = -4,
    DriverRequired = -5,
    Unsupported = -6,
    DeviceInUse = -7,
}

public static class EngineResultExtensions
{
    public static bool IsSuccess(this EngineResult result) => (int)result >= 0;

    public static string Describe(this EngineResult result) => result switch
    {
        EngineResult.Ok => "OK",
        EngineResult.Fail => "Operation failed",
        EngineResult.InvalidArg => "Invalid argument",
        EngineResult.NotInitialized => "Audio engine not initialized",
        EngineResult.NotFound => "Not found",
        EngineResult.DriverRequired => "Requires the FineTune Virtual Audio Sink (Full DSP Engine)",
        EngineResult.Unsupported => "Not supported by this device",
        EngineResult.DeviceInUse => "Device is in use in exclusive mode by another application",
        _ => $"HRESULT 0x{(int)result:X8}",
    };
}

public static class DeviceTransportExtensions
{
    public static string DisplayName(this DeviceTransport transport) => transport switch
    {
        DeviceTransport.BuiltIn => "Built-in",
        DeviceTransport.Usb => "USB",
        DeviceTransport.Bluetooth => "Bluetooth",
        DeviceTransport.Hdmi => "HDMI",
        DeviceTransport.DisplayPort => "DisplayPort",
        DeviceTransport.Spdif => "S/PDIF",
        DeviceTransport.Virtual => "Virtual",
        DeviceTransport.Line => "Line",
        _ => "Unknown",
    };

    public static string DisplayName(this VolumeTier tier) => tier switch
    {
        VolumeTier.Hardware => "Hardware",
        VolumeTier.Ddc => "DDC",
        VolumeTier.Software => "Software",
        _ => tier.ToString(),
    };
}
