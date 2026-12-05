// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.ViewModels;

/// <summary>A sample-rate choice in the Device Inspector picker.</summary>
public sealed record SampleRateOption(uint Rate, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// Inline Device Inspector / DeviceDetailSheet (spec §6 Edit Mode): Transport, Sample rate picker, Format,
/// Device ID with one-click copy, Hog/Exclusive Mode warning banner, "Auto: Hardware/DDC/Software" badge and the
/// "Use FineTune's software volume" toggle.
/// </summary>
public sealed class DeviceInspectorViewModel : ObservableObject
{
    private readonly AudioEngineCoordinator _coordinator;
    private readonly IClock _clock;
    private readonly IDispatcher _dispatcher;
    private SampleRateOption? _selectedSampleRate;
    private bool _suppressRateWrite;
    private string? _errorMessage;
    private bool _showCopied;
    private IDisposable? _copiedTimer;
    private bool _attached;

    public DeviceInspectorViewModel(AudioDevice device, AudioEngineCoordinator coordinator, IClock clock, IDispatcher dispatcher)
    {
        Device = device ?? throw new ArgumentNullException(nameof(device));
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        Device.PropertyChanged += OnDevicePropertyChanged;
        _attached = true;
        Refresh();
    }

    public AudioDevice Device { get; }

    public string TransportDisplayName => Device.TransportDisplayName;

    public string FormatDescription => Device.FormatDescription;

    public string Uid => Device.Uid;

    public bool ExclusiveInUse => Device.ExclusiveInUse;

    public string ExclusiveWarning => "Another app is using this device in exclusive mode. Format changes and FineTune processing are unavailable until it releases the device.";

    public string VolumeTierBadge => Device.VolumeTierBadge;

    /// <summary>Supported sample rates (44.1 … 192 kHz as reported by the endpoint).</summary>
    public ObservableCollection<SampleRateOption> SampleRates { get; } = new();

    public bool HasSampleRates => SampleRates.Count > 0;

    public SampleRateOption? SelectedSampleRate
    {
        get => _selectedSampleRate;
        set
        {
            if (Equals(_selectedSampleRate, value)) return;
            var previous = _selectedSampleRate;
            SetProperty(ref _selectedSampleRate, value);
            if (_suppressRateWrite || value is null) return;
            if (value.Rate == Device.SampleRate) return;
            var result = _coordinator.SetDeviceSampleRate(Device.Uid, value.Rate);
            if (result.IsSuccess())
            {
                ErrorMessage = null;
            }
            else
            {
                ErrorMessage = result.Describe();
                _suppressRateWrite = true;
                try { SetProperty(ref _selectedSampleRate, previous, nameof(SelectedSampleRate)); }
                finally { _suppressRateWrite = false; }
            }
        }
    }

    /// <summary>"Use FineTune's software volume" (deviceVolumeTierOverride[uid] = software).</summary>
    public bool UseSoftwareVolume
    {
        get => Device.HasSoftwareVolumeOverride;
        set
        {
            if (value == Device.HasSoftwareVolumeOverride) return;
            _coordinator.SetDeviceSoftwareVolumeOverride(Device.Uid, value);
            OnPropertyChanged();
        }
    }

    /// <summary>Inline error (e.g. sample-rate change refused).</summary>
    public string? ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value)) OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => !string.IsNullOrEmpty(_errorMessage);

    /// <summary>"Copied" confirmation after the Device ID copy button.</summary>
    public bool ShowCopied
    {
        get => _showCopied;
        private set => SetProperty(ref _showCopied, value);
    }

    /// <summary>The view copied <see cref="Uid"/> to the clipboard: show the confirmation for 1.5 s.</summary>
    public void NotifyCopied()
    {
        ShowCopied = true;
        _copiedTimer?.Dispose();
        _copiedTimer = _clock.Schedule(DesignSystem.DesignTokens.CopiedFeedbackDuration, () => _dispatcher.Run(() => ShowCopied = false));
    }

    /// <summary>Re-reads supported rates and the current format.</summary>
    public void Refresh()
    {
        _suppressRateWrite = true;
        try
        {
            SampleRates.Clear();
            var rates = Device.SupportedSampleRates.Count > 0
                ? Device.SupportedSampleRates
                : (Device.SampleRate != 0 ? new[] { Device.SampleRate } : Array.Empty<uint>());
            foreach (uint rate in rates.Distinct().OrderBy(r => r))
            {
                SampleRates.Add(new SampleRateOption(rate, AudioDevice.FormatSampleRate(rate)));
            }
            _selectedSampleRate = SampleRates.FirstOrDefault(o => o.Rate == Device.SampleRate);
            OnPropertyChanged(nameof(SelectedSampleRate));
            OnPropertyChanged(nameof(HasSampleRates));
        }
        finally
        {
            _suppressRateWrite = false;
        }
    }

    public void Detach()
    {
        _copiedTimer?.Dispose();
        _copiedTimer = null;
        if (!_attached) return;
        _attached = false;
        Device.PropertyChanged -= OnDevicePropertyChanged;
    }

    private void OnDevicePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AudioDevice.Transport):
            case nameof(AudioDevice.TransportDisplayName):
                OnPropertyChanged(nameof(TransportDisplayName));
                break;
            case nameof(AudioDevice.FormatDescription):
                OnPropertyChanged(nameof(FormatDescription));
                break;
            case nameof(AudioDevice.SampleRate):
            case nameof(AudioDevice.SupportedSampleRates):
                OnPropertyChanged(nameof(FormatDescription));
                Refresh();
                break;
            case nameof(AudioDevice.ExclusiveInUse):
                OnPropertyChanged(nameof(ExclusiveInUse));
                break;
            case nameof(AudioDevice.VolumeTierBadge):
            case nameof(AudioDevice.AutoVolumeTier):
            case nameof(AudioDevice.EffectiveVolumeTier):
                OnPropertyChanged(nameof(VolumeTierBadge));
                break;
            case nameof(AudioDevice.HasSoftwareVolumeOverride):
                OnPropertyChanged(nameof(UseSoftwareVolume));
                OnPropertyChanged(nameof(VolumeTierBadge));
                break;
        }
    }
}
