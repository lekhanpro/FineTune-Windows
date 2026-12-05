// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using CommunityToolkit.Mvvm.ComponentModel;
using FineTune.Models;

namespace FineTune.Services;

/// <summary>
/// Settings → Updates tab logic ("Automatic updates" toggle, "Last checked" + "Check Now").
/// Wraps an <see cref="IUpdateService"/> (Velopack in the App). Automatic checks run at startup when the last
/// check is older than <see cref="AutomaticCheckInterval"/> (24 h) and then every 24 h while enabled.
/// appSettings.automaticUpdateChecks / lastUpdateCheck persist the state.
/// THREADING: call from the UI thread; completions are marshalled through <see cref="IDispatcher"/>.
/// (Named UpdateCoordinator to avoid clashing with Velopack.UpdateManager.)
/// </summary>
public sealed class UpdateCoordinator : ObservableObject, IDisposable
{
    public static readonly TimeSpan AutomaticCheckInterval = TimeSpan.FromHours(24);

    /// <summary>Delay of the first automatic check after startup (keeps launch light).</summary>
    public static readonly TimeSpan StartupCheckDelay = TimeSpan.FromSeconds(30);

    private readonly IUpdateService _service;
    private readonly SettingsManager _settings;
    private readonly IClock _clock;
    private readonly IDispatcher _dispatcher;
    private IDisposable? _timer;
    private UpdateState _state = UpdateState.Idle;
    private UpdateInfo? _availableUpdate;
    private string? _errorMessage;
    private int _downloadProgress;
    private bool _disposed;
    private CancellationTokenSource? _cts;

    public UpdateCoordinator(IUpdateService service, SettingsManager settings, IClock? clock = null, IDispatcher? dispatcher = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _clock = clock ?? SystemClock.Instance;
        _dispatcher = dispatcher ?? ImmediateDispatcher.Instance;
        if (!_service.IsUpdateSupported) _state = UpdateState.NotSupported;
    }

    public string CurrentVersion => _service.CurrentVersion;

    public bool IsUpdateSupported => _service.IsUpdateSupported;

    public UpdateState State
    {
        get => _state;
        private set
        {
            if (SetProperty(ref _state, value))
            {
                OnPropertyChanged(nameof(IsBusy));
                OnPropertyChanged(nameof(StatusText));
            }
        }
    }

    public bool IsBusy => _state is UpdateState.Checking or UpdateState.Downloading;

    public UpdateInfo? AvailableUpdate
    {
        get => _availableUpdate;
        private set => SetProperty(ref _availableUpdate, value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value)) OnPropertyChanged(nameof(StatusText));
        }
    }

    /// <summary>0..100 while <see cref="UpdateState.Downloading"/>.</summary>
    public int DownloadProgress
    {
        get => _downloadProgress;
        private set => SetProperty(ref _downloadProgress, value);
    }

    public bool AutomaticUpdatesEnabled => _settings.AppSettings.AutomaticUpdateChecks;

    public DateTimeOffset? LastChecked => _settings.AppSettings.LastUpdateCheck;

    /// <summary>"Last checked: 5 minutes ago" value part (call <see cref="RefreshRelativeTime"/> periodically).</summary>
    public string LastCheckedDisplay => RelativeTimeFormatter.Format(LastChecked, _clock.UtcNow);

    /// <summary>Human-readable status line for the Updates tab.</summary>
    public string StatusText => _state switch
    {
        UpdateState.Checking => "Checking for updates…",
        UpdateState.UpToDate => $"FineTune {CurrentVersion} is up to date",
        UpdateState.UpdateAvailable => $"Version {_availableUpdate?.Version} is available",
        UpdateState.Downloading => "Downloading update…",
        UpdateState.ReadyToInstall => $"Version {_availableUpdate?.Version} is ready to install",
        UpdateState.NotSupported => "Updates are managed manually for this installation",
        UpdateState.Failed => "Update check failed" + (string.IsNullOrEmpty(_errorMessage) ? string.Empty : ": " + _errorMessage),
        _ => $"FineTune {CurrentVersion}",
    };

    /// <summary>Starts the automatic schedule (call once after settings are loaded).</summary>
    public void Start()
    {
        ThrowIfDisposed();
        ScheduleNextAutomaticCheck();
    }

    public void SetAutomaticUpdatesEnabled(bool enabled)
    {
        _settings.Update(s => s.AppSettings.AutomaticUpdateChecks = enabled);
        OnPropertyChanged(nameof(AutomaticUpdatesEnabled));
        ScheduleNextAutomaticCheck();
    }

    /// <summary>Time until the next automatic check, or null when disabled / unsupported.</summary>
    public TimeSpan? NextAutomaticCheckDelay()
    {
        if (!AutomaticUpdatesEnabled || !_service.IsUpdateSupported) return null;
        var last = LastChecked;
        if (last is null) return StartupCheckDelay;
        var due = last.Value + AutomaticCheckInterval - _clock.UtcNow;
        return due < StartupCheckDelay ? StartupCheckDelay : due;
    }

    /// <summary>"Check Now" (also used by the automatic schedule). Returns the result.</summary>
    public async Task<UpdateCheckResult> CheckNowAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (!_service.IsUpdateSupported)
        {
            State = UpdateState.NotSupported;
            return UpdateCheckResult.NotSupported;
        }
        if (IsBusy) return new UpdateCheckResult(UpdateCheckStatus.Failed, null, "An update operation is already running");

        State = UpdateState.Checking;
        ErrorMessage = null;
        UpdateCheckResult result;
        try
        {
            result = await _service.CheckForUpdatesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            result = UpdateCheckResult.Failure("Cancelled");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException)
        {
            result = UpdateCheckResult.Failure(ex.Message);
        }

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _dispatcher.Post(() =>
        {
            try { ApplyCheckResult(result); }
            finally { tcs.TrySetResult(); }
        });
        await tcs.Task.ConfigureAwait(false);
        return result;
    }

    /// <summary>Downloads the available update; State becomes ReadyToInstall on success.</summary>
    public async Task<bool> DownloadAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        var update = AvailableUpdate;
        if (update is null || IsBusy) return false;
        _cts?.Dispose();
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        State = UpdateState.Downloading;
        DownloadProgress = 0;
        var progress = new DispatcherProgress(p => _dispatcher.Post(() =>
        {
            if (State == UpdateState.Downloading) DownloadProgress = Math.Clamp(p, 0, 100);
        }));
        string? error = null;
        try
        {
            await _service.DownloadUpdateAsync(update, progress, _cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            error = "Download cancelled";
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            error = ex.Message;
        }

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _dispatcher.Post(() =>
        {
            if (error is null)
            {
                DownloadProgress = 100;
                State = UpdateState.ReadyToInstall;
                tcs.TrySetResult(true);
            }
            else
            {
                ErrorMessage = error;
                State = UpdateState.Failed;
                tcs.TrySetResult(false);
            }
        });
        return await tcs.Task.ConfigureAwait(false);
    }

    public void CancelDownload() => _cts?.Cancel();

    /// <summary>Applies the downloaded update and restarts (flush settings first).</summary>
    public void InstallAndRestart()
    {
        var update = AvailableUpdate;
        if (update is null || State != UpdateState.ReadyToInstall) return;
        _settings.FlushSync();
        _service.ApplyUpdateAndRestart(update);
    }

    /// <summary>Applies a downloaded update when the app quits (call from the shutdown path).</summary>
    public void ApplyPendingOnExit()
    {
        var update = AvailableUpdate;
        if (update is not null && State == UpdateState.ReadyToInstall) _service.ApplyUpdateOnExit(update);
    }

    /// <summary>Re-raises <see cref="LastCheckedDisplay"/> (call from a 1-minute UI timer while the tab is visible).</summary>
    public void RefreshRelativeTime() => OnPropertyChanged(nameof(LastCheckedDisplay));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer?.Dispose();
        _timer = null;
        _cts?.Cancel();
        _cts?.Dispose();
    }

    private void ApplyCheckResult(UpdateCheckResult result)
    {
        if (result.Status != UpdateCheckStatus.Failed && result.Status != UpdateCheckStatus.NotSupported)
        {
            var now = _clock.UtcNow;
            _settings.Update(s => s.AppSettings.LastUpdateCheck = now);
            OnPropertyChanged(nameof(LastChecked));
            OnPropertyChanged(nameof(LastCheckedDisplay));
        }
        switch (result.Status)
        {
            case UpdateCheckStatus.UpdateAvailable:
                AvailableUpdate = result.Update;
                State = UpdateState.UpdateAvailable;
                break;
            case UpdateCheckStatus.UpToDate:
                AvailableUpdate = null;
                State = UpdateState.UpToDate;
                break;
            case UpdateCheckStatus.NotSupported:
                State = UpdateState.NotSupported;
                break;
            default:
                ErrorMessage = result.ErrorMessage;
                State = UpdateState.Failed;
                break;
        }
        ScheduleNextAutomaticCheck();
    }

    private void ScheduleNextAutomaticCheck()
    {
        _timer?.Dispose();
        _timer = null;
        if (_disposed) return;
        var delay = NextAutomaticCheckDelay();
        if (delay is null) return;
        _timer = _clock.Schedule(delay.Value, () => _dispatcher.Post(() =>
        {
            if (_disposed || !AutomaticUpdatesEnabled) return;
            _timer = null;
            if (IsBusy || State is UpdateState.ReadyToInstall) { ScheduleNextAutomaticCheck(); return; }
            _ = CheckNowAsync();
        }));
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(UpdateCoordinator));
    }

    /// <summary>Synchronous IProgress (System.Progress would post to an arbitrary SynchronizationContext).</summary>
    private sealed class DispatcherProgress : IProgress<int>
    {
        private readonly Action<int> _report;

        public DispatcherProgress(Action<int> report) => _report = report;

        public void Report(int value) => _report(value);
    }
}
