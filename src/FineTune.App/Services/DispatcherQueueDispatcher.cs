// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using Microsoft.UI.Dispatching;

namespace FineTune.Services;

/// <summary><see cref="IDispatcher"/> backed by the WinUI UI-thread <see cref="DispatcherQueue"/>.</summary>
public sealed class DispatcherQueueDispatcher : IDispatcher
{
    private readonly DispatcherQueue _queue;

    public DispatcherQueueDispatcher(DispatcherQueue queue)
    {
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
    }

    public DispatcherQueue Queue => _queue;

    public bool HasThreadAccess => _queue.HasThreadAccess;

    /// <summary>Queues the action; silently dropped when the queue is shutting down (app exit).</summary>
    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        _queue.TryEnqueue(DispatcherQueuePriority.Normal, () => action());
    }
}
