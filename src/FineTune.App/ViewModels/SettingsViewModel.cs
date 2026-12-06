// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.ViewModels;

/// <summary>
/// View model of the Settings window (spec §6 "Settings Window", 720 × 560; Material 3 redesign: navigation rail with
/// General (incl. Appearance) / Audio (incl. Sleep Timer) / Shortcuts / Scenes / Jam Room (incl. Recordings) /
/// Updates / About). WinUI-free: it only talks to Core services, <see cref="GlobalHotkeyService"/> (suspended while a
/// hotkey is being recorded) and <see cref="ILaunchAtLoginService"/>. THREADING: create and use on the UI thread.
/// </summary>
/// <remarks>
/// Construction (composition root, after <c>coord.Start()</c>):
/// <code>
/// var settingsVm = new SettingsViewModel(coord, shortcuts, hotkeys, login, updates, dispatcher, scenes, jam, recorder, sleep);
/// var window = new SettingsWindow(settingsVm); window.ShowAndActivate("general");
/// </code>
/// The v13 feature services are optional: without a <see cref="SceneManager"/> the Scenes page shows an
/// "unavailable" state; without <see cref="JamRoomService"/> / <see cref="RecordingService"/> the defaults are written
/// straight to settings.json. The view model can outlive its window (one instance for the app lifetime); call
/// <see cref="Dispose"/> on exit.
/// </remarks>
public sealed partial class SettingsViewModel : ObservableObject, IDisposable
{
    public const string DonateUrl = "https://ko-fi.com/ronitsingh10";
    public const string OriginalRepositoryUrl = "https://github.com/ronitsingh10/FineTune";
    public const string WindowsPortRepositoryUrl = "https://github.com/lekhanpro/FineTune-Windows";
    public const string ReleasesUrl = "https://github.com/lekhanpro/FineTune-Windows/releases";
    public const string LicenseUrl = "https://github.com/ronitsingh10/FineTune/blob/main/LICENSE";
    public const string LicenseText = "GPL-3.0 · © 2026 Ronit Singh";
    public const string PortAttributionText = "Windows port © 2026 FineTune for Windows contributors (lekhanpro/FineTune-Windows). Derived from FineTune by Ronit Singh.";
    public const string WarrantyText = "FineTune is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License, version 3 or later. It comes with ABSOLUTELY NO WARRANTY.";
    public const string SinkSetupExecutableName = "FineTuneSinkSetup.exe";

    /// <summary>First year of the upstream copyright line ("© 2026 Ronit Singh" / "© 2026-2028 Ronit Singh").</summary>
    public const int CopyrightStartYear = 2026;

    /// <summary>Navigation tags of the pages, in rail order (also accepted by <c>SettingsWindow.NavigateTo</c>).</summary>
    public static IReadOnlyList<string> TabTags { get; } = new[] { "general", "audio", "shortcuts", "scenes", "jam", "updates", "about" };

    /// <summary>
    /// Maps a caller tag (including aliases such as "appearance", "sleep" or "recordings") to a page tag of
    /// <see cref="TabTags"/>; unknown / empty tags map to "general".
    /// </summary>
    public static string ResolveTabTag(string? tag)
    {
        string t = (tag ?? string.Empty).Trim().ToLowerInvariant();
        return t switch
        {
            "" => TabTags[0],
            "appearance" or "theme" or "color" or "colour" => "general",
            "sleep" or "sleeptimer" or "sleep-timer" or "volume" => "audio",
            "hotkeys" or "keys" or "mediakeys" or "media-keys" => "shortcuts",
            "scene" => "scenes",
            "jamroom" or "jam-room" or "recordings" or "recorder" or "recording" => "jam",
            "update" => "updates",
            _ => TabTags.Contains(t) ? t : TabTags[0],
        };
    }

    private const int ErrorCancelled = 1223; // ERROR_CANCELLED (UAC prompt declined)

    private readonly AudioEngineCoordinator _coordinator;
    private readonly SettingsManager _settings;
    private readonly ShortcutsRegistry _shortcuts;
    private readonly GlobalHotkeyService? _hotkeys;
    private readonly ILaunchAtLoginService _launchAtLogin;
    private readonly UpdateCoordinator _updates;
    private readonly IDispatcher _dispatcher;
    private readonly SceneManager? _scenes;
    private readonly JamRoomService? _jam;
    private readonly RecordingService? _recorder;
    private readonly SleepTimerService? _sleep;
    private readonly Dictionary<ShortcutAction, HotkeyRowViewModel> _rowsByAction = new();
    private int _recordingDepth;
    private bool _disposed;
    private string? _sinkSetupPathOverride;
    private double? _polledAlertVolume;

    public SettingsViewModel(
        AudioEngineCoordinator coordinator,
        ShortcutsRegistry shortcuts,
        GlobalHotkeyService? hotkeys,
        ILaunchAtLoginService launchAtLogin,
        UpdateCoordinator updates,
        IDispatcher dispatcher,
        SceneManager? scenes = null,
        JamRoomService? jam = null,
        RecordingService? recorder = null,
        SleepTimerService? sleep = null)
    {
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _settings = coordinator.Settings;
        _shortcuts = shortcuts ?? throw new ArgumentNullException(nameof(shortcuts));
        _hotkeys = hotkeys;
        _launchAtLogin = launchAtLogin ?? throw new ArgumentNullException(nameof(launchAtLogin));
        _updates = updates ?? throw new ArgumentNullException(nameof(updates));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _scenes = scenes;
        _jam = jam;
        _recorder = recorder;
        _sleep = sleep;

        foreach (var action in ShortcutActionExtensions.All)
        {
            var row = new HotkeyRowViewModel(action);
            _rowsByAction[action] = row;
            HotkeyRows.Add(row);
        }
        VolumeSteps = VolumeHotkeyStepExtensions.All.Select(s => s.DisplayName()).ToList();
        RefreshHotkeyRows();

        _settings.Changed += OnSettingsChanged;
        _coordinator.PropertyChanged += OnCoordinatorPropertyChanged;
        _shortcuts.BindingsChanged += OnBindingsChanged;
        if (_hotkeys is not null) _hotkeys.RegistrationChanged += OnHotkeyRegistrationChanged;
        _updates.PropertyChanged += OnUpdatesPropertyChanged;

        InitializeScenes();
        InitializeFeatures();
    }

    /// <summary>Raised when Settings asks to show a message the view should surface (non-fatal errors).</summary>
    public event EventHandler<string>? ErrorOccurred;

    private void ReportError(string message) => ErrorOccurred?.Invoke(this, message);

    // ================================================================== General

    /// <summary>Launch at Login (HKCU\Software\Microsoft\Windows\CurrentVersion\Run) — persisted as launchAtLogin too.</summary>
    public bool LaunchAtLogin
    {
        get => _launchAtLogin.IsEnabled;
        set
        {
            if (value == _launchAtLogin.IsEnabled && value == _settings.AppSettings.LaunchAtLogin) return;
            bool ok = _launchAtLogin.SetEnabled(value);
            if (ok) _settings.Update(s => s.AppSettings.LaunchAtLogin = value);
            else ReportError("FineTune could not update the Windows startup entry.");
            OnPropertyChanged();
        }
    }

    public bool ShowDeviceDisconnectAlerts
    {
        get => _settings.AppSettings.ShowDeviceDisconnectAlerts;
        set
        {
            if (value == _settings.AppSettings.ShowDeviceDisconnectAlerts) return;
            _coordinator.SetShowDeviceDisconnectAlerts(value);
            OnPropertyChanged();
        }
    }

    public IReadOnlyList<MenuBarIconStyle> IconStyles => MenuBarIconStyleExtensions.All;

    public MenuBarIconStyle IconStyle
    {
        get => _settings.AppSettings.MenuBarIconStyle;
        set
        {
            if (value == _settings.AppSettings.MenuBarIconStyle) return;
            _settings.Update(s => s.AppSettings.MenuBarIconStyle = value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(IconStyleIndex));
        }
    }

    /// <summary>Index into <see cref="IconStyles"/> for the 5-way connected button group.</summary>
    public int IconStyleIndex
    {
        get => IndexOf(MenuBarIconStyleExtensions.All, IconStyle);
        set
        {
            if (value >= 0 && value < MenuBarIconStyleExtensions.All.Count) IconStyle = MenuBarIconStyleExtensions.All[value];
            else RestoreSelection(nameof(IconStyleIndex));
        }
    }

    /// <summary>
    /// "Reset All Settings" (after the confirmation dialog). <see cref="SettingsManager.ResetToDefaults"/> replaces the whole
    /// settings.json with defaults — app volumes, mutes, boosts, EQ, routing, pinned / ignored apps, device priorities,
    /// hidden devices, icon overrides, AutoEQ selections and favourites, user EQ presets, shortcuts, preferences and the
    /// v13 additions (scenes, Jam Room, recorder folder, sleep timer, seed colour). The coordinator and the scene manager
    /// reload themselves via <see cref="SettingsManager.DataReplaced"/>; hotkeys are reloaded here and the startup entry
    /// removed. A running sleep timer is cancelled so no fade from the old session keeps running.
    /// </summary>
    public void ResetAllSettings()
    {
        bool wasLaunchAtLogin = _launchAtLogin.IsEnabled;
        _sleep?.Cancel();
        _settings.ResetToDefaults();                 // coordinator + scene manager reload via SettingsManager.DataReplaced
        _shortcuts.Reload();
        if (wasLaunchAtLogin && !_settings.AppSettings.LaunchAtLogin && !_launchAtLogin.SetEnabled(false))
            ReportError("FineTune could not remove the Windows startup entry.");
        _coordinator.SetMediaKeyControlEnabled(_settings.AppSettings.MediaKeyControlEnabled);
        foreach (var row in HotkeyRows) row.InfoMessage = null;
        _polledAlertVolume = null;
        RebuildSceneRows();
        RefreshAll();
    }

    // ================================================================== Audio

    /// <summary>Default volume for new apps, 10..100 %.</summary>
    public double DefaultNewAppVolumePercent
    {
        get => Math.Round(_settings.AppSettings.DefaultNewAppVolume * 100.0);
        set
        {
            if (double.IsNaN(value)) return;
            double pct = Math.Clamp(Math.Round(value), AppSettings.MinDefaultNewAppVolume * 100.0, AppSettings.MaxDefaultNewAppVolume * 100.0);
            if (Math.Abs(pct - DefaultNewAppVolumePercent) < 0.5)
            {
                // A typed value outside the range snaps back: make the bound controls re-read the clamped value.
                if (Math.Abs(pct - value) > 0.001) RestoreSelection(nameof(DefaultNewAppVolumePercent));
                return;
            }
            _coordinator.SetDefaultNewAppVolume(pct / 100.0);
            OnPropertyChanged();
            OnPropertyChanged(nameof(DefaultNewAppVolumeInt));
            OnPropertyChanged(nameof(DefaultNewAppVolumeText));
        }
    }

    /// <summary>Integer view of <see cref="DefaultNewAppVolumePercent"/> for the editable percentage field.</summary>
    public int DefaultNewAppVolumeInt => (int)DefaultNewAppVolumePercent;

    public string DefaultNewAppVolumeText => FormatPercent(DefaultNewAppVolumePercent);

    /// <summary>Unified Loudness Compensation toggle (sets loudnessCompensationEnabled + loudnessEqualizationEnabled).</summary>
    public bool LoudnessEnabled
    {
        get => _coordinator.IsLoudnessEnabled;
        set
        {
            if (value == _coordinator.IsLoudnessEnabled) return;
            _coordinator.SetLoudnessEnabled(value);
            OnPropertyChanged();
        }
    }

    public bool LockInputDevice
    {
        get => _settings.AppSettings.LockInputDevice;
        set
        {
            if (value == _settings.AppSettings.LockInputDevice) return;
            _coordinator.SetLockInputDevice(value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(LockInputDeviceDetail));
        }
    }

    /// <summary>Upstream description, plus the currently locked device when the lock is on.</summary>
    public string LockInputDeviceDetail
    {
        get
        {
            const string upstream = "Prevent auto-switching when devices connect";
            if (!LockInputDevice) return upstream;
            string? name = _coordinator.FindDevice(DataFlow.Capture, _coordinator.LockedInputDeviceUid)?.Name
                           ?? _coordinator.DefaultInputDevice?.Name;
            return name is null ? upstream : $"{upstream} · Keeps “{name}”";
        }
    }

    /// <summary>Windows plays system sounds on the default output endpoint (no separate system-output device).</summary>
    public string SystemSoundsDeviceName => _coordinator.DefaultOutputDevice?.Name ?? "Windows default output";

    public string SystemSoundsDetail => "Where alerts and effects play";

    public string SystemSoundsTooltip => "Windows plays system sounds on the default output device. Change it from the FineTune popup or Windows Sound settings.";

    /// <summary>Alert Volume (Windows System Sounds session), 0..100 %.</summary>
    public double AlertVolumePercent
    {
        get => Math.Round((_polledAlertVolume ?? _coordinator.AlertVolume) * 100.0);
        set
        {
            if (double.IsNaN(value)) return;
            double pct = Math.Clamp(Math.Round(value), 0, 100);
            if (Math.Abs(pct - AlertVolumePercent) < 0.5)
            {
                if (Math.Abs(pct - value) > 0.001) RestoreSelection(nameof(AlertVolumePercent));
                return;
            }
            var result = _coordinator.SetAlertVolume(pct / 100.0);
            if (result.IsSuccess()) _polledAlertVolume = null;
            else ReportError("Alert volume could not be changed: " + result.Describe());
            RaiseAlertVolume();
        }
    }

    public int AlertVolumeInt => (int)AlertVolumePercent;

    public string AlertVolumeText => FormatPercent(AlertVolumePercent);

    /// <summary>
    /// Re-reads the System Sounds volume (upstream polls every 2 s while the Audio tab is visible, because the Windows
    /// Volume Mixer can change it outside FineTune). Called by the window's 2 s timer.
    /// </summary>
    public void PollAlertVolume()
    {
        if (_disposed) return;
        float? v;
        try
        {
            v = _coordinator.Engine.GetSystemSoundsVolume();
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or ObjectDisposedException)
        {
            return;
        }
        if (v is not { } value || float.IsNaN(value)) return;
        double clamped = Math.Clamp(value, 0.0, 1.0);
        double shown = _polledAlertVolume ?? _coordinator.AlertVolume;
        if (Math.Abs(clamped - shown) < 0.004) return;
        _polledAlertVolume = clamped;
        RaiseAlertVolume();
    }

    public bool IsFullDspAvailable => _coordinator.IsFullDspAvailable;

    public bool IsDriverlessMode => !_coordinator.IsFullDspAvailable;

    public bool IsVirtualSinkInstalled => _coordinator.IsVirtualSinkInstalled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInstallSink), nameof(CanUninstallSink))]
    private bool _isSinkOperationRunning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSinkOperationMessage))]
    private string? _sinkOperationMessage;

    public bool HasSinkOperationMessage => !string.IsNullOrEmpty(SinkOperationMessage);

    /// <summary>Show "Locate setup…" + "Get driver package" when FineTuneSinkSetup.exe is not next to FineTune.</summary>
    public bool IsSinkSetupMissing => SinkSetupPath is null;

    /// <summary>0 = Full DSP active, 1 = installed but restart needed, 2 = Driverless (drives the status icon colour).</summary>
    public int SinkStatusLevel => _coordinator.IsFullDspAvailable ? 0 : _coordinator.IsVirtualSinkInstalled ? 1 : 2;

    public string SinkStatusTitle
    {
        get
        {
            if (_coordinator.IsFullDspAvailable) return "Full DSP engine active";
            if (_coordinator.IsVirtualSinkInstalled) return "FineTune Audio Sink installed — restart FineTune";
            return "Driverless mode";
        }
    }

    public string SinkStatusDetail
    {
        get
        {
            if (_coordinator.IsFullDspAvailable)
                return "The FineTune Audio Sink is installed. Boost, EQ, AutoEQ, Loudness and multi-device output are available.";
            if (_coordinator.IsVirtualSinkInstalled)
                return "Quit and reopen FineTune to switch to the Full DSP engine.";
            return "Volume, mute, routing, device control, hotkeys and media keys work. Boost 2×–4×, per-app EQ, AutoEQ, " +
                   "Loudness Compensation and multi-device output need the FineTune Audio Sink driver.";
        }
    }

    public bool CanInstallSink => !IsSinkOperationRunning && !_coordinator.IsVirtualSinkInstalled;

    public bool CanUninstallSink => !IsSinkOperationRunning && _coordinator.IsVirtualSinkInstalled;

    /// <summary>Full path of FineTuneSinkSetup.exe, or null when it is not shipped next to FineTune.</summary>
    public string? SinkSetupPath => LocateSinkSetup();

    public bool IsSinkSetupAvailable => SinkSetupPath is not null;

    /// <summary>Remembers a FineTuneSinkSetup.exe picked by the user (from the extracted driver zip).</summary>
    public bool SetSinkSetupPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
        if (!string.Equals(Path.GetFileName(path), SinkSetupExecutableName, StringComparison.OrdinalIgnoreCase)) return false;
        _sinkSetupPathOverride = Path.GetFullPath(path);
        OnPropertyChanged(nameof(SinkSetupPath));
        OnPropertyChanged(nameof(IsSinkSetupAvailable));
        OnPropertyChanged(nameof(IsSinkSetupMissing));
        SinkOperationMessage = null;
        return true;
    }

    /// <summary>Installs the FineTune Audio Sink: runs "FineTuneSinkSetup.exe install" elevated (UAC).</summary>
    [RelayCommand]
    private Task InstallVirtualSinkAsync() => RunSinkSetupAsync("install");

    /// <summary>Removes the FineTune Audio Sink: runs "FineTuneSinkSetup.exe uninstall" elevated (UAC).</summary>
    [RelayCommand]
    private Task UninstallVirtualSinkAsync() => RunSinkSetupAsync("uninstall");

    private async Task RunSinkSetupAsync(string verb)
    {
        if (IsSinkOperationRunning) return;
        string? setup = LocateSinkSetup();
        if (setup is null)
        {
            SinkOperationMessage = $"{SinkSetupExecutableName} was not found. Download the FineTune Virtual Sink package from the Releases page, extract it and choose “Locate setup…”.";
            return;
        }

        IsSinkOperationRunning = true;
        SinkOperationMessage = verb == "install" ? "Installing the FineTune Audio Sink…" : "Removing the FineTune Audio Sink…";
        try
        {
            var psi = new ProcessStartInfo(setup, verb)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Path.GetDirectoryName(setup) ?? AppContext.BaseDirectory,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            using var process = Process.Start(psi);
            int? exitCode = null;
            if (process is not null)
            {
                await process.WaitForExitAsync().ConfigureAwait(true);
                try { exitCode = process.ExitCode; }
                catch (InvalidOperationException) { exitCode = null; }
            }

            // FT_IsVirtualSinkInstalled works without FT_Initialize; re-probe after the setup finished.
            bool installed = _coordinator.IsVirtualSinkInstalled;
            if (verb == "install")
            {
                SinkOperationMessage = installed
                    ? "FineTune Audio Sink installed. Quit and reopen FineTune to enable the Full DSP engine."
                    : $"Installation did not complete (exit code {FormatExitCode(exitCode)}). Test-signed drivers require Windows test signing; see the troubleshooting guide.";
            }
            else
            {
                SinkOperationMessage = !installed
                    ? "FineTune Audio Sink removed. Quit and reopen FineTune to finish switching to Driverless mode."
                    : $"The driver could not be removed (exit code {FormatExitCode(exitCode)}).";
            }
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            SinkOperationMessage = "Administrator permission was declined; nothing was changed.";
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            SinkOperationMessage = $"{SinkSetupExecutableName} could not be started: {ex.Message}";
        }
        finally
        {
            IsSinkOperationRunning = false;
            RaiseSinkStatus();
        }
    }

    private string? LocateSinkSetup()
    {
        if (_sinkSetupPathOverride is not null && File.Exists(_sinkSetupPathOverride)) return _sinkSetupPathOverride;
        string baseDir = AppContext.BaseDirectory;
        string arch = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";
        var candidates = new[]
        {
            Path.Combine(baseDir, SinkSetupExecutableName),
            Path.Combine(baseDir, "Driver", SinkSetupExecutableName),
            Path.Combine(baseDir, "Driver", arch, SinkSetupExecutableName),
            Path.Combine(baseDir, "VirtualSink", SinkSetupExecutableName),
            Path.Combine(AppPaths.Root, "Driver", SinkSetupExecutableName),
            Path.Combine(AppPaths.Root, "Driver", arch, SinkSetupExecutableName),
        };
        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static string FormatExitCode(int? code) => code is null ? "unknown" : "0x" + code.Value.ToString("X", System.Globalization.CultureInfo.InvariantCulture);

    // ================================================================== Shortcuts

    /// <summary>Display names of <see cref="VolumeHotkeyStepExtensions.All"/> for the Volume Step menu.</summary>
    public IReadOnlyList<string> VolumeSteps { get; }

    public int VolumeStepIndex
    {
        get => IndexOf(VolumeHotkeyStepExtensions.All, _settings.AppSettings.VolumeHotkeyStep);
        set
        {
            if (value < 0 || value >= VolumeHotkeyStepExtensions.All.Count) { RestoreSelection(nameof(VolumeStepIndex)); return; }
            var step = VolumeHotkeyStepExtensions.All[value];
            if (step == _settings.AppSettings.VolumeHotkeyStep) return;
            _coordinator.SetVolumeHotkeyStep(step);
            OnPropertyChanged();
            OnPropertyChanged(nameof(VolumeStepText));
        }
    }

    /// <summary>Current Volume Step ("Normal (6.25%)") for the menu button label.</summary>
    public string VolumeStepText => _settings.AppSettings.VolumeHotkeyStep.DisplayName();

    public bool MediaKeyControlEnabled
    {
        get => _settings.AppSettings.MediaKeyControlEnabled;
        set
        {
            if (value == _settings.AppSettings.MediaKeyControlEnabled) return;
            var result = _coordinator.SetMediaKeyControlEnabled(value);
            if (!result.IsSuccess()) ReportError("Media key control: " + result.Describe());
            OnPropertyChanged();
            RaiseMediaKeyStatus();
        }
    }

    public bool IsMediaKeyHookActive => _coordinator.IsMediaKeyHookActive;

    /// <summary>"Active" / "Not active" / "Off" indicator under the Media Keys toggle.</summary>
    public string MediaKeyStatusText
    {
        get
        {
            if (!MediaKeyControlEnabled) return "Off — Windows handles the volume keys";
            return _coordinator.IsMediaKeyHookActive
                ? "Active — volume keys control FineTune"
                : "Not active — the keyboard hook could not be installed";
        }
    }

    /// <summary>0 = off, 1 = active, 2 = enabled but hook not installed (warning).</summary>
    public int MediaKeyStatusLevel => !MediaKeyControlEnabled ? 0 : _coordinator.IsMediaKeyHookActive ? 1 : 2;

    /// <summary>"Media keys offline" card (upstream MediaKeyOfflineCard): enabled but the keyboard hook is not installed.</summary>
    public bool IsMediaKeyOffline => MediaKeyControlEnabled && !_coordinator.IsMediaKeyHookActive;

    /// <summary>HUD Style is only meaningful (and only shown upstream) while Media Keys Control is on.</summary>
    public bool IsHudStyleVisible => MediaKeyControlEnabled;

    /// <summary>"Retry" on the offline card: removes and reinstalls the media-key keyboard hook.</summary>
    [RelayCommand]
    private void RetryMediaKeys()
    {
        if (!MediaKeyControlEnabled) return;
        _coordinator.SetMediaKeyControlEnabled(false);
        var result = _coordinator.SetMediaKeyControlEnabled(true);
        if (!result.IsSuccess() || !_coordinator.IsMediaKeyHookActive)
            ReportError("The media-key keyboard hook could not be reinstalled" + (result.IsSuccess() ? "." : ": " + result.Describe()));
        RaiseMediaKeyStatus();
    }

    public HudStyle HudStyle
    {
        get => _settings.AppSettings.HudStyle;
        set
        {
            if (value == _settings.AppSettings.HudStyle) return;
            _settings.Update(s => s.AppSettings.HudStyle = value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(HudStyleIndex));
        }
    }

    /// <summary>0 = Tahoe, 1 = Classic (HUD style tiles).</summary>
    public int HudStyleIndex
    {
        get => HudStyle == HudStyle.Classic ? 1 : 0;
        set
        {
            if (value is 0 or 1) HudStyle = value == 1 ? HudStyle.Classic : HudStyle.Tahoe;
            else RestoreSelection(nameof(HudStyleIndex));
        }
    }

    /// <summary>The 4 recordable shortcut rows, in <see cref="ShortcutActionExtensions.All"/> order.</summary>
    public ObservableCollection<HotkeyRowViewModel> HotkeyRows { get; } = new();

    public HotkeyRowViewModel TogglePopupHotkey => _rowsByAction[ShortcutAction.TogglePopup];

    public HotkeyRowViewModel AppVolumeUpHotkey => _rowsByAction[ShortcutAction.FrontmostAppVolumeUp];

    public HotkeyRowViewModel AppVolumeDownHotkey => _rowsByAction[ShortcutAction.FrontmostAppVolumeDown];

    public HotkeyRowViewModel AppMuteToggleHotkey => _rowsByAction[ShortcutAction.FrontmostAppMuteToggle];

    public HotkeyRowViewModel RowFor(ShortcutAction action) => _rowsByAction[action];

    /// <summary>Recorder started capturing keys: unregister global hotkeys so the keys reach the window.</summary>
    public void BeginHotkeyRecording()
    {
        if (_recordingDepth++ == 0) _hotkeys?.Suspend();
    }

    /// <summary>Recorder finished (recorded, cancelled or lost focus): re-register global hotkeys.</summary>
    public void EndHotkeyRecording()
    {
        if (_recordingDepth == 0) return;
        if (--_recordingDepth == 0) _hotkeys?.Resume();
    }

    /// <summary>Stores a recorded binding. Returns false (and sets the row message) for invalid combinations.</summary>
    public bool RecordHotkey(ShortcutAction action, KeyBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        var row = _rowsByAction[action];
        if (!binding.IsValid)
        {
            row.InfoMessage = KeyBinding.IsModifierKey(binding.VirtualKey)
                ? "Press a key together with the modifiers."
                : "Add Ctrl, Alt, Shift or Win (only F-keys, Pause and media keys work alone).";
            row.IsInfoWarning = true;
            return false;
        }

        foreach (var r in HotkeyRows) r.InfoMessage = null;
        ShortcutAction? displaced;
        try
        {
            displaced = _shortcuts.SetBinding(action, binding);
        }
        catch (ArgumentException ex)
        {
            row.InfoMessage = ex.Message;
            row.IsInfoWarning = true;
            return false;
        }

        if (displaced is { } other)
        {
            var otherRow = _rowsByAction[other];
            row.InfoMessage = $"Moved from “{otherRow.Title}”.";
            row.IsInfoWarning = false;
            otherRow.InfoMessage = $"Now used by “{row.Title}”.";
            otherRow.IsInfoWarning = true;
        }
        RefreshHotkeyRows();
        return true;
    }

    public void ClearHotkey(ShortcutAction action)
    {
        _rowsByAction[action].InfoMessage = null;
        _shortcuts.ClearBinding(action);
        RefreshHotkeyRows();
    }

    private void RefreshHotkeyRows()
    {
        var failures = _hotkeys?.RegistrationFailures ?? Array.Empty<ShortcutAction>();
        foreach (var row in HotkeyRows)
        {
            row.Update(_shortcuts.GetBinding(row.Action), failures.Contains(row.Action));
        }
    }

    // ================================================================== Updates

    /// <summary>The underlying coordinator (for advanced bindings).</summary>
    public UpdateCoordinator Updates => _updates;

    public bool AutomaticUpdatesEnabled
    {
        get => _updates.AutomaticUpdatesEnabled;
        set
        {
            if (value == _updates.AutomaticUpdatesEnabled) return;
            _updates.SetAutomaticUpdatesEnabled(value);
            OnPropertyChanged();
        }
    }

    /// <summary>Kept for callers of the earlier API: "Last checked: 5 minutes ago".</summary>
    public string LastCheckedText => "Last checked: " + _updates.LastCheckedDisplay;

    /// <summary>Upstream "Last checked" row description: "Version 1.2.3 · 5 minutes ago" / "Version 1.2.3 · Never checked".</summary>
    public string LastCheckedDetail
    {
        get
        {
            string relative = _updates.LastChecked is null ? "Never checked" : _updates.LastCheckedDisplay;
            return $"Version {_updates.CurrentVersion} · {relative}";
        }
    }

    public string UpdateStatusText => _updates.StatusText;

    public bool IsUpdateSupported => _updates.IsUpdateSupported;

    /// <summary>Portable / development copy (not installed by the Velopack installer): updates are manual.</summary>
    public bool IsUpdateNotSupported => !_updates.IsUpdateSupported;

    public bool IsUpdateBusy => _updates.IsBusy;

    public bool CanCheckNow => !_updates.IsBusy && _updates.State != UpdateState.ReadyToInstall;

    public bool IsUpdateAvailable => _updates.State == UpdateState.UpdateAvailable;

    public bool IsDownloading => _updates.State == UpdateState.Downloading;

    public bool IsReadyToInstall => _updates.State == UpdateState.ReadyToInstall;

    public bool HasUpdateError => _updates.State == UpdateState.Failed;

    public double DownloadProgress => _updates.DownloadProgress;

    public string AvailableUpdateText
    {
        get
        {
            var info = _updates.AvailableUpdate;
            if (info is null) return string.Empty;
            string size = info.DownloadSizeDisplay is { } s ? $" · {s}" + (info.IsDelta ? " (delta)" : string.Empty) : string.Empty;
            return $"FineTune {info.Version}{size}";
        }
    }

    public string ReleaseNotes => _updates.AvailableUpdate?.ReleaseNotesMarkdown?.Trim() ?? string.Empty;

    public bool HasReleaseNotes => !string.IsNullOrEmpty(ReleaseNotes);

    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        if (!CanCheckNow) return;
        await _updates.CheckNowAsync().ConfigureAwait(true);
        RaiseUpdates();
    }

    [RelayCommand]
    private async Task DownloadUpdateAsync()
    {
        await _updates.DownloadAsync().ConfigureAwait(true);
        RaiseUpdates();
    }

    [RelayCommand]
    private void CancelDownload() => _updates.CancelDownload();

    [RelayCommand]
    private void InstallUpdateAndRestart() => _updates.InstallAndRestart();

    /// <summary>Re-evaluates "Last checked" (called by the window's 1-minute timer while it is open).</summary>
    public void RefreshRelativeTime()
    {
        _updates.RefreshRelativeTime();
        OnPropertyChanged(nameof(LastCheckedDetail));
        RefreshSceneRelativeTimes();
    }

    // ================================================================== About

    public string AppName => "FineTune";

    /// <summary>Upstream "Version {short} ({build})" line, e.g. "Version 1.2.0 (3f2a9c1)".</summary>
    public string VersionText => $"Version {_updates.CurrentVersion} ({BuildNumber})";

    /// <summary>The build identifier: source revision of the informational version, else the file version.</summary>
    public static string BuildNumber
    {
        get
        {
            var asm = Assembly.GetEntryAssembly() ?? typeof(SettingsViewModel).Assembly;
            string? info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrEmpty(info))
            {
                int plus = info.IndexOf('+', StringComparison.Ordinal);
                if (plus >= 0 && plus < info.Length - 1)
                {
                    string rev = info[(plus + 1)..];
                    return rev.Length > 7 && rev.All(Uri.IsHexDigit) ? rev[..7] : rev;
                }
            }
            string? file = asm.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version;
            return !string.IsNullOrEmpty(file) ? file : asm.GetName().Version?.ToString() ?? "1";
        }
    }

    /// <summary>Extra line under the version: "x64 · Full DSP".</summary>
    public string BuildText
    {
        get
        {
            string arch = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.Arm64 => "ARM64",
                Architecture.X64 => "x64",
                Architecture.X86 => "x86",
                var other => other.ToString(),
            };
            string engine = _coordinator.IsFullDspAvailable ? "Full DSP" : "Driverless";
            return $"{arch} · {engine}";
        }
    }

    /// <summary>"© 2026 Ronit Singh" or "© 2026-{current year} Ronit Singh" (upstream footer).</summary>
    public static string CopyrightText
    {
        get
        {
            int year = DateTime.Now.Year;
            return year > CopyrightStartYear
                ? $"© {CopyrightStartYear}-{year} Ronit Singh"
                : $"© {CopyrightStartYear} Ronit Singh";
        }
    }

    public string License => LicenseText;

    public string PortAttribution => PortAttributionText;

    public string Warranty => WarrantyText;

    // ================================================================== lifecycle

    /// <summary>Re-raises every property (after Reset or when the window is reopened).</summary>
    public void RefreshAll()
    {
        RefreshHotkeyRows();
        RefreshSceneRows();
        OnPropertyChanged(string.Empty);
    }

    /// <summary>The window closed: make sure global hotkeys are registered again.</summary>
    public void OnViewClosed()
    {
        if (_recordingDepth > 0)
        {
            _recordingDepth = 0;
            _hotkeys?.Resume();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        OnViewClosed();
        _settings.Changed -= OnSettingsChanged;
        _coordinator.PropertyChanged -= OnCoordinatorPropertyChanged;
        _shortcuts.BindingsChanged -= OnBindingsChanged;
        if (_hotkeys is not null) _hotkeys.RegistrationChanged -= OnHotkeyRegistrationChanged;
        _updates.PropertyChanged -= OnUpdatesPropertyChanged;
        DisposeScenes();
        DisposeFeatures();
    }

    // ================================================================== change propagation

    private void OnSettingsChanged(object? sender, EventArgs e) => _dispatcher.Run(() =>
    {
        if (_disposed) return;
        RaiseAppearance();
        OnPropertyChanged(nameof(LaunchAtLogin));
        OnPropertyChanged(nameof(ShowDeviceDisconnectAlerts));
        OnPropertyChanged(nameof(IconStyle));
        OnPropertyChanged(nameof(IconStyleIndex));
        OnPropertyChanged(nameof(HudStyleIndex));
        OnPropertyChanged(nameof(DefaultNewAppVolumePercent));
        OnPropertyChanged(nameof(DefaultNewAppVolumeInt));
        OnPropertyChanged(nameof(DefaultNewAppVolumeText));
        OnPropertyChanged(nameof(LoudnessEnabled));
        OnPropertyChanged(nameof(LockInputDevice));
        OnPropertyChanged(nameof(LockInputDeviceDetail));
        OnPropertyChanged(nameof(VolumeStepIndex));
        OnPropertyChanged(nameof(VolumeStepText));
        OnPropertyChanged(nameof(MediaKeyControlEnabled));
        OnPropertyChanged(nameof(HudStyle));
        OnPropertyChanged(nameof(AutomaticUpdatesEnabled));
        OnPropertyChanged(nameof(LastCheckedDetail));
        RaiseMediaKeyStatus();
        RaiseFeatureSettings();
    });

    private void OnCoordinatorPropertyChanged(object? sender, PropertyChangedEventArgs e) => _dispatcher.Run(() =>
    {
        if (_disposed) return;
        switch (e.PropertyName)
        {
            case nameof(AudioEngineCoordinator.AlertVolume):
                _polledAlertVolume = null;
                RaiseAlertVolume();
                break;
            case nameof(AudioEngineCoordinator.IsMediaKeyHookActive):
                RaiseMediaKeyStatus();
                break;
            case nameof(AudioEngineCoordinator.Tier):
            case nameof(AudioEngineCoordinator.IsFullDspAvailable):
                RaiseSinkStatus();
                OnPropertyChanged(nameof(BuildText));
                break;
            case nameof(AudioEngineCoordinator.DefaultOutputDevice):
            case nameof(AudioEngineCoordinator.DefaultOutputDeviceUid):
                OnPropertyChanged(nameof(SystemSoundsDeviceName));
                RaiseDeviceNames();
                break;
            case nameof(AudioEngineCoordinator.DefaultInputDevice):
            case nameof(AudioEngineCoordinator.DefaultInputDeviceUid):
                OnPropertyChanged(nameof(LockInputDeviceDetail));
                RaiseDeviceNames();
                break;
            case null:
            case "":
                OnPropertyChanged(string.Empty);
                break;
        }
    });

    private void OnBindingsChanged(object? sender, EventArgs e) => _dispatcher.Run(() =>
    {
        if (!_disposed) RefreshHotkeyRows();
    });

    private void OnHotkeyRegistrationChanged(object? sender, EventArgs e) => _dispatcher.Run(() =>
    {
        if (!_disposed) RefreshHotkeyRows();
    });

    private void OnUpdatesPropertyChanged(object? sender, PropertyChangedEventArgs e) => _dispatcher.Run(() =>
    {
        if (_disposed) return;
        switch (e.PropertyName)
        {
            case nameof(UpdateCoordinator.LastCheckedDisplay):
            case nameof(UpdateCoordinator.LastChecked):
                OnPropertyChanged(nameof(LastCheckedText));
                OnPropertyChanged(nameof(LastCheckedDetail));
                break;
            case nameof(UpdateCoordinator.DownloadProgress):
                OnPropertyChanged(nameof(DownloadProgress));
                break;
            case nameof(UpdateCoordinator.AutomaticUpdatesEnabled):
                OnPropertyChanged(nameof(AutomaticUpdatesEnabled));
                break;
            default:
                RaiseUpdates();
                break;
        }
    });

    private void RaiseAlertVolume()
    {
        OnPropertyChanged(nameof(AlertVolumePercent));
        OnPropertyChanged(nameof(AlertVolumeInt));
        OnPropertyChanged(nameof(AlertVolumeText));
    }

    private void RaiseMediaKeyStatus()
    {
        OnPropertyChanged(nameof(IsMediaKeyHookActive));
        OnPropertyChanged(nameof(MediaKeyStatusText));
        OnPropertyChanged(nameof(MediaKeyStatusLevel));
        OnPropertyChanged(nameof(IsMediaKeyOffline));
        OnPropertyChanged(nameof(IsHudStyleVisible));
    }

    private void RaiseSinkStatus()
    {
        OnPropertyChanged(nameof(IsFullDspAvailable));
        OnPropertyChanged(nameof(IsDriverlessMode));
        OnPropertyChanged(nameof(IsVirtualSinkInstalled));
        OnPropertyChanged(nameof(SinkStatusLevel));
        OnPropertyChanged(nameof(SinkStatusTitle));
        OnPropertyChanged(nameof(SinkStatusDetail));
        OnPropertyChanged(nameof(CanInstallSink));
        OnPropertyChanged(nameof(CanUninstallSink));
        OnPropertyChanged(nameof(SinkSetupPath));
        OnPropertyChanged(nameof(IsSinkSetupAvailable));
        OnPropertyChanged(nameof(IsSinkSetupMissing));
    }

    private void RaiseUpdates()
    {
        OnPropertyChanged(nameof(UpdateStatusText));
        OnPropertyChanged(nameof(LastCheckedText));
        OnPropertyChanged(nameof(LastCheckedDetail));
        OnPropertyChanged(nameof(IsUpdateSupported));
        OnPropertyChanged(nameof(IsUpdateNotSupported));
        OnPropertyChanged(nameof(IsUpdateBusy));
        OnPropertyChanged(nameof(CanCheckNow));
        OnPropertyChanged(nameof(IsUpdateAvailable));
        OnPropertyChanged(nameof(IsDownloading));
        OnPropertyChanged(nameof(IsReadyToInstall));
        OnPropertyChanged(nameof(HasUpdateError));
        OnPropertyChanged(nameof(DownloadProgress));
        OnPropertyChanged(nameof(AvailableUpdateText));
        OnPropertyChanged(nameof(ReleaseNotes));
        OnPropertyChanged(nameof(HasReleaseNotes));
        OnPropertyChanged(nameof(VersionText));
    }

    /// <summary>A picker reported "nothing selected" (e.g. Ctrl+click): re-select the persisted value after the
    /// control finished its own update.</summary>
    private void RestoreSelection(string propertyName) => _dispatcher.Post(() =>
    {
        if (!_disposed) OnPropertyChanged(propertyName);
    });

    private static string FormatPercent(double percent)
        => ((int)Math.Round(percent)).ToString(System.Globalization.CultureInfo.CurrentCulture) + "%";

    private static int IndexOf<T>(IReadOnlyList<T> list, T value)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (EqualityComparer<T>.Default.Equals(list[i], value)) return i;
        }
        return 0;
    }
}

/// <summary>One "Hotkeys" row in Settings → Shortcuts (spec §5: 4 recordable <see cref="ShortcutAction"/>s).</summary>
public sealed partial class HotkeyRowViewModel : ObservableObject
{
    public HotkeyRowViewModel(ShortcutAction action)
    {
        Action = action;
    }

    public ShortcutAction Action { get; }

    /// <summary>Upstream row title ("App Mute" for the mute toggle; persistence keys are unchanged).</summary>
    public string Title => Action == ShortcutAction.FrontmostAppMuteToggle ? "App Mute" : Action.DisplayName();

    /// <summary>Upstream description (ShortcutsTab.description(for:)), with Windows wording.</summary>
    public string Subtitle => Action switch
    {
        ShortcutAction.TogglePopup => "Show or hide the FineTune popup",
        ShortcutAction.FrontmostAppVolumeUp => "Raise volume for the app playing audio",
        ShortcutAction.FrontmostAppVolumeDown => "Lower volume for the app playing audio",
        ShortcutAction.FrontmostAppMuteToggle => "Mute or unmute the app playing audio",
        _ => Action.DisplayName(),
    };

    /// <summary>Extra hint shown as the row tooltip.</summary>
    public string Hint => Action.SupportsKeyRepeat()
        ? "Hold to repeat"
        : Action == ShortcutAction.TogglePopup ? "Works over fullscreen apps" : "Targets the app you are using";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBinding), nameof(DisplayString))]
    private KeyBinding? _binding;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(HasStatus), nameof(IsStatusWarning))]
    private bool _isRegistrationFailed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(HasStatus), nameof(IsStatusWarning))]
    private string? _infoMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStatusWarning))]
    private bool _isInfoWarning;

    public bool HasBinding => Binding is not null;

    public string DisplayString => Binding?.DisplayString ?? "Not set";

    /// <summary>Registration failure wins over informational messages.</summary>
    public string StatusText => IsRegistrationFailed
        ? "Already used by another app — record a different shortcut."
        : InfoMessage ?? string.Empty;

    public bool HasStatus => !string.IsNullOrEmpty(StatusText);

    public bool IsStatusWarning => IsRegistrationFailed || (InfoMessage is not null && IsInfoWarning);

    internal void Update(KeyBinding? binding, bool registrationFailed)
    {
        Binding = binding;
        IsRegistrationFailed = binding is not null && registrationFailed;
    }
}
