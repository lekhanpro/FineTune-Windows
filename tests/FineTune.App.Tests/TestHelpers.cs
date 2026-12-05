// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Net;
using System.Reflection;
using FineTune.Models;
using FineTune.Services;

namespace FineTune.Tests;

/// <summary>A unique temporary directory deleted on dispose.</summary>
public sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "FineTune.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // Best effort.
        }
        catch (UnauthorizedAccessException)
        {
            // Best effort.
        }
    }
}

public static class TestData
{
    public static string Read(string name)
    {
        var asm = Assembly.GetExecutingAssembly();
        using var stream = asm.GetManifestResourceStream("FineTune.Tests.TestData." + name)
            ?? throw new InvalidOperationException("Missing embedded test resource " + name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

public static class Dev
{
    public const string Speakers = "{0.0.0.00000000}.{speakers}";
    public const string Headphones = "{0.0.0.00000000}.{headphones}";
    public const string Hdmi = "{0.0.0.00000000}.{hdmi}";
    public const string BtHeadset = "{0.0.0.00000000}.{bt-headset}";
    public const string Monitor = "{0.0.0.00000000}.{ddc-monitor}";
    public const string BuiltInMic = "{0.0.1.00000000}.{builtin-mic}";
    public const string UsbMic = "{0.0.1.00000000}.{usb-mic}";
    public const string BtMic = "{0.0.1.00000000}.{bt-mic}";

    public static AudioDeviceInfo Output(string uid, string name, DeviceTransport transport = DeviceTransport.BuiltIn,
        bool isDefault = false, VolumeTier tier = VolumeTier.Hardware)
        => new()
        {
            Uid = uid, Name = name, Flow = DataFlow.Render, Transport = transport, IsDefault = isDefault, IsDefaultComms = isDefault,
            VolumeTier = tier, SampleRate = 48000, BitsPerSample = 24, Channels = 2,
            FormFactor = transport == DeviceTransport.Hdmi ? DeviceFormFactor.DigitalDisplay : DeviceFormFactor.Speakers,
            SupportsAutoEQ = transport is DeviceTransport.Bluetooth or DeviceTransport.Usb,
        };

    public static AudioDeviceInfo Input(string uid, string name, DeviceTransport transport = DeviceTransport.BuiltIn, bool isDefault = false)
        => new()
        {
            Uid = uid, Name = name, Flow = DataFlow.Capture, Transport = transport, IsDefault = isDefault, IsDefaultComms = isDefault,
            VolumeTier = VolumeTier.Hardware, SampleRate = 48000, BitsPerSample = 16, Channels = 1, FormFactor = DeviceFormFactor.Microphone,
        };

    public static AudioSessionInfo Session(string appId, uint pid, bool active = true, string? device = Speakers, string? name = null)
        => new() { AppId = appId, ProcessId = pid, IsActive = active, DeviceUid = device, DisplayName = name ?? string.Empty };
}

/// <summary>Coordinator + fake engine + manual clock + temp settings, wired like the app (ImmediateDispatcher).</summary>
public sealed class CoordinatorHarness : IDisposable
{
    private readonly TempDir _dir = new();

    public CoordinatorHarness(EngineTier tier = EngineTier.FullDsp, Action<SettingsData>? seedSettings = null, IForegroundAppProvider? foreground = null)
    {
        Clock = new ManualClock();
        Engine = new FakeAudioEngine(tier);
        Settings = new SettingsManager(_dir.File("settings.json"), Clock);
        Settings.Load();
        if (seedSettings is not null) Settings.Update(seedSettings);
        Foreground = foreground ?? new NullForegroundAppProvider();
        Resolver = new TargetAppResolver(Foreground, ownProcessId: 999_999);
        Coordinator = new AudioEngineCoordinator(Engine, Settings, Clock, ImmediateDispatcher.Instance, null, Resolver);
    }

    public ManualClock Clock { get; }
    public FakeAudioEngine Engine { get; }
    public SettingsManager Settings { get; }
    public IForegroundAppProvider Foreground { get; }
    public TargetAppResolver Resolver { get; }
    public AudioEngineCoordinator Coordinator { get; }
    public string SettingsPath => Settings.SettingsPath;

    public EngineResult Start() => Coordinator.Start(_dir.File("journal.json"));

    public void Dispose()
    {
        Coordinator.Dispose();
        Settings.Dispose();
        _dir.Dispose();
    }
}

/// <summary>HttpMessageHandler returning canned responses and recording requests.</summary>
public sealed class FakeHttpHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

    public FakeHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

    public List<Uri> Requests { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        lock (Requests) Requests.Add(request.RequestUri!);
        return Task.FromResult(_respond(request));
    }

    public static HttpResponseMessage Text(string body, HttpStatusCode code = HttpStatusCode.OK)
        => new(code) { Content = new StringContent(body) };
}

public sealed class FakeForegroundProvider : IForegroundAppProvider
{
    public ForegroundAppInfo? Current { get; set; }

    public ForegroundAppInfo? GetForegroundApp() => Current;
}
