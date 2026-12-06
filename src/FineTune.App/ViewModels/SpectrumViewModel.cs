// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using CommunityToolkit.Mvvm.ComponentModel;
using FineTune.Services;

namespace FineTune.ViewModels;

/// <summary>
/// Feed of one live spectrum (48 log-spaced bars behind the EQ band sliders). Subscribes to
/// <see cref="SpectrumService"/> only while <see cref="IsActive"/> is true and an <see cref="AppId"/> is set, so the
/// engine analyser runs at 30 fps only while the EQ panel is open (spec). WinUI-free; UI-thread affine.
/// </summary>
public sealed class SpectrumViewModel : ObservableObject, IDisposable
{
    private readonly SpectrumService? _service;
    private readonly int _binCount;
    private float[] _bars;
    private string? _appId;
    private bool _isActive;
    private IDisposable? _subscription;
    private bool _disposed;

    /// <param name="service">Feed; null = <see cref="SharedService"/> (no feed → bars stay at 0).</param>
    /// <param name="binCount">Bars (1..256, default 48 = FT_SPECTRUM_BINS).</param>
    public SpectrumViewModel(SpectrumService? service = null, int binCount = SpectrumService.DefaultBinCount)
    {
        _service = service;
        _binCount = Math.Clamp(binCount, 1, 256);
        _bars = new float[_binCount];
    }

    /// <summary>
    /// Ambient <see cref="SpectrumService"/> used by <c>SpectrumView</c> when no explicit service is given. The
    /// composition root assigns it once after creating the service.
    /// </summary>
    public static SpectrumService? SharedService { get; set; }

    public int BinCount => _binCount;

    /// <summary>Latest bars 0..1 (with fall-off smoothing). The array instance is replaced on every frame.</summary>
    public float[] Bars => _bars;

    /// <summary>App whose post-EQ spectrum is shown.</summary>
    public string? AppId
    {
        get => _appId;
        set
        {
            string? v = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (string.Equals(_appId, v, StringComparison.OrdinalIgnoreCase)) return;
            _appId = v;
            OnPropertyChanged();
            Resubscribe();
        }
    }

    /// <summary>The view is loaded and visible (EQ panel open). Subscribes / unsubscribes the feed.</summary>
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (!SetProperty(ref _isActive, value)) return;
            Resubscribe();
        }
    }

    /// <summary>True while frames are being received.</summary>
    public bool IsSubscribed => _subscription is not null;

    /// <summary>Raised on the UI thread for every new frame (30 fps while subscribed) and when bars are cleared.</summary>
    public event EventHandler? FrameUpdated;

    /// <summary>Highest bar of the latest frame (for "silent" detection).</summary>
    public float MaxLevel
    {
        get
        {
            float max = 0f;
            foreach (float v in _bars) max = Math.Max(max, v);
            return max;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Unsubscribe();
    }

    private SpectrumService? EffectiveService => _service ?? SharedService;

    private void Resubscribe()
    {
        Unsubscribe();
        if (_disposed || !_isActive || _appId is null) return;
        var service = EffectiveService;
        if (service is null) return;
        try
        {
            _subscription = service.Subscribe(_appId, OnFrame, _binCount);
        }
        catch (ObjectDisposedException)
        {
            _subscription = null;
        }
        OnPropertyChanged(nameof(IsSubscribed));
    }

    private void Unsubscribe()
    {
        if (_subscription is null) return;
        _subscription.Dispose();
        _subscription = null;
        _bars = new float[_binCount];
        OnPropertyChanged(nameof(IsSubscribed));
        FrameUpdated?.Invoke(this, EventArgs.Empty);
    }

    private void OnFrame(SpectrumFrame frame)
    {
        if (_disposed || _subscription is null && !_isActive) return;
        var bins = frame.Bins;
        if (bins.Length == _binCount)
        {
            _bars = bins;
        }
        else
        {
            var resized = new float[_binCount];
            Array.Copy(bins, resized, Math.Min(bins.Length, _binCount));
            _bars = resized;
        }
        FrameUpdated?.Invoke(this, EventArgs.Empty);
    }
}
