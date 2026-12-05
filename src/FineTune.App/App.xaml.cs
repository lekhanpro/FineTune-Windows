// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.DesignSystem;
using FineTune.Interop;
using FineTune.Models;
using FineTune.Services;
using FineTune.ViewModels;
using FineTune.Views;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace FineTune;

/// <summary>
/// Composition root (see docs/CORE_API.md §1, docs/UI_POPUP_API.md, docs/SHELL_APP_API.md). FineTune is a tray
/// application: no window is shown at startup except the tray popup on a plain manual launch.
/// <para>Startup: settings → engine (CrashGuard journal) → coordinator → AutoEQ → shortcuts / hotkeys → toasts →
/// Bluetooth → updates → tray icon → popup → HUD → media-key router → single-instance IPC + finetune:// URLs.</para>
/// <para>Shutdown (Quit, or WM_QUERYENDSESSION / WM_ENDSESSION): <c>SettingsManager.FlushSync</c> and
/// <c>FT_Shutdown</c> (restores every app redirected to the virtual sink) happen synchronously.</para>
/// </summary>
public partial class App : Application
{
    private static readonly TimeSpan SessionEndRecoveryDelay = TimeSpan.FromSeconds(20);

    private readonly SingleInstanceService _single;
    private readonly ActivationArguments _launchActivation;

    private DispatcherQueue? _queue;
    private DispatcherQueueDispatcher? _dispatcher;
    private SettingsManager? _settings;
    private HttpClient? _http;
    private AutoEQProfileManager? _autoEq;
    private NativeAudioEngine? _engine;
    private AudioEngineCoordinator? _coordinator;
    private ShortcutsRegistry? _shortcuts;
    private GlobalHotkeyService? _hotkeys;
    private UrlHandler? _urls;
    private ToastService? _toasts;
    private BluetoothDeviceMonitor? _bluetooth;
    private LaunchAtLoginService? _launchAtLogin;
    private UpdateCoordinator? _updates;
    private AppIconService? _icons;
    private TrayIconCoordinator? _tray;
    private TrayPopupViewModel? _popupViewModel;
    private TrayPopupWindow? _popup;
    private HudController? _hud;
    private MediaKeyRouter? _router;
    private SettingsViewModel? _settingsViewModel;
    private SettingsWindow? _settingsWindow;
    private DispatcherQueueTimer? _sessionRecoveryTimer;
    private AppearanceMode _appliedAppearance;
    private bool _launched;
    private bool _sessionEnded;
    private bool _shuttingDown;

    public App(SingleInstanceService single, ActivationArguments launchActivation)
    {
        _single = single ?? throw new ArgumentNullException(nameof(single));
        _launchActivation = launchActivation ?? new ActivationArguments(Array.Empty<string>(), ShowPopup: false, Background: true);
        Instance = this;
        InitializeComponent();
        // Tray app: closing Settings / HUD windows must never end the dispatcher loop — only Quit does.
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
        UnhandledException += OnUnhandledException;
    }

    /// <summary>The running application (null before construction).</summary>
    public static App? Instance { get; private set; }

    public AudioEngineCoordinator Coordinator => _coordinator ?? throw NotLaunched();

    public SettingsManager Settings => _settings ?? throw NotLaunched();

    public ShortcutsRegistry Shortcuts => _shortcuts ?? throw NotLaunched();

    public GlobalHotkeyService Hotkeys => _hotkeys ?? throw NotLaunched();

    public UpdateCoordinator Updates => _updates ?? throw NotLaunched();

    public ILaunchAtLoginService LaunchAtLogin => _launchAtLogin ?? throw NotLaunched();

    public AutoEQProfileManager AutoEQ => _autoEq ?? throw NotLaunched();

    public AppIconService Icons => _icons ?? throw NotLaunched();

    public IDispatcher Dispatcher => _dispatcher ?? throw NotLaunched();

    public TrayIconCoordinator Tray => _tray ?? throw NotLaunched();

    // ------------------------------------------------------------------ startup

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        if (_launched) return;
        _launched = true;

        _queue = DispatcherQueue.GetForCurrentThread();
        var dispatcher = _dispatcher = new DispatcherQueueDispatcher(_queue);
        AccentColorService.Start(Resources, _queue);

        // Settings (migrates v10 / v11, recovers corrupt files).
        var settings = _settings = new SettingsManager();
        settings.SaveFailed += (_, message) => Program.Log("Settings save failed: " + message);
        settings.Load();
        if (settings.LoadOutcome is not (SettingsLoadOutcome.Loaded or SettingsLoadOutcome.None)) Program.Log("Settings: " + settings.LoadOutcome + " (from v" + settings.LoadedFromVersion + ").");

        // AutoEQ catalog + engine + coordinator.
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("FineTune-Windows");
        var autoEq = _autoEq = new AutoEQProfileManager(new AutoEQFetcher(_http), settings);
        var resolver = new TargetAppResolver(new WindowsForegroundAppProvider());
        _engine = new NativeAudioEngine();
        var coordinator = _coordinator = new AudioEngineCoordinator(_engine, settings, SystemClock.Instance, dispatcher, autoEq, resolver);
        coordinator.Diagnostic += (_, e) => { if (e.Level >= EngineLogLevel.Warning) Program.Log("Engine " + e.Level + ": " + e.Message); };
        var init = coordinator.Start(AppPaths.CrashGuardJournal);
        Program.Log("FineTune started: engine " + init.Describe() + ", tier " + coordinator.Tier + ", engine available " + _engine.IsEngineAvailable + ".");
        Observe(autoEq.LoadAsync(), "AutoEQ catalog load");

        // Global shortcuts (the MediaKeyRouter executes them; see below).
        _shortcuts = new ShortcutsRegistry(settings);
        _hotkeys = new GlobalHotkeyService(_shortcuts, dispatcher);
        _hotkeys.Start();
        if (_hotkeys.RegistrationFailures.Count > 0) Program.Log("Hotkeys already taken by other apps: " + string.Join(", ", _hotkeys.RegistrationFailures) + ".");

        _urls = new UrlHandler(coordinator);

        // Toasts (device disconnected).
        _toasts = new ToastService();
        _toasts.Failed += (_, message) => Program.Log("Toast: " + message);
        _toasts.Register();
        coordinator.DeviceDisconnected += (_, e) => _toasts?.ShowDeviceDisconnected(e);
        _toasts.ActivationRequested += (_, _) => dispatcher.Post(ShowPopup);

        _bluetooth = new BluetoothDeviceMonitor(dispatcher);
        _launchAtLogin = new LaunchAtLoginService();
        _updates = new UpdateCoordinator(new VelopackUpdateService(), settings, SystemClock.Instance, dispatcher);
        _icons = new AppIconService();

        // Tray icon.
        var tray = _tray = new TrayIconCoordinator(coordinator, settings, dispatcher);
        tray.LeftClicked += (_, e) => _popup?.Toggle(e.IconBounds, e.Anchor);
        tray.OpenRequested += (_, _) => ShowPopup();
        tray.SettingsRequested += (_, _) => ShowSettings();
        tray.QuitRequested += (_, _) => Quit();
        tray.SessionEnding += (_, _) => OnSessionEnding();
        tray.ThemeChanged += (_, _) => ApplyTheme();

        // Tray popup.
        _popupViewModel = new TrayPopupViewModel(coordinator, autoEq, _bluetooth, SystemClock.Instance, dispatcher);
        _popup = new TrayPopupWindow(_popupViewModel, _icons);
        _popupViewModel.SettingsRequested += (_, _) => ShowSettings();
        _popupViewModel.QuitRequested += (_, _) => Quit();
        _popupViewModel.InstallFullDspRequested += (_, _) => ShowSettings("audio");
        _popup.Opened += (_, _) => _hud?.Hide();
        coordinator.TogglePopupRequested += (_, _) => TogglePopup();

        // Volume HUD + media keys / hotkeys routing.
        _hud = new HudController(coordinator, _queue)
        {
            IsPopupOpen = () => _popup?.IsOpen == true,
            PopupHwnd = () => _popup?.Hwnd ?? IntPtr.Zero,
        };
        _router = new MediaKeyRouter(coordinator, _shortcuts, _hud, tray);
        _router.Start();

        // Single instance IPC + finetune:// protocol.
        _single.ActivationReceived += (_, activation) => dispatcher.Post(() => HandleActivation(activation));
        _single.ServerError += (_, message) => Program.Log("Single-instance server: " + message);
        _single.StartServer();
        if (!_single.RegisterUrlProtocol()) Program.Log("Could not register the finetune:// URL protocol.");

        tray.Start();
        _updates.Start();
        if (settings.AppSettings.LaunchAtLogin && !_launchAtLogin.RepairIfStale()) Program.Log("Could not repair the Launch at Login entry.");
        _bluetooth.Start();

        _appliedAppearance = settings.AppSettings.Appearance;
        settings.Changed += OnSettingsChanged;
        settings.DataReplaced += OnSettingsDataReplaced;

        // Launch arguments of this (primary) instance: URLs run now; a plain manual launch shows the popup once the
        // tray icon exists (it anchors to it). "--background" (Launch at Login) stays silent.
        dispatcher.Post(() => HandleActivation(_launchActivation));
    }

    // ------------------------------------------------------------------ public shell actions

    /// <summary>Shows the tray popup next to the tray icon (or at the cursor when the icon is in the overflow).</summary>
    public void ShowPopup()
    {
        if (_shuttingDown || _popup is null) return;
        _popup.ShowAt(_tray?.GetIconBounds(), CursorPosition());
    }

    /// <summary>Toggles the tray popup (togglePopup global shortcut).</summary>
    public void TogglePopup()
    {
        if (_shuttingDown || _popup is null) return;
        _popup.Toggle(_tray?.GetIconBounds(), CursorPosition());
    }

    /// <summary>Opens (or focuses) the Settings window at a tab: general | audio | shortcuts | updates | about.</summary>
    public void ShowSettings(string? tag = null)
    {
        if (_shuttingDown || _coordinator is null || _shortcuts is null || _launchAtLogin is null || _updates is null || _dispatcher is null) return;
        _popup?.HidePopup();
        _settingsViewModel ??= new SettingsViewModel(_coordinator, _shortcuts, _hotkeys, _launchAtLogin, _updates, _dispatcher);
        if (_settingsWindow is null)
        {
            var window = new SettingsWindow(_settingsViewModel);
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(_settingsWindow, window)) _settingsWindow = null;
            };
            _settingsWindow = window;
            ApplyTheme(window);
        }
        _settingsWindow.ShowAndActivate(string.IsNullOrWhiteSpace(tag) ? "general" : tag);
    }

    /// <summary>Re-applies <see cref="AppSettings.Appearance"/> to the shell-owned windows.</summary>
    public void ApplyTheme()
    {
        if (_settingsWindow is not null) ApplyTheme(_settingsWindow);
    }

    /// <summary>Clean exit: restores redirected apps (FT_Shutdown), flushes settings, removes the tray icon.</summary>
    public void Quit()
    {
        if (_shuttingDown) return;
        ShutDownServices();
        Exit();
    }

    // ------------------------------------------------------------------ activation / settings / session

    private void HandleActivation(ActivationArguments activation)
    {
        if (_shuttingDown || _urls is null) return;
        foreach (string url in activation.Urls)
        {
            try
            {
                var result = _urls.Handle(url);
                if (!result.Success) Program.Log("URL '" + url + "' failed: " + string.Join("; ", result.Errors));
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException or UriFormatException)
            {
                Program.Log("URL '" + url + "' failed: " + ex.Message);
            }
        }
        if (activation.ShowPopup) ShowPopup();
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        if (_settings is null) return;
        var appearance = _settings.AppSettings.Appearance;
        if (appearance == _appliedAppearance) return;
        _appliedAppearance = appearance;
        ApplyTheme();
    }

    private void OnSettingsDataReplaced(object? sender, EventArgs e)
    {
        // Reset All Settings: the coordinator reloads itself; shortcuts and theme follow here.
        _shortcuts?.Reload();
        if (_settings is not null) _appliedAppearance = _settings.AppSettings.Appearance;
        ApplyTheme();
        _tray?.Refresh();
    }

    private void ApplyTheme(Window window)
    {
        if (_settings is null || window.Content is not FrameworkElement root) return;
        root.RequestedTheme = _settings.AppSettings.Appearance switch
        {
            AppearanceMode.Light => ElementTheme.Light,
            AppearanceMode.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
    }

    /// <summary>
    /// WM_QUERYENDSESSION / WM_ENDSESSION (raised synchronously in the tray window procedure): restore redirected apps
    /// and persist settings before Windows terminates the process. If the session end is cancelled (another app
    /// blocked it) the engine is started again after <see cref="SessionEndRecoveryDelay"/>.
    /// </summary>
    private void OnSessionEnding()
    {
        if (_shuttingDown || _coordinator is null || _settings is null) return;
        if (!_sessionEnded)
        {
            _sessionEnded = true;
            _hud?.Hide();
            _popup?.HidePopup();
            Try(() => _updates?.ApplyPendingOnExit(), "apply pending update");
            Try(() => _coordinator.Stop(), "coordinator stop (session end)"); // FlushDdc + FlushSync + FT_Shutdown
            Try(() => _settings.FlushSync(), "settings flush (session end)");
            Program.Log("Session ending: engine shut down, settings flushed.");
        }

        if (_queue is null) return;
        _sessionRecoveryTimer ??= CreateSessionRecoveryTimer(_queue);
        _sessionRecoveryTimer.Stop();
        _sessionRecoveryTimer.Start();
    }

    private DispatcherQueueTimer CreateSessionRecoveryTimer(DispatcherQueue queue)
    {
        var timer = queue.CreateTimer();
        timer.Interval = SessionEndRecoveryDelay;
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            if (_shuttingDown || !_sessionEnded || _coordinator is null) return;
            _sessionEnded = false;
            var result = _coordinator.Start(AppPaths.CrashGuardJournal);
            Program.Log("Session end was cancelled; engine restarted (" + result.Describe() + ").");
        };
        return timer;
    }

    private void ShutDownServices()
    {
        _shuttingDown = true;
        _sessionRecoveryTimer?.Stop();
        if (_settings is not null)
        {
            _settings.Changed -= OnSettingsChanged;
            _settings.DataReplaced -= OnSettingsDataReplaced;
        }

        Try(() => _updates?.ApplyPendingOnExit(), "apply pending update");
        Try(() => _router?.Dispose(), "media key router");
        Try(() => _hud?.Dispose(), "HUD");
        Try(() => _popup?.HidePopup(), "popup");
        Try(() => _settingsWindow?.Close(), "settings window");
        Try(() => _settingsViewModel?.Dispose(), "settings view model");
        Try(() => _hotkeys?.Dispose(), "hotkeys");
        Try(() => _bluetooth?.Dispose(), "bluetooth");
        Try(() => _updates?.Dispose(), "updates");
        Try(() => _coordinator?.Stop(), "coordinator stop");          // FlushDdc + FlushSync + FT_Shutdown
        Try(() => _coordinator?.Dispose(), "coordinator");
        Try(() => _settings?.FlushSync(), "settings flush");
        Try(() => _settings?.Dispose(), "settings");
        Try(() => _engine?.Dispose(), "engine");
        Try(() => _tray?.Dispose(), "tray icon");
        Try(() => _toasts?.Dispose(), "toasts");
        Try(() => _single.Dispose(), "single instance");
        Try(() => _http?.Dispose(), "http");
        Try(() => _popup?.Close(), "popup window");
        Program.Log("FineTune exited cleanly.");
    }

    // ------------------------------------------------------------------ helpers

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        Program.Log("Unhandled UI exception: " + e.Exception);
        // A tray utility should survive a faulty binding or event handler; the engine keeps running.
        e.Handled = true;
    }

    private static POINT CursorPosition() => Win32.GetCursorPos(out POINT p) ? p : default;

    private static void Observe(Task task, string what)
    {
        task.ContinueWith(
            t => Program.Log(what + " failed: " + t.Exception?.GetBaseException().Message),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private static void Try(Action action, string what)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Program.Log("Shutdown step '" + what + "' failed: " + ex.Message);
        }
    }

    private static InvalidOperationException NotLaunched() => new("FineTune has not finished launching.");
}
