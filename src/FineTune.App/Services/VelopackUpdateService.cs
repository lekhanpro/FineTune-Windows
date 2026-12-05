// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Reflection;
using Velopack;
using Velopack.Sources;

namespace FineTune.Services;

/// <summary>
/// <see cref="IUpdateService"/> over Velopack: UpdateManager + GithubSource("https://github.com/lekhanpro/FineTune-Windows").
/// Portable / development builds (not installed by Velopack) report <see cref="IsUpdateSupported"/> = false.
/// <c>VelopackApp.Build().Run()</c> must be the first statement of Program.Main (Shell agent).
/// </summary>
public sealed class VelopackUpdateService : IUpdateService
{
    public const string RepositoryUrl = "https://github.com/lekhanpro/FineTune-Windows";

    private readonly UpdateManager _manager;
    private readonly object _gate = new();
    private Velopack.UpdateInfo? _pending;

    public VelopackUpdateService(bool includePrereleases = false)
    {
        _manager = new UpdateManager(new GithubSource(RepositoryUrl, null, includePrereleases));
    }

    public string CurrentVersion
    {
        get
        {
            try
            {
                if (_manager.IsInstalled && _manager.CurrentVersion is { } v) return v.ToString();
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException)
            {
                // Fall back to the assembly version.
            }
            var asm = Assembly.GetEntryAssembly() ?? typeof(VelopackUpdateService).Assembly;
            string? info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrEmpty(info))
            {
                int plus = info.IndexOf('+');
                return plus > 0 ? info[..plus] : info;
            }
            return asm.GetName().Version?.ToString(3) ?? "1.0.0";
        }
    }

    public bool IsUpdateSupported
    {
        get
        {
            try
            {
                return _manager.IsInstalled;
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException)
            {
                return false;
            }
        }
    }

    public async Task<FineTune.Models.UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        if (!IsUpdateSupported) return FineTune.Models.UpdateCheckResult.NotSupported;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var info = await _manager.CheckForUpdatesAsync().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (info is null)
            {
                lock (_gate) _pending = null;
                return FineTune.Models.UpdateCheckResult.UpToDate;
            }
            lock (_gate) _pending = info;
            var target = info.TargetFullRelease;
            bool delta = info.DeltasToTarget is { Length: > 0 };
            long size = delta ? info.DeltasToTarget!.Sum(d => d.Size) : target.Size;
            return FineTune.Models.UpdateCheckResult.Available(new FineTune.Models.UpdateInfo(
                target.Version.ToString(),
                string.IsNullOrWhiteSpace(target.NotesMarkdown) ? null : target.NotesMarkdown,
                size,
                delta));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return FineTune.Models.UpdateCheckResult.Failure(ex.Message);
        }
    }

    public async Task DownloadUpdateAsync(FineTune.Models.UpdateInfo update, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        var pending = RequirePending(update);
        await _manager.DownloadUpdatesAsync(pending, p => progress?.Report(p), cancelToken: cancellationToken).ConfigureAwait(false);
    }

    public void ApplyUpdateAndRestart(FineTune.Models.UpdateInfo update)
    {
        var pending = RequirePending(update);
        _manager.ApplyUpdatesAndRestart(pending.TargetFullRelease);
    }

    public void ApplyUpdateOnExit(FineTune.Models.UpdateInfo update)
    {
        var pending = RequirePending(update);
        _manager.WaitExitThenApplyUpdates(pending.TargetFullRelease, silent: true, restart: false);
    }

    private Velopack.UpdateInfo RequirePending(FineTune.Models.UpdateInfo update)
    {
        lock (_gate)
        {
            if (_pending is null || !string.Equals(_pending.TargetFullRelease.Version.ToString(), update.Version, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The update was not found by the last check. Check for updates again.");
            }
            return _pending;
        }
    }
}
