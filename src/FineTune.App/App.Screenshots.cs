// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Globalization;
using System.Reflection;
using System.Text;
using FineTune.Material;
using FineTune.Models;
using FineTune.Services;
using FineTune.ViewModels;
using FineTune.Views;
using Microsoft.UI.Xaml;

namespace FineTune;

/// <summary>
/// <c>FineTune.exe --screenshots &lt;dir&gt;</c>: renders every screen with <see cref="FakeAudioEngine"/> sample data,
/// entirely off-screen (windows parked at x = −32000, never activated, <c>WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE</c>), in
/// light and dark, via <c>RenderTargetBitmap</c> to <c>&lt;dir&gt;\&lt;screen&gt;-&lt;theme&gt;.png</c>; writes
/// <c>screenshots.txt</c> (one line per PNG with its pixel size), <c>errors.txt</c> when anything failed, then exits with
/// code 0. A watchdog ends the process after <see cref="ScreenshotWatchdog"/> so a hung render can never block a test run.
/// <para>Screens: <c>popup</c>, <c>popup-edit</c>, <c>popup-eq</c>, <c>popup-inspector</c>, <c>popup-jam</c>,
/// <c>settings-&lt;tab&gt;</c> (every <see cref="SettingsViewModel.TabTags"/>), <c>hud-tahoe</c>, <c>hud-tahoe-app</c>,
/// <c>hud-classic</c>, <c>gallery</c>, <c>jamroom</c>. Windows implementing <see cref="ICaptureTarget"/> lay themselves out;
/// others are captured generically.</para>
/// </summary>
public partial class App
{
    /// <summary>Constant FakeAudioEngine animation time used for deterministic screenshots (seconds).</summary>
    public const double ScreenshotAnimationTime = 1.25;

    /// <summary>Hard limit for the whole screenshot run.</summary>
    public static readonly TimeSpan ScreenshotWatchdog = TimeSpan.FromMinutes(4);

    private const double SettingsWidth = 720;
    private const double SettingsHeight = 560;
    private const double JamRoomWidth = 720;
    private const double JamRoomHeight = 520;

    private static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(700);
    private static readonly (string Name, AppearanceMode Mode, ElementTheme Theme)[] CaptureThemes =
    {
        ("light", AppearanceMode.Light, ElementTheme.Light),
        ("dark", AppearanceMode.Dark, ElementTheme.Dark),
    };

    private readonly List<string> _captureErrors = new();
    private readonly List<string> _captureManifest = new();
    private Timer? _screenshotWatchdog;

    private async Task RunScreenshotModeAsync()
    {
        string dir = _options.ScreenshotDirectory!;
        Directory.CreateDirectory(dir);
        foreach (string stale in new[] { "errors.txt", "screenshots.txt" })
        {
            try { File.Delete(Path.Combine(dir, stale)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Program.Log("Screenshots: " + ex.Message); }
        }
        _screenshotWatchdog = new Timer(_ => OnScreenshotWatchdog(dir), null, ScreenshotWatchdog, Timeout.InfiniteTimeSpan);
        Program.Log("Screenshots: rendering into " + dir + ".");

        try
        {
            SeedScreenshotData(dir);
            await Task.Delay(SettleDelay);
            foreach (var theme in CaptureThemes)
            {
                ApplyCaptureTheme(theme.Mode);
                await Task.Delay(SettleDelay);
                await CapturePopupAsync(dir, theme.Name, theme.Theme);
                await CaptureSettingsAsync(dir, theme.Name, theme.Theme);
                await CaptureHudsAsync(dir, theme.Name, theme.Theme);
                await CaptureGalleryAsync(dir, theme.Name, theme.Theme);
                await CaptureJamRoomAsync(dir, theme.Name, theme.Theme);
            }
        }
        catch (Exception ex)
        {
            RecordCaptureError("screenshot run", ex);
        }
        finally
        {
            FinishScreenshotRun(dir);
        }
    }

    // ------------------------------------------------------------------ data

    private void SeedScreenshotData(string dir)
    {
        if (_fakeEngine is not null) _fakeEngine.WriteRecordingFiles = false;
        _recorder?.SetOutputFolder(Path.Combine(dir, "recordings"));

        if (_scenes is not null && _scenes.Scenes.Count == 0)
        {
            _scenes.SaveScene("Focus", "headphones", _coordinator?.OutputDevices.Skip(1).FirstOrDefault()?.Uid);
            _scenes.SaveScene("Movie night", "movie");
            _scenes.SaveScene("Gaming", "sports_esports");
            _scenes.ApplyScene("Focus", animate: false);
        }

        // A live jam room, an app recording and a running sleep timer so every indicator has something to show.
        TryStep("jam room start", () =>
        {
            var result = _jam!.Start();
            if (!result.IsSuccess()) throw new InvalidOperationException("JamRoomService.Start returned " + result.Describe());
            _jam.SetVisible(true);
            _jam.PollNow();
        });
        TryStep("app recording", () =>
        {
            var app = _coordinator?.Apps.FirstOrDefault();
            if (app is null) return;
            var result = _recorder!.TryStartAppRecording(app.AppId, app.DisplayName, out _);
            if (!result.IsSuccess()) throw new InvalidOperationException("TryStartAppRecording returned " + result.Describe());
        });
        TryStep("sleep timer", () => _sleep?.StartMinutes(30));
    }

    private void ApplyCaptureTheme(AppearanceMode mode)
    {
        _settings?.Update(d => d.AppSettings.Appearance = mode);
        if (_settings is not null) ThemeService.Current.ApplySettings(_settings.AppSettings);
        ThemeService.Current.SetMode(mode);
    }

    // ------------------------------------------------------------------ screens

    private async Task CapturePopupAsync(string dir, string theme, ElementTheme elementTheme)
    {
        TrayPopupViewModel vm;
        TrayPopupWindow window;
        try
        {
            CreatePopup(); // same construction + slot wiring as the normal shell
            vm = _popupViewModel ?? throw new InvalidOperationException("The popup view model was not created.");
            window = _popup ?? throw new InvalidOperationException("The popup window was not created.");
        }
        catch (Exception ex)
        {
            RecordCaptureError("popup (construction)", ex);
            return;
        }

        async Task Shot(string screen, Action? setup)
        {
            try
            {
                ResetPopupState(vm);
                setup?.Invoke();
                await Task.Delay(SettleDelay);
                FrameworkElement target = await ShowPopupForCaptureAsync(window, vm, elementTheme);
                await SaveAsync(dir, screen, theme, target);
            }
            catch (Exception ex)
            {
                RecordCaptureError(screen + "-" + theme, ex);
            }
        }

        await Shot("popup", null);
        await Shot("popup-edit", () => vm.IsEditMode = true);
        await Shot("popup-eq", () =>
        {
            var row = vm.AppRows.FirstOrDefault() ?? throw new InvalidOperationException("The popup lists no apps.");
            row.IsEQExpanded = true;
        });
        await Shot("popup-inspector", () =>
        {
            vm.IsEditMode = true;
            var row = vm.DeviceRows.FirstOrDefault() ?? throw new InvalidOperationException("The popup lists no devices.");
            row.IsInspectorExpanded = true;
        });
        await Shot("popup-jam", () => SelectPopupJamTab(vm));
        ResetPopupState(vm);
    }

    private static void ResetPopupState(TrayPopupViewModel vm)
    {
        vm.CollapseAppEQ();
        vm.CollapseDeviceInspector();
        if (vm.IsEditMode) vm.IsEditMode = false;
        if (vm.SelectedTabIndex != 0) vm.SelectedTabIndex = 0;
        if (!vm.IsOpen) vm.OnOpened();
    }

    /// <summary>The Jam tab is the popup's third header tab: a <c>ShowJamTab()</c> method, else tab index 2.</summary>
    private static void SelectPopupJamTab(TrayPopupViewModel vm)
    {
        MethodInfo? method = vm.GetType().GetMethod("ShowJamTab", BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes);
        if (method is not null)
        {
            method.Invoke(vm, null);
            return;
        }
        vm.SelectedTabIndex = 2;
        if (vm.SelectedTabIndex != 2) throw new InvalidOperationException("The popup has no Jam tab (SelectedTabIndex = 2 was rejected).");
    }

    private static async Task<FrameworkElement> ShowPopupForCaptureAsync(TrayPopupWindow window, TrayPopupViewModel vm, ElementTheme theme)
    {
        if ((object)window is ICaptureTarget target)
        {
            target.ShowForCapture(theme);
            await Task.Delay(SettleDelay);
            return target.CaptureRoot;
        }

        var root = window.Content as FrameworkElement ?? throw new InvalidOperationException("The popup window has no content.");
        root.RequestedTheme = theme;
        CaptureSupport.ShowOffscreen(window, vm.PopupWidth, vm.MaxPopupHeight);
        await Task.Delay(SettleDelay);
        double height = CaptureSupport.MeasureHeight(root, vm.PopupWidth, 120, vm.MaxPopupHeight);
        CaptureSupport.ShowOffscreen(window, vm.PopupWidth, height);
        await Task.Delay(SettleDelay);
        return root;
    }

    /// <summary>
    /// Shows <paramref name="window"/> for capture: through <see cref="ICaptureTarget"/> when it implements it, else
    /// generically (theme on the root, parked off-screen as a never-activated tool window of the given size).
    /// </summary>
    private static FrameworkElement ShowWindowForCapture(Window window, ElementTheme theme, double widthDip, double heightDip)
    {
        if (window is ICaptureTarget target)
        {
            target.ShowForCapture(theme);
            return target.CaptureRoot;
        }
        var root = window.Content as FrameworkElement
                   ?? throw new InvalidOperationException(window.GetType().Name + " has no content.");
        root.RequestedTheme = theme;
        CaptureSupport.ShowOffscreen(window, widthDip, heightDip);
        return root;
    }

    private async Task CaptureSettingsAsync(string dir, string theme, ElementTheme elementTheme)
    {
        SettingsWindow? window;
        try
        {
            window = GetOrCreateSettingsWindow() ?? throw new InvalidOperationException("Settings services are not available.");
        }
        catch (Exception ex)
        {
            RecordCaptureError("settings (construction)", ex);
            return;
        }

        foreach (string tag in SettingsViewModel.TabTags)
        {
            string screen = "settings-" + tag;
            try
            {
                window.NavigateTo(tag);
                ShowWindowForCapture(window, elementTheme, SettingsWidth, SettingsHeight);
                await Task.Delay(SettleDelay);
                // Again after the page finished loading (ICaptureTarget windows re-measure their content).
                FrameworkElement root = ShowWindowForCapture(window, elementTheme, SettingsWidth, SettingsHeight);
                await Task.Delay(SettleDelay);
                await SaveAsync(dir, screen, theme, root);
            }
            catch (Exception ex)
            {
                RecordCaptureError(screen + "-" + theme, ex);
            }
        }
    }

    private async Task CaptureHudsAsync(string dir, string theme, ElementTheme elementTheme)
    {
        if (_coordinator is null) return;
        var device = _coordinator.DefaultOutputDevice ?? _coordinator.OutputDevices.FirstOrDefault();
        var app = _coordinator.Apps.FirstOrDefault();
        using var vm = new HudViewModel(_coordinator);

        async Task Shot(string screen, Func<Window> create, Action load, HudStyle style)
        {
            Window? hud = null;
            try
            {
                load();
                hud = create();
                var metrics = style.Metrics();
                FrameworkElement root = ShowWindowForCapture(hud, elementTheme, metrics.Width, metrics.Height);
                await Task.Delay(SettleDelay);
                await SaveAsync(dir, screen, theme, root);
            }
            catch (Exception ex)
            {
                RecordCaptureError(screen + "-" + theme, ex);
            }
            finally
            {
                hud?.Close();
            }
        }

        void LoadDevice() => vm.ShowDevice(device?.Uid, device?.Name ?? "Speakers", device?.Volume ?? 0.62, device?.IsMuted ?? false);

        await Shot("hud-tahoe", () => new TahoeHudWindow(vm) { Icons = _icons }, LoadDevice, HudStyle.Tahoe);
        await Shot("hud-tahoe-app", () => new TahoeHudWindow(vm) { Icons = _icons },
            () => vm.ShowApp(app?.AppId, app?.DisplayName ?? "Spotify", app?.Volume ?? 0.8, app?.IsMuted ?? false, muteVariant: false),
            HudStyle.Tahoe);
        await Shot("hud-classic", () => new ClassicHudWindow(vm), LoadDevice, HudStyle.Classic);
    }

    private async Task CaptureGalleryAsync(string dir, string theme, ElementTheme elementTheme)
    {
        try
        {
            if (_galleryWindow is null)
            {
                _galleryWindow = new GalleryWindow();
                _galleryWindow.MoveOffscreen();
                CaptureSupport.ShowOffscreen(_galleryWindow, GalleryWindow.DefaultWidth, GalleryWindow.DefaultHeight);
                await Task.Delay(TimeSpan.FromSeconds(2));
            }
            FrameworkElement page = elementTheme == ElementTheme.Dark ? _galleryWindow.DarkGallery : _galleryWindow.LightGallery;
            await SaveAsync(dir, "gallery", theme, page);
        }
        catch (Exception ex)
        {
            RecordCaptureError("gallery-" + theme, ex);
        }
    }

    private async Task CaptureJamRoomAsync(string dir, string theme, ElementTheme elementTheme)
    {
        try
        {
            Window window = GetOrCreateJamRoomWindow(out string? error)
                            ?? throw new InvalidOperationException("JamRoomWindow could not be created: " + error);
            FrameworkElement root = ShowWindowForCapture(window, elementTheme, JamRoomWidth, JamRoomHeight);
            await Task.Delay(SettleDelay + SettleDelay);
            await SaveAsync(dir, "jamroom", theme, root);
        }
        catch (Exception ex)
        {
            RecordCaptureError("jamroom-" + theme, ex);
        }
    }

    // ------------------------------------------------------------------ output

    private async Task SaveAsync(string dir, string screen, string theme, FrameworkElement element)
    {
        string file = screen + "-" + theme + ".png";
        var (w, h) = await CaptureSupport.RenderToPngAsync(element, Path.Combine(dir, file));
        lock (_captureErrors) _captureManifest.Add(file + " " + w.ToString(CultureInfo.InvariantCulture) + "x" + h.ToString(CultureInfo.InvariantCulture));
        Program.Log("Screenshots: " + file + " (" + w + "x" + h + ").");
    }

    private void TryStep(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            RecordCaptureError(what, ex);
        }
    }

    private void RecordCaptureError(string what, Exception ex)
    {
        Exception inner = ex is TargetInvocationException { InnerException: { } i } ? i : ex;
        string line = what + ": " + inner.GetType().Name + ": " + inner.Message;
        lock (_captureErrors) _captureErrors.Add(line + Environment.NewLine + "    " + (inner.StackTrace ?? string.Empty).Replace(Environment.NewLine, Environment.NewLine + "    ", StringComparison.Ordinal));
        Program.Log("Screenshots: " + line);
    }

    private void WriteScreenshotReports(string dir)
    {
        try
        {
            string[] manifest, errors;
            lock (_captureErrors)
            {
                manifest = _captureManifest.ToArray();
                errors = _captureErrors.ToArray();
            }
            File.WriteAllLines(Path.Combine(dir, "screenshots.txt"), manifest, Encoding.UTF8);
            if (errors.Length > 0) File.WriteAllLines(Path.Combine(dir, "errors.txt"), errors, Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Program.Log("Screenshots: could not write the reports: " + ex.Message);
        }
    }

    private void FinishScreenshotRun(string dir)
    {
        _screenshotWatchdog?.Dispose();
        _screenshotWatchdog = null;
        WriteScreenshotReports(dir);
        Program.Log("Screenshots: done, " + _captureManifest.Count + " PNG(s), " + _captureErrors.Count + " error(s).");
        if (_shuttingDown) return;
        ShutDownServices();
        Exit();
    }

    private void OnScreenshotWatchdog(string dir)
    {
        lock (_captureErrors) _captureErrors.Add("watchdog: the screenshot run did not finish within " + ScreenshotWatchdog.TotalSeconds + " s; exiting.");
        WriteScreenshotReports(dir);
        Program.Log("Screenshots: watchdog fired; exiting.");
        Environment.Exit(0);
    }
}
