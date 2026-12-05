// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;
using FineTune.Services;

namespace FineTune.Tests;

public class AudioEngineCoordinatorStartupTests
{
    [Fact]
    public void Start_EnumeratesSortsAndConfirmsDefaults()
    {
        using var h = new CoordinatorHarness(seedSettings: s => s.OutputDevicePriority.AddRange(new[] { Dev.Headphones, Dev.Speakers }));
        h.Engine.SeedDevice(Dev.Output(Dev.Speakers, "Speakers", isDefault: true), 0.6f);
        h.Engine.SeedDevice(Dev.Output(Dev.Headphones, "Headphones", DeviceTransport.Usb), 0.3f);
        h.Engine.SeedDevice(Dev.Input(Dev.BuiltInMic, "Mic", isDefault: true));
        h.Engine.SeedSession(Dev.Session("spotify.exe", 10, name: "Spotify"));

        Assert.Equal(EngineResult.Ok, h.Start());
        Assert.Equal(new[] { Dev.Headphones, Dev.Speakers }, h.Coordinator.OutputDevices.Select(d => d.Uid));
        Assert.Equal(2, h.Coordinator.OutputDevices[1].PriorityNumber);
        Assert.Equal(Dev.Speakers, h.Coordinator.DefaultOutputDeviceUid);
        Assert.Equal(Dev.BuiltInMic, h.Coordinator.DefaultInputDeviceUid);
        Assert.Equal(0.6, h.Coordinator.FindDevice(Dev.Speakers)!.Volume, 5);
        Assert.True(h.Coordinator.IsFullDspAvailable);
        var app = Assert.Single(h.Coordinator.Apps);
        Assert.Equal("Spotify", app.DisplayName);
        Assert.True(h.Engine.AppStates.ContainsKey("spotify.exe"));
        Assert.Equal(1.0, h.Settings.Data.AppVolumes["spotify.exe"]); // default new-app volume persisted on first sight
        // Input lock defaults on: the current mic becomes preferred + locked.
        Assert.Equal(Dev.BuiltInMic, h.Settings.Data.PreferredInputDeviceUID);
        Assert.Equal(Dev.BuiltInMic, h.Settings.Data.LockedInputDeviceUID);
    }

    [Fact]
    public void NewApps_UseDefaultNewAppVolume_AndPinnedInactiveAppsAreListed()
    {
        using var h = new CoordinatorHarness(seedSettings: s =>
        {
            s.AppSettings.DefaultNewAppVolume = 0.5;
            s.PinnedApps.Add("vlc.exe");
            s.PinnedAppInfo["vlc.exe"] = new PinnedAppInfo { PersistenceIdentifier = "vlc.exe", DisplayName = "VLC media player" };
        });
        h.Engine.SeedDevice(Dev.Output(Dev.Speakers, "Speakers", isDefault: true));
        h.Start();
        var vlc = Assert.Single(h.Coordinator.Apps);
        Assert.True(vlc.IsPinned);
        Assert.True(vlc.IsInactive);
        Assert.Equal("VLC media player", vlc.DisplayName);

        h.Engine.SimulateSessionAdded(Dev.Session("chrome.exe", 20, name: "Chrome"));
        var chrome = h.Coordinator.GetApp("CHROME.EXE")!;
        Assert.Equal(0.5, chrome.Volume);
        Assert.Equal(new[] { "chrome.exe", "vlc.exe" }, h.Coordinator.Apps.Select(a => a.AppId)); // active first, then pinned

        h.Engine.SimulateSessionRemoved("chrome.exe", 20);
        Assert.Null(h.Coordinator.GetApp("chrome.exe"));
        h.Coordinator.SetAppPinned("vlc.exe", false);
        Assert.Empty(h.Coordinator.Apps);
    }

    [Fact]
    public void AppSetters_PersistAndPushToEngine()
    {
        using var h = new CoordinatorHarness();
        h.Engine.SeedDevice(Dev.Output(Dev.Speakers, "Speakers", isDefault: true));
        h.Engine.SeedDevice(Dev.Output(Dev.Headphones, "Headphones", DeviceTransport.Usb));
        h.Engine.SeedSession(Dev.Session("spotify.exe", 10));
        h.Start();

        h.Coordinator.SetAppVolume("spotify.exe", 0.25);
        Assert.Equal(BoostLevel.X2, h.Coordinator.CycleAppBoost("spotify.exe"));
        h.Coordinator.ApplyEQPreset("spotify.exe", EQPreset.Jazz);
        h.Coordinator.SetAppOutputDevice("spotify.exe", Dev.Headphones);
        var state = h.Engine.AppStates["spotify.exe"];
        Assert.Equal(0.25, state.SliderVolume, 9);
        Assert.Equal(BoostLevel.X2, state.Boost);
        Assert.Equal(EQPreset.Jazz, state.EQ.MatchingPreset());
        Assert.False(state.FollowsDefault);
        Assert.Equal(Dev.Headphones, state.DeviceUid);
        Assert.Equal("Headphones", h.Coordinator.GetApp("spotify.exe")!.RoutingSubtitle);

        Assert.True(h.Coordinator.SetAppMultiDeviceSelected("spotify.exe", Dev.Speakers, true));
        state = h.Engine.AppStates["spotify.exe"];
        Assert.Equal(DeviceSelectionMode.Multi, state.RoutingMode);
        Assert.Equal(new[] { Dev.Speakers }, state.MultiDeviceUids);
        Assert.Equal(DeviceSelectionMode.Multi, h.Settings.Data.AppDeviceSelectionMode["spotify.exe"]);

        h.Coordinator.SetAppMuted("spotify.exe", true);
        Assert.Contains("\"spotify.exe\": true", File.ReadAllText(h.SettingsPath)); // mute is flushed immediately
        h.Coordinator.SetAppIgnored("spotify.exe", true);
        Assert.Contains("spotify.exe", h.Engine.IgnoredApps);
        Assert.True(h.Coordinator.GetApp("spotify.exe")!.IsIgnored);
    }

    [Fact]
    public void UserEQPresets_CrudPersists()
    {
        using var h = new CoordinatorHarness();
        h.Start();
        var p = h.Coordinator.SaveUserEQPreset("Warm", new float[] { 1, 1, 1, 0, 0, 0, 0, 0, 0, 0 });
        Assert.True(h.Coordinator.RenameUserEQPreset(p.Id, "Warmer"));
        Assert.Equal("Warmer", h.Settings.Data.UserEQPresets.Single().Name);
        Assert.Equal("Warmer", h.Coordinator.UserEQPresets.Single().Name);
        Assert.True(h.Coordinator.DeleteUserEQPreset(p.Id));
        Assert.Empty(h.Settings.Data.UserEQPresets);
    }

    [Fact]
    public void DriverlessTier_ExternalSessionVolumeFlowsBackAsSlider()
    {
        using var h = new CoordinatorHarness(EngineTier.Driverless);
        h.Engine.SeedDevice(Dev.Output(Dev.Speakers, "Speakers", isDefault: true));
        h.Engine.SeedSession(Dev.Session("spotify.exe", 10));
        h.Start();
        Assert.False(h.Coordinator.IsFullDspAvailable);
        h.Engine.SimulateSessionVolume("spotify.exe", 0.25f, muted: true);
        var app = h.Coordinator.GetApp("spotify.exe")!;
        Assert.Equal(0.5, app.Volume, 5);
        Assert.True(app.IsMuted);
        Assert.Equal(0.5, h.Settings.Data.AppVolumes["spotify.exe"], 5);
    }

    [Fact]
    public void Stop_FlushesAndShutsDownEngine()
    {
        using var h = new CoordinatorHarness();
        h.Engine.SeedDevice(Dev.Output(Dev.Speakers, "Speakers", isDefault: true));
        h.Start();
        h.Coordinator.SetDefaultNewAppVolume(0.7);
        h.Coordinator.Stop();
        Assert.False(h.Engine.IsInitialized);
        Assert.Contains("FlushDdc()", h.Engine.Calls);
        Assert.Contains("\"defaultNewAppVolume\": 0.7", File.ReadAllText(h.SettingsPath));
    }
}

public class AudioEngineCoordinatorPriorityTests
{
    private static CoordinatorHarness Create(params string[] priority)
    {
        var h = new CoordinatorHarness(seedSettings: s => s.OutputDevicePriority.AddRange(priority));
        h.Engine.SeedDevice(Dev.Output(Dev.Speakers, "Speakers", isDefault: true));
        return h;
    }

    [Fact]
    public void HigherPriorityDevice_Connects_SwitchesDefault()
    {
        using var h = Create(Dev.Headphones, Dev.Speakers);
        h.Start();
        var changes = new List<DefaultDeviceChangedEventArgs>();
        h.Coordinator.DefaultDeviceChanged += (_, e) => changes.Add(e);

        h.Engine.SimulateDeviceAdded(Dev.Output(Dev.Headphones, "Headphones", DeviceTransport.Usb));
        Assert.Equal(Dev.Headphones, h.Coordinator.DefaultOutputDeviceUid);
        Assert.Equal(Dev.Headphones, h.Engine.GetDefaultDeviceUid(DataFlow.Render));
        Assert.Contains($"SetDefaultDevice({Dev.Headphones},Render)", h.Engine.Calls);
        Assert.True(Assert.Single(changes).IsAutomatic);
        Assert.Null(h.Coordinator.GetPendingAutoSwitch(DataFlow.Render));
    }

    [Fact]
    public void LowerPriorityWiredDevice_DriverSwitchInsideGrace_IsReverted()
    {
        using var h = Create(Dev.Speakers);
        h.Start();
        h.Engine.SimulateDeviceAdded(Dev.Output(Dev.Hdmi, "Monitor HDMI", DeviceTransport.Hdmi));
        var pending = h.Coordinator.GetPendingAutoSwitch(DataFlow.Render);
        Assert.NotNull(pending);
        Assert.Equal(TimeSpan.FromSeconds(2.0), pending!.Deadline - pending.StartedAt);

        h.Clock.Advance(TimeSpan.FromSeconds(1.5));
        h.Engine.SimulateOsDefaultChange(Dev.Hdmi, DataFlow.Render);
        Assert.Equal(Dev.Speakers, h.Coordinator.DefaultOutputDeviceUid);
        Assert.Equal(Dev.Speakers, h.Engine.GetDefaultDeviceUid(DataFlow.Render));
    }

    [Fact]
    public void LowerPriorityWiredDevice_AfterGraceAndSettling_UserChangeIsAccepted()
    {
        using var h = Create(Dev.Speakers);
        h.Start();
        h.Engine.SimulateDeviceAdded(Dev.Output(Dev.Hdmi, "Monitor HDMI", DeviceTransport.Hdmi));
        h.Clock.Advance(TimeSpan.FromSeconds(2.1));
        Assert.Null(h.Coordinator.GetPendingAutoSwitch(DataFlow.Render));

        var changes = new List<DefaultDeviceChangedEventArgs>();
        h.Coordinator.DefaultDeviceChanged += (_, e) => changes.Add(e);
        h.Engine.SimulateOsDefaultChange(Dev.Hdmi, DataFlow.Render);
        Assert.Equal(Dev.Hdmi, h.Coordinator.DefaultOutputDeviceUid);
        Assert.False(Assert.Single(changes).IsAutomatic);
    }

    [Fact]
    public void BluetoothDevice_GetsFiveSecondGrace()
    {
        using var h = Create(Dev.Speakers);
        h.Start();
        h.Engine.SimulateDeviceAdded(Dev.Output(Dev.BtHeadset, "WH-1000XM5", DeviceTransport.Bluetooth));
        var pending = h.Coordinator.GetPendingAutoSwitch(DataFlow.Render)!;
        Assert.Equal(TimeSpan.FromSeconds(5.0), pending.Deadline - pending.StartedAt);

        h.Clock.Advance(TimeSpan.FromSeconds(4.0)); // past the wired grace, inside Bluetooth grace
        h.Engine.SimulateOsDefaultChange(Dev.BtHeadset, DataFlow.Render);
        Assert.Equal(Dev.Speakers, h.Coordinator.DefaultOutputDeviceUid);

        h.Clock.Advance(TimeSpan.FromSeconds(1.5));
        Assert.Null(h.Coordinator.GetPendingAutoSwitch(DataFlow.Render));
    }

    [Fact]
    public void SettlingWindow_DistinguishesDriverSwitchFromUserChange()
    {
        using var h = Create(Dev.Speakers, Dev.Headphones, Dev.Hdmi);
        h.Engine.SeedDevice(Dev.Output(Dev.Headphones, "Headphones", DeviceTransport.Usb));
        h.Engine.SeedDevice(Dev.Output(Dev.Hdmi, "Monitor", DeviceTransport.Hdmi));
        h.Start();

        // Unplugging an unrelated device is a topology change; a lower-ranked switch within 1.0 s is a driver switch.
        h.Engine.SimulateDeviceRemoved(Dev.Headphones);
        h.Clock.Advance(TimeSpan.FromSeconds(0.5));
        h.Engine.SimulateOsDefaultChange(Dev.Hdmi, DataFlow.Render);
        Assert.Equal(Dev.Speakers, h.Coordinator.DefaultOutputDeviceUid);

        // Outside the settling window the same change is deliberate.
        h.Clock.Advance(TimeSpan.FromSeconds(1.1));
        h.Engine.SimulateOsDefaultChange(Dev.Hdmi, DataFlow.Render);
        Assert.Equal(Dev.Hdmi, h.Coordinator.DefaultOutputDeviceUid);
    }

    [Fact]
    public void DefaultDisconnect_FallsBackToHighestPriority_AndRaisesAlert()
    {
        using var h = Create(Dev.Headphones, Dev.Hdmi, Dev.Speakers);
        h.Engine.SeedDevice(Dev.Output(Dev.Headphones, "Headphones", DeviceTransport.Usb, isDefault: true));
        h.Engine.SeedDevice(Dev.Output(Dev.Hdmi, "Monitor", DeviceTransport.Hdmi));
        h.Engine.SeedSession(Dev.Session("spotify.exe", 10, device: Dev.Headphones));
        h.Engine.SeedSession(Dev.Session("chrome.exe", 20, device: Dev.Headphones));
        h.Start();
        Assert.Equal(Dev.Headphones, h.Coordinator.DefaultOutputDeviceUid);

        DeviceDisconnectedEventArgs? alert = null;
        h.Coordinator.DeviceDisconnected += (_, e) => alert = e;
        h.Engine.SimulateDeviceRemoved(Dev.Headphones, osFallbackUid: Dev.Speakers);

        Assert.Equal(Dev.Hdmi, h.Coordinator.DefaultOutputDeviceUid); // priority beats the OS's own fallback
        Assert.Equal(Dev.Hdmi, h.Engine.GetDefaultDeviceUid(DataFlow.Render));
        Assert.NotNull(alert);
        Assert.Equal("Headphones", alert!.DeviceName);
        Assert.Equal("Monitor", alert.FallbackDeviceName);
        Assert.Equal(2, alert.AffectedAppCount);
    }

    [Fact]
    public void DisconnectAlerts_CanBeDisabled()
    {
        using var h = Create(Dev.Speakers);
        h.Engine.SeedDevice(Dev.Output(Dev.Headphones, "Headphones", DeviceTransport.Usb));
        h.Start();
        h.Coordinator.SetShowDeviceDisconnectAlerts(false);
        h.Coordinator.SetDefaultDevice(Dev.Headphones, DataFlow.Render);
        bool raised = false;
        h.Coordinator.DeviceDisconnected += (_, _) => raised = true;
        h.Engine.SimulateDeviceRemoved(Dev.Headphones);
        Assert.False(raised);
        Assert.Equal(Dev.Speakers, h.Coordinator.DefaultOutputDeviceUid);
    }

    [Fact]
    public void AutoRestore_AppRoutedToDevice_ReturnsAfterReconnect()
    {
        using var h = Create(Dev.Speakers, Dev.Headphones);
        h.Engine.SeedDevice(Dev.Output(Dev.Headphones, "Headphones", DeviceTransport.Usb));
        h.Engine.SeedSession(Dev.Session("spotify.exe", 10));
        h.Start();
        h.Coordinator.SetAppOutputDevice("spotify.exe", Dev.Headphones);
        h.Coordinator.SetAppVolume("spotify.exe", 0.3);
        h.Coordinator.SetAppBoost("spotify.exe", BoostLevel.X3);

        h.Engine.SimulateDeviceRemoved(Dev.Headphones);
        var whileGone = h.Engine.AppStates["spotify.exe"];
        Assert.True(whileGone.FollowsDefault);
        Assert.Equal(Dev.Headphones, h.Settings.Data.AppDeviceRouting["spotify.exe"]); // routing intent kept
        Assert.Equal("Disconnected device · using default", h.Coordinator.GetApp("spotify.exe")!.RoutingSubtitle);

        h.Engine.SimulateDeviceAdded(Dev.Output(Dev.Headphones, "Headphones", DeviceTransport.Usb));
        var restored = h.Engine.AppStates["spotify.exe"];
        Assert.False(restored.FollowsDefault);
        Assert.Equal(Dev.Headphones, restored.DeviceUid);
        Assert.Equal(0.3, restored.SliderVolume, 9);
        Assert.Equal(BoostLevel.X3, restored.Boost);
    }

    [Fact]
    public void UserSelection_IsEchoed_NotTreatedAsDriverSwitch()
    {
        using var h = Create(Dev.Speakers);
        h.Engine.SeedDevice(Dev.Output(Dev.Hdmi, "Monitor", DeviceTransport.Hdmi));
        h.Start();
        var changes = new List<DefaultDeviceChangedEventArgs>();
        h.Coordinator.DefaultDeviceChanged += (_, e) => changes.Add(e);
        Assert.Equal(EngineResult.Ok, h.Coordinator.SetDefaultDevice(Dev.Hdmi, DataFlow.Render));
        Assert.Equal(Dev.Hdmi, h.Coordinator.DefaultOutputDeviceUid);
        Assert.False(Assert.Single(changes).IsAutomatic);
        Assert.Equal(EngineResult.NotFound, h.Coordinator.SetDefaultDevice("nope", DataFlow.Render));
    }

    [Fact]
    public void PriorityReorder_And_HiddenDevices()
    {
        using var h = Create(Dev.Speakers);
        h.Engine.SeedDevice(Dev.Output(Dev.Headphones, "Headphones", DeviceTransport.Usb));
        h.Engine.SeedDevice(Dev.Output(Dev.Hdmi, "Monitor", DeviceTransport.Hdmi));
        h.Start();
        h.Coordinator.MoveDevicePriority(DataFlow.Render, Dev.Hdmi, 0);
        Assert.Equal(Dev.Hdmi, h.Coordinator.OutputDevices[0].Uid);
        Assert.Equal(Dev.Hdmi, h.Settings.Data.OutputDevicePriority[0]);

        Assert.False(h.Coordinator.SetDeviceHidden(Dev.Speakers, true)); // default cannot be hidden
        Assert.True(h.Coordinator.SetDeviceHidden(Dev.Headphones, true));
        Assert.DoesNotContain(h.Coordinator.GetVisibleDevices(DataFlow.Render), d => d.Uid == Dev.Headphones);
        Assert.Contains(Dev.Headphones, h.Settings.Data.HiddenOutputDeviceUIDs);
    }
}

public class AudioEngineCoordinatorInputLockTests
{
    private static CoordinatorHarness Create()
    {
        var h = new CoordinatorHarness();
        h.Engine.SeedDevice(Dev.Output(Dev.Speakers, "Speakers", isDefault: true));
        h.Engine.SeedDevice(Dev.Input(Dev.BuiltInMic, "Built-in Mic", isDefault: true));
        return h;
    }

    [Fact]
    public void HeadsetMicTakeover_IsReverted_WhileLocked()
    {
        using var h = Create();
        h.Start();
        h.Engine.SimulateDeviceAdded(Dev.Input(Dev.BtMic, "Headset Mic", DeviceTransport.Bluetooth));
        Assert.NotNull(h.Coordinator.GetPendingAutoSwitch(DataFlow.Capture));
        h.Clock.Advance(TimeSpan.FromSeconds(3));
        h.Engine.SimulateOsDefaultChange(Dev.BtMic, DataFlow.Capture);
        Assert.Equal(Dev.BuiltInMic, h.Coordinator.DefaultInputDeviceUid);
        Assert.Equal(Dev.BuiltInMic, h.Engine.GetDefaultDeviceUid(DataFlow.Capture));
    }

    [Fact]
    public void PreferredMic_Reconnect_RelocksAutomatically()
    {
        using var h = Create();
        h.Engine.SeedDevice(Dev.Input(Dev.UsbMic, "USB Mic", DeviceTransport.Usb));
        h.Start();
        Assert.Equal(EngineResult.Ok, h.Coordinator.SetDefaultDevice(Dev.UsbMic, DataFlow.Capture));
        Assert.Equal(Dev.UsbMic, h.Settings.Data.PreferredInputDeviceUID);
        Assert.Equal(Dev.UsbMic, h.Coordinator.LockedInputDeviceUid);

        h.Engine.SimulateDeviceRemoved(Dev.UsbMic);
        Assert.Equal(Dev.BuiltInMic, h.Coordinator.DefaultInputDeviceUid);
        Assert.Equal(Dev.BuiltInMic, h.Coordinator.LockedInputDeviceUid);
        Assert.Equal(Dev.UsbMic, h.Coordinator.PreferredInputDeviceUid);

        h.Clock.Advance(TimeSpan.FromSeconds(10));
        h.Engine.SimulateDeviceAdded(Dev.Input(Dev.UsbMic, "USB Mic", DeviceTransport.Usb));
        Assert.Equal(Dev.UsbMic, h.Coordinator.DefaultInputDeviceUid);
        Assert.Equal(Dev.UsbMic, h.Coordinator.LockedInputDeviceUid);
    }

    [Fact]
    public void Unlocked_UserChangeInWindowsSettings_IsAccepted()
    {
        using var h = Create();
        h.Engine.SeedDevice(Dev.Input(Dev.UsbMic, "USB Mic", DeviceTransport.Usb));
        h.Start();
        h.Coordinator.SetLockInputDevice(false);
        h.Clock.Advance(TimeSpan.FromSeconds(5));
        h.Engine.SimulateOsDefaultChange(Dev.UsbMic, DataFlow.Capture);
        Assert.Equal(Dev.UsbMic, h.Coordinator.DefaultInputDeviceUid);
    }
}

public class AudioEngineCoordinatorKeysTests
{
    [Fact]
    public void MediaKeys_StepDefaultDevice_WithHudAndAutoMute()
    {
        using var h = new CoordinatorHarness();
        h.Engine.SeedDevice(Dev.Output(Dev.Speakers, "Speakers", isDefault: true), 0.5f);
        h.Start();
        var huds = new List<VolumeHudEventArgs>();
        h.Coordinator.VolumeHudRequested += (_, e) => huds.Add(e);

        h.Engine.SimulateMediaKey(MediaKey.VolumeUp);
        var speakers = h.Coordinator.FindDevice(Dev.Speakers)!;
        Assert.Equal(0.5625, speakers.Volume, 5);
        Assert.True(h.Engine.TryGetDeviceVolume(Dev.Speakers, out float v, out _));
        Assert.Equal(0.5625f, v, 4);
        Assert.Equal(VolumeHudKind.DeviceVolume, huds[^1].Kind);
        Assert.Equal("Speakers", huds[^1].Title);
        Assert.Equal(56, huds[^1].Percent);

        h.Engine.SimulateMediaKey(MediaKey.VolumeMute);
        Assert.True(speakers.IsMuted);
        h.Engine.SimulateMediaKey(MediaKey.VolumeMute, isRepeat: true);
        Assert.True(speakers.IsMuted); // held mute does not flicker
        h.Engine.SimulateMediaKey(MediaKey.VolumeUp);
        Assert.False(speakers.IsMuted); // volume up unmutes

        h.Coordinator.SetDeviceVolume(Dev.Speakers, 0.05);
        h.Engine.SimulateMediaKey(MediaKey.VolumeDown);
        Assert.True(speakers.IsMuted);
        Assert.Equal(0.0, speakers.Volume, 9);
    }

    [Fact]
    public void Shortcut_TargetsForegroundAudibleApp()
    {
        var fg = new FakeForegroundProvider();
        using var h = new CoordinatorHarness(foreground: fg);
        h.Engine.SeedDevice(Dev.Output(Dev.Speakers, "Speakers", isDefault: true));
        h.Engine.SeedSession(Dev.Session("spotify.exe", 10, name: "Spotify"));
        h.Engine.SeedSession(Dev.Session("chrome.exe", 20, name: "Chrome"));
        h.Start();
        h.Coordinator.SetVolumeHotkeyStep(VolumeHotkeyStep.Coarse);
        h.Coordinator.SetAppVolume("chrome.exe", 0.5);
        fg.Current = new ForegroundAppInfo(20, "chrome.exe", "Chrome", new uint[] { 20 });

        var hud = h.Coordinator.ExecuteShortcut(ShortcutAction.FrontmostAppVolumeDown)!;
        Assert.Equal(VolumeHudKind.AppVolume, hud.Kind);
        Assert.Equal("chrome.exe", hud.AppId);
        Assert.Equal(0.375, h.Coordinator.GetApp("chrome.exe")!.Volume, 9);
        Assert.Equal(1.0, h.Coordinator.GetApp("spotify.exe")!.Volume, 9);

        h.Coordinator.ExecuteShortcut(ShortcutAction.FrontmostAppMuteToggle);
        Assert.True(h.Coordinator.GetApp("chrome.exe")!.IsMuted);
        Assert.Null(h.Coordinator.ExecuteShortcut(ShortcutAction.FrontmostAppMuteToggle, isRepeat: true));
    }

    [Fact]
    public void Shortcut_NothingAudible_ShowsFeedbackHud()
    {
        var fg = new FakeForegroundProvider { Current = new ForegroundAppInfo(55, "notepad.exe", "Notepad", new uint[] { 55 }) };
        using var h = new CoordinatorHarness(foreground: fg);
        h.Engine.SeedDevice(Dev.Output(Dev.Speakers, "Speakers", isDefault: true));
        h.Engine.SeedSession(Dev.Session("vlc.exe", 10, active: false));
        h.Start();
        var hud = h.Coordinator.ExecuteShortcut(ShortcutAction.FrontmostAppVolumeUp)!;
        Assert.Equal(VolumeHudKind.NoControllableApp, hud.Kind);
        Assert.Equal("Notepad", hud.Title);
    }

    [Fact]
    public void TogglePopupShortcut_RaisesEvent()
    {
        using var h = new CoordinatorHarness();
        h.Start();
        int toggles = 0;
        h.Coordinator.TogglePopupRequested += (_, _) => toggles++;
        h.Coordinator.ExecuteShortcut(ShortcutAction.TogglePopup);
        Assert.Equal(1, toggles);
    }

    [Fact]
    public void DdcWrites_AreRateLimitedTo80ms_AndMuteSavesVolume()
    {
        using var h = new CoordinatorHarness();
        h.Engine.SeedDevice(Dev.Output(Dev.Monitor, "Dell Monitor", DeviceTransport.DisplayPort, isDefault: true, tier: VolumeTier.Ddc), 0.4f);
        h.Start();
        var dev = h.Coordinator.FindDevice(Dev.Monitor)!;
        Assert.Equal(VolumeTier.Ddc, dev.EffectiveVolumeTier);

        int Writes() => h.Engine.Calls.Count(c => c.StartsWith($"SetDeviceVolume({Dev.Monitor}", StringComparison.Ordinal));
        int baseline = Writes();
        h.Coordinator.SetDeviceVolume(Dev.Monitor, 0.50);
        h.Coordinator.SetDeviceVolume(Dev.Monitor, 0.55);
        h.Coordinator.SetDeviceVolume(Dev.Monitor, 0.60);
        Assert.Equal(baseline + 1, Writes());
        h.Clock.Advance(TimeSpan.FromMilliseconds(80));
        Assert.Equal(baseline + 2, Writes());
        Assert.True(h.Engine.TryGetDeviceVolume(Dev.Monitor, out float v, out _));
        Assert.Equal(0.60f, v, 4);
        Assert.Equal(60, h.Settings.Data.DdcVolumes[Dev.Monitor]);

        h.Coordinator.SetDeviceMuted(Dev.Monitor, true);
        Assert.Equal(60, h.Settings.Data.DdcSavedVolumes[Dev.Monitor]);
        Assert.True(h.Settings.Data.DdcMuteStates[Dev.Monitor]);
        h.Coordinator.SetDeviceMuted(Dev.Monitor, false);
        Assert.False(h.Settings.Data.DdcMuteStates[Dev.Monitor]);
        Assert.Equal(0.6, dev.Volume, 5);
    }

    [Fact]
    public void SoftwareTierOverride_PersistsVolume()
    {
        using var h = new CoordinatorHarness();
        h.Engine.SeedDevice(Dev.Output(Dev.Hdmi, "TV", DeviceTransport.Hdmi, isDefault: true));
        h.Start();
        h.Coordinator.SetDeviceSoftwareVolumeOverride(Dev.Hdmi, true);
        var dev = h.Coordinator.FindDevice(Dev.Hdmi)!;
        Assert.Equal(VolumeTier.Software, dev.EffectiveVolumeTier);
        Assert.Equal("Software (override)", dev.VolumeTierBadge);
        h.Coordinator.SetDeviceVolume(Dev.Hdmi, 0.3);
        Assert.Equal(0.3, h.Settings.Data.SoftwareDeviceVolumes[Dev.Hdmi], 9);
        h.Coordinator.SetDeviceMuted(Dev.Hdmi, true);
        Assert.Equal(0.3, h.Settings.Data.SoftwareDeviceSavedVolumes[Dev.Hdmi], 9);
    }

    [Fact]
    public void LoudnessToggle_IsUnified()
    {
        using var h = new CoordinatorHarness();
        h.Start();
        h.Coordinator.SetLoudnessEnabled(true);
        Assert.Equal((true, true), h.Engine.GlobalDsp);
        Assert.True(h.Coordinator.IsLoudnessEnabled);
        h.Coordinator.SetLoudnessEnabled(false);
        Assert.Equal((false, false), h.Engine.GlobalDsp);
    }

    [Fact]
    public void ResetAllSettings_ReloadsCoordinator()
    {
        using var h = new CoordinatorHarness();
        h.Engine.SeedDevice(Dev.Output(Dev.Speakers, "Speakers", isDefault: true));
        h.Engine.SeedSession(Dev.Session("spotify.exe", 10));
        h.Start();
        h.Coordinator.SetAppVolume("spotify.exe", 0.2);
        h.Settings.ResetToDefaults();
        Assert.Equal(1.0, h.Coordinator.GetApp("spotify.exe")!.Volume, 9);
        Assert.Equal(1.0, h.Engine.AppStates["spotify.exe"].SliderVolume, 9);
    }
}
