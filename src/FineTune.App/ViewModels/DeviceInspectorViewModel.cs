// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using FineTune.DesignSystem;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.ViewModels;

/// <summary>A sample-rate choice in the Device Inspector picker.</summary>
public sealed record SampleRateOption(uint Rate, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// Inline Device Inspector (upstream <c>DeviceDetailSheet</c> + <c>DeviceInspectorInfoGrid</c>): Transport, Sample rate
/// (a picker only when the rate is settable and more than one rate exists, otherwise plain text), Format
/// ("24-bit PCM" / "32-bit float", hidden when unknown), Channels, Device ID (middle-truncated, one-click copy with a
/// 1.5 s check-mark confirmation), the exclusive-use row, the "Couldn't change sample rate" banner (auto-clears after
/// 3 s) and, unless the auto-detected volume tier is already Software (and only for outputs), the
/// "Auto: Hardware/DDC" badge with the "Use FineTune's software volume" switch and its callout.
/// </summary>
public sealed class DeviceInspectorViewModel : ObservableObject
{
    /// <summary>Error banner text when a sample-rate write was refused (upstream wording).</summary>
    public const string SampleRateRefusedText = "Couldn't change sample rate. The device refused.";

    /// <summary>Caption under the software-volume switch (upstream wording).</summary>
    public const string SoftwareVolumeCalloutText = "Turn on only if the volume slider doesn't work. FineTune remembers this for each device.";

    /// <summary>Exclusive-use row text. WASAPI does not report the owning process, so the owner is not named.</summary>
    public const string ExclusiveInUseText = "In exclusive use by another app";

    /// <summary>Device IDs longer than this are shown middle-truncated (the full ID stays in the tooltip).</summary>
    public const int UidDisplayMaxLength = 40;

    private const int UidKeepChars = 18;

    /// <summary>How long the sample-rate error banner stays visible.</summary>
    public static readonly TimeSpan ErrorDisplayDuration = TimeSpan.FromSeconds(3);

    private readonly AudioEngineCoordinator _coordinator;
    private readonly IClock _clock;
    private readonly IDispatcher _dispatcher;
    private SampleRateOption? _selectedSampleRate;
    private bool _suppressRateWrite;
    private string? _errorMessage;
    private bool _showCopied;
    private IDisposable? _copiedTimer;
    private IDisposable? _errorTimer;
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

    public bool IsOutput => Device.IsOutput;

    // ------------------------------------------------------------------ info grid

    /// <summary>"Built-in", "USB", "Bluetooth", "HDMI", …</summary>
    public string TransportDisplayName => Device.TransportDisplayName;

    /// <summary>Legacy one-line description ("48 kHz · 24-bit · Float · 2 ch").</summary>
    public string FormatDescription => Device.FormatDescription;

    /// <summary>Current rate as text: "48 kHz", "44.1 kHz", or "—" when unknown.</summary>
    public string SampleRateText => FormatRate(Device.SampleRate);

    /// <summary>Narrator name of the sample-rate picker ("Sample rate: 48 kHz. Activate to change.").</summary>
    public string SampleRateAutomationName => "Sample rate: " + SampleRateText + ". Activate to change.";

    /// <summary>The rate can be changed here: more than one rate is known and nobody holds the device exclusively.</summary>
    public bool CanChangeSampleRate => SampleRates.Count > 1 && !Device.ExclusiveInUse;

    /// <summary>Plain-text rate shown instead of the picker.</summary>
    public bool ShowSampleRateText => !CanChangeSampleRate;

    /// <summary>"24-bit PCM" for integer formats, "32-bit float" for float; null when the bit depth is unknown.</summary>
    public string? FormatText
    {
        get
        {
            int bits = Device.BitsPerSample;
            if (bits <= 0) return null;
            string b = bits.ToString(CultureInfo.InvariantCulture);
            return Device.IsFloat ? b + "-bit float" : b + "-bit PCM";
        }
    }

    public bool HasFormat => FormatText is not null;

    /// <summary>"Mono", "Stereo" or "6 channels"; null when unknown (Windows addition to the upstream grid).</summary>
    public string? ChannelsText => Device.Channels switch
    {
        <= 0 => null,
        1 => "Mono",
        2 => "Stereo",
        int n => n.ToString(CultureInfo.InvariantCulture) + " channels",
    };

    public bool HasChannels => ChannelsText is not null;

    /// <summary>Full endpoint ID (clipboard, tooltip, selection).</summary>
    public string Uid => Device.Uid;

    /// <summary>Endpoint ID, middle-truncated to <see cref="UidDisplayMaxLength"/> characters.</summary>
    public string UidDisplay => TruncateMiddle(Device.Uid);

    // ------------------------------------------------------------------ exclusive use

    public bool ExclusiveInUse => Device.ExclusiveInUse;

    /// <summary>Exclusive-use row text (lock glyph + this).</summary>
    public string ExclusiveText => ExclusiveInUseText;

    /// <summary>Long explanation (tooltip of the exclusive-use row).</summary>
    public string ExclusiveWarning => "Another app is using this device in exclusive mode. Format changes and FineTune processing are unavailable until it releases the device.";

    // ------------------------------------------------------------------ volume tier

    /// <summary>Legacy badge ("Software (override)" while overridden).</summary>
    public string VolumeTierBadge => Device.VolumeTierBadge;

    /// <summary>Always the auto-detected tier: "Auto: Hardware" / "Auto: DDC" / "Auto: Software".</summary>
    public string AutoVolumeTierBadge => "Auto: " + Device.AutoVolumeTier.DisplayName();

    /// <summary>Badge + switch + callout are shown for outputs whose auto tier is not already Software.</summary>
    public bool ShowSoftwareVolumeSection => Device.IsOutput && Device.AutoVolumeTier != VolumeTier.Software;

    public string SoftwareVolumeCallout => SoftwareVolumeCalloutText;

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

    // ------------------------------------------------------------------ sample rate picker

    /// <summary>Supported sample rates (ascending).</summary>
    public ObservableCollection<SampleRateOption> SampleRates { get; } = new();

    public bool HasSampleRates => SampleRates.Count > 0;

    /// <summary>Selected rate (TwoWay). A refused change reverts and shows <see cref="SampleRateRefusedText"/> for 3 s.</summary>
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
                ClearError();
                RaiseRateChanged();
            }
            else
            {
                System.Diagnostics.Debug.WriteLine($"FineTune: sample rate {value.Rate} refused for {Device.Uid}: {result.Describe()}");
                ShowError(SampleRateRefusedText);
                _suppressRateWrite = true;
                try { SetProperty(ref _selectedSampleRate, previous, nameof(SelectedSampleRate)); }
                finally { _suppressRateWrite = false; }
            }
        }
    }

    /// <summary>Picks a rate by value (menu item click). Same rules as <see cref="SelectedSampleRate"/>.</summary>
    public void SelectSampleRate(uint rate)
    {
        var option = SampleRates.FirstOrDefault(o => o.Rate == rate);
        if (option is not null) SelectedSampleRate = option;
    }

    // ------------------------------------------------------------------ error banner

    /// <summary>Inline error (sample-rate change refused); auto-clears after <see cref="ErrorDisplayDuration"/>.</summary>
    public string? ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value)) OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => !string.IsNullOrEmpty(_errorMessage);

    // ------------------------------------------------------------------ copy device ID

    /// <summary>True for 1.5 s after the Device ID was copied.</summary>
    public bool ShowCopied
    {
        get => _showCopied;
        private set
        {
            if (!SetProperty(ref _showCopied, value)) return;
            OnPropertyChanged(nameof(CopyGlyph));
            OnPropertyChanged(nameof(CopyToolTip));
            OnPropertyChanged(nameof(CopyAutomationName));
        }
    }

    /// <summary>Material Symbols glyph of the copy button (content_copy ↔ check).</summary>
    public string CopyGlyph => _showCopied ? M3Glyphs.Check : M3Glyphs.ContentCopy;

    public string CopyToolTip => _showCopied ? "Copied" : "Copy device ID";

    public string CopyAutomationName => _showCopied ? "Device ID copied" : "Copy device ID";

    /// <summary>The view copied <see cref="Uid"/> to the clipboard: show the confirmation for 1.5 s.</summary>
    public void NotifyCopied()
    {
        ShowCopied = true;
        _copiedTimer?.Dispose();
        _copiedTimer = _clock.Schedule(DesignTokens.CopiedFeedbackDuration, () => _dispatcher.Run(() => ShowCopied = false));
    }

    // ------------------------------------------------------------------ lifecycle

    /// <summary>Re-reads supported rates and the current format.</summary>
    public void Refresh()
    {
        _suppressRateWrite = true;
        try
        {
            IReadOnlyList<uint> rates = Device.SupportedSampleRates.Count > 0
                ? Device.SupportedSampleRates
                : (Device.SampleRate != 0 ? new[] { Device.SampleRate } : Array.Empty<uint>());
            var desired = rates.Where(r => r > 0).Distinct().OrderBy(r => r).ToList();
            if (!desired.SequenceEqual(SampleRates.Select(o => o.Rate)))
            {
                SampleRates.Clear();
                foreach (uint rate in desired) SampleRates.Add(new SampleRateOption(rate, FormatRate(rate)));
            }
            _selectedSampleRate = SampleRates.FirstOrDefault(o => o.Rate == Device.SampleRate);
            OnPropertyChanged(nameof(SelectedSampleRate));
            OnPropertyChanged(nameof(HasSampleRates));
        }
        finally
        {
            _suppressRateWrite = false;
        }
        RaiseRateChanged();
        RaiseFormatChanged();
        OnPropertyChanged(nameof(ExclusiveInUse));
        RaiseTierChanged();
    }

    public void Detach()
    {
        _copiedTimer?.Dispose();
        _copiedTimer = null;
        _errorTimer?.Dispose();
        _errorTimer = null;
        if (!_attached) return;
        _attached = false;
        Device.PropertyChanged -= OnDevicePropertyChanged;
    }

    /// <summary>"48 kHz" / "44.1 kHz"; "—" for 0.</summary>
    public static string FormatRate(uint rate) => rate == 0 ? "—" : AudioDevice.FormatSampleRate(rate);

    /// <summary>Middle truncation ("first 18…last 18") for IDs longer than <see cref="UidDisplayMaxLength"/>.</summary>
    public static string TruncateMiddle(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        if (text.Length <= UidDisplayMaxLength) return text;
        return string.Concat(text.AsSpan(0, UidKeepChars), "…", text.AsSpan(text.Length - UidKeepChars));
    }

    // ------------------------------------------------------------------ internals

    private void ShowError(string message)
    {
        ErrorMessage = message;
        _errorTimer?.Dispose();
        _errorTimer = _clock.Schedule(ErrorDisplayDuration, () => _dispatcher.Run(() =>
        {
            if (ErrorMessage == message) ErrorMessage = null;
        }));
    }

    private void ClearError()
    {
        _errorTimer?.Dispose();
        _errorTimer = null;
        ErrorMessage = null;
    }

    private void RaiseRateChanged()
    {
        OnPropertyChanged(nameof(SampleRateText));
        OnPropertyChanged(nameof(SampleRateAutomationName));
        OnPropertyChanged(nameof(CanChangeSampleRate));
        OnPropertyChanged(nameof(ShowSampleRateText));
    }

    private void RaiseFormatChanged()
    {
        OnPropertyChanged(nameof(FormatDescription));
        OnPropertyChanged(nameof(FormatText));
        OnPropertyChanged(nameof(HasFormat));
        OnPropertyChanged(nameof(ChannelsText));
        OnPropertyChanged(nameof(HasChannels));
    }

    private void RaiseTierChanged()
    {
        OnPropertyChanged(nameof(VolumeTierBadge));
        OnPropertyChanged(nameof(AutoVolumeTierBadge));
        OnPropertyChanged(nameof(ShowSoftwareVolumeSection));
        OnPropertyChanged(nameof(UseSoftwareVolume));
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
            case nameof(AudioDevice.BitsPerSample):
            case nameof(AudioDevice.IsFloat):
            case nameof(AudioDevice.Channels):
                RaiseFormatChanged();
                break;
            case nameof(AudioDevice.SampleRate):
            case nameof(AudioDevice.SupportedSampleRates):
                Refresh();
                break;
            case nameof(AudioDevice.ExclusiveInUse):
                OnPropertyChanged(nameof(ExclusiveInUse));
                RaiseRateChanged();
                break;
            case nameof(AudioDevice.VolumeTierBadge):
            case nameof(AudioDevice.AutoVolumeTier):
            case nameof(AudioDevice.EffectiveVolumeTier):
            case nameof(AudioDevice.HasSoftwareVolumeOverride):
                RaiseTierChanged();
                break;
        }
    }
}
