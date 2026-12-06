// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

namespace FineTune.Services;

/// <summary>One spectrum analyser frame: log-spaced bars 0..1 (with fall-off smoothing).</summary>
public sealed record SpectrumFrame(string AppId, float[] Bins);

/// <summary>
/// Live spectrum analyser feed (48 log-spaced bars behind the EQ sliders). Polls IAudioEngine.GetAppSpectrum at
/// 30 fps ONLY while at least one subscription exists; dispose the subscription when the EQ panel closes.
/// Bars rise instantly and fall by <see cref="FallPerFrame"/> per frame. UI-thread affine.
/// </summary>
public sealed class SpectrumService : IDisposable
{
    public const int DefaultBinCount = 48;
    public const float FallPerFrame = 0.82f;
    public static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(33);

    private readonly IAudioEngine _engine;
    private readonly ClockTicker _ticker;
    private readonly List<Subscription> _subscriptions = new();
    private bool _disposed;

    public SpectrumService(IAudioEngine engine, IClock? clock = null, IDispatcher? dispatcher = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _ticker = new ClockTicker(clock ?? SystemClock.Instance, dispatcher ?? ImmediateDispatcher.Instance, FrameInterval, PollNow);
    }

    public bool IsPolling => _ticker.IsRunning;

    public int SubscriberCount => _subscriptions.Count;

    /// <summary>Starts delivering frames for <paramref name="appId"/>; the first frame is delivered immediately.</summary>
    public IDisposable Subscribe(string appId, Action<SpectrumFrame> onFrame, int binCount = DefaultBinCount)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(SpectrumService));
        if (string.IsNullOrWhiteSpace(appId)) throw new ArgumentException("appId required", nameof(appId));
        ArgumentNullException.ThrowIfNull(onFrame);
        var sub = new Subscription(this, appId.Trim(), onFrame, Math.Clamp(binCount, 1, 256));
        _subscriptions.Add(sub);
        _ticker.Start();
        Deliver(sub);
        return sub;
    }

    /// <summary>Polls every subscription once (the ticker calls this at 30 fps).</summary>
    public void PollNow()
    {
        if (_disposed) return;
        foreach (var sub in _subscriptions.ToArray())
        {
            // A callback may dispose another subscription (or the service) mid-frame.
            if (_disposed) return;
            if (!sub.IsDisposed) Deliver(sub);
        }
    }

    /// <summary>Centre frequencies of <paramref name="binCount"/> log-spaced bands between minHz and maxHz.</summary>
    public static double[] LogBandCenters(int binCount, double minHz = 20, double maxHz = 20000)
    {
        if (binCount <= 0) return Array.Empty<double>();
        var result = new double[binCount];
        double lo = Math.Log(minHz), hi = Math.Log(maxHz);
        for (int i = 0; i < binCount; i++)
        {
            double x = (i + 0.5) / binCount;
            result[i] = Math.Exp(lo + (hi - lo) * x);
        }
        return result;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _subscriptions.Clear();
        _ticker.Dispose();
    }

    private void Deliver(Subscription sub)
    {
        Span<float> raw = sub.Raw;
        int n = _engine.GetAppSpectrum(sub.AppId, raw);
        if (n < raw.Length) raw[Math.Max(0, n)..].Clear();
        for (int i = 0; i < raw.Length; i++)
        {
            float v = float.IsFinite(raw[i]) ? Math.Clamp(raw[i], 0f, 1f) : 0f;
            float fallen = sub.Display[i] * FallPerFrame;
            sub.Display[i] = v > fallen ? v : fallen;
        }
        sub.OnFrame(new SpectrumFrame(sub.AppId, (float[])sub.Display.Clone()));
    }

    private void Remove(Subscription sub)
    {
        _subscriptions.Remove(sub);
        if (_subscriptions.Count == 0) _ticker.Stop();
    }

    private sealed class Subscription : IDisposable
    {
        private readonly SpectrumService _owner;
        private bool _disposed;

        public Subscription(SpectrumService owner, string appId, Action<SpectrumFrame> onFrame, int binCount)
        {
            _owner = owner;
            AppId = appId;
            OnFrame = onFrame;
            Raw = new float[binCount];
            Display = new float[binCount];
        }

        public string AppId { get; }
        public Action<SpectrumFrame> OnFrame { get; }
        public float[] Raw { get; }
        public float[] Display { get; }
        public bool IsDisposed => _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _owner.Remove(this);
        }
    }
}
