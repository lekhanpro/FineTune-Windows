// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using FineTune.Models;
using FineTune.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Velopack;

namespace FineTune;

/// <summary>
/// Custom entry point (DISABLE_XAML_GENERATED_MAIN):
///  1. <c>VelopackApp.Build().Run()</c> first — handles install / update / uninstall hooks and exits for them;
///     the uninstall hook runs the CrashGuard orphan cleanup and removes the per-user registrations.
///  2. <c>--cleanup-orphans</c>: headless CrashGuard pass (restores apps left redirected to the virtual sink by a crash),
///     used by the uninstaller / watchdog. Skipped while a primary FineTune instance is running.
///  3. Single instance: a secondary launch forwards its arguments (finetune:// URLs, re-launch) to the primary and exits.
///  4. Developer / test modes (<see cref="LaunchOptions"/>): <c>--screenshots &lt;dir&gt;</c>, <c>--fake-engine</c> and
///     <c>--gallery</c> skip the single-instance claim (they never own the tray icon, hotkeys or finetune:// URLs) so they
///     can run next to an installed FineTune.
///  5. XAML bootstrap: XamlCheckProcessRequirements → ComWrappers → Application.Start on a DispatcherQueue sync context.
/// </summary>
public static class Program
{
    public const string CleanupOrphansArgument = "--cleanup-orphans";

    private static readonly object LogGate = new();

    [STAThread]
    public static int Main(string[] args)
    {
        VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ => RunUninstallCleanup())
            .Run();

        args ??= Array.Empty<string>();
        if (args.Any(a => string.Equals(a?.Trim(), CleanupOrphansArgument, StringComparison.OrdinalIgnoreCase)))
        {
            return RunOrphanCleanup(skipWhenPrimaryRunning: true);
        }

        var options = LaunchOptions.Parse(args);
        if (options.IsIsolatedMode)
        {
            return RunIsolated(options);
        }

        var single = new SingleInstanceService();
        bool primary;
        try
        {
            primary = single.TryClaim(args);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
        {
            Log("Single-instance check failed; continuing as primary: " + ex.Message);
            primary = true;
        }
        if (!primary)
        {
            single.Dispose();
            return 0;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log("Unhandled exception (terminating=" + e.IsTerminating + "): " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log("Unobserved task exception: " + e.Exception);
            e.SetObserved();
        };

        var activation = ActivationArguments.Parse(args);

        XamlCheckProcessRequirements();
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(initParams =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App(single, activation, options);
        });

        single.Dispose();
        return 0;
    }

    /// <summary>
    /// <c>--screenshots</c> / <c>--gallery</c> / <c>--fake-engine</c>: no single-instance claim, no tray / hotkeys / URL
    /// registration. Screenshot mode ends the dispatcher loop once the PNGs were written (failures are listed in
    /// <c>errors.txt</c>) and the process exits with code 0.
    /// </summary>
    private static int RunIsolated(LaunchOptions options)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log("Unhandled exception (" + options.Describe() + ", terminating=" + e.IsTerminating + "): " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log("Unobserved task exception (" + options.Describe() + "): " + e.Exception);
            e.SetObserved();
        };

        XamlCheckProcessRequirements();
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(initParams =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App(single: null, new ActivationArguments(Array.Empty<string>(), ShowPopup: false, Background: true), options);
        });
        return 0;
    }

    /// <summary>
    /// Headless CrashGuard pass: FT_Initialize performs OrphanedTapCleanup from the journal before anything else,
    /// FT_RunOrphanCleanup re-runs it explicitly, FT_Shutdown restores anything still redirected.
    /// Exit codes: 0 ok / skipped, 1 cleanup reported a failure, 2 engine unavailable.
    /// </summary>
    public static int RunOrphanCleanup(bool skipWhenPrimaryRunning)
    {
        if (skipWhenPrimaryRunning && IsPrimaryInstanceRunning())
        {
            Log("--cleanup-orphans skipped: FineTune is running and owns its taps.");
            return 0;
        }

        try
        {
            AppPaths.EnsureDirectory(AppPaths.Root);
            using var engine = new NativeAudioEngine();
            var init = engine.Initialize(AppPaths.CrashGuardJournal);
            if (!engine.IsEngineAvailable)
            {
                Log("Orphan cleanup: FineTune.Engine.dll unavailable (" + init.Describe() + ").");
                return 2;
            }
            var cleanup = engine.RunOrphanCleanup();
            var shutdown = engine.Shutdown();
            bool ok = cleanup.IsSuccess() && (shutdown.IsSuccess() || shutdown == EngineResult.NotInitialized);
            Log("Orphan cleanup: init=" + init.Describe() + ", cleanup=" + cleanup.Describe() + ", shutdown=" + shutdown.Describe() + ".");
            return ok ? 0 : 1;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log("Orphan cleanup failed: " + ex);
            return 1;
        }
    }

    /// <summary>Velopack uninstall hook (no UI, must finish within 30 s).</summary>
    private static void RunUninstallCleanup()
    {
        RunOrphanCleanup(skipWhenPrimaryRunning: false);
        try
        {
            SingleInstanceService.UnregisterUrlProtocol();
            new LaunchAtLoginService().SetEnabled(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log("Uninstall cleanup of registrations failed: " + ex.Message);
        }
    }

    private static bool IsPrimaryInstanceRunning()
    {
        if (Mutex.TryOpenExisting(SingleInstanceService.MutexName, out var existing))
        {
            existing.Dispose();
            return true;
        }
        return false;
    }

    /// <summary>Appends a timestamped line to %LOCALAPPDATA%\FineTune\Logs\FineTune.log (best effort, capped at 1 MB).</summary>
    public static void Log(string message)
    {
        try
        {
            lock (LogGate)
            {
                string dir = AppPaths.EnsureDirectory(AppPaths.LogsDirectory);
                string path = Path.Combine(dir, "FineTune.log");
                var info = new FileInfo(path);
                if (info.Exists && info.Length > 1024 * 1024)
                {
                    string old = Path.Combine(dir, "FineTune.old.log");
                    File.Copy(path, old, overwrite: true);
                    File.Delete(path);
                }
                string line = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture) + "  " + message + Environment.NewLine;
                File.AppendAllText(path, line, Encoding.UTF8);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Logging must never take the app down.
        }
    }

    [DllImport("Microsoft.ui.xaml.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern void XamlCheckProcessRequirements();
}

/// <summary>
/// Developer / test launch modes (parsed by <see cref="Program"/>, consumed by <see cref="App"/>):
/// <list type="bullet">
/// <item><c>--fake-engine</c>: <see cref="FakeAudioEngine"/> sample data instead of FineTune.Engine.dll; settings live in
/// <c>%LOCALAPPDATA%\FineTune\FakeEngine\settings.json</c> (never the real settings file). Shows the popup.</item>
/// <item><c>--screenshots &lt;dir&gt;</c> (implies the fake engine): renders every screen off-screen (x = −32000, never
/// activated) in light and dark to <c>&lt;dir&gt;\&lt;screen&gt;-&lt;theme&gt;.png</c>, logs failures to
/// <c>&lt;dir&gt;\errors.txt</c> and exits with code 0.</item>
/// <item><c>--gallery</c>: opens the Material 3 gallery window (debug).</item>
/// </list>
/// </summary>
public sealed record LaunchOptions(string? ScreenshotDirectory, bool FakeEngine, bool Gallery)
{
    public const string ScreenshotsArgument = "--screenshots";
    public const string FakeEngineArgument = "--fake-engine";
    public const string GalleryArgument = "--gallery";

    public static LaunchOptions Default { get; } = new(null, false, false);

    /// <summary>True when screenshots are requested.</summary>
    public bool IsScreenshotMode => ScreenshotDirectory is not null;

    /// <summary>Modes that must not claim the single instance (tray icon, hotkeys, URL protocol).</summary>
    public bool IsIsolatedMode => IsScreenshotMode || FakeEngine || Gallery;

    /// <summary>The fake engine is used for <c>--fake-engine</c> and for screenshots.</summary>
    public bool UseFakeEngine => FakeEngine || IsScreenshotMode;

    public string Describe()
    {
        var parts = new List<string>();
        if (IsScreenshotMode) parts.Add(ScreenshotsArgument + " \"" + ScreenshotDirectory + "\"");
        if (FakeEngine) parts.Add(FakeEngineArgument);
        if (Gallery) parts.Add(GalleryArgument);
        return parts.Count == 0 ? "normal" : string.Join(' ', parts);
    }

    /// <summary>Parses the developer switches; other arguments (finetune:// URLs, --background) are ignored here.</summary>
    public static LaunchOptions Parse(IReadOnlyList<string?>? args)
    {
        if (args is null || args.Count == 0) return Default;
        string? screenshots = null;
        bool fake = false, gallery = false;
        for (int i = 0; i < args.Count; i++)
        {
            string a = (args[i] ?? string.Empty).Trim().Trim('"');
            if (a.Length == 0) continue;
            if (a.StartsWith(ScreenshotsArgument + "=", StringComparison.OrdinalIgnoreCase))
            {
                screenshots = NormalizeDirectory(a[(ScreenshotsArgument.Length + 1)..]);
            }
            else if (string.Equals(a, ScreenshotsArgument, StringComparison.OrdinalIgnoreCase))
            {
                string? next = i + 1 < args.Count ? args[i + 1]?.Trim().Trim('"') : null;
                if (!string.IsNullOrEmpty(next) && !next.StartsWith("--", StringComparison.Ordinal))
                {
                    screenshots = NormalizeDirectory(next);
                    i++;
                }
                else
                {
                    screenshots = NormalizeDirectory(Path.Combine(AppContext.BaseDirectory, "screenshots"));
                }
            }
            else if (string.Equals(a, FakeEngineArgument, StringComparison.OrdinalIgnoreCase))
            {
                fake = true;
            }
            else if (string.Equals(a, GalleryArgument, StringComparison.OrdinalIgnoreCase))
            {
                gallery = true;
            }
        }
        return new LaunchOptions(screenshots, fake, gallery);
    }

    private static string NormalizeDirectory(string path)
    {
        try
        {
            return Path.GetFullPath(Environment.ExpandEnvironmentVariables(path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Path.Combine(AppContext.BaseDirectory, "screenshots");
        }
    }
}
