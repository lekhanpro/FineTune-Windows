// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using FineTune.Models;
using FineTune.Services;

namespace FineTune.Tests;

public class TargetAppResolverTests
{
    private const uint Own = 4242;

    private static AudioApp App(string id, bool audible, params uint[] pids)
        => new(id) { IsActive = true, IsAudible = audible, ProcessIds = pids, PrimaryProcessId = pids.FirstOrDefault() };

    [Fact]
    public void PrefersAudibleForegroundApp_AndRemembersIt()
    {
        var fg = new FakeForegroundProvider();
        var resolver = new TargetAppResolver(fg, Own);
        var spotify = App("spotify.exe", true, 100);
        var chrome = App("chrome.exe", true, 200, 201);
        fg.Current = new ForegroundAppInfo(201, "chrome.exe", "Chrome", new uint[] { 201, 200 });

        var r = resolver.Resolve(new[] { spotify, chrome });
        Assert.Same(chrome, r.App);
        Assert.Equal(TargetResolutionReason.Foreground, r.Reason);
        Assert.Equal("chrome.exe", resolver.LastTargetedAppId);

        // Foreground moves to a silent app: the last targeted (still audible) app wins.
        fg.Current = new ForegroundAppInfo(300, "notepad.exe", "Notepad", new uint[] { 300 });
        r = resolver.Resolve(new[] { spotify, chrome });
        Assert.Same(chrome, r.App);
        Assert.Equal(TargetResolutionReason.LastTargeted, r.Reason);
    }

    [Fact]
    public void MatchesForegroundThroughProcessAncestry()
    {
        var fg = new FakeForegroundProvider { Current = new ForegroundAppInfo(555, "helper.exe", "Helper", new uint[] { 555, 200 }) };
        var resolver = new TargetAppResolver(fg, Own);
        var discord = App("discord.exe", true, 200);
        Assert.Same(discord, resolver.Resolve(new[] { App("spotify.exe", true, 100), discord }).App);
    }

    [Fact]
    public void FallsBackToFirstAudible()
    {
        var resolver = new TargetAppResolver(new FakeForegroundProvider(), Own);
        var silent = App("vlc.exe", false, 1);
        var playing = App("spotify.exe", true, 2);
        var r = resolver.Resolve(new[] { silent, playing });
        Assert.Same(playing, r.App);
        Assert.Equal(TargetResolutionReason.FirstAudible, r.Reason);
    }

    [Fact]
    public void PeakAboveThreshold_CountsAsAudible()
    {
        var resolver = new TargetAppResolver(new FakeForegroundProvider(), Own);
        var app = App("game.exe", false, 7);
        app.PeakLevel = 0.01;
        Assert.Same(app, resolver.Resolve(new[] { app }).App);
    }

    [Fact]
    public void ExcludesSelfSystemDaemonsAndIgnoredApps()
    {
        var fg = new FakeForegroundProvider { Current = new ForegroundAppInfo(Own, "finetune.exe", "FineTune", new uint[] { Own }) };
        var resolver = new TargetAppResolver(fg, Own);
        var self = App("finetune.exe", true, Own);
        var audiodg = App("audiodg.exe", true, 10);
        var ignored = App("teams.exe", true, 11);
        ignored.IsIgnored = true;
        var r = resolver.Resolve(new[] { self, audiodg, ignored });
        Assert.Null(r.App);
        Assert.Equal(TargetResolutionReason.NothingAudible, r.Reason);
        Assert.Null(r.Foreground); // FineTune itself is never "the frontmost app"
    }

    [Fact]
    public void NothingAudible_ReportsForegroundForFeedbackHud()
    {
        var fg = new FakeForegroundProvider { Current = new ForegroundAppInfo(12, "notepad.exe", "Notepad", new uint[] { 12 }) };
        var r = new TargetAppResolver(fg, Own).Resolve(new[] { App("vlc.exe", false, 1) });
        Assert.Null(r.App);
        Assert.Equal("notepad.exe", r.Foreground?.AppId);
    }
}

public class ShortcutsRegistryTests
{
    private static readonly KeyBinding CtrlAltP = new(HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x50);
    private static readonly KeyBinding CtrlAltUp = new(HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x26);

    [Fact]
    public void SetBinding_PersistsAndDisplacesDuplicates()
    {
        using var dir = new TempDir();
        var settings = new SettingsManager(dir.File("settings.json"), new ManualClock());
        settings.Load();
        var registry = new ShortcutsRegistry(settings);

        Assert.Null(registry.SetBinding(ShortcutAction.TogglePopup, CtrlAltP));
        Assert.Equal(CtrlAltP, settings.AppSettings.CustomShortcuts["togglePopup"]);
        Assert.Equal(ShortcutAction.TogglePopup, registry.SetBinding(ShortcutAction.FrontmostAppMuteToggle, CtrlAltP));
        Assert.Null(registry.GetBinding(ShortcutAction.TogglePopup));
        Assert.Equal(ShortcutAction.FrontmostAppMuteToggle, registry.FindAction(CtrlAltP));

        settings.FlushSync();
        var reloaded = new SettingsManager(dir.File("settings.json"), new ManualClock());
        reloaded.Load();
        var registry2 = new ShortcutsRegistry(reloaded);
        Assert.Equal(CtrlAltP, registry2.GetBinding(ShortcutAction.FrontmostAppMuteToggle));
        Assert.Equal("Ctrl+Alt+P", registry2.GetBinding(ShortcutAction.FrontmostAppMuteToggle)!.DisplayString);

        registry2.ClearBinding(ShortcutAction.FrontmostAppMuteToggle);
        Assert.Empty(reloaded.AppSettings.CustomShortcuts);
        settings.Dispose();
        reloaded.Dispose();
    }

    [Fact]
    public void InvalidBindings_AreRejected()
    {
        var registry = new ShortcutsRegistry();
        Assert.Throws<ArgumentException>(() => registry.SetBinding(ShortcutAction.TogglePopup, new KeyBinding(HotkeyModifiers.None, 0x41)));
        Assert.Throws<ArgumentException>(() => registry.SetBinding(ShortcutAction.TogglePopup, new KeyBinding(HotkeyModifiers.Control, 0x11)));
        Assert.True(new KeyBinding(HotkeyModifiers.None, 0x7A).IsValid); // F11 alone is allowed
        Assert.Equal(new[] { "Ctrl", "Alt", "↑" }, CtrlAltUp.KeyCaps);
    }

    [Fact]
    public void Invoke_DropsRepeatsForNonRepeatableActions()
    {
        var registry = new ShortcutsRegistry();
        var fired = new List<(ShortcutAction, bool)>();
        registry.ActionInvoked += (_, e) => fired.Add((e.Action, e.IsRepeat));
        Assert.True(registry.Invoke(ShortcutAction.FrontmostAppVolumeUp, isRepeat: true));
        Assert.False(registry.Invoke(ShortcutAction.TogglePopup, isRepeat: true));
        Assert.False(registry.Invoke(ShortcutAction.FrontmostAppMuteToggle, isRepeat: true));
        Assert.True(registry.Invoke(ShortcutAction.TogglePopup));
        Assert.Equal(new[] { (ShortcutAction.FrontmostAppVolumeUp, true), (ShortcutAction.TogglePopup, false) }, fired);
    }

    [Fact]
    public void KeyRepeatTiming_450Then60()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(450), ShortcutsRegistry.KeyRepeatInitialDelay);
        Assert.Equal(TimeSpan.FromMilliseconds(60), ShortcutsRegistry.KeyRepeatInterval);
        Assert.Equal(0, ShortcutsRegistry.RepeatCountAfter(TimeSpan.FromMilliseconds(449)));
        Assert.Equal(1, ShortcutsRegistry.RepeatCountAfter(TimeSpan.FromMilliseconds(450)));
        Assert.Equal(1, ShortcutsRegistry.RepeatCountAfter(TimeSpan.FromMilliseconds(509)));
        Assert.Equal(2, ShortcutsRegistry.RepeatCountAfter(TimeSpan.FromMilliseconds(510)));
        Assert.Equal(TimeSpan.FromMilliseconds(450), ShortcutsRegistry.NextRepeatDelay(0));
        Assert.Equal(TimeSpan.FromMilliseconds(60), ShortcutsRegistry.NextRepeatDelay(3));
    }

    [Fact]
    public void ApplyVolumeStep_SemanticsAndKeys()
    {
        var up = ShortcutsRegistry.ApplyVolumeStep(new VolumeState(0.5, true), ShortcutAction.FrontmostAppVolumeUp, VolumeHotkeyStep.Coarse);
        Assert.Equal(new VolumeState(0.625, false), up);
        var mute = ShortcutsRegistry.ApplyVolumeStep(new VolumeState(0.5, false), ShortcutAction.FrontmostAppMuteToggle, VolumeHotkeyStep.Coarse);
        Assert.True(mute.Muted);
        Assert.Equal(
            new[] { "togglePopup", "frontmostAppVolumeUp", "frontmostAppVolumeDown", "frontmostAppMuteToggle" },
            ShortcutActionExtensions.All.Select(a => a.Key()).ToArray());
        Assert.Equal(ShortcutAction.FrontmostAppVolumeDown, ShortcutActionExtensions.FromKey("FRONTMOSTAPPVOLUMEDOWN"));
    }
}

public class UrlHandlerTests
{
    private sealed class FakeController : IAppVolumeController
    {
        public Dictionary<string, VolumeState> States { get; } = new(StringComparer.OrdinalIgnoreCase)
        {
            ["spotify.exe"] = new VolumeState(0.5, false),
            ["chrome.exe"] = new VolumeState(0.8, true),
        };

        public Dictionary<string, string?> Devices { get; } = new(StringComparer.OrdinalIgnoreCase);

        public string ResolveAppId(string requested)
        {
            string n = AppIdentity.Normalize(requested);
            if (!AppIdentity.IsAumid(n) && !n.Contains('.')) n += ".exe";
            return n;
        }

        public IReadOnlyCollection<string> KnownAppIds => States.Keys.ToList();

        public VolumeState GetAppVolumeState(string appId) => States.TryGetValue(appId, out var s) ? s : new VolumeState(1.0, false);

        public void SetAppVolume(string appId, double sliderVolume) => States[appId] = GetAppVolumeState(appId) with { Volume = sliderVolume };

        public void SetAppMuted(string appId, bool muted) => States[appId] = GetAppVolumeState(appId) with { Muted = muted };

        public bool TrySetAppOutputDevice(string appId, string deviceUidOrName)
        {
            if (deviceUidOrName == "missing") return false;
            Devices[appId] = deviceUidOrName == "default" ? null : deviceUidOrName;
            return true;
        }
    }

    [Fact]
    public void SetVolumes_MultiplePairs_IncludingInactiveApps()
    {
        var c = new FakeController();
        var r = new UrlHandler(c).Handle("finetune://set-volumes?app=spotify.exe&volume=30&app=VLC&volume=75%25");
        Assert.True(r.Success);
        Assert.Equal(0.30, c.States["spotify.exe"].Volume, 9);
        Assert.Equal(0.75, c.States["vlc.exe"].Volume, 9);
        Assert.Equal(new[] { "spotify.exe", "vlc.exe" }, r.AffectedAppIds);
    }

    [Theory]
    [InlineData("up", 0.55)]
    [InlineData("+", 0.55)]
    [InlineData("down", 0.45)]
    [InlineData("-", 0.45)]
    public void StepVolume_FivePercent(string direction, double expected)
    {
        var c = new FakeController();
        Assert.True(new UrlHandler(c).Handle($"finetune://step-volume?app=spotify.exe&direction={direction}").Success);
        Assert.Equal(expected, c.States["spotify.exe"].Volume, 9);
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("1", true)]
    [InlineData("YES", true)]
    [InlineData("false", false)]
    [InlineData("0", false)]
    [InlineData("no", false)]
    public void SetMute_AcceptsBooleanSpellings(string value, bool muted)
    {
        var c = new FakeController();
        Assert.True(new UrlHandler(c).Handle($"finetune://set-mute?app=chrome.exe&muted={value}").Success);
        Assert.Equal(muted, c.States["chrome.exe"].Muted);
    }

    [Fact]
    public void ToggleMute_AndCaseInsensitiveCommand()
    {
        var c = new FakeController();
        Assert.True(new UrlHandler(c).Handle("FINETUNE://Toggle-Mute?APP=Spotify.EXE").Success);
        Assert.True(c.States["spotify.exe"].Muted);
    }

    [Fact]
    public void SetDevice_ReportsUnknownDevice()
    {
        var c = new FakeController();
        var h = new UrlHandler(c);
        Assert.True(h.Handle("finetune://set-device?app=spotify.exe&device=%7B0.0.0.00000000%7D.%7Babc%7D").Success);
        Assert.Equal("{0.0.0.00000000}.{abc}", c.Devices["spotify.exe"]);
        var fail = h.Handle("finetune://set-device?app=spotify.exe&device=missing");
        Assert.False(fail.Success);
        Assert.NotEmpty(fail.Errors);
    }

    [Fact]
    public void Reset_SingleAndAll()
    {
        var c = new FakeController();
        var h = new UrlHandler(c);
        Assert.True(h.Handle("finetune://reset?app=chrome.exe").Success);
        Assert.Equal(new VolumeState(1.0, false), c.States["chrome.exe"]);
        Assert.Equal(0.5, c.States["spotify.exe"].Volume);
        c.States["spotify.exe"] = new VolumeState(0.1, true);
        Assert.True(h.Handle("finetune://reset").Success);
        Assert.All(c.States.Values, s => Assert.Equal(new VolumeState(1.0, false), s));
    }

    [Theory]
    [InlineData("https://example.com")]
    [InlineData("finetune://explode")]
    [InlineData("finetune://set-volumes")]
    [InlineData("finetune://set-volumes?app=x&volume=loud")]
    [InlineData("finetune://step-volume?app=x&direction=sideways")]
    [InlineData("finetune://set-mute?app=x&muted=maybe")]
    [InlineData("finetune://toggle-mute")]
    [InlineData("finetune://set-device?app=x")]
    public void InvalidUrls_FailWithoutSideEffects(string url)
    {
        var c = new FakeController();
        var before = c.States.ToDictionary(kv => kv.Key, kv => kv.Value);
        var r = new UrlHandler(c).Handle(url);
        Assert.False(r.Success);
        Assert.NotEmpty(r.Errors);
        Assert.Equal(before, c.States);
    }

    [Fact]
    public void Parse_KeepsLiteralPlus_AndClampsPercent()
    {
        Assert.True(UrlHandler.TryParse("finetune:step-volume?app=a&direction=+", out var cmd, out _));
        Assert.Equal(1, cmd!.Direction);
        Assert.True(UrlHandler.TryParse("finetune://set-volumes?app=a&volume=150", out cmd, out _));
        Assert.Equal(100, cmd!.Volumes[0].Percent);
        Assert.True(UrlHandler.TryParse("finetune://set-volumes?app=a&volume=10&app=b", out cmd, out _));
        Assert.Single(cmd!.Volumes);
        Assert.NotEmpty(cmd.Warnings);
    }

    [Fact]
    public void WorksAgainstTheRealCoordinator_ForInactiveApps()
    {
        using var h = new CoordinatorHarness();
        h.Engine.SeedDevice(Dev.Output(Dev.Speakers, "Speakers", isDefault: true));
        h.Start();
        var url = new UrlHandler(h.Coordinator);
        Assert.True(url.Handle("finetune://set-volumes?app=Spotify&volume=40").Success);
        Assert.Equal(0.4, h.Settings.Data.AppVolumes["spotify.exe"], 9);
        Assert.True(url.Handle("finetune://set-mute?app=spotify.exe&muted=1").Success);
        Assert.True(h.Settings.Data.AppMutes["spotify.exe"]);

        // When the app starts later it picks up the pre-configured state.
        h.Engine.SimulateSessionAdded(Dev.Session("spotify.exe", 77));
        var app = h.Coordinator.GetApp("spotify.exe")!;
        Assert.Equal(0.4, app.Volume, 9);
        Assert.True(app.IsMuted);
        Assert.True(h.Engine.AppStates["spotify.exe"].Muted);
    }
}
