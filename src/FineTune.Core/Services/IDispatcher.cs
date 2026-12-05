// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

namespace FineTune.Services;

/// <summary>
/// Marshals work onto the thread that owns observable state (the UI thread in the app).
/// The App provides a DispatcherQueue-backed implementation (FineTune.Services.DispatcherQueueDispatcher).
/// </summary>
public interface IDispatcher
{
    /// <summary>True when the caller is already on the owning thread.</summary>
    bool HasThreadAccess { get; }

    /// <summary>Queues <paramref name="action"/> to run on the owning thread.</summary>
    void Post(Action action);
}

/// <summary>Runs actions inline (tests, design-time, single-threaded hosts).</summary>
public sealed class ImmediateDispatcher : IDispatcher
{
    public static ImmediateDispatcher Instance { get; } = new();

    public bool HasThreadAccess => true;

    public void Post(Action action) => action();
}

public static class DispatcherExtensions
{
    /// <summary>Runs inline when on the owning thread, otherwise posts.</summary>
    public static void Run(this IDispatcher dispatcher, Action action)
    {
        if (dispatcher.HasThreadAccess) action();
        else dispatcher.Post(action);
    }
}
