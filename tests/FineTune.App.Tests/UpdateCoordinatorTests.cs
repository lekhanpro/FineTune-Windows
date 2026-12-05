// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;
using FineTune.Services;

namespace FineTune.Tests;

public class UpdateCoordinatorTests
{
    private sealed class FakeUpdateService : IUpdateService
    {
        public string CurrentVersion => "1.0.0";
        public bool IsUpdateSupported { get; set; } = true;
        public UpdateCheckResult NextResult { get; set; } = UpdateCheckResult.UpToDate;
        public int Checks { get; private set; }
        public UpdateInfo? Applied { get; private set; }
        public bool FailDownload { get; set; }

        public Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
        {
            Checks++;
            return Task.FromResult(NextResult);
        }

        public Task DownloadUpdateAsync(UpdateInfo update, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
        {
            if (FailDownload) throw new IOException("disk full");
            progress?.Report(50);
            return Task.CompletedTask;
        }

        public void ApplyUpdateAndRestart(UpdateInfo update) => Applied = update;

        public void ApplyUpdateOnExit(UpdateInfo update) => Applied = update;
    }

    private static (UpdateCoordinator C, FakeUpdateService S, SettingsManager Settings, ManualClock Clock, TempDir Dir) Create(bool supported = true)
    {
        var dir = new TempDir();
        var clock = new ManualClock();
        var settings = new SettingsManager(dir.File("settings.json"), clock);
        settings.Load();
        var service = new FakeUpdateService { IsUpdateSupported = supported };
        return (new UpdateCoordinator(service, settings, clock, ImmediateDispatcher.Instance), service, settings, clock, dir);
    }

    [Fact]
    public async Task CheckNow_UpToDate_RecordsLastChecked()
    {
        var (c, s, settings, clock, dir) = Create();
        using (dir)
        {
            Assert.Equal("Never", c.LastCheckedDisplay);
            var r = await c.CheckNowAsync();
            Assert.Equal(UpdateCheckStatus.UpToDate, r.Status);
            Assert.Equal(UpdateState.UpToDate, c.State);
            Assert.Equal(clock.UtcNow, settings.AppSettings.LastUpdateCheck);
            Assert.Equal("Just now", c.LastCheckedDisplay);
            clock.Advance(TimeSpan.FromMinutes(5));
            Assert.Equal("5 minutes ago", c.LastCheckedDisplay);
            Assert.Equal("FineTune 1.0.0 is up to date", c.StatusText);
            c.Dispose();
            settings.Dispose();
        }
    }

    [Fact]
    public async Task UpdateAvailable_DownloadAndInstall()
    {
        var (c, s, settings, clock, dir) = Create();
        using (dir)
        {
            var info = new UpdateInfo("1.1.0", "notes", 5 * 1024 * 1024, IsDelta: true);
            s.NextResult = UpdateCheckResult.Available(info);
            await c.CheckNowAsync();
            Assert.Equal(UpdateState.UpdateAvailable, c.State);
            Assert.Equal("5.0 MB", c.AvailableUpdate!.DownloadSizeDisplay);
            Assert.True(await c.DownloadAsync());
            Assert.Equal(UpdateState.ReadyToInstall, c.State);
            Assert.Equal(100, c.DownloadProgress);
            c.InstallAndRestart();
            Assert.Same(info, s.Applied);
            c.Dispose();
            settings.Dispose();
        }
    }

    [Fact]
    public async Task DownloadFailure_SetsFailedState()
    {
        var (c, s, settings, clock, dir) = Create();
        using (dir)
        {
            s.NextResult = UpdateCheckResult.Available(new UpdateInfo("2.0.0", null, 0, false));
            s.FailDownload = true;
            await c.CheckNowAsync();
            Assert.False(await c.DownloadAsync());
            Assert.Equal(UpdateState.Failed, c.State);
            Assert.Equal("disk full", c.ErrorMessage);
            c.Dispose();
            settings.Dispose();
        }
    }

    [Fact]
    public void AutomaticChecks_RunAfterStartupDelay_ThenDaily()
    {
        var (c, s, settings, clock, dir) = Create();
        using (dir)
        {
            c.Start();
            Assert.Equal(UpdateCoordinator.StartupCheckDelay, c.NextAutomaticCheckDelay());
            clock.Advance(TimeSpan.FromSeconds(29));
            Assert.Equal(0, s.Checks);
            clock.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(1, s.Checks);
            clock.Advance(TimeSpan.FromHours(23));
            Assert.Equal(1, s.Checks);
            clock.Advance(TimeSpan.FromHours(1));
            Assert.Equal(2, s.Checks);

            c.SetAutomaticUpdatesEnabled(false);
            Assert.Null(c.NextAutomaticCheckDelay());
            clock.Advance(TimeSpan.FromDays(3));
            Assert.Equal(2, s.Checks);
            Assert.False(settings.AppSettings.AutomaticUpdateChecks);
            c.Dispose();
            settings.Dispose();
        }
    }

    [Fact]
    public async Task UnsupportedInstall_NeverChecks()
    {
        var (c, s, settings, clock, dir) = Create(supported: false);
        using (dir)
        {
            Assert.Equal(UpdateState.NotSupported, c.State);
            c.Start();
            clock.Advance(TimeSpan.FromDays(2));
            Assert.Equal(UpdateCheckStatus.NotSupported, (await c.CheckNowAsync()).Status);
            Assert.Equal(0, s.Checks);
            c.Dispose();
            settings.Dispose();
        }
    }

    [Theory]
    [InlineData(30, "Just now")]
    [InlineData(60, "1 minute ago")]
    [InlineData(7200, "2 hours ago")]
    [InlineData(100000, "Yesterday")]
    [InlineData(864000, "10 days ago")]
    public void RelativeTime(int secondsAgo, string expected)
    {
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(expected, RelativeTimeFormatter.Format(now.AddSeconds(-secondsAgo), now));
    }
}
