// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.ViewModels;

/// <summary>One preset of the sleep-timer menu.</summary>
public sealed record SleepTimerPresetOption(int Minutes, string Label, bool IsDefault);

/// <summary>
/// View model of the header <c>SleepTimerChip</c> and the sleep-timer menu (presets 15/30/45/60/90, custom minutes,
/// +15 min, cancel). Wraps <see cref="SleepTimerService"/>; WinUI-free; UI-thread affine.
/// </summary>
public sealed partial class SleepTimerViewModel : ObservableObject, IDisposable
{
    public const int ExtendMinutes = 15;

    private readonly SleepTimerService _service;
    private readonly SettingsManager _settings;
    private int _customMinutes;
    private bool _disposed;

    public SleepTimerViewModel(SleepTimerService service, SettingsManager settings)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _customMinutes = Math.Clamp(settings.Data.SleepTimer.LastCustomMinutes, SleepTimerSettings.MinMinutes, SleepTimerSettings.MaxMinutes);
        _service.PropertyChanged += OnServiceChanged;
        _service.Expired += OnExpired;
    }

    /// <summary>
    /// Ambient instance used by <c>SleepTimerChip</c> / <c>SleepTimerMenu</c> when no explicit view model is given.
    /// The composition root assigns it once after creating the <see cref="SleepTimerService"/>.
    /// </summary>
    public static SleepTimerViewModel? Shared
    {
        get => _shared;
        set
        {
            if (ReferenceEquals(_shared, value)) return;
            _shared = value;
            SharedChanged?.Invoke(null, EventArgs.Empty);
        }
    }

    /// <summary>Raised when <see cref="Shared"/> changes (chips placed before the composition root ran re-bind).</summary>
    public static event EventHandler? SharedChanged;

    private static SleepTimerViewModel? _shared;

    public SleepTimerService Service => _service;

    public SleepTimerState State => _service.State;

    public bool IsActive => _service.State.IsActive;

    /// <summary>Remaining fraction 1 → 0 (the chip's wavy progress shows what is left).</summary>
    public double RemainingFraction => IsActive ? 1.0 - _service.State.Progress : 0.0;

    /// <summary>Elapsed fraction 0 → 1.</summary>
    public double Progress => _service.State.Progress;

    /// <summary>"29:59" / "1:05:00".</summary>
    public string RemainingLabel => _service.State.RemainingLabel;

    /// <summary>In the final fade window (volume going down).</summary>
    public bool IsFading => _service.State.IsFading;

    public string ChipToolTip => !IsActive
        ? string.Empty
        : IsFading
            ? $"Sleep timer: fading out, {RemainingLabel} left"
            : $"Sleep timer: {RemainingLabel} left (ends {EndsAtLocal:t})";

    public string ChipAutomationName => IsActive ? $"Sleep timer, {SpokenRemaining} remaining" : "Sleep timer off";

    public DateTime EndsAtLocal => _service.State.EndsAt.ToLocalTime().DateTime;

    public IReadOnlyList<SleepTimerPresetOption> Presets
    {
        get
        {
            int def = _settings.Data.SleepTimer.DefaultMinutes;
            return SleepTimerService.PresetMinutes.Select(m => new SleepTimerPresetOption(m, FormatMinutes(m), m == def)).ToList();
        }
    }

    /// <summary>Minutes of the running timer when it was started from a preset (radio check), else null.</summary>
    public int? ActivePresetMinutes
    {
        get
        {
            if (!IsActive) return null;
            double total = _service.State.Duration.TotalMinutes;
            return SleepTimerService.PresetMinutes.Contains((int)total) && Math.Abs(total - Math.Round(total)) < 1e-9 ? (int)total : null;
        }
    }

    /// <summary>Value of the "Custom…" editor (TwoWay), clamped 1..720.</summary>
    public int CustomMinutes
    {
        get => _customMinutes;
        set => SetProperty(ref _customMinutes, Math.Clamp(value, SleepTimerSettings.MinMinutes, SleepTimerSettings.MaxMinutes));
    }

    public static int MinMinutes => SleepTimerSettings.MinMinutes;

    public static int MaxMinutes => SleepTimerSettings.MaxMinutes;

    public string ExtendText => $"+{ExtendMinutes} minutes";

    /// <summary>The timer reached zero (forwarded from the service).</summary>
    public event EventHandler? Expired;

    /// <summary>"15 min", "1 h", "1 h 30 min".</summary>
    public static string FormatMinutes(int minutes)
    {
        if (minutes < 60) return $"{minutes} min";
        int h = minutes / 60, m = minutes % 60;
        return m == 0 ? $"{h} h" : $"{h} h {m} min";
    }

    private string SpokenRemaining
    {
        get
        {
            var r = _service.State.Remaining;
            if (r < TimeSpan.Zero) r = TimeSpan.Zero;
            int total = (int)Math.Ceiling(r.TotalSeconds);
            int h = total / 3600, m = total / 60 % 60, s = total % 60;
            if (h > 0) return $"{h} hours {m} minutes";
            return m > 0 ? $"{m} minutes {s} seconds" : $"{s} seconds";
        }
    }

    // ------------------------------------------------------------------ commands

    [RelayCommand]
    private void StartPreset(int minutes) => _service.StartMinutes(minutes);

    /// <summary>Starts with <see cref="CustomMinutes"/> (remembered as settings.sleepTimer.lastCustomMinutes).</summary>
    [RelayCommand]
    private void StartCustom() => _service.StartCustom(_customMinutes);

    [RelayCommand(CanExecute = nameof(IsActive))]
    private void Extend() => _service.Extend(TimeSpan.FromMinutes(ExtendMinutes));

    [RelayCommand(CanExecute = nameof(IsActive))]
    private void Cancel() => _service.Cancel();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _service.PropertyChanged -= OnServiceChanged;
        _service.Expired -= OnExpired;
        if (ReferenceEquals(Shared, this)) Shared = null;
    }

    private void OnExpired(object? sender, EventArgs e) => Expired?.Invoke(this, EventArgs.Empty);

    private void OnServiceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SleepTimerService.State) or nameof(SleepTimerService.IsActive) or null)
        {
            OnPropertyChanged(nameof(State));
            OnPropertyChanged(nameof(IsActive));
            OnPropertyChanged(nameof(RemainingFraction));
            OnPropertyChanged(nameof(Progress));
            OnPropertyChanged(nameof(RemainingLabel));
            OnPropertyChanged(nameof(IsFading));
            OnPropertyChanged(nameof(ChipToolTip));
            OnPropertyChanged(nameof(ChipAutomationName));
            OnPropertyChanged(nameof(EndsAtLocal));
            OnPropertyChanged(nameof(ActivePresetMinutes));
            ExtendCommand.NotifyCanExecuteChanged();
            CancelCommand.NotifyCanExecuteChanged();
        }
    }
}
