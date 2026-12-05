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
///  4. XAML bootstrap: XamlCheckProcessRequirements → ComWrappers → Application.Start on a DispatcherQueue sync context.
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
            _ = new App(single, activation);
        });

        single.Dispose();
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
