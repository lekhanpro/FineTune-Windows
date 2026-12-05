// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using CommunityToolkit.Mvvm.ComponentModel;

namespace FineTune.Models;

/// <summary>
/// Observable per-app model (active audio app, pinned inactive app or ignored app).
/// Mutate only through <see cref="FineTune.Services.AudioEngineCoordinator"/> so settings and the engine stay in sync.
/// </summary>
public sealed class AudioApp : ObservableObject
{
    private string _displayName;
    private string? _exePath;
    private uint _primaryProcessId;
    private IReadOnlyList<uint> _processIds = Array.Empty<uint>();
    private bool _isActive;
    private bool _isAudible;
    private bool _isPinned;
    private bool _isIgnored;
    private double _volume = 1.0;
    private bool _isMuted;
    private BoostLevel _boost = BoostLevel.X1;
    private EQSettings _eq = EQSettings.Flat;
    private DeviceSelectionMode _selectionMode = DeviceSelectionMode.Single;
    private string? _routedDeviceUid;
    private IReadOnlyList<string> _selectedDeviceUids = Array.Empty<string>();
    private double _peakLevel;
    private string? _routingSubtitle;

    public AudioApp(string appId, string? displayName = null)
    {
        AppId = appId;
        _displayName = string.IsNullOrWhiteSpace(displayName) ? AppIdentity.DisplayNameFromId(appId) : displayName!;
    }

    /// <summary>Persistence id (lowercase exe name or AUMID).</summary>
    public string AppId { get; }

    public string DisplayName { get => _displayName; set => SetProperty(ref _displayName, value); }
    public string? ExePath { get => _exePath; set => SetProperty(ref _exePath, value); }
    public uint PrimaryProcessId { get => _primaryProcessId; set => SetProperty(ref _primaryProcessId, value); }
    public IReadOnlyList<uint> ProcessIds { get => _processIds; set => SetProperty(ref _processIds, value); }

    /// <summary>Has at least one live audio session.</summary>
    public bool IsActive
    {
        get => _isActive;
        set { if (SetProperty(ref _isActive, value)) OnPropertyChanged(nameof(IsInactive)); }
    }

    public bool IsInactive => !_isActive;

    /// <summary>At least one session is in AudioSessionStateActive (currently rendering).</summary>
    public bool IsAudible { get => _isAudible; set => SetProperty(ref _isAudible, value); }

    public bool IsPinned { get => _isPinned; set => SetProperty(ref _isPinned, value); }
    public bool IsIgnored { get => _isIgnored; set => SetProperty(ref _isIgnored, value); }

    /// <summary>Slider position 0..1 (gain = slider²).</summary>
    public double Volume
    {
        get => _volume;
        set { if (SetProperty(ref _volume, VolumeMapping.Clamp01(value))) OnPropertyChanged(nameof(VolumePercent)); }
    }

    public int VolumePercent => VolumeMapping.ToPercent(_volume);

    public bool IsMuted { get => _isMuted; set => SetProperty(ref _isMuted, value); }

    public BoostLevel Boost
    {
        get => _boost;
        set { if (SetProperty(ref _boost, value.Normalize())) OnPropertyChanged(nameof(BoostLabel)); }
    }

    public string BoostLabel => _boost.Label();

    public EQSettings EQ { get => _eq; set => SetProperty(ref _eq, value ?? EQSettings.Flat); }

    public DeviceSelectionMode SelectionMode
    {
        get => _selectionMode;
        set { if (SetProperty(ref _selectionMode, value)) OnPropertyChanged(nameof(FollowsDefault)); }
    }

    /// <summary>Single-mode explicit device; null = follows Windows default.</summary>
    public string? RoutedDeviceUid
    {
        get => _routedDeviceUid;
        set { if (SetProperty(ref _routedDeviceUid, value)) OnPropertyChanged(nameof(FollowsDefault)); }
    }

    /// <summary>Multi-mode device set (persisted order).</summary>
    public IReadOnlyList<string> SelectedDeviceUids
    {
        get => _selectedDeviceUids;
        set { if (SetProperty(ref _selectedDeviceUids, value ?? Array.Empty<string>())) OnPropertyChanged(nameof(MultiDeviceCount)); }
    }

    public int MultiDeviceCount => _selectedDeviceUids.Count;

    public bool FollowsDefault => _selectionMode == DeviceSelectionMode.Single && _routedDeviceUid is null;

    /// <summary>Routing subtitle shown when not following default (e.g. "Headphones" or "3 devices").</summary>
    public string? RoutingSubtitle { get => _routingSubtitle; set => SetProperty(ref _routingSubtitle, value); }

    public double PeakLevel { get => _peakLevel; set => SetProperty(ref _peakLevel, value); }

    public VolumeState VolumeState => new(_volume, _isMuted);

    public override string ToString() => $"{DisplayName} ({AppId})";
}
