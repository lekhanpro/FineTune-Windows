// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Reflection;
using FineTune.Components;
using FineTune.DesignSystem;
using FineTune.Interop;
using FineTune.Material;
using FineTune.Models;
using FineTune.Services;
using FineTune.ViewModels;
using FineTune.Views;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FineTune;

/// <summary>
/// Composition root (see docs/CORE_API.md §1, docs/CORE_API_V2.md, docs/MATERIAL_API.md §1, docs/SHELL_APP_API.md).
/// FineTune is a tray application: no window is shown at startup except the tray popup on a plain manual launch.
/// <para>Startup: Material theme (before any window) → settings → engine (CrashGuard journal) → coordinator → AutoEQ →
/// v2 services (recorder, scenes, jam room, sleep timer, spectrum) → shortcuts / hotkeys → toasts → Bluetooth → updates
/// → tray icon → popup → HUD → media-key router → single-instance IPC + finetune:// URLs.</para>
/// <para>Developer modes (<see cref="LaunchOptions"/>): <c>--fake-engine</c> (FakeAudioEngine, separate settings, no
/// hotkeys / URL protocol / updates), <c>--gallery</c> (Material gallery only) and <c>--screenshots &lt;dir&gt;</c>
/// (off-screen PNG capture of every screen, then exit; see <c>App.Screenshots.cs</c>).</para>
/// <para>Shutdown (Quit, or WM_QUERYENDSESSION / WM_ENDSESSION): <c>SettingsManager.FlushSync</c> and
/// <c>FT_Shutdown</c> (restores every app redirected to the virtual sink) happen synchronously.</para>
/// </summary>
public partial class App : Application
{
    private static readonly TimeSpan SessionEndRecoveryDelay = TimeSpan.FromSeconds(20);

    private readonly SingleInstanceService? _single;
    private readonly ActivationArguments _launchActivation;
    private readonly LaunchOptions _options;
    private readonly ServiceResolver _resolver = new();

    private DispatcherQueue? _queue;
    private DispatcherQueueDispatcher? _dispatcher;
    private SettingsManager? _settings;
    private HttpClient? _http;
    private AutoEQProfileManager? _autoEq;
    private IAudioEngine? _engine;
    private NativeAudioEngine? _nativeEngine;
    private FakeAudioEngine? _fakeEngine;
    private AudioEngineCoordinator? _coordinator;
    private RecordingService? _recorder;
    private SceneManager? _scenes;
    private JamRoomService? _jam;
    private SleepTimerService? _sleep;
    private SpectrumService? _spectrum;
    private SceneMenuViewModel? _sceneMenuViewModel;
    private RecorderViewModel? _recorderViewModel;
    private SleepTimerViewModel? _sleepTimerViewModel;
    private FineTune.ViewModels.JamRoom.JamRoomViewModel? _jamRoomViewModel;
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
    private Window? _jamRoomWindow;
    private GalleryWindow? _galleryWindow;
    private DispatcherQueueTimer? _sessionRecoveryTimer;
    private bool _launched;
    private bool _sessionEnded;
    private bool _shuttingDown;

    public App(SingleInstanceService? single, ActivationArguments launchActivation, LaunchOptions? options = null)
    {
        _single = single;
        _launchActivation = launchActivation ?? new ActivationArguments(Array.Empty<string>(), ShowPopup: false, Background: true);
        _options = options ?? LaunchOptions.Default;
        Instance = this;
        InitializeComponent();
        // Tray app: closing Settings / HUD windows must never end the dispatcher loop — only Quit does.
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
        UnhandledException += OnUnhandledException;
    }

    /// <summary>The running application (null before construction).</summary>
    public static App? Instance { get; private set; }

    /// <summary>Developer / test switches of this process.</summary>
    public LaunchOptions Options => _options;

    public AudioEngineCoordinator Coordinator => _coordinator ?? throw NotLaunched();

    public SettingsManager Settings => _settings ?? throw NotLaunched();

    public ShortcutsRegistry Shortcuts => _shortcuts ?? throw NotLaunched();

    /// <summary>RegisterHotKey service (null in the isolated developer modes).</summary>
    public GlobalHotkeyService? Hotkeys => _hotkeys;

    public UpdateCoordinator Updates => _updates ?? throw NotLaunched();

    public ILaunchAtLoginService LaunchAtLogin => _launchAtLogin ?? throw NotLaunched();

    public AutoEQProfileManager AutoEQ => _autoEq ?? throw NotLaunched();

    public AppIconService Icons => _icons ?? throw NotLaunched();

    public IDispatcher Dispatcher => _dispatcher ?? throw NotLaunched();

    /// <summary>Tray icon (null in screenshot / gallery mode).</summary>
    public TrayIconCoordinator? Tray => _tray;

    /// <summary>Scenes (docs/CORE_API_V2.md).</summary>
    public SceneManager Scenes => _scenes ?? throw NotLaunched();

    /// <summary>Jam Room state machine.</summary>
    public JamRoomService JamRoom => _jam ?? throw NotLaunched();

    /// <summary>Per-app and jam recorder.</summary>
    public RecordingService Recorder => _recorder ?? throw NotLaunched();

    /// <summary>Sleep timer.</summary>
    public SleepTimerService SleepTimer => _sleep ?? throw NotLaunched();

    /// <summary>Live spectrum polling for the EQ panel.</summary>
    public SpectrumService Spectrum => _spectrum ?? throw NotLaunched();

    /// <summary>Every shared service, for constructing screens whose constructors take any of them.</summary>
    public ServiceResolver Services => _resolver;

    // ------------------------------------------------------------------ startup

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        if (_launched) return;
        _launched = true;

        _queue = DispatcherQueue.GetForCurrentThread();
        var dispatcher = _dispatcher = new DispatcherQueueDispatcher(_queue);

        // Theme first: every window created below resolves M3 brushes from the seed + appearance.
        AccentColorService.Start(Resources, _queue);
        ThemeService.Current.Start(Resources, _queue);

        if (_options.Gallery && !_options.IsScreenshotMode)
        {
            LaunchGallery();
            return;
        }

        // Settings (migrates v10 → v13, recovers corrupt files). Developer modes never touch the real settings file.
        var settings = _settings = new SettingsManager(IsolatedSettingsPath());
        settings.SaveFailed += (_, message) => Program.Log("Settings save failed: " + message);
        settings.Load();
        if (settings.LoadOutcome is not (SettingsLoadOutcome.Loaded or SettingsLoadOutcome.None)) Program.Log("Settings: " + settings.LoadOutcome + " (from v" + settings.LoadedFromVersion + ").");
        ThemeService.Current.ApplySettings(settings.AppSettings);

        ComposeCore(settings, dispatcher);

        if (_options.IsScreenshotMode)
        {
            _ = RunScreenshotModeAsync();
            return;
        }

        ComposeShell(settings, dispatcher);
    }

    /// <summary>Engine, coordinator, AutoEQ and the v2 feature services (shared by every mode except the gallery).</summary>
    private void ComposeCore(SettingsManager settings, DispatcherQueueDispatcher dispatcher)
    {
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("FineTune-Windows");
        var autoEq = _autoEq = new AutoEQProfileManager(new AutoEQFetcher(_http), settings);
        var resolver = new TargetAppResolver(new WindowsForegroundAppProvider());

        if (_options.UseFakeEngine)
        {
            var fake = _fakeEngine = FakeAudioEngine.CreateSample();
            if (_options.IsScreenshotMode) fake.AnimationClock = () => ScreenshotAnimationTime;
            _engine = fake;
        }
        else
        {
            _engine = _nativeEngine = new NativeAudioEngine();
        }

        var coordinator = _coordinator = new AudioEngineCoordinator(_engine, settings, SystemClock.Instance, dispatcher, autoEq, resolver);
        coordinator.Diagnostic += (_, e) => { if (e.Level >= EngineLogLevel.Warning) Program.Log("Engine " + e.Level + ": " + e.Message); };
        string journal = _options.UseFakeEngine ? Path.Combine(Path.GetDirectoryName(settings.SettingsPath) ?? AppPaths.Root, "active_tapped_pids.json") : AppPaths.CrashGuardJournal;
        var init = coordinator.Start(journal);
        Program.Log("FineTune started (" + _options.Describe() + "): engine " + init.Describe() + ", tier " + coordinator.Tier
                    + ", native engine available " + (_nativeEngine?.IsEngineAvailable ?? false) + ".");
        if (!_options.IsScreenshotMode) Observe(autoEq.LoadAsync(), "AutoEQ catalog load");

        // v2 features (docs/CORE_API_V2.md "Composition").
        _recorder = new RecordingService(_engine, settings, SystemClock.Instance, dispatcher);
        _recorder.RecordingFailed += (_, message) => Program.Log("Recording failed: " + message);
        _scenes = new SceneManager(coordinator, SystemClock.Instance, dispatcher);
        _scenes.SceneApplied += (_, e) => Program.Log("Scene applied: " + e.Scene.Name + (e.IsAutomatic ? " (automatic)" : string.Empty) + ".");
        _jam = new JamRoomService(_engine, settings, _recorder, SystemClock.Instance, dispatcher);
        _sleep = new SleepTimerService(_engine, settings, SystemClock.Instance, dispatcher, coordinator);
        _sleep.Expired += (_, _) => Program.Log("Sleep timer expired.");
        _spectrum = new SpectrumService(_engine, SystemClock.Instance, dispatcher);
        _urls = new UrlHandler(coordinator, _scenes);
        _recorder.RecordingFinished += OnRecordingFinished;

        _shortcuts = new ShortcutsRegistry(settings);
        _launchAtLogin = new LaunchAtLoginService();
        _updates = new UpdateCoordinator(new VelopackUpdateService(), settings, SystemClock.Instance, dispatcher);
        _icons = new AppIconService();
        _bluetooth = new BluetoothDeviceMonitor(dispatcher);

        _resolver
            .Register<IDispatcher>(dispatcher)
            .Register<IClock>(SystemClock.Instance)
            .Register(_queue)
            .Register(settings)
            .Register(_engine)
            .Register(coordinator)
            .Register(autoEq)
            .Register(_recorder)
            .Register(_scenes)
            .Register(_jam)
            .Register(_sleep)
            .Register(_spectrum)
            .Register(_shortcuts)
            .Register(_updates)
            .Register<ILaunchAtLoginService>(_launchAtLogin)
            .Register(_icons)
            .Register<IBluetoothDeviceMonitor>(_bluetooth)
            .Register(this);

        ComposeFeatureViewModels();
    }

    /// <summary>
    /// Shared view models of the v2 features. The popup header chips (<c>SceneChip</c>, <c>RecorderChip</c>,
    /// <c>SleepTimerChip</c>), the AppRow recorder item and the EQ spectrum read the ambient <c>Shared</c> /
    /// <c>SharedService</c> instances; the popup Jam tab and the pop-out <c>JamRoomWindow</c> share one
    /// <see cref="FineTune.ViewModels.JamRoom.JamRoomViewModel"/> (constructor-injected through <see cref="Services"/>).
    /// </summary>
    private void ComposeFeatureViewModels()
    {
        SpectrumViewModel.SharedService = _spectrum;
        _sceneMenuViewModel = CreateOptional<SceneMenuViewModel>("scene menu view model");
        SceneMenuViewModel.Shared = _sceneMenuViewModel;
        _recorderViewModel = CreateOptional<RecorderViewModel>("recorder view model");
        RecorderViewModel.Shared = _recorderViewModel;
        _sleepTimerViewModel = CreateOptional<SleepTimerViewModel>("sleep timer view model");
        SleepTimerViewModel.Shared = _sleepTimerViewModel;
        _jamRoomViewModel = CreateOptional<FineTune.ViewModels.JamRoom.JamRoomViewModel>("jam room view model");
    }

    /// <summary>Builds <typeparamref name="T"/> through the resolver; a failure is logged and leaves the feature off.</summary>
    private T? CreateOptional<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicConstructors)] T>(string what)
        where T : class
    {
        try
        {
            return _resolver.Create<T>();
        }
        catch (InvalidOperationException ex)
        {
            Program.Log("Could not create the " + what + ": " + ex.Message);
            return null;
        }
    }

    /// <summary>Tray icon, popup, HUD, shortcuts, toasts, updates and single-instance IPC (normal and --fake-engine).</summary>
    private void ComposeShell(SettingsManager settings, DispatcherQueueDispatcher dispatcher)
    {
        var coordinator = _coordinator!;
        bool isolated = _options.IsIsolatedMode;

        // Global shortcuts (the MediaKeyRouter executes them; see below). Never registered by a developer instance,
        // which would steal the keys from an installed FineTune.
        if (!isolated)
        {
            _hotkeys = new GlobalHotkeyService(_shortcuts!, dispatcher);
            _hotkeys.Start();
            if (_hotkeys.RegistrationFailures.Count > 0) Program.Log("Hotkeys already taken by other apps: " + string.Join(", ", _hotkeys.RegistrationFailures) + ".");
            _resolver.Register(_hotkeys);
        }

        // Toasts (device disconnected, recording finished).
        _toasts = new ToastService();
        _toasts.Failed += (_, message) => Program.Log("Toast: " + message);
        if (!isolated) _toasts.Register();
        coordinator.DeviceDisconnected += (_, e) => _toasts?.ShowDeviceDisconnected(e);
        _toasts.ActivationRequested += (_, _) => dispatcher.Post(ShowPopup);
        _resolver.Register(_toasts);

        // Tray icon (+ Material context menu with scenes, sleep timer and Jam Room).
        var tray = _tray = new TrayIconCoordinator(coordinator, settings, dispatcher)
        {
            Scenes = _scenes,
            SleepTimer = _sleep,
            JamRoom = _jam,
        };
        tray.LeftClicked += (_, e) => _popup?.Toggle(e.IconBounds, e.Anchor);
        tray.OpenRequested += (_, _) => ShowPopup();
        tray.SettingsRequested += (_, _) => ShowSettings();
        tray.JamRoomRequested += (_, _) => ShowJamRoom();
        tray.QuitRequested += (_, _) => Quit();
        tray.SessionEnding += (_, _) => OnSessionEnding();
        tray.ThemeChanged += (_, _) => ApplyTheme();
        _resolver.Register(tray);

        // Tray popup (constructed through the resolver: its constructor takes whichever services it needs).
        CreatePopup();
        coordinator.TogglePopupRequested += (_, _) => TogglePopup();

        // Volume HUD + media keys / hotkeys routing.
        _hud = new HudController(coordinator, _queue!)
        {
            IsPopupOpen = () => _popup?.IsOpen == true,
            PopupHwnd = () => _popup?.Hwnd ?? IntPtr.Zero,
        };
        _router = new MediaKeyRouter(coordinator, _shortcuts!, _hud, tray);
        _router.Start();
        _resolver.Register(_hud);

        if (!isolated && _single is not null)
        {
            // Single instance IPC + finetune:// protocol.
            _single.ActivationReceived += (_, activation) => dispatcher.Post(() => HandleActivation(activation));
            _single.ServerError += (_, message) => Program.Log("Single-instance server: " + message);
            _single.StartServer();
            if (!_single.RegisterUrlProtocol()) Program.Log("Could not register the finetune:// URL protocol.");
        }

        tray.Start();
        if (!isolated)
        {
            _updates!.Start();
            if (settings.AppSettings.LaunchAtLogin && !_launchAtLogin!.RepairIfStale()) Program.Log("Could not repair the Launch at Login entry.");
        }
        _bluetooth!.Start();

        settings.Changed += OnSettingsChanged;
        settings.DataReplaced += OnSettingsDataReplaced;

        // Launch arguments of this (primary) instance: URLs run now; a plain manual launch shows the popup once the
        // tray icon exists (it anchors to it). "--background" (Launch at Login) stays silent. --fake-engine shows the popup.
        var activation = isolated ? new ActivationArguments(Array.Empty<string>(), ShowPopup: true, Background: false) : _launchActivation;
        dispatcher.Post(() => HandleActivation(activation));
    }

    /// <summary>Creates the (hidden) tray popup and its view model and fills its extension slots.</summary>
    private void CreatePopup()
    {
        if (_popup is not null) return;
        var vm = _popupViewModel = _resolver.Create<TrayPopupViewModel>();
        var popup = _popup = _resolver.Create<TrayPopupWindow>();
        vm.SettingsRequested += (_, _) => ShowSettings();
        vm.QuitRequested += (_, _) => Quit();
        vm.InstallFullDspRequested += (_, _) => ShowSettings("audio");
        popup.Opened += (_, _) => _hud?.Hide();
        if (popup.Content is FrameworkElement root) ThemeService.Current.Attach(root);
        WirePopupSlots(popup);
    }

    /// <summary>
    /// Content for one popup extension slot (see <see cref="PopupSlots"/>), or null when that feature is unavailable in
    /// this build (logged). Each call returns a new element.
    /// </summary>
    public UIElement? CreatePopupSlotContent(string slot)
    {
        switch (slot)
        {
            case PopupSlots.JamTab:
                if (_resolver.TryCreate(PopupSlots.JamTabViewTypeName, out string? error) is UIElement jamTab) return jamTab;
                Program.Log("Popup Jam tab unavailable: " + error);
                return null;
            case PopupSlots.SceneChip:
                return _sceneMenuViewModel is null ? null : new SceneChip { ViewModel = _sceneMenuViewModel };
            case PopupSlots.RecorderChip:
                return _recorderViewModel is null ? null : new RecorderChip { ViewModel = _recorderViewModel };
            case PopupSlots.SleepTimerChip:
                return _sleepTimerViewModel is null ? null : new SleepTimerChip { ViewModel = _sleepTimerViewModel };
            case PopupSlots.HeaderChips:
            {
                var panel = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                AutomationProperties.SetName(panel, "Scenes, recording and sleep timer");
                foreach (string chip in new[] { PopupSlots.SceneChip, PopupSlots.RecorderChip, PopupSlots.SleepTimerChip })
                {
                    if (CreatePopupSlotContent(chip) is { } element) panel.Children.Add(element);
                }
                return panel;
            }
            default:
                return null;
        }
    }

    /// <summary>
    /// Pushes the slot content into the popup window when it exposes a slot entry point (<see cref="PopupSlots"/>):
    /// a public <c>SetSlotContent(string slot, UIElement? content)</c> method, otherwise public settable
    /// <c>&lt;Slot&gt;Content</c> properties (<c>JamTabContent</c>, <c>HeaderChipsContent</c>, <c>SceneChipContent</c>,
    /// <c>RecorderChipContent</c>, <c>SleepTimerChipContent</c>) that are still empty. Windows that place the chips
    /// themselves pull them with <see cref="PopupSlots.Create"/> instead (the chips also fall back to the ambient view
    /// models assigned in <see cref="ComposeFeatureViewModels"/>).
    /// </summary>
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "FineTune.App is not trimmed (PublishTrimmed=false).")]
    private void WirePopupSlots(Window popup)
    {
        Type type = popup.GetType();
        var setSlot = type.GetMethod("SetSlotContent", BindingFlags.Public | BindingFlags.Instance, new[] { typeof(string), typeof(UIElement) });
        foreach (string slot in PopupSlots.All)
        {
            try
            {
                if (setSlot is not null)
                {
                    UIElement? content = CreatePopupSlotContent(slot);
                    if (content is not null) setSlot.Invoke(popup, new object?[] { slot, content });
                    continue;
                }
                PropertyInfo? property = type.GetProperty(char.ToUpperInvariant(slot[0]) + slot[1..] + "Content", BindingFlags.Public | BindingFlags.Instance);
                if (property is null || !property.CanWrite || !property.CanRead) continue;
                if (!property.PropertyType.IsAssignableFrom(typeof(UIElement)) && !typeof(UIElement).IsAssignableFrom(property.PropertyType)) continue;
                if (property.GetValue(popup) is not null) continue;
                UIElement? element = CreatePopupSlotContent(slot);
                if (element is not null && property.PropertyType.IsInstanceOfType(element)) property.SetValue(popup, element);
            }
            catch (Exception ex) when (ex is TargetInvocationException or ArgumentException or InvalidOperationException or MethodAccessException)
            {
                Program.Log("Popup slot '" + slot + "' could not be filled: " + (ex.InnerException ?? ex).Message);
            }
        }
    }

    private void OnRecordingFinished(object? sender, RecordingInfo info)
    {
        Program.Log("Recording saved: " + info.FilePath);
        if (_options.IsScreenshotMode || _toasts is null || _settings?.Data.Recorder.NotifyOnFinish != true) return;
        _toasts.Show("Recording saved", info.FileName);
    }

    private void LaunchGallery()
    {
        var window = _galleryWindow = new GalleryWindow();
        window.Closed += (_, _) =>
        {
            _galleryWindow = null;
            Exit();
        };
        window.Activate();
    }

    /// <summary>Settings path for the developer modes (null = the real %LOCALAPPDATA%\FineTune\settings.json).</summary>
    private string? IsolatedSettingsPath()
    {
        if (_options.IsScreenshotMode)
        {
            string dir = Directory.CreateDirectory(_options.ScreenshotDirectory!).FullName;
            string path = Path.Combine(dir, "settings.json");
            // Deterministic screenshots: always start from defaults.
            foreach (string stale in new[] { path, path + ".bak", path + ".tmp" })
            {
                try { File.Delete(stale); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Program.Log("Screenshots: could not delete " + stale + ": " + ex.Message); }
            }
            return path;
        }
        if (_options.FakeEngine)
        {
            string dir = Path.Combine(AppPaths.Root, "FakeEngine");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "settings.json");
        }
        return null;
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

    /// <summary>Opens (or focuses) the Settings window at a tab (see <see cref="SettingsViewModel.TabTags"/>).</summary>
    public void ShowSettings(string? tag = null)
    {
        if (_shuttingDown) return;
        var window = GetOrCreateSettingsWindow();
        if (window is null) return;
        _popup?.HidePopup();
        window.ShowAndActivate(string.IsNullOrWhiteSpace(tag) ? SettingsViewModel.TabTags[0] : tag);
    }

    /// <summary>Opens (or focuses) the pop-out Jam Room window (720 × 520), when this build contains it.</summary>
    public void ShowJamRoom()
    {
        if (_shuttingDown) return;
        var window = GetOrCreateJamRoomWindow(out string? error);
        if (window is null)
        {
            Program.Log("Jam Room window unavailable: " + error);
            ShowPopup();
            return;
        }
        _popup?.HidePopup();
        window.Activate();
        Win32.SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(window));
    }

    /// <summary>Re-applies the Material theme (seed + Light / Dark / System) to every attached window.</summary>
    public void ApplyTheme()
    {
        if (_settings is not null) ThemeService.Current.ApplySettings(_settings.AppSettings);
        ThemeService.Current.RefreshWindowsAccent();
    }

    /// <summary>Clean exit: restores redirected apps (FT_Shutdown), flushes settings, removes the tray icon.</summary>
    public void Quit()
    {
        if (_shuttingDown) return;
        ShutDownServices();
        Exit();
    }

    private SettingsWindow? GetOrCreateSettingsWindow()
    {
        if (_coordinator is null || _shortcuts is null || _launchAtLogin is null || _updates is null || _dispatcher is null) return null;
        // Constructed through the resolver so new Settings pages (appearance seed colour, scenes, jam room, recorder,
        // sleep timer) can take the v2 services without changing this file.
        _settingsViewModel ??= _resolver.Create<SettingsViewModel>();
        if (_settingsWindow is null || _settingsWindow.IsClosed)
        {
            var window = new SettingsWindow(_settingsViewModel);
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(_settingsWindow, window)) _settingsWindow = null;
            };
            if (window.Content is FrameworkElement root) ThemeService.Current.Attach(root);
            _settingsWindow = window;
        }
        return _settingsWindow;
    }

    private Window? GetOrCreateJamRoomWindow(out string? error)
    {
        error = null;
        if (_jamRoomWindow is not null) return _jamRoomWindow;
        if (_resolver.TryCreate("FineTune.Views.JamRoomWindow", out error) is not Window window) return null;
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_jamRoomWindow, window)) _jamRoomWindow = null;
        };
        if (window.Content is FrameworkElement root) ThemeService.Current.Attach(root);
        _jamRoomWindow = window;
        return window;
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
        // Seed colour and appearance (ThemeService ignores unchanged values).
        if (_settings is not null) ThemeService.Current.ApplySettings(_settings.AppSettings);
    }

    private void OnSettingsDataReplaced(object? sender, EventArgs e)
    {
        // Reset All Settings: the coordinator reloads itself; shortcuts and theme follow here.
        _shortcuts?.Reload();
        ApplyTheme();
        _tray?.Refresh();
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
            Try(() => _jam?.Stop(), "jam room stop (session end)");
            Try(() => _recorder?.StopAll(), "recordings stop (session end)");
            Try(() => _sleep?.Cancel(), "sleep timer cancel (session end)");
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
        Try(() => _jamRoomWindow?.Close(), "jam room window");
        Try(() => _galleryWindow?.Close(), "gallery window");
        Try(() => _settingsViewModel?.Dispose(), "settings view model");
        // Feature view models (unsubscribe from their services) and the ambient instances the chips read.
        if (_recorder is not null) _recorder.RecordingFinished -= OnRecordingFinished;
        Try(() => _jamRoomViewModel?.Dispose(), "jam room view model");
        Try(() => _sceneMenuViewModel?.Dispose(), "scene menu view model");
        Try(() => _recorderViewModel?.Dispose(), "recorder view model");
        Try(() => _sleepTimerViewModel?.Dispose(), "sleep timer view model");
        SceneMenuViewModel.Shared = null;
        RecorderViewModel.Shared = null;
        SleepTimerViewModel.Shared = null;
        SpectrumViewModel.SharedService = null;
        // v2 services before the engine (docs/CORE_API_V2.md "On quit").
        Try(() => _jam?.Dispose(), "jam room");
        Try(() => _recorder?.StopAll(), "recordings");
        Try(() => _recorder?.Dispose(), "recorder");
        Try(() => _sleep?.Cancel(), "sleep timer cancel");
        Try(() => _sleep?.Dispose(), "sleep timer");
        Try(() => _scenes?.Dispose(), "scenes");
        Try(() => _spectrum?.Dispose(), "spectrum");
        Try(() => _hotkeys?.Dispose(), "hotkeys");
        Try(() => _bluetooth?.Dispose(), "bluetooth");
        Try(() => _updates?.Dispose(), "updates");
        Try(() => _coordinator?.Stop(), "coordinator stop");          // FlushDdc + FlushSync + FT_Shutdown
        Try(() => _coordinator?.Dispose(), "coordinator");
        Try(() => _settings?.FlushSync(), "settings flush");
        Try(() => _settings?.Dispose(), "settings");
        Try(() => (_engine as IDisposable)?.Dispose(), "engine");
        Try(() => _tray?.Dispose(), "tray icon");
        Try(() => _toasts?.Dispose(), "toasts");
        Try(() => _single?.Dispose(), "single instance");
        Try(() => _http?.Dispose(), "http");
        Try(() => _popup?.Close(), "popup window");
        Try(() => _popupViewModel?.Dispose(), "popup view model");
        Try(() => ThemeService.Current.Stop(), "theme service");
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

/// <summary>
/// Extension slots of the tray popup whose content the shell provides (the popup window and the slot components are
/// developed separately). Slot names are camelCase; a window may pull content with <see cref="Create"/> or receive it
/// through <c>SetSlotContent(string, UIElement)</c> / <c>&lt;Slot&gt;Content</c> properties (see
/// <c>App.WirePopupSlots</c>).
/// </summary>
public static class PopupSlots
{
    /// <summary>Content of the popup's third header tab "Jam": a <see cref="JamTabViewTypeName"/> instance.</summary>
    public const string JamTab = "jamTab";

    /// <summary>Horizontal panel (spacing 8) with the scene, recorder and sleep-timer chips, for the popup header.</summary>
    public const string HeaderChips = "headerChips";

    /// <summary>A <c>SceneChip</c> bound to the shared <see cref="SceneMenuViewModel"/>.</summary>
    public const string SceneChip = "sceneChip";

    /// <summary>A <c>RecorderChip</c> bound to the shared <see cref="RecorderViewModel"/> (hides itself when idle).</summary>
    public const string RecorderChip = "recorderChip";

    /// <summary>A <c>SleepTimerChip</c> bound to the shared <see cref="SleepTimerViewModel"/> (hides itself when off).</summary>
    public const string SleepTimerChip = "sleepTimerChip";

    /// <summary>Type of the Jam tab content (constructor-injected: shares the app's <see cref="FineTune.ViewModels.JamRoom.JamRoomViewModel"/>).</summary>
    public const string JamTabViewTypeName = "FineTune.Components.Jam.JamTabView";

    /// <summary>Every slot, in the order the shell fills them.</summary>
    public static IReadOnlyList<string> All { get; } = new[] { JamTab, HeaderChips, SceneChip, RecorderChip, SleepTimerChip };

    /// <summary>New content for <paramref name="slot"/>, or null when the app is not launched or the feature is unavailable.</summary>
    public static UIElement? Create(string slot) => App.Instance?.CreatePopupSlotContent(slot);
}
